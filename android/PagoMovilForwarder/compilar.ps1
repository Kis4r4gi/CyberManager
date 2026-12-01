#Requires -Version 5.1
<#
.SYNOPSIS
    Compila la APK del reenviador de Pago Móvil.

.DESCRIPTION
    Configura JAVA_HOME y ANDROID_HOME con las herramientas instaladas en
    C:\CyberBuildTools, genera local.properties, ejecuta Gradle y copia la APK
    resultante a artifacts con un nombre versionado.

.EXAMPLE
    .\compilar.ps1
#>
$ErrorActionPreference = "Stop"

$jdk = "C:\CyberBuildTools\jdk17"
$sdk = "C:\CyberBuildTools\android-sdk"

if (-not (Test-Path -LiteralPath (Join-Path $jdk "bin\java.exe"))) {
    throw "No se encontró JDK 17 en $jdk."
}
if (-not (Test-Path -LiteralPath (Join-Path $sdk "platforms\android-35\android.jar"))) {
    throw "No se encontró Android SDK Platform 35 en $sdk."
}

$env:JAVA_HOME = $jdk
$env:PATH = "$jdk\bin;$env:PATH"
$env:ANDROID_HOME = $sdk
$env:ANDROID_SDK_ROOT = $sdk

$sdkDir = $sdk.Replace("\", "/")
Set-Content -LiteralPath (Join-Path $PSScriptRoot "local.properties") `
    -Value "sdk.dir=$sdkDir" -Encoding Ascii

Push-Location $PSScriptRoot
try {
    & .\gradlew.bat assembleDebug --no-daemon
    if ($LASTEXITCODE -ne 0) { throw "Falló la compilación de la APK." }

    $apk = Join-Path $PSScriptRoot "app\build\outputs\apk\debug\app-debug.apk"
    if (-not (Test-Path -LiteralPath $apk)) { throw "No se generó la APK en $apk." }

    $artifacts = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) "artifacts"
    New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
    $destino = Join-Path $artifacts "CyberManager-PagoMovilForwarder-1.1.0.apk"
    Copy-Item -LiteralPath $apk -Destination $destino -Force

    $hash = (Get-FileHash -LiteralPath $destino -Algorithm SHA256).Hash
    Write-Host "APK: $destino" -ForegroundColor Green
    Write-Host "SHA-256: $hash" -ForegroundColor Green
}
finally {
    Pop-Location
}
