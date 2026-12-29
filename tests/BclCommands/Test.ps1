param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
dotnet build "$PSScriptRoot/../../Prism.Bcl.Commands" -c $Configuration
if ($LASTEXITCODE) { throw 'Bcl.Commands build failed.' }

foreach ($asset in 'netstandard2.0', 'netstandard2.1', 'net8.0', 'net10.0') {
    dotnet run --project $PSScriptRoot -c $Configuration "-p:BclAsset=$asset" -- $asset
    if ($LASTEXITCODE) { throw "Bcl.Commands regression for $asset failed." }
}
