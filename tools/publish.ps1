#requires -Version 5.1
<#
.SYNOPSIS
    Builds a release folder for Wallback Engine.
.PARAMETER Runtime
    win-x64, win-arm64 or win-x86. Default: win-x64.
.PARAMETER SelfContained
    Bundle the .NET runtime. Produces a larger folder that runs without the
    Desktop Runtime installed.
.PARAMETER Zip
    Also write dist\Wallback-<runtime>[-self-contained].zip.
#>
param(
    [string]$Runtime = 'win-x64',
    [switch]$SelfContained,
    [switch]$Zip
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\Wallback.App\Wallback.App.csproj'
$out = Join-Path $root "dist\$Runtime"

if (-not (Test-Path $project)) {
    throw "Could not find the app project at $project"
}

if (Test-Path $out) {
    Remove-Item $out -Recurse -Force
}

$self = if ($SelfContained) { 'true' } else { 'false' }

Write-Host "Publishing Wallback for $Runtime (self-contained=$self)..." -ForegroundColor Cyan

dotnet publish $project `
    -c Release `
    -r $Runtime `
    --self-contained $self `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -o $out

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

if ($Zip) {
    $suffix = if ($SelfContained) { '-self-contained' } else { '' }
    $zip = Join-Path $root "dist\Wallback-$Runtime$suffix.zip"

    if (Test-Path $zip) {
        Remove-Item $zip -Force
    }

    Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
    Write-Host "Wrote $zip" -ForegroundColor Green
}

Write-Host "Done. Run $(Join-Path $out 'Wallback.exe')" -ForegroundColor Green
