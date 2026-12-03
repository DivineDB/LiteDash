$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
New-Item -ItemType Directory -Path "$PSScriptRoot\dist" -Force | Out-Null

$outExe = "$PSScriptRoot\dist\LiteDash.exe"
$src = "$PSScriptRoot\src\Program.cs"
$ico = "$PSScriptRoot\assets\litedash.ico"
$iconArg = if (Test-Path $ico) { "/win32icon:$ico" } else { "" }

& $csc `
    /target:winexe `
    /optimize+ `
    /platform:x64 `
    $iconArg `
    /out:$outExe `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\PresentationFramework.dll" `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"System.Xaml.dll" `
    /r:"System.Drawing.dll" `
    /r:"System.Windows.Forms.dll" `
    /r:"System.Net.Http.dll" `
    /r:"System.Web.Extensions.dll" `
    $src

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$sizeKB = [math]::Round((Get-Item $outExe).Length / 1KB, 1)
Write-Host "Built $outExe ($sizeKB KB)"

