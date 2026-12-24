param([string]$ExpectedCommit)

$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
[xml]$project = Get-Content -Raw -LiteralPath (Join-Path $root 'src/Lokad.Git/Lokad.Git.csproj')
$version = $project.Project.PropertyGroup.Version
$directory = Join-Path $root "artifacts/nuget/$version"

foreach ($extension in 'nupkg', 'snupkg') {
    $file = Join-Path $directory "Lokad.Git.$version.$extension"
    $archive = [System.IO.Compression.ZipFile]::OpenRead($file)
    try {
        $reader = [System.IO.StreamReader]::new($archive.GetEntry('Lokad.Git.nuspec').Open())
        try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $metadata = $manifest.package.metadata
        if ($metadata.id -ne 'Lokad.Git' -or $metadata.version -ne $version) {
            throw "Unexpected package identity in $file"
        }
        if ($ExpectedCommit -and $metadata.repository.commit -ne $ExpectedCommit) {
            throw "Unexpected repository commit in $file"
        }
        if ($manifest.SelectSingleNode("//*[local-name()='dependency']")) {
            throw "Unexpected package dependency in $file"
        }

        $expected = if ($extension -eq 'nupkg') {
            'README.md', 'LICENSE.txt', 'icon.png'
            foreach ($target in 'net10.0', 'net11.0') {
                "lib/$target/Lokad.Git.dll"
                "lib/$target/Lokad.Git.xml"
            }
        } else {
            'lib/net10.0/Lokad.Git.pdb', 'lib/net11.0/Lokad.Git.pdb'
        }
        $contents = $archive.Entries.FullName | Where-Object {
            $_ -notmatch '^(_rels/|package/services/metadata/|\[Content_Types\]\.xml$|Lokad\.Git\.nuspec$)'
        }
        $difference = Compare-Object -ReferenceObject $expected -DifferenceObject $contents -CaseSensitive
        if ($difference) { throw "Unexpected contents in $file`n$($difference | Out-String)" }
        if ($extension -eq 'nupkg') {
            $reader = [System.IO.StreamReader]::new($archive.GetEntry('README.md').Open())
            try { $readme = $reader.ReadToEnd() } finally { $reader.Dispose() }
            foreach ($link in [regex]::Matches($readme, '\]\(([^ )]+)')) {
                $target = $link.Groups[1].Value
                if (!$target.StartsWith('#') -and ![Uri]::IsWellFormedUriString($target, [UriKind]::Absolute)) {
                    throw "Relative link in the packaged README: $target"
                }
            }
        }
        Write-Host "Verified $file"
    } finally {
        $archive.Dispose()
    }
}

# Use a fresh cache and only the local feed. This also catches stale packages with
# the same version and accidental dependencies on internals or project outputs.
$consumer = [System.IO.Directory]::CreateTempSubdirectory("lokad-git-consumer-")
try {
    $projectFile = Join-Path $consumer.FullName 'Consumer.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <UseAppHost>false</UseAppHost>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Lokad.Git" Version="[$version]" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $projectFile
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PackageSmoke.cs') -Destination $consumer.FullName
    Copy-Item -Path (Join-Path $root 'tests/Fixtures/*.cs') -Destination $consumer.FullName
    # Some SDK layouts restore the previous runtime's targeting packs from NuGet.
    # Reuse only those framework archives from the locked library restore.
    $feed = $consumer.CreateSubdirectory('frameworks')
    $assets = Get-Content -Raw (Join-Path $root 'src/Lokad.Git/obj/project.assets.json') | ConvertFrom-Json -AsHashtable
    foreach ($framework in $assets.project.frameworks.Values) {
        foreach ($pack in $framework.downloadDependencies) {
            $name = $pack.name.ToLowerInvariant()
            $number = $pack.version.TrimStart('[').Split(',')[0]
            $cached = Join-Path $assets.project.restore.packagesPath "$name/$number/$name.$number.nupkg"
            Copy-Item -LiteralPath $cached -Destination $feed.FullName
        }
    }
    dotnet restore $projectFile --source $directory --source $feed.FullName --packages (Join-Path $consumer.FullName 'packages')
    if ($LASTEXITCODE) { throw 'Could not restore the local package.' }
    dotnet build $projectFile -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Could not build the package consumer.' }
    $symbols = Join-Path $directory "Lokad.Git.$version.snupkg"
    foreach ($target in 'net10.0', 'net11.0') {
        dotnet (Join-Path $consumer.FullName "bin/Release/$target/Consumer.dll") $symbols $target
        if ($LASTEXITCODE) { throw "Package smoke check failed on $target." }
    }
} finally {
    $consumer.Delete($true)
}
