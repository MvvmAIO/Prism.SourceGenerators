param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
foreach ($version in '8.1.97', '9.0.537') {
    dotnet build $PSScriptRoot -c $Configuration "-p:PrismVersion=$version"
    if ($LASTEXITCODE) { throw "Command build failed with Prism $version." }
    foreach ($framework in 'net8.0', 'net9.0', 'net10.0') {
        dotnet "$PSScriptRoot/bin/$Configuration/$framework/BclCommandConsumer.dll"
        if ($LASTEXITCODE) { throw "Runtime test failed with Prism $version on $framework." }
    }
    if ($IsWindows) {
        & "$PSScriptRoot/bin/$Configuration/net48/BclCommandConsumer.exe"
        if ($LASTEXITCODE) { throw "Runtime test failed with Prism $version on net48." }
    }
}

$output = dotnet build $PSScriptRoot -c $Configuration -f net8.0 -p:AliasOnly=true 2>&1
$errors = $output -match 'error [A-Z]+[0-9]+'
if (!$LASTEXITCODE -or !($errors -match 'error PSG3002') -or $errors -notmatch 'error PSG3002') {
    throw "Alias-only Bcl.Commands must report PSG3002 without C# errors. $output"
}
Write-Host ($errors | Select-Object -First 1)
Write-Host 'Alias-only Bcl.Commands reported PSG3002.'
