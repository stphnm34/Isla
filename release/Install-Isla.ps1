<#
  Installs Isla from the release zip (this folder must contain Isla.msix and IslaDev.cer).

  Isla is signed with a self-signed certificate, so Windows has to trust it once: this asks for admin
  rights (a UAC prompt) to add IslaDev.cer to "Trusted People" on this PC. Nothing else needs admin.
#>
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$msix = Join-Path $here 'Isla.msix'
$cer = Join-Path $here 'IslaDev.cer'

function Pause-Exit($code) { Write-Host ''; Read-Host 'Press Enter to close'; exit $code }

try {
    if (-not (Test-Path $msix) -or -not (Test-Path $cer)) {
        throw 'Isla.msix and IslaDev.cer must be in the same folder as this script. Unzip the whole download first.'
    }

    # ---- .NET 8 Desktop Runtime -------------------------------------------------
    $runtimes = & dotnet --list-runtimes 2>$null
    if (-not ($runtimes -match 'Microsoft\.WindowsDesktop\.App 8\.')) {
        Write-Host 'Isla needs the .NET 8 Desktop Runtime, which is not installed.' -ForegroundColor Yellow
        Write-Host 'Opening the download page: get ".NET Desktop Runtime 8" for x64, install it, then run this again.'
        Start-Process 'https://dotnet.microsoft.com/download/dotnet/8.0'
        Pause-Exit 1
    }

    # ---- Trust the certificate (one time, needs admin) -------------------------------
    $thumb = (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer).Thumbprint
    if (-not (Test-Path "Cert:\LocalMachine\TrustedPeople\$thumb")) {
        Write-Host 'Windows needs to trust the Isla certificate (one time). Click Yes on the admin prompt...'
        $cmd = "Import-Certificate -FilePath '$cer' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
        Start-Process powershell -Verb RunAs -Wait -ArgumentList '-NoProfile', '-Command', $cmd
        if (-not (Test-Path "Cert:\LocalMachine\TrustedPeople\$thumb")) {
            throw 'The certificate was not trusted, so Windows will refuse to install Isla.'
        }
    }

    # ---- Install & start ---------------------------------------------------------------
    Get-Process Isla -ErrorAction SilentlyContinue | Stop-Process -Force
    Write-Host 'Installing Isla...'
    Add-AppxPackage -Path $msix -ForceApplicationShutdown
    $pkg = Get-AppxPackage -Name 'Isla.DynamicIsland'
    Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!Isla"

    Write-Host ''
    Write-Host "Isla $($pkg.Version) is installed and running: drag down the small arrow at the top of your screen." -ForegroundColor Green
    Write-Host 'Windows will ask once to allow access to your notifications: choose Allow.'
    Write-Host 'Uninstall any time from Settings > Apps.'
    Pause-Exit 0
}
catch {
    Write-Host ''
    Write-Host "Install failed: $($_.Exception.Message)" -ForegroundColor Red
    Pause-Exit 1
}
