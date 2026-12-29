# Compare packed files with the exact build outputs, including centralized SDK outputs.
param(
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][string]$Version,
    [string]$ArtifactsPath
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$bands = @{ '4.0' = '4001'; '4.3' = '4031'; '4.12' = '4120'; '5.0' = '5000' }
foreach ($id in 'MvvmAIO.Prism.SourceGenerators','MvvmAIO.Prism.Bcl.Commands') {
    $package = Get-Item "$Feed/$id.$Version.nupkg"
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $entries = @($archive.Entries | Where-Object Name -Like '*.dll')
        $expected = if ($id.EndsWith('SourceGenerators')) { 5 } else { 4 }
        if ($entries.Count -ne $expected -or ($entries.FullName | Sort-Object -Unique).Count -ne $expected) {
            throw "Unexpected DLL set in $package"
        }
        foreach ($entry in $entries) {
            $tfm = 'netstandard2.0'
            $pivot = 'release'
            if ($id.EndsWith('SourceGenerators') -and $entry.FullName -match '^analyzers/dotnet/roslyn([0-9.]+)/cs/Prism\.SourceGenerators\.dll$') {
                $project = 'Prism.SourceGenerators.Roslyn' + $bands[$Matches[1]]
            } elseif ($id.EndsWith('SourceGenerators') -and $entry.FullName -eq 'lib/netstandard2.0/MvvmAIO.Prism.Core.dll') {
                $project = 'Prism.SourceGenerators.Core'
            } elseif ($id.EndsWith('Commands') -and $entry.FullName -match '^lib/(netstandard2\.[01]|net8\.0|net10\.0)/MvvmAIO\.Prism\.Bcl\.Commands\.dll$') {
                $project = 'Prism.Bcl.Commands'
                $tfm = $Matches[1]
                $pivot = "release_$tfm"
            } else {
                throw "Unexpected asset $entry"
            }
            $dir = if ($ArtifactsPath) { "$ArtifactsPath/bin/$project/$pivot" } else { "$root/$project/bin/Release/$tfm" }
            $dll = Get-Item "$dir/$($entry.Name)"
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath $dll).Hash) { throw "Mismatched asset $entry" }
            $product = $dll.VersionInfo.ProductVersion
            if ($product.Split('+')[0] -ne $Version) { throw "Unexpected version $product in $dll" }
            Write-Host "PASS $entry $product $hash $dll"
        }
    } finally { $archive.Dispose() }
}
