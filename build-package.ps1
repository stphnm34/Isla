<#
  Builds Isla as an installable, signed MSIX package: out\Isla.msix
  Then run .\install-package.ps1 to install it.

  First run also: downloads the packaging tools (Microsoft.Windows.SDK.BuildTools from NuGet) into
  .tools\, and creates a self-signed certificate "CN=IslaDev" in your user certificate store.
#>
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'out'
$layout = Join-Path $out 'layout'
$tools = Join-Path $root '.tools'
$publisher = 'CN=IslaDev'
$pfx = Join-Path $tools 'IslaDev.pfx'
$cer = Join-Path $out 'IslaDev.cer'
$pfxPassword = 'isla-dev'   # protects only the local dev certificate file

# ---- Packaging tools ------------------------------------------------------
$makeappx = Get-ChildItem $tools -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
    Where-Object FullName -like '*\x64\*' | Select-Object -First 1
if (-not $makeappx) {
    Write-Host 'Downloading packaging tools (one time)...'
    New-Item -ItemType Directory -Force $tools | Out-Null
    $id = 'microsoft.windows.sdk.buildtools'
    $versions = (Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/$id/index.json").versions |
        Where-Object { $_ -notmatch '-' }
    $version = $versions[-1]
    $nupkg = Join-Path $tools "$id.$version.zip"
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$id/$version/$id.$version.nupkg" -OutFile $nupkg -UseBasicParsing
    Expand-Archive $nupkg (Join-Path $tools 'sdk') -Force
    Remove-Item $nupkg
    $makeappx = Get-ChildItem $tools -Recurse -Filter makeappx.exe | Where-Object FullName -like '*\x64\*' | Select-Object -First 1
}
$signtool = Join-Path $makeappx.DirectoryName 'signtool.exe'

# ---- Certificate ------------------------------------------------------------
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $publisher -and $_.NotAfter -gt (Get-Date) } |
    Select-Object -First 1
if (-not $cert) {
    Write-Host "Creating self-signed certificate $publisher (one time)..."
    $cert = New-SelfSignedCertificate -Type Custom -Subject $publisher -KeyUsage DigitalSignature `
        -FriendlyName 'Isla dev signing' -CertStoreLocation Cert:\CurrentUser\My `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') -NotAfter (Get-Date).AddYears(5)
}
New-Item -ItemType Directory -Force $tools, $out | Out-Null
$secure = ConvertTo-SecureString $pfxPassword -AsPlainText -Force
Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $secure | Out-Null
Export-Certificate -Cert $cert -FilePath $cer | Out-Null

# ---- Build ------------------------------------------------------------------
Write-Host 'Publishing Isla...'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
dotnet publish (Join-Path $root 'Isla.csproj') -c Release -r win-x64 --self-contained false -o $layout -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# Version: <csproj major.minor>.<day of year>.<minute of day>, so every build installs over the last one.
[xml]$proj = Get-Content (Join-Path $root 'Isla.csproj')
$v = [version]($proj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
$now = Get-Date
$version = "$($v.Major).$($v.Minor).$($now.DayOfYear + 1000 * ($now.Year % 50)).$([int]$now.TimeOfDay.TotalMinutes)"

(Get-Content (Join-Path $root 'Package\AppxManifest.xml') -Raw).
    Replace('$VERSION$', $version).Replace('$PUBLISHER$', $publisher) |
    Set-Content (Join-Path $layout 'AppxManifest.xml') -Encoding UTF8

# ---- Logos: a black pill on transparent ---------------------------------------
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $layout 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null
foreach ($logo in @(@{ n = 'Square44x44Logo'; s = 44 }, @{ n = 'Square150x150Logo'; s = 150 }, @{ n = 'StoreLogo'; s = 50 })) {
    $s = $logo.s
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    # Dark rounded tile, so the icon reads on light and dark taskbars alike.
    $r = $s * 0.22
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tile.AddArc(0, 0, 2 * $r, 2 * $r, 180, 90)
    $tile.AddArc($s - 2 * $r - 1, 0, 2 * $r, 2 * $r, 270, 90)
    $tile.AddArc($s - 2 * $r - 1, $s - 2 * $r - 1, 2 * $r, 2 * $r, 0, 90)
    $tile.AddArc(0, $s - 2 * $r - 1, 2 * $r, 2 * $r, 90, 90)
    $tile.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 14, 16))), $tile)

    # The island logo, drawn on a 24x16 grid (same shape as in the app) and scaled into the tile.
    $k = $s * 0.68 / 24; $ox = ($s - 24 * $k) / 2; $oy = ($s - 16 * $k) / 2
    function P($x, $y) { New-Object System.Drawing.PointF ([float]($ox + $x * $k)), ([float]($oy + $y * $k)) }
    $peaks = [System.Drawing.PointF[]]@((P 2 11.5), (P 8 4.5), (P 11 8), (P 15 2), (P 22 11.5))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 242, 242, 242))), $peaks)
    $wave = [System.Drawing.PointF[]](0..40 | ForEach-Object {
        $t = $_ / 40; P (1.5 + 21 * $t) (14.5 - 1.1 * [math]::Sin($t * [math]::PI * 4)) })
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 47, 123, 246)), ([float](1.7 * $k))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawLines($pen, $wave)
    $bmp.Save((Join-Path $assets "$($logo.n).png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

# ---- Pack & sign ------------------------------------------------------------------
$msix = Join-Path $out 'Isla.msix'
Write-Host "Packing Isla $version..."
& $makeappx.FullName pack /d $layout /p $msix /o /nv | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }
& $signtool sign /fd SHA256 /f $pfx /p $pfxPassword $msix | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'signtool failed' }

Write-Host ''
Write-Host "Built $msix (version $version)."
Write-Host 'Install it with: .\install-package.ps1'
