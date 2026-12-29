# Run after Release Pack. Keep the scratch directory to inspect the actual restore graphs.
param(
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][string]$Version,
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) ("prism-" + [guid]::NewGuid())),
    [string]$DependencySource = 'https://api.nuget.org/v3/index.json'
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$Feed = (Resolve-Path -LiteralPath $Feed).Path
$oldCache = $env:NUGET_PACKAGES
$main = 'MvvmAIO.Prism.SourceGenerators'
$bcl = 'MvvmAIO.Prism.Bcl.Commands'
function Get-Nuspec([string] $file) {
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $entry = $zip.Entries | Where-Object Name -Like '*.nuspec'
        $reader = [IO.StreamReader]::new($entry.Open())
        try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
}
function Test-InstalledPackage([string] $id) {
    $local = Get-FileHash "$Feed/$id.$Version.nupkg"
    $name = $id.ToLowerInvariant()
    $restored = Get-FileHash "$env:NUGET_PACKAGES/$name/$Version/$name.$Version.nupkg"
    if ($local.Hash -ne $restored.Hash) { throw "Wrong $name package" }
    $spec = (Get-Nuspec $local.Path).package.metadata
    Write-Host "$id SHA256=$($local.Hash) commit=$($spec.repository.commit)"
    $files = @(Get-ChildItem "$env:NUGET_PACKAGES/$name/$Version" -Filter '*.dll' -Recurse)
    $expected = if ($id -eq $main) { 5 } else { 4 }
    if ($files.Count -ne $expected) { throw "Unexpected package contents for $id" }
    foreach ($file in $files) {
        $product = $file.VersionInfo.ProductVersion
        if ($product.Split('+')[0] -ne $Version) { throw "Wrong product version in $file ($product)" }
        Write-Host "$file $product SHA256=$((Get-FileHash $file).Hash)"
    }
    if ($id -eq $main -and $spec.dependencies.group.dependency.id -notcontains 'System.ComponentModel.Annotations') {
        throw 'Missing Annotations'
    }
}
function New-Consumer([string] $name, [string] $output, [string] $references) {
    New-Item -ItemType Directory -Path $name | Out-Null
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>$output</OutputType></PropertyGroup>
  <ItemGroup>$references</ItemGroup>
</Project>
"@ | Set-Content "$name/$name.csproj"
    if ($name -ne 'Downstream') { Copy-Item "$PSScriptRoot/Vm.cs" $name }
    if ($output -eq 'Exe') { Copy-Item "$PSScriptRoot/Program.cs" $name }
}
New-Item -ItemType Directory -Path $Work | Out-Null
Push-Location $Work
try {
    Copy-Item "$PSScriptRoot/../../global.json" .
    Write-Host "Testing in $PWD"
    $env:NUGET_PACKAGES = Join-Path $PWD 'packages'
    $scratchFeed = New-Item -ItemType Directory -Path 'feed'
    foreach ($id in $main,$bcl) { Copy-Item -LiteralPath "$Feed/$id.$Version.nupkg" -Destination $scratchFeed }
    $escapedFeed = [System.Security.SecurityElement]::Escape($scratchFeed.FullName)
    $escapedSource = [System.Security.SecurityElement]::Escape($DependencySource)
    @"
<configuration>
  <packageSources><clear/><add key="feed" value="$escapedFeed"/><add key="dependencies" value="$escapedSource"/></packageSources>
  <packageSourceMapping>
    <packageSource key="feed"><package pattern="MvvmAIO.Prism.*"/><package pattern="Business"/></packageSource>
    <packageSource key="dependencies"><package pattern="*"/></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content NuGet.Config
    @'
<Project>
  <Target Name="ReportInputs" BeforeTargets="CoreCompile">
    <WriteLinesToFile File="$(MSBuildProjectDirectory)/inputs.txt" Lines="@(Analyzer);@(ReferencePath)" Overwrite="true" />
  </Target>
</Project>
'@ | Set-Content Directory.Build.targets
    $refs = '<PackageReference Include="Prism.Core" Version="8.1.97" />' +
        ('<PackageReference Include="{0}" Version="{1}" />' -f $bcl,$Version)
    New-Consumer 'Business' 'Library' $refs
    dotnet add Business package $main --version $Version
    Test-InstalledPackage $main
    Test-InstalledPackage $bcl
    $businessVersion = if ($Version.Contains('-')) { '1.0.0-test' } else { '1.0.0' }
    dotnet pack Business -c Release --no-restore -o $scratchFeed -p:Version=$businessVersion
    $deps = (Get-Nuspec "$scratchFeed/Business.$businessVersion.nupkg").package.metadata.dependencies.group.dependency
    if ($deps.id -notcontains $main) { throw 'Business lost its runtime dependency' }
    New-Consumer 'Downstream' 'Exe' ('<PackageReference Include="Business" Version="{0}" />' -f $businessVersion)
    New-Consumer 'Direct' 'Exe' $refs
    dotnet add Direct package $main --version $Version
    New-Consumer 'Examples' 'Library' $refs
    dotnet add Examples package $main --version $Version
    $files = @(Get-ChildItem "$PSScriptRoot/../../README*.md") + @(Get-Item "$PSScriptRoot/../../Prism.SourceGenerators.Package/README.md","$PSScriptRoot/../../Prism.Bcl.Commands/README.md")
    $number = 0
    foreach ($file in $files) {
        foreach ($match in [regex]::Matches((Get-Content $file -Raw), '(?s)```csharp\r?\n(.*?)```')) {
            $code = $match.Groups[1].Value
            if ($code -notmatch 'public partial class') { continue }
            $number++
            Write-Host "Compiling $file example $number"
            "namespace Example$number {`n$code`n}" | Set-Content "Examples/Example$number.cs"
        }
    }
    if ($number -eq 0) { throw 'Missing README examples' }
    dotnet build Examples -c Release -warnaserror
    foreach ($name in 'Direct','Downstream') {
        dotnet run --project $name -c Release
        $assets = Get-Content "$name/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        if (!$assets.libraries.Contains("$main/$Version")) { throw "Missing runtime graph for $name" }
        $core = Get-FileHash "$name/bin/Release/net10.0/MvvmAIO.Prism.Core.dll"
        $installed = Get-FileHash "$env:NUGET_PACKAGES/$($main.ToLowerInvariant())/$Version/lib/netstandard2.0/MvvmAIO.Prism.Core.dll"
        if ($core.Hash -ne $installed.Hash) { throw "Wrong runtime assembly for $name" }
        Write-Host "$name Core SHA256=$($core.Hash)"
        $inputs = @(Get-Content "$name/inputs.txt" | Where-Object { $_ -match '[/\\]Prism.SourceGenerators.dll$' })
        Write-Host "$name analyzers = $inputs"
        if ($name -eq 'Downstream' -and $inputs.Count -ne 0) { throw 'Analyzer leaked through business package' }
        if ($name -eq 'Direct' -and ($inputs.Count -ne 1 -or $inputs[0] -notmatch 'roslyn5\.0')) { throw 'Wrong analyzer' }
    }
} finally {
    Pop-Location
    $env:NUGET_PACKAGES = $oldCache
}
