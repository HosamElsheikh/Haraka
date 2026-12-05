# Builds the latest Haraka.exe and installs it: stops the running Haraka, copies the new exe to
# %LOCALAPPDATA%\Haraka and starts it again. Your settings and history (%APPDATA%\Haraka) are not touched.
# Double-click Publish.cmd to run it (Windows opens .ps1 files in Notepad when double-clicked).
#   -NoInstall   only build into publish\, don't replace the running app
param([switch]$NoInstall)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$out  = Join-Path $root 'publish'
$app  = Join-Path $env:LOCALAPPDATA 'Haraka'

# Same version as the GitHub release of this commit (1.0.<commit count>), so the installed copy only updates itself
# when a newer commit is released.
$count = git -C $root rev-list --count HEAD 2>$null
$version = if ($LASTEXITCODE -eq 0 -and $count) { "1.0.$($count.Trim())" } else { '1.0.0' }

Write-Host "Building Haraka $version..." -ForegroundColor Cyan
dotnet publish (Join-Path $root 'src\Haraka\Haraka.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:Version=$version -o $out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "The build failed (dotnet publish exit code $LASTEXITCODE)." }
Write-Host "Built $(Join-Path $out 'Haraka.exe')" -ForegroundColor Green
if ($NoInstall) { return }

Write-Host 'Stopping the running Haraka...' -ForegroundColor Cyan
Get-Process Haraka -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

New-Item -ItemType Directory -Force $app | Out-Null
$target = Join-Path $app 'Haraka.exe'
for ($i = 1; ; $i++) {
    # The old process can hold the file for a moment after it's stopped.
    try { Copy-Item (Join-Path $out 'Haraka.exe') $target -Force; break }
    catch { if ($i -ge 10) { throw }; Start-Sleep -Milliseconds 500 }
}

Start-Process $target
Write-Host "Haraka updated in $app and started." -ForegroundColor Green
