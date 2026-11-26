# Builds PC Deployment Toolkit and packages it as a Windows installer.
# Run from anywhere:   powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
# Output:              installer\Output\PCDeploymentToolkit-Setup-1.1.0.exe
#                      installer\Output\BreakFixToolkit-portable.exe  (no-install version)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

Write-Host "`n[1/3] Publishing self-contained x64 EXE..." -ForegroundColor Green
dotnet publish src/BreakFix.Ui -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$publish = Join-Path $root "src\BreakFix.Ui\bin\Release\net10.0-windows\win-x64\publish"
$out = Join-Path $PSScriptRoot "Output"
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item (Join-Path $publish "BreakFixToolkit.exe") (Join-Path $out "BreakFixToolkit-portable.exe") -Force

Write-Host "`n[2/3] Finding Inno Setup..." -ForegroundColor Green
$iscc = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    throw "Inno Setup not found. Install it with:  winget install JRSoftware.InnoSetup   then run this script again."
}

Write-Host "`n[3/3] Building installer with $iscc ..." -ForegroundColor Green
& $iscc (Join-Path $PSScriptRoot "PCDeploymentToolkit.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup build failed" }

Write-Host "`nDone. Files are in: $out" -ForegroundColor Green
Get-ChildItem $out | Format-Table Name, @{n="Size (MB)";e={[math]::Round($_.Length/1MB,1)}}
explorer.exe $out
