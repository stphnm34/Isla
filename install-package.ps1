<#
  Installs (or updates) out\Isla.msix built by build-package.ps1.

  The first time, Windows must trust the self-signed certificate: this asks for admin rights once
  (a UAC prompt) to add out\IslaDev.cer to "Trusted People" on this PC.
#>
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'out'
$msix = Join-Path $out 'Isla.msix'
$cer = Join-Path $out 'IslaDev.cer'
if (-not (Test-Path $msix)) { throw 'out\Isla.msix not found. Run .\build-package.ps1 first.' }

# ---- Trust the certificate (one time, needs admin) ----------------------------
$thumb = (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer).Thumbprint
if (-not (Test-Path "Cert:\LocalMachine\TrustedPeople\$thumb")) {
    Write-Host 'Windows needs to trust the Isla certificate (one time). Approve the admin prompt...'
    $cmd = "Import-Certificate -FilePath '$cer' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
    $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-Command', $cmd
    if ($p.ExitCode -ne 0 -or -not (Test-Path "Cert:\LocalMachine\TrustedPeople\$thumb")) {
        throw 'The certificate was not trusted, so Windows will refuse to install Isla.'
    }
}

# ---- Replace the unpackaged dev copy ------------------------------------------
Get-Process Isla -ErrorAction SilentlyContinue | Stop-Process -Force
# The dev build registered itself in the Run key; the package has its own startup entry instead.
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Isla' -ErrorAction SilentlyContinue

# ---- Install & start ----------------------------------------------------------------
Write-Host 'Installing Isla...'
Add-AppxPackage -Path $msix -ForceApplicationShutdown
$pkg = Get-AppxPackage -Name 'Isla.DynamicIsland'
Write-Host "Installed Isla $($pkg.Version)."
Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!Isla"
Write-Host 'Isla is starting. Windows will ask once to allow access to your notifications: choose Allow.'
