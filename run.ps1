$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:SCHOOL_PYTHON=Join-Path $PSScriptRoot '.venv/Scripts/python.exe'
dotnet run --project src/EtiquetasEscolares/EtiquetasEscolares.csproj -c Release --no-build
