# Lokad.NGit

Read the build and packaging commands in `README.md`. When a local `PLAN.md`
is present, consult it for the intended scope and implementation order.

- Keep the library fully managed and dependency-free on .NET 10 and .NET 11.
  Never delegate production operations to a Git executable or a native Git library.
- Keep package versions in `Directory.Packages.props` and preserve lock files.
  xUnit and its test runner belong in tests. BenchmarkDotNet belongs in benchmarks.
- Check Git behavior with small reproducible fixtures. Keep tests and CI
  independent of local repositories, credentials and network services.
- Validate benchmark results before measuring. Record time and managed allocations
  for representative inputs. Keep generated reports and traces local.
- Only the library packs. Use the Release configuration and verify both archives.
  Publishing is a separate step.
- Keep local plans, external reference checkouts and generated artifacts ignored.
  Do not copy upstream source into the library.
