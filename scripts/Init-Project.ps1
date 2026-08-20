[CmdletBinding()]
param (
  [Parameter()]
  [string]
  $LSPVersion
)

$ErrorActionPreference = 'Stop'

$Private:RootPath = Split-Path $PSScriptRoot
$Private:LSPVersionPath = Join-Path $Private:RootPath 'LSPVersion'
$Private:MetaModelPath = Join-Path $Private:RootPath 'metaModel.json'
$Private:ModelGenerator = Join-Path $Private:RootPath 'generator' 'Shimakaze.LanguageServerProtocol.Model.Generator' 'Shimakaze.LanguageServerProtocol.Model.Generator.csproj'
$Private:ModelTarget = Join-Path $Private:RootPath 'src' 'Shimakaze.LanguageServerProtocol.Model' 'Generated'

if (-not $LSPVersion) {
  $LSPVersion = Get-Content $Private:LSPVersionPath -TotalCount 1
}

Write-Host "LSPVersion: $LSPVersion" -ForegroundColor Blue

$Private:IRUrl = "https://microsoft.github.io/language-server-protocol/specifications/lsp/$LSPVersion/metaModel/metaModel.json"

Write-Host 'Building Generator...' -ForegroundColor Blue
dotnet build $Private:ModelGenerator
if ($LASTEXITCODE -ne 0) {
  throw 'Build Generator failed.'
}

Write-Host "Downloading metaModel from $Private:IRUrl ..." -ForegroundColor Blue
Invoke-WebRequest -Uri $Private:IRUrl -OutFile $Private:MetaModelPath

Write-Host 'Generating Model Codes...' -ForegroundColor Blue
dotnet run --no-build --no-launch-profile -f net10.0 --project $Private:ModelGenerator -- $Private:MetaModelPath -o $Private:ModelTarget -n Shimakaze.LanguageServerProtocol.Model
if ($LASTEXITCODE -ne 0) {
  throw 'Generate Model Codes failed.'
}