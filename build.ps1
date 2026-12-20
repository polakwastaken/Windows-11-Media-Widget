$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Quellcode\MediaWidget.csproj'
$out = Join-Path $PSScriptRoot 'publish'

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

dotnet publish $project -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -o (Join-Path $out 'framework')

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o (Join-Path $out 'standalone')

Copy-Item (Join-Path $out 'framework\PolaksMediaWidget.exe') (Join-Path $out 'PolaksMediaWidget.exe')
Copy-Item (Join-Path $out 'standalone\PolaksMediaWidget.exe') (Join-Path $out 'PolaksMediaWidget-Standalone.exe')

Get-ChildItem $out -Filter *.exe | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
