#Requires -Version 5.1
<#
.SYNOPSIS
    Conserva solo las últimas versiones de las releases de GitHub.

.DESCRIPTION
    Lista las releases del repositorio actual y elimina las que tengan una
    versión numérica más antigua que las últimas N. Los assets se borran con la
    release. Los tags se conservan por omisión; use -DeleteTags para borrarlos
    también. Las releases con tags no numéricos se conservan y se avisa de ello.

.PARAMETER Keep
    Cantidad de releases que se conservan. Por omisión, 2.

.PARAMETER Repo
    Repositorio en formato propietario/nombre. Por omisión, el repositorio
    asociado al directorio de trabajo actual de GitHub CLI.

.PARAMETER DeleteTags
    Borra también el tag de cada release eliminada (gh --cleanup-tag).

.EXAMPLE
    .\scripts\limpiar-releases.ps1

.EXAMPLE
    .\scripts\limpiar-releases.ps1 -WhatIf

.EXAMPLE
    .\scripts\limpiar-releases.ps1 -Repo Kis4r4gi/CyberManager -DeleteTags
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateRange(1, 100)]
    [int]$Keep = 2,
    [string]$Repo,
    [switch]$DeleteTags
)

$ErrorActionPreference = "Stop"

if (-not $Repo) {
    $Repo = (& gh repo view --json nameWithOwner --jq .nameWithOwner).Trim()
    if (-not $?) { throw "No se pudo determinar el repositorio actual. Use -Repo propietario/nombre." }
}
if ([string]::IsNullOrWhiteSpace($Repo)) {
    throw "No se pudo determinar el repositorio actual. Use -Repo propietario/nombre."
}

$versionPattern = '^v?(\d+(?:\.\d+){1,3})$'
$raw = & gh api "repos/$Repo/releases" --paginate --jq '.[] | [.tag_name, .published_at] | @tsv'
if (-not $?) { throw "No se pudieron listar las releases de $Repo." }

$releases = foreach ($line in $raw) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $parts = $line -split "`t"
    $tag = $parts[0]
    $match = [regex]::Match($tag, $versionPattern)
    $version = $null
    if ($match.Success) { $version = [version]$match.Groups[1].Value }

    [pscustomobject]@{
        Tag       = $tag
        Published = $parts[1]
        Version   = $version
    }
}

$versioned = @($releases | Where-Object { $_.Version } | Sort-Object -Descending Version)
$kept = @($versioned | Select-Object -First $Keep)
$toDelete = @($versioned | Select-Object -Skip $Keep)

foreach ($release in $releases | Where-Object { -not $_.Version }) {
    Write-Warning "La release $($release.Tag) no tiene versión numérica; se conserva."
}

if (-not $toDelete) {
    $tags = @($kept | ForEach-Object { $_.Tag }) -join ", "
    Write-Host "Se conservan $($kept.Count) release(s) en $Repo`: $tags" -ForegroundColor Green
    return
}

foreach ($release in $toDelete) {
    if (-not $PSCmdlet.ShouldProcess($release.Tag, "Eliminar release de GitHub")) { continue }

    $ghArgs = @("release", "delete", $release.Tag, "--yes")
    if ($DeleteTags) { $ghArgs += "--cleanup-tag" }
    & gh @ghArgs
    if (-not $?) {
        Write-Warning "No se pudo eliminar la release $($release.Tag)."
    }
}

$tags = @($kept | ForEach-Object { $_.Tag }) -join ", "
Write-Host "Versiones conservadas: $tags" -ForegroundColor Green
