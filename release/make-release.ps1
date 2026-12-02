<#
  Builds the two release downloads into out\release\:
    Isla-<version>-Setup.zip     signed MSIX + certificate + one-click installer (all features)
    Isla-<version>-Portable.zip  plain Isla.exe, no install (everything except notifications)
  Version comes from Isla.csproj.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'out'
$dist = Join-Path $out 'release'

[xml]$proj = Get-Content (Join-Path $root 'Isla.csproj')
$version = ($proj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)

# Packaged build (signed MSIX).
& (Join-Path $root 'build-package.ps1')

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force $dist | Out-Null

# ---- Setup zip ----
$setup = Join-Path $dist 'setup'
New-Item -ItemType Directory -Force $setup | Out-Null
Copy-Item (Join-Path $out 'Isla.msix'), (Join-Path $out 'IslaDev.cer') $setup
Copy-Item (Join-Path $PSScriptRoot 'Install-Isla.ps1'), (Join-Path $PSScriptRoot 'Install Isla.cmd') $setup
Compress-Archive -Path (Join-Path $setup '*') -DestinationPath (Join-Path $dist "Isla-$version-Setup.zip")

# ---- Portable zip ----
$portable = Join-Path $dist 'Isla'
dotnet publish (Join-Path $root 'Isla.csproj') -c Release -r win-x64 --self-contained false -o $portable -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Get-ChildItem $portable -Filter *.pdb | Remove-Item
Compress-Archive -Path $portable -DestinationPath (Join-Path $dist "Isla-$version-Portable.zip")

Remove-Item $setup, $portable -Recurse -Force
Get-ChildItem $dist | Select-Object Name, @{ n = 'KB'; e = { [int]($_.Length / 1KB) } }
