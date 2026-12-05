param(
    [string]$OutDir = "out"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $Root

Write-Host "==> 1. Building React UI (Vite)..."
if (-not (Test-Path "node_modules")) {
    npm install --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw "npm install failed" }
}
npm run build
if ($LASTEXITCODE -ne 0) { throw "npm run build failed" }

Write-Host "==> 2. Ensuring WebView2 SDK..."
$wvCore = Join-Path $Root "webview2\lib\net462\Microsoft.Web.WebView2.Core.dll"
$wvWinForms = Join-Path $Root "webview2\lib\net462\Microsoft.Web.WebView2.WinForms.dll"
$wvLoader = Join-Path $Root "webview2\runtimes\win-x64\native\WebView2Loader.dll"

if (-not (Test-Path $wvCore)) {
    New-Item -ItemType Directory -Force -Path (Join-Path $Root "webview2") | Out-Null
    $nupkg = Join-Path $Root "webview2\webview2.zip"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri "https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2/1.0.2903.40" -OutFile $nupkg -UseBasicParsing
    Expand-Archive -Path $nupkg -DestinationPath (Join-Path $Root "webview2") -Force
}

$iconPng = Join-Path $Root "public\icon.png"
$faviconIco = Join-Path $Root "public\favicon.ico"
if (-not (Test-Path $iconPng) -or -not (Test-Path $faviconIco)) {
    Write-Host "==> Generating default Slate icon assets..."
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap 256, 256
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $bgBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(24, 24, 27))
    $g.FillEllipse($bgBrush, 8, 8, 240, 240)
    $accentBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(245, 245, 247))
    $g.FillRectangle($accentBrush, 72, 76, 112, 24)
    $g.FillRectangle($accentBrush, 72, 116, 84, 24)
    $g.FillRectangle($accentBrush, 72, 156, 56, 24)
    $g.Dispose()
    New-Item -ItemType Directory -Force -Path (Join-Path $Root "public") | Out-Null
    $bmp.Save($iconPng, [System.Drawing.Imaging.ImageFormat]::Png)
    $hIcon = $bmp.GetHicon()
    $ico = [System.Drawing.Icon]::FromHandle($hIcon)
    $fs = [System.IO.File]::Create($faviconIco)
    $ico.Save($fs)
    $fs.Close()
    $ico.Dispose()
    $bmp.Dispose()
    Copy-Item $iconPng (Join-Path $Root "dist\icon.png") -Force
    Copy-Item $faviconIco (Join-Path $Root "dist\favicon.ico") -Force
}

$outFull = Join-Path $Root $OutDir
New-Item -ItemType Directory -Force -Path $outFull | Out-Null

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

Write-Host "==> 3. Compiling Slate.exe..."
$resArgs = @()
Get-ChildItem -Path (Join-Path $Root "dist") -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring((Join-Path $Root "dist").Length + 1).Replace('\', '/')
    $resArgs += "/resource:`"$($_.FullName)`",`"dist/$rel`""
}
$resArgs += "/resource:`"$wvLoader`",`"native/WebView2Loader.dll`""
$resArgs += "/resource:`"$wvCore`",`"managed/Microsoft.Web.WebView2.Core.dll`""
$resArgs += "/resource:`"$wvWinForms`",`"managed/Microsoft.Web.WebView2.WinForms.dll`""

$slateExe = Join-Path $outFull "Slate.exe"
$rspApp = Join-Path $outFull "slate_app.rsp"
$appArgs = @(
    "/nologo"
    "/platform:x64"
    "/target:winexe"
    "/optimize+"
    "/out:`"$slateExe`""
    "/win32icon:`"$faviconIco`""
    "/win32manifest:`"$(Join-Path $Root 'app.manifest')`""
    "/r:System.dll"
    "/r:System.Core.dll"
    "/r:System.Drawing.dll"
    "/r:System.Windows.Forms.dll"
    "/r:System.Web.Extensions.dll"
    "/r:Microsoft.VisualBasic.dll"
    "/r:`"$wvCore`""
    "/r:`"$wvWinForms`""
) + $resArgs + @("`"$(Join-Path $Root 'SlateApp.cs')`"")

Set-Content -Path $rspApp -Value ($appArgs -join "`r`n") -Encoding UTF8
& $csc "@$rspApp"
if ($LASTEXITCODE -ne 0) { throw "SlateApp.cs compilation failed" }

Copy-Item $wvCore $outFull -Force
Copy-Item $wvWinForms $outFull -Force
Copy-Item $wvLoader $outFull -Force

Write-Host "==> 4. Compiling Slate-Setup.exe..."
$setupExe = Join-Path $outFull "Slate-Setup.exe"
$rspSetup = Join-Path $outFull "slate_setup.rsp"
$setupArgs = @(
    "/nologo"
    "/platform:x64"
    "/target:winexe"
    "/optimize+"
    "/out:`"$setupExe`""
    "/win32icon:`"$faviconIco`""
    "/win32manifest:`"$(Join-Path $Root 'app.manifest')`""
    "/r:System.dll"
    "/r:System.Core.dll"
    "/r:System.Drawing.dll"
    "/r:System.Windows.Forms.dll"
    "/r:Microsoft.CSharp.dll"
    "/resource:`"$slateExe`",`"payload/Slate.exe`""
    "/resource:`"$wvCore`",`"payload/Microsoft.Web.WebView2.Core.dll`""
    "/resource:`"$wvWinForms`",`"payload/Microsoft.Web.WebView2.WinForms.dll`""
    "/resource:`"$wvLoader`",`"payload/WebView2Loader.dll`""
    "/resource:`"$iconPng`",`"icon.png`""
    "`"$(Join-Path $Root 'SlateSetup.cs')`""
)

Set-Content -Path $rspSetup -Value ($setupArgs -join "`r`n") -Encoding UTF8
& $csc "@$rspSetup"
if ($LASTEXITCODE -ne 0) { throw "SlateSetup.cs compilation failed" }

Remove-Item $rspApp, $rspSetup -ErrorAction SilentlyContinue
Write-Host "==> Done! Outputs in $outFull"
