# Gera dist/AlvisHome.exe: um arquivo só, com o .NET dentro. Não instala nada.
$ErrorActionPreference = 'Stop'
$publish = Join-Path $PSScriptRoot 'dist/publicado'
& dotnet publish (Join-Path $PSScriptRoot 'app/AlvisHome.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'A publicação falhou.' }
Move-Item -LiteralPath (Join-Path $publish 'AlvisHome.exe') -Destination (Join-Path $PSScriptRoot 'dist/AlvisHome.exe') -Force
Remove-Item -LiteralPath $publish -Recurse -Force
Get-Item -LiteralPath (Join-Path $PSScriptRoot 'dist/AlvisHome.exe') | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
