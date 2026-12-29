# Run from the repository root with PowerShell 7 and .NET SDK 10.
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'PrismContracts.csproj'

function Test-PrismConsumer([string]$Target, [string[]]$Options = @()) {
    Write-Host "Running $Target $Options"
    dotnet run --project $project -c $Configuration -f $Target -p:TreatWarningsAsErrors=true @Options
    if ($LASTEXITCODE -ne 0) { throw "Prism contract failed on $Target" }
}

function Test-InvalidRegistration([string]$Target) {
    Write-Host "Checking invalid registrations on $Target"
    $log = [System.IO.Path]::GetTempFileName()
    try {
        $output = dotnet build $project -f $Target -c $Configuration -p:InvalidRegistrations=true "-p:RegistrationLog=$log"
        $exitCode = $LASTEXITCODE
        $report = Get-Content -LiteralPath $log -Raw | ConvertFrom-Json
        if (-not $report.runs) {
            $output | Write-Host
            throw "No compiler diagnostic log on $Target"
        }
        $issues = @($report.runs[0].results | Where-Object { $_.level -in 'warning', 'error' } |
            ForEach-Object { "$($_.level) $($_.ruleId)" } | Sort-Object)
        $expected = 'error PSG4003,error PSG4003,error PSG4004,error PSG4004,error PSG4006,error PSG4006,warning PSG4001,warning PSG4002'
        if ($exitCode -eq 0 -or ($issues -join ',') -ne $expected) {
            $output | Write-Host
            throw "Unexpected registration diagnostics on $Target"
        }
        Write-Host "PASS $issues"
    } finally {
        Remove-Item -LiteralPath $log
    }
}

Test-InvalidRegistration 'net8.0'
if ($IsWindows) { Test-InvalidRegistration 'net8.0-windows' }
Test-PrismConsumer 'net10.0' @('-p:MixedApi=true')
Test-PrismConsumer 'net10.0'
Test-PrismConsumer 'net8.0'
if ($IsWindows) { Test-PrismConsumer 'net8.0-windows' }
