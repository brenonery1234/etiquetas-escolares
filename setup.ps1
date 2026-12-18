$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Instale o .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0' }
if (-not (Test-Path .venv/Scripts/python.exe)) { python -m venv .venv; if($LASTEXITCODE){throw 'Instale Python 3.12 ou superior com python no PATH.'} }
& .venv/Scripts/python.exe -m pip install -r requirements.txt
if($LASTEXITCODE){throw 'Falha instalando dependências Python.'}
dotnet build src/EtiquetasEscolares/EtiquetasEscolares.csproj -c Release
if($LASTEXITCODE){throw 'Falha compilando o aplicativo.'}
Write-Host 'Pronto. Execute .\run.ps1'
