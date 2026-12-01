#Requires -Version 5.1
<#
.SYNOPSIS
    Limpia los restos de actualizaciones anteriores de una instalación de
    CyberManager.

.DESCRIPTION
    Se ejecuta al final de cada instalación o actualización. Elimina:

    - Los archivos *.old que quedan cuando un binario estaba en uso.
    - Las carpetas de respaldo creadas antes de una actualización local
      (_server-pre-*, _admin-pre-*, _bin-pre-*, _clientupdate-pre-*,
      _clientupdate-*, _preupdate_*).

    No toca la base de datos, la carpeta respaldos, appsettings.json, wwwroot
    ni ClientUpdate.

.PARAMETER AppDir
    Carpeta raíz de la instalación. Por omisión, la carpeta padre de scripts.

.PARAMETER KeepBackups
    Cantidad de respaldos de cada tipo que se conservan. Por omisión se borran todos;
    aumente el valor si necesita conservar alguna copia.

.EXAMPLE
    .\limpiar-instalacion.ps1 -AppDir C:\CyberManager\Servidor

.EXAMPLE
    .\limpiar-instalacion.ps1 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$AppDir = (Split-Path -Parent $PSScriptRoot),
    [ValidateRange(0, 100)]
    [int]$KeepBackups = 0
)

$ErrorActionPreference = 'SilentlyContinue'

function Remove-OldFiles {
    param([string]$Folder)

    if (-not (Test-Path -LiteralPath $Folder)) { return }

    Get-ChildItem -LiteralPath $Folder -Recurse -File -Filter '*.old' |
        ForEach-Object {
            if ($PSCmdlet.ShouldProcess($_.FullName, 'Eliminar archivo anterior')) {
                Remove-Item -LiteralPath $_.FullName -Force
            }
        }
}

if (-not (Test-Path -LiteralPath $AppDir)) {
    Write-Host "No existe la carpeta $AppDir; no hay nada que limpiar."
    return
}

$AppDir = (Resolve-Path -LiteralPath $AppDir).Path
Write-Host "Limpiando restos de actualizaciones en $AppDir..."

foreach ($folder in 'Client', 'Agent', 'Server', 'Admin') {
    Remove-OldFiles (Join-Path $AppDir $folder)
}

$legacyPatterns = @(
    '_server-pre-*',
    '_admin-pre-*',
    '_bin-pre-*',
    '_clientupdate-pre-*',
    '_clientupdate-*',
    '_preupdate_*'
)

foreach ($pattern in $legacyPatterns) {
    $backups = Get-ChildItem -LiteralPath $AppDir -Directory -Filter $pattern |
        Sort-Object LastWriteTime -Descending

    $backups | Select-Object -Skip $KeepBackups | ForEach-Object {
        if ($PSCmdlet.ShouldProcess($_.FullName, 'Eliminar respaldo de actualización')) {
            Remove-Item -LiteralPath $_.FullName -Recurse -Force
        }
    }
}

Write-Host 'Limpieza terminada.'
