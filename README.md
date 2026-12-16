# Lokad.NGit

Lokad.NGit is a fully managed Git client in development for .NET 10 and .NET 11.
The goal is fast repository access and synchronization from C# with no NuGet
dependencies, native Git libraries or Git executable required by the client.

This repository currently contains the build, test, benchmark and packaging
infrastructure. There is no public Git API yet.

## Build and test

Install the .NET 11 SDK specified in `global.json` and the .NET 10 SDK.
Run these commands from the repository root.

```sh
dotnet restore Lokad.NGit.slnx --locked-mode
dotnet build Lokad.NGit.slnx -c Release --no-restore
dotnet test Lokad.NGit.slnx -c Release --no-build
```

The solution builds both library targets and runs xUnit on both runtimes.
CI repeats these steps on Windows and Linux.

## Benchmarks

The .NET 11 BenchmarkDotNet harness currently measures the framework's SHA-1
and SHA-256 baselines for a 4 KiB Git blob. The smoke check verifies both
object IDs against fixed values from Git. Client performance measurements
will follow once repository operations are available.

```sh
dotnet run -c Release --project benchmarks/Lokad.NGit.Benchmarks -- --smoke
dotnet run -c Release --project benchmarks/Lokad.NGit.Benchmarks -- --filter '*'
```

## Packaging

```sh
dotnet pack src/Lokad.NGit/Lokad.NGit.csproj -c Release --no-build --no-restore
pwsh -File tools/VerifyPackage.ps1
```

Only the library packs. The package and portable symbols go to
`artifacts/nuget/<version>/`. CI verifies the contents and uploads both
files for review. Tagging and publication to NuGet are separate release steps.
