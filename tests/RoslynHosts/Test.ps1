param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
foreach ($band in '4001', '4031', '4120', '5000') {
    dotnet build $PSScriptRoot -c $Configuration "-p:HostBand=$band"
    if ($LASTEXITCODE) { throw "Roslyn $band host build failed." }
    $output = "$PSScriptRoot/bin/$Configuration/$band/net10.0"
    $actual = Get-FileHash "$output/Prism.SourceGenerators.dll"
    $expected = Get-FileHash "$PSScriptRoot/../../Prism.SourceGenerators.Roslyn$band/bin/$Configuration/netstandard2.0/Prism.SourceGenerators.dll"
    if ($expected.Hash -ne $actual.Hash) { throw "Unexpected generator DLL in $output." }
    Write-Host "Roslyn $band generator SHA-256 $($actual.Hash)"
    dotnet "$output/RoslynHosts.dll" $band
    if ($LASTEXITCODE) { throw "Roslyn $band consumer failed." }
}
