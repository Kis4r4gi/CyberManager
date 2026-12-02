#Requires -Version 5.1
<#
.SYNOPSIS
    Conserva solo las últimas versiones de los instaladores y del agente.

.DESCRIPTION
    Revisa la carpeta artifacts y elimina los instaladores del servidor, de la
    estación y los zips del agente cuyas versiones sean más antiguas que las
    últimas N. Se usa después de generar una versión nueva para no acumular
    releases locales.

.PARAMETER ArtifactsDir
    Carpeta donde están los instaladores. Por omisión, artifacts del repositorio.

.PARAMETER Keep
    Cantidad de versiones que se conservan. Por omisión, 2.

.EXAMPLE
    .\scripts\limpiar-artifacts.ps1

.EXAMPLE
    .\scripts\limpiar-artifacts.ps1 -Keep 3 -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$ArtifactsDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "artifacts"),
    [ValidateRange(1, 100)]
    [int]$Keep = 2
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $ArtifactsDir)) {
    Write-Host "No existe $ArtifactsDir; no hay nada que limpiar."
    return
}

$installerPattern = '^CyberManager-(?:Servidor|Estacion)-(\d+(?:\.\d+){1,3})\.exe$'
$agentPattern = '^CyberManager-Agente-(\d+(?:\.\d+){1,3})-x(?:64|86)\.zip$'
$serverUpdatePattern = '^CyberManager-Servidor-Actualizacion-(\d+(?:\.\d+){1,3})-x(?:64|86)\.zip$'

$files = Get-ChildItem -LiteralPath $ArtifactsDir -File -ErrorAction SilentlyContinue |
    ForEach-Object {
        $version = $null
        if ($_.Name -match $installerPattern) { $version = [version]$matches[1] }
        elseif ($_.Name -match $agentPattern) { $version = [version]$matches[1] }
        elseif ($_.Name -match $serverUpdatePattern) { $version = [version]$matches[1] }

        if ($version) {
            [pscustomobject]@{ File = $_; Version = $version }
        }
    }

$versions = $files | ForEach-Object { $_.Version } | Sort-Object -Unique -Descending
$oldVersions = @($versions | Select-Object -Skip $Keep)

if (-not $oldVersions) {
    Write-Host "Se conservan $($versions.Count) versión(es) en $ArtifactsDir."
    return
}

foreach ($item in $files) {
    if ($oldVersions -notcontains $item.Version) { continue }

    if ($PSCmdlet.ShouldProcess($item.File.FullName, "Eliminar instalador antiguo")) {
        Remove-Item -LiteralPath $item.File.FullName -Force
        Write-Host "  Eliminado: $($item.File.Name)" -ForegroundColor DarkGray
    }
}

$kept = @($versions | Select-Object -First $Keep) -join ", "
Write-Host "Versiones conservadas: $kept" -ForegroundColor Green
