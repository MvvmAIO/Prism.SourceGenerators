param([string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
foreach ($tfm in 'net8.0', 'net10.0') {
    $out = Join-Path $PSScriptRoot "bin/published/$tfm/$Runtime"
    dotnet publish "$PSScriptRoot/TrimValidation.csproj" -c Release -f $tfm -r $Runtime --self-contained true -o $out
    if ($LASTEXITCODE) { throw "Trim publish failed for $tfm" }
    $app = if ($Runtime.StartsWith('win-')) { 'TrimValidation.exe' } else { 'TrimValidation' }
    & (Join-Path $out $app)
    if ($LASTEXITCODE) { throw "Trim validation failed for $tfm" }
}
