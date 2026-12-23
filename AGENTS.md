# Lokad.Git

Read the build and packaging commands in `README.md`. When a local `PLAN.md`
is present, consult it for the intended scope and implementation order.

- Keep the library fully managed and dependency-free on .NET 10 and .NET 11.
  Never delegate production operations to a Git executable or a native Git library.
- Optimize for .NET 11 and later only. Keep testing .NET 10 for correctness.
- Lokad.Git is unreleased. Update callers directly when an API changes.
  Remove superseded names and signatures without adding compatibility shims.
- Keep package versions in `Directory.Packages.props` and preserve lock files.
  xUnit and its test runner belong in tests. BenchmarkDotNet belongs in benchmarks.
- Check Git behavior with small reproducible fixtures. Keep tests and CI
  independent of local repositories, credentials and network services.
- Validate benchmark results before measuring. Record time and managed allocations
  for representative inputs. Keep generated reports and traces local.
- For long benchmark loops, save full output locally. Use `summarize.py --gaps`
  for paired runs and show only the leading gaps, split decisions and failures.
  Monitor local logs between phases to avoid disturbing the quiet machine.
- Document current performance and comparisons with other readers. Replace
  stale measurements in place and omit historical comparisons between builds.
- Only the library packs. Use the Release configuration and verify both archives.
  Publishing is a separate step.
- Keep local plans, external reference checkouts and generated artifacts ignored.
  Do not copy upstream source into the library.
