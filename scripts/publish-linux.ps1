# Publishes a self-contained Linux x64 build of deej·studio into dist/linux-x64.
# No .NET runtime needed on the target machine.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'src/DeejControl.App/DeejControl.App.csproj'
$out  = Join-Path $root 'dist/linux-x64'

dotnet publish $proj -c Release -f net10.0 -r linux-x64 --self-contained true -o $out

Copy-Item (Join-Path $PSScriptRoot 'run-linux.sh') (Join-Path $out 'run.sh') -Force
Write-Host ""
Write-Host "Done -> $out"
Write-Host "Copy that folder to Ubuntu, then:  chmod +x run.sh && ./run.sh"
