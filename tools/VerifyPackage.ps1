param([string]$ExpectedCommit)

$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
[xml]$project = Get-Content -Raw -LiteralPath (Join-Path $root 'src/Lokad.NGit/Lokad.NGit.csproj')
$version = $project.Project.PropertyGroup.Version
$directory = Join-Path $root "artifacts/nuget/$version"

foreach ($extension in 'nupkg', 'snupkg') {
    $file = Join-Path $directory "Lokad.NGit.$version.$extension"
    $archive = [System.IO.Compression.ZipFile]::OpenRead($file)
    try {
        $reader = [System.IO.StreamReader]::new($archive.GetEntry('Lokad.NGit.nuspec').Open())
        try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $metadata = $manifest.package.metadata
        if ($metadata.id -ne 'Lokad.NGit' -or $metadata.version -ne $version) {
            throw "Unexpected package identity in $file"
        }
        if ($ExpectedCommit -and $metadata.repository.commit -ne $ExpectedCommit) {
            throw "Unexpected repository commit in $file"
        }
        if ($manifest.SelectSingleNode("//*[local-name()='dependency']")) {
            throw "Unexpected package dependency in $file"
        }

        $expected = if ($extension -eq 'nupkg') {
            'README.md', 'CHANGELOG.md', 'LICENSE.txt', 'icon.png'
            foreach ($target in 'net10.0', 'net11.0') {
                "lib/$target/Lokad.NGit.dll"
                "lib/$target/Lokad.NGit.xml"
            }
        } else {
            'lib/net10.0/Lokad.NGit.pdb', 'lib/net11.0/Lokad.NGit.pdb'
        }
        $contents = $archive.Entries.FullName | Where-Object {
            $_ -notmatch '^(_rels/|package/services/metadata/|\[Content_Types\]\.xml$|Lokad\.NGit\.nuspec$)'
        }
        $difference = Compare-Object -ReferenceObject $expected -DifferenceObject $contents -CaseSensitive
        if ($difference) { throw "Unexpected contents in $file`n$($difference | Out-String)" }
        Write-Host "Verified $file"
    } finally {
        $archive.Dispose()
    }
}
