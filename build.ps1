$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot 'EP1Kit\EP1Kit.csproj'
$destination = Join-Path $PSScriptRoot 'publish'
dotnet publish $project -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=false `
  -p:DebugType=None -p:DebugSymbols=false -o $destination --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $destination 'EP1Kit.exe')

