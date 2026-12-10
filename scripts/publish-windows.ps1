# Publishes a self-contained Windows x64 build of deej·studio into dist/win-x64.
# No .NET runtime needed on the target machine.
#
# dist/win-x64/DeejControl.exe is what the desktop shortcut (hence Windows search) and the login
# autostart launch, so publishing here is what updates the app the user actually runs. The app
# registers itself to start at login in the tray (HKCU Run key; setting "Lancer au démarrage de
# l'ordinateur" of the Appareil tab) and deletes the old "Deej Autostart" scheduled task. A running instance locks the exe, so it's stopped first and relaunched after.
#
# From then on the app updates itself in place from the GitHub releases published on every
# merge to main (see AppUpdater): this script is only needed once, or to test a local build.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'src/DeejControl.App/DeejControl.App.csproj'
$out  = Join-Path $root 'dist/win-x64'
$exe  = Join-Path $out 'DeejControl.exe'

$running = Get-Process -Name DeejControl -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and ([IO.Path]::GetFullPath($_.Path) -eq [IO.Path]::GetFullPath($exe)) }
if ($running) {
    Write-Host "Stopping running DeejControl (pid $($running.Id -join ', '))..."
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
}

dotnet publish $proj -c Release -f net10.0-windows -r win-x64 --self-contained true -p:DeejAutoUpdate=true -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

Write-Host ""
Write-Host "Done -> $exe"

if ($running) {
    Write-Host "Relaunching DeejControl..."
    Start-Process -FilePath $exe -WorkingDirectory $out
}
