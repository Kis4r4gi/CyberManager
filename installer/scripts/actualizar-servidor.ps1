#Requires -Version 5.1
<#
.SYNOPSIS
    Instala un paquete de actualizacion del servidor de CyberManager y lo reinicia.

.DESCRIPTION
    Lo ejecuta el servidor despues de descargar y verificar el paquete publicado en
    GitHub. El script:

    1. Detiene el servidor y, si existe, la tarea programada CyberManagerServer.
    2. Guarda un respaldo de los binarios y portales actuales.
    3. Reemplaza los binarios del servidor, la consola de administración y los
       scripts, conservando la base de datos, appsettings.json, Logs, keys,
       Assets y los respaldos del negocio.
    4. Inicia de nuevo la tarea programada o el ejecutable del servidor.
    5. Si algo falla, restaura el respaldo y vuelve a iniciar la version anterior.

    Deja el resultado en %ProgramData%\CyberManager\Updates\last-update.json y el
    registro completo en la misma carpeta.

.PARAMETER AppDir
    Carpeta raiz de la instalacion (por ejemplo C:\CyberManager\Servidor).

.PARAMETER StageDir
    Carpeta donde el servidor extrajo el paquete. Debe contener Server\, Admin\ y Scripts\.

.PARAMETER ZipPath
    Paquete descargado. Se elimina despues de una actualizacion correcta.

.PARAMETER Version
    Version que se esta instalando.

.PARAMETER Port
    Puerto local del servidor para comprobar /api/health.

.PARAMETER SkipStart
    Aplica los archivos pero no inicia el servidor. Se usa en pruebas.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$AppDir,

    [Parameter(Mandatory = $true)]
    [string]$StageDir,

    [string]$ZipPath,

    [Parameter(Mandatory = $true)]
    [string]$Version,

    [int]$Port = 5080,

    [switch]$SkipStart
)

$ErrorActionPreference = 'Stop'

$AppDir = [System.IO.Path]::GetFullPath($AppDir)
$StageDir = [System.IO.Path]::GetFullPath($StageDir)
# Instalación unificada: el servidor vive en la raíz de AppDir (sin subcarpeta Server).
# Compatibilidad: si existe el layout antiguo (AppDir\Server\CyberManager.Server.exe) y
# no existe el ejecutable en la raíz, se usa el layout antiguo.
$legacyServerDir = Join-Path $AppDir 'Server'
$rootExe = Join-Path $AppDir 'CyberManager.Server.exe'
if ((Test-Path -LiteralPath (Join-Path $legacyServerDir 'CyberManager.Server.exe')) -and -not (Test-Path -LiteralPath $rootExe)) {
    $serverDir = $legacyServerDir
} else {
    $serverDir = $AppDir
}
$scriptsDir = Join-Path $AppDir 'scripts'
$adminDir = Join-Path $AppDir 'Admin'
$serverExe = Join-Path $serverDir 'CyberManager.Server.exe'
$taskName = 'CyberManagerServer'
$updateRoot = Join-Path $env:ProgramData 'CyberManager\Updates'

if (-not (Test-Path -LiteralPath $updateRoot)) {
    New-Item -ItemType Directory -Force -Path $updateRoot | Out-Null
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$logFile = Join-Path $updateRoot ("actualizacion-{0}-{1}.log" -f $Version, $stamp)
$backupRoot = Join-Path $AppDir ("_server-pre-{0}-{1}" -f $Version, $stamp)

function Write-Log([string]$Message) {
    $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
    Write-Host $line
}

function Write-Result([string]$State, [string]$Message) {
    $result = [ordered]@{
        state      = $State
        version    = $Version
        message    = $Message
        logFile    = $logFile
        updatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    }

    $json = $result | ConvertTo-Json
    [System.IO.File]::WriteAllText(
        (Join-Path $updateRoot 'last-update.json'),
        $json,
        (New-Object System.Text.UTF8Encoding($false)))
}

function Get-AppProcesses {
    foreach ($name in @('CyberManager.Server', 'CyberManager', 'CyberManager.Admin')) {
        Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object {
            try {
                $_.Path -and
                $_.Path.StartsWith($serverDir, [System.StringComparison]::OrdinalIgnoreCase)
            }
            catch {
                $false
            }
        }
    }
}

function Stop-AppProcesses([int]$TimeoutSeconds) {
    Write-Log 'Deteniendo todas las instancias de CyberManager.Server.exe y CyberManager.Admin.exe...'

    # Primero mata por imagen: es la garantía principal, incluso si el proceso fue
    # iniciado desde una ruta temporal o no está registrado como tarea/servicio.
    foreach ($image in @('CyberManager.Server.exe', 'CyberManager.Admin.exe', 'CyberManager.exe')) {
        try {
            & (Join-Path $env:SystemRoot 'System32\taskkill.exe') /F /IM $image /T 2>$null
            if ($LASTEXITCODE -gt 1) {
                Write-Log "taskkill /IM $image devolvió código $LASTEXITCODE."
            }
        }
        catch {
            Write-Log "No se pudo ejecutar taskkill /IM $image`: $($_.Exception.Message)"
        }
    }

    # También mata por PID cualquier proceso que siga ocupando el puerto configurado.
    try {
        foreach ($pid in @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
                    Select-Object -ExpandProperty OwningProcess -Unique)) {
            if ($pid) {
                Write-Log "Deteniendo PID $pid que ocupa el puerto $Port..."
                & (Join-Path $env:SystemRoot 'System32\taskkill.exe') /F /PID $pid /T 2>$null
            }
        }
    }
    catch {
        Write-Log "No se pudo detener por puerto: $($_.Exception.Message)"
    }

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $serverRunning = Get-Process -Name 'CyberManager.Server' -ErrorAction SilentlyContinue
        $adminRunning = Get-Process -Name 'CyberManager.Admin' -ErrorAction SilentlyContinue
        $portOwner = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
        if (-not $serverRunning -and -not $adminRunning -and -not $portOwner) { break }
        Start-Sleep -Milliseconds 500
    }

    Start-Sleep -Seconds 2
}

function Invoke-Robocopy {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination,
        [string[]]$ExcludeDirs = @(),
        [string[]]$ExcludeFiles = @()
    )

    if (-not (Test-Path -LiteralPath $Source)) { return }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null

    $arguments = @($Source, $Destination, '/E', '/IS', '/IT', '/NFL', '/NDL', '/NJH', '/NJS', '/NP')
    if ($ExcludeDirs.Count -gt 0) {
        $arguments += '/XD'
        $arguments += $ExcludeDirs
    }
    if ($ExcludeFiles.Count -gt 0) {
        $arguments += '/XF'
        $arguments += $ExcludeFiles
    }

    & (Join-Path $env:SystemRoot 'System32\robocopy.exe') @arguments | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "Robocopy fallo al copiar $Source a $Destination (codigo $LASTEXITCODE)."
    }
}

function Remove-ServerBinaries {
    Get-ChildItem -LiteralPath $serverDir -File -Force -ErrorAction SilentlyContinue |
        Where-Object {
            ($_.Extension -in @('.dll', '.exe', '.pdb') -or
            $_.Name -like '*.deps.json' -or
            $_.Name -like '*.runtimeconfig.json') -and
            $_.Name -notlike 'unins000*'
        } |
        Remove-Item -Force -ErrorAction SilentlyContinue

    $runtimes = Join-Path $serverDir 'runtimes'
    if (Test-Path -LiteralPath $runtimes) {
        Remove-Item -LiteralPath $runtimes -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Backup-AdminBinaries {
    if (-not (Test-Path -LiteralPath $adminDir)) { return }

    # Se respaldan solo los binarios propios de la consola para poder revertir
    # la versión si falla la actualización, sin duplicar todo el runtime de WPF.
    $adminBackup = Join-Path $backupRoot 'Admin'
    New-Item -ItemType Directory -Force -Path $adminBackup | Out-Null
    Get-ChildItem -LiteralPath $adminDir -File -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like 'CyberManager.*' -or $_.Name -like 'unins000*' } |
        ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $adminBackup $_.Name) -Force
        }
}

function Restore-AdminBinaries {
    $adminBackup = Join-Path $backupRoot 'Admin'
    if (-not (Test-Path -LiteralPath $adminBackup)) { return }

    New-Item -ItemType Directory -Force -Path $adminDir | Out-Null
    Copy-Item -Path (Join-Path $adminBackup '*') -Destination $adminDir -Force
}

function Get-ScheduledTaskCommand {
    $output = (& (Join-Path $env:SystemRoot 'System32\schtasks.exe') /Query /TN $taskName /XML 2>$null) -join "`n"
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($output)) { return $null }

    if ($output -match '<Command>(.*?)</Command>') {
        $command = [System.Net.WebUtility]::HtmlDecode($matches[1]).Trim()
        try { return [System.IO.Path]::GetFullPath($command) } catch { return $command }
    }

    return $null
}

function Test-ServerHealth {
    try {
        $response = Invoke-WebRequest -UseBasicParsing `
            -Uri "http://127.0.0.1:$Port/api/health" -TimeoutSec 2
        return $response.StatusCode -eq 200
    }
    catch {
        return $false
    }
}

function Start-Server {
    # El servidor que arranca lee last-update.json al iniciar. Se elimina el
    # resultado anterior para que no muestre el estado de una actualización vieja
    # mientras este proceso todavía está comprobando la nueva versión.
    Remove-Item -LiteralPath (Join-Path $updateRoot 'last-update.json') -Force -ErrorAction SilentlyContinue

    $taskCommand = Get-ScheduledTaskCommand
    $taskMatches = $taskCommand -and
        $taskCommand.Equals($serverExe, [System.StringComparison]::OrdinalIgnoreCase)

    # El inicio directo es deliberado: evita que una tarea vieja abra otra copia
    # desde una carpeta temporal o conserve el ejecutable anterior.
    Write-Log "Iniciando el servidor directamente desde la carpeta real: $serverExe"
    Start-Process -FilePath $serverExe -WorkingDirectory $serverDir -WindowStyle Hidden | Out-Null

    for ($i = 0; $i -lt 60; $i++) {
        if (Test-ServerHealth) {
            Write-Log 'El servidor responde en /api/health.'
            return $true
        }
        Start-Sleep -Seconds 1
    }

    return $false
}

function Remove-OldBackups {
    Get-ChildItem -LiteralPath $AppDir -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like '_server-pre-*' } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -Skip 2 |
        ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue
        }
}

$replaced = $false
$backupCreated = $false

try {
    Write-Log "Actualizacion $Version en $AppDir."

    if (-not (Test-Path -LiteralPath $serverDir)) {
        throw "No existe la carpeta del servidor: $serverDir"
    }
    if (-not (Test-Path -LiteralPath (Join-Path $StageDir 'Server\CyberManager.Server.exe'))) {
        throw 'El paquete no contiene Server\CyberManager.Server.exe.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $StageDir 'Scripts\actualizar-servidor.ps1'))) {
        throw 'El paquete no contiene el script actualizar-servidor.ps1.'
    }

    Write-Log 'Deteniendo el servidor...'
    $taskCommand = Get-ScheduledTaskCommand
    if ($taskCommand) {
        Write-Log "Deteniendo la tarea programada $taskName (comando: $taskCommand)..."
        & (Join-Path $env:SystemRoot 'System32\schtasks.exe') /End /TN $taskName | Out-Null
    }
    Stop-AppProcesses 90

    Write-Log "Creando respaldo en $backupRoot..."
    Invoke-Robocopy -Source $serverDir -Destination $backupRoot `
        -ExcludeDirs @(
            (Join-Path $serverDir 'Logs'),
            (Join-Path $serverDir 'respaldos'),
            (Join-Path $serverDir 'Backups'),
            (Join-Path $serverDir 'keys'),
            (Join-Path $serverDir 'Assets'),
            (Join-Path $serverDir 'Admin'),
            (Join-Path $serverDir 'vnc'),
            (Join-Path $serverDir 'scripts'),
            '_server-pre-*',
            '_root-db-backup-*',
            $backupRoot
        ) `
        -ExcludeFiles @('*.db', '*.db-shm', '*.db-wal')
    $backupCreated = $true
    Backup-AdminBinaries

    Write-Log 'Eliminando los binarios anteriores...'
    Remove-ServerBinaries

    $replaced = $true
    Write-Log 'Copiando los archivos nuevos del servidor...'
    Invoke-Robocopy -Source (Join-Path $StageDir 'Server') -Destination $serverDir

    if (Test-Path -LiteralPath (Join-Path $StageDir 'Scripts')) {
        Write-Log 'Actualizando los scripts de configuracion...'
        Invoke-Robocopy -Source (Join-Path $StageDir 'Scripts') -Destination $scriptsDir
    }

    if (Test-Path -LiteralPath $serverExe) {
        Copy-Item -LiteralPath $serverExe -Destination (Join-Path $serverDir 'CyberManager.exe') -Force
    }

    $stagedAdmin = Join-Path $StageDir 'Admin'
    if (Test-Path -LiteralPath (Join-Path $stagedAdmin 'CyberManager.Admin.exe')) {
        Write-Log 'Actualizando la consola de administración...'
        Invoke-Robocopy -Source $stagedAdmin -Destination $adminDir
    }

    # Sincroniza el canal de actualización del cliente con la versión instalada.
    # Esto evita que un manifiesto antiguo (por ejemplo 1.7.7) siga publicándose
    # después de reemplazar los binarios del servidor.
    $clientUpdateDir = Join-Path $serverDir 'ClientUpdate'
    $stagedClientUpdate = Join-Path $StageDir 'Server\ClientUpdate'
    if (Test-Path -LiteralPath $stagedClientUpdate) {
        Write-Log 'Sincronizando el paquete de cliente del nuevo servidor...'
        Invoke-Robocopy -Source $stagedClientUpdate -Destination $clientUpdateDir

        $clientZip = Join-Path $clientUpdateDir 'client.zip'
        $agentZip = Join-Path $clientUpdateDir 'agent.zip'
        $manifestFile = Join-Path $clientUpdateDir 'manifest.json'
        if (Test-Path -LiteralPath $clientZip) {
            $manifest = [ordered]@{
                version = $Version
                fileName = 'client.zip'
                size = (Get-Item -LiteralPath $clientZip).Length
                sha256 = (Get-FileHash -LiteralPath $clientZip -Algorithm SHA256).Hash.ToLowerInvariant()
                publishedUtc = (Get-Date).ToUniversalTime().ToString('o')
            }

            if (Test-Path -LiteralPath $agentZip) {
                $manifest.agentVersion = $Version
                $manifest.agentFileName = 'agent.zip'
                $manifest.agentSize = (Get-Item -LiteralPath $agentZip).Length
                $manifest.agentSha256 = (Get-FileHash -LiteralPath $agentZip -Algorithm SHA256).Hash.ToLowerInvariant()
            }

            $manifest | ConvertTo-Json -Depth 4 |
                Set-Content -LiteralPath $manifestFile -Encoding UTF8
        }
    }

    if ($SkipStart) {
        Write-Log 'Se omite el inicio del servidor por el parametro -SkipStart.'
    }
    elseif (-not (Start-Server)) {
        throw 'El servidor no respondio despues de la actualizacion.'
    }

    $message = "Servidor actualizado a la version $Version."
    Write-Result 'completed' $message
    Write-Log $message

    if ($ZipPath -and (Test-Path -LiteralPath $ZipPath)) {
        Remove-Item -LiteralPath $ZipPath -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $StageDir) {
        Remove-Item -LiteralPath $StageDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Remove-OldBackups
    exit 0
}
catch {
    $message = $_.Exception.Message
    Write-Log "ERROR: $message"

    if ($replaced -and $backupCreated) {
        Write-Log 'Restaurando los archivos anteriores...'
        try {
            Remove-ServerBinaries
            $clientUpdate = Join-Path $serverDir 'ClientUpdate'
            if (Test-Path -LiteralPath $clientUpdate) {
                Remove-Item -LiteralPath $clientUpdate -Recurse -Force -ErrorAction SilentlyContinue
            }

            Invoke-Robocopy -Source $backupRoot -Destination $serverDir
            Restore-AdminBinaries
            Copy-Item -LiteralPath $serverExe `
                -Destination (Join-Path $serverDir 'CyberManager.exe') -Force
            Copy-Item -LiteralPath $serverExe `
                -Destination (Join-Path $AppDir 'CyberManager.exe') -Force
            Write-Log 'Archivos anteriores restaurados.'
        }
        catch {
            Write-Log "No se pudo restaurar el respaldo: $($_.Exception.Message)"
        }
    }

    if (-not $SkipStart) {
        try {
            if (-not (Start-Server)) {
                Write-Log 'El servidor anterior tampoco respondio despues de restaurar.'
            }
        }
        catch {
            Write-Log "No se pudo reiniciar el servidor: $($_.Exception.Message)"
        }
    }

    Write-Result 'failed' $message
    exit 1
}
