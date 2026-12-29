# Use the scratch directory from Test.ps1. Requires SDKs 8, 9 and 10.
param([Parameter(Mandatory)][string]$Work, [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$Work = (Resolve-Path $Work).Path
$package = '<PackageReference Include="MvvmAIO.Prism.SourceGenerators" Version="' + $Version + '" />'
$local = "<ProjectReference Include='$root/Prism.SourceGenerators.Roslyn4120/Prism.SourceGenerators.Roslyn4120.csproj' OutputItemType='Analyzer' ReferenceOutputAssembly='false' />"
$coreProject = "<ProjectReference Include='$root/Prism.SourceGenerators.Core/Prism.SourceGenerators.Core.csproj' />"
$manual = "<Reference Include='MvvmAIO.Prism.Core'><HintPath>$root/Prism.SourceGenerators.Core/bin/Release/netstandard2.0/MvvmAIO.Prism.Core.dll</HintPath></Reference>"
function Test-Consumer([string]$Name, [int]$Sdk, [string]$Tfm, [string]$Lang, [string]$Refs, [string]$Expected, [string]$Properties = '') {
    New-Item -ItemType Directory -Path "$Work/$Name" -Force | Out-Null
    Push-Location "$Work/$Name"
    try {
        @{ sdk = @{ version = "$Sdk.0.100"; rollForward = "latestFeature" } } | ConvertTo-Json | Set-Content global.json
        $kind = if ($Tfm.StartsWith("netstandard")) { 'Library' } else { 'Exe' }
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$Tfm</TargetFramework>
    <LangVersion>$Lang</LangVersion>
    <RestorePackagesPath>$Work/packages</RestorePackagesPath>
    <OutputType>$kind</OutputType>
    $Properties
  </PropertyGroup>
  <ItemGroup>$Refs</ItemGroup>
</Project>
"@ | Set-Content "$Name.csproj"
        if ($Expected) {
            @'
using Prism.SourceGenerators;
[BindableValidator]
public partial class Form
{
    [ObservableProperty] private int _age;
    public static void Main()
    {
        var form = new Form();
        form.Age = 7;
        if (form.HasErrors || form.Age != 7) throw new System.Exception();
        System.Console.WriteLine("Age=7 HasErrors=false runtime=" + System.Environment.Version);
    }
}
'@ | Set-Content Form.cs
        } else {
            'public class Test { public System.Type Attribute => typeof(Prism.SourceGenerators.ObservablePropertyAttribute); }' | Set-Content Form.cs
        }
        dotnet --version
        dotnet build -c Release
        $inputs = Get-Content inputs.txt
        $analyzers = @($inputs | Where-Object { $_ -match '[/\\]Prism.SourceGenerators.dll$' })
        $cores = @($inputs | Where-Object { $_ -match '[/\\]MvvmAIO.Prism.Core.dll$' })
        Write-Host "$Name analyzer=$analyzers core=$cores"
        if ($cores.Count -ne 1) { throw "Expected one Core in $Name" }
        if ($Name -in 'Manual','Combined','Local' -and $cores[0] -notmatch 'Prism.SourceGenerators.Core[/\\]') { throw 'Ignored local Core' }
        if ($Expected) {
            if ($analyzers.Count -ne 1 -or $analyzers[0] -notmatch $Expected) { throw "Analyzer mismatch in $Name" }
        } elseif ($analyzers.Count -ne 0) { throw 'Disabled analyzer still present' }
        if ($kind -eq 'Exe') {
            if ($Tfm -eq 'net48') { & "./bin/Release/net48/$Name.exe" }
            else { dotnet "./bin/Release/$Tfm/$Name.dll" }
        }
    } finally { Pop-Location }
}
Test-Consumer Sdk8 8 net8.0 12 $package 'roslyn4\.3'
Test-Consumer Sdk9 9 net9.0 13 $package 'roslyn4\.12'
Test-Consumer Sdk10 10 net10.0 14 $package 'roslyn5\.0'
Test-Consumer Standard 10 netstandard2.0 10 $package 'roslyn5\.0'
Test-Consumer Standard21 10 netstandard2.1 10 $package 'roslyn5\.0'
if ($IsWindows) {
    Test-Consumer Framework 10 net48 7.3 $package 'roslyn5\.0'
    Test-Consumer Explicit 10 net10.0 14 $package 'roslyn5\.0' '<CscToolPath>$(MSBuildToolsPath)/Roslyn/bincore/</CscToolPath><CscToolExe>csc.exe</CscToolExe><UseSharedCompilation>false</UseSharedCompilation>'
    Push-Location "$Work/Explicit"
    try {
        dotnet msbuild -getProperty:CscToolPath,CscToolExe -p:CscToolExe=csc.dll
    } finally { Pop-Location }
}
Test-Consumer Disabled 10 netstandard2.1 10 $package '' '<MvvmAIOPrismSourceGeneratorsImportAnalyzers>false</MvvmAIOPrismSourceGeneratorsImportAnalyzers>'
Test-Consumer Manual 10 net10.0 14 ($package + $manual) 'roslyn5\.0'
Test-Consumer Local 10 net10.0 14 ($local + $coreProject) 'Roslyn4120'
Test-Consumer Combined 10 net10.0 14 ($package + $local + $coreProject) 'Roslyn4120'
