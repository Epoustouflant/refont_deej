# Publishes a self-contained Windows x64 build of deej·studio into dist/win-x64.
# No .NET runtime needed on the target machine.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'src/DeejControl.App/DeejControl.App.csproj'
$out  = Join-Path $root 'dist/win-x64'

dotnet publish $proj -c Release -f net10.0-windows -r win-x64 --self-contained true -o $out

Write-Host ""
Write-Host "Done -> $out\DeejControl.exe"
