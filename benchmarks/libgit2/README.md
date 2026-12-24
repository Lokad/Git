# Compare Lokad.Git with libgit2

This optional Linux runner calls the libgit2 C API on the same disposable
bare SHA-1 repositories as Lokad.Git. The library and BenchmarkDotNet
jobs use no native adapter. See the [current measurements](../../docs/libgit2-performance.md)
or run the [moving release report](../Lokad.Git.Workloads/README.md#paired-release-report-on-linux).

## Build and check the adapter

Start a fresh Bash session in the repository root. Set `LIBGIT2_SOURCE`
to an independent libgit2 v1.9.7 checkout. Install GCC, CMake, zlib
development headers and the .NET 11 SDK. Keep libgit2's default SHA-1
provider. Choose an idle CPU from the allowed affinity set with `CPU`
(default 2). Use a quiet host and leave the filesystem cache warm.

```sh
set -eu
bench=benchmarks/Lokad.Git.Benchmarks
work="$PWD/tmp/libgit2"
mkdir -p "$work/home" "$work/tmp"
dotnet restore Lokad.Git.slnx --locked-mode
dotnet build "$bench" -c Release --no-restore
cmake -S "$LIBGIT2_SOURCE" -B "$work/build" -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_INSTALL_PREFIX="$work/prefix" -DCMAKE_INSTALL_LIBDIR=lib \
  -DCMAKE_INSTALL_RPATH_USE_LINK_PATH=ON \
  -DBUILD_TESTS=OFF -DBUILD_CLI=OFF -DUSE_SSH=OFF -DUSE_HTTPS=OFF \
  -DREGEX_BACKEND=regcomp -DUSE_NTLMCLIENT=OFF
cmake --build "$work/build" --parallel
cmake --install "$work/build"
bin="$bench/bin/Release/net11.0"
cc -O3 -std=c11 -Wall -Wextra -Werror -fPIC -shared \
  -I"$work/prefix/include" -L"$work/prefix/lib" -Wl,-rpath,"$work/prefix/lib" \
  -o "$bin/liblokad_git_bench.so" benchmarks/libgit2/reader.c -lgit2
export HOME="$work/home" XDG_CONFIG_HOME="$work/home" TMPDIR="$work/tmp"
export GIT_CONFIG_NOSYSTEM=1 DOTNET_EnableDiagnostics=0 DOTNET_TieredCompilation=0
export DOTNET_gcServer=0 DOTNET_gcConcurrent=0
compare_readers() {
  taskset -c "${CPU:-2}" dotnet "$bin/Lokad.Git.Benchmarks.dll" --compare-libgit2 "$@"
}
compare_readers --smoke
```

Keep the same shell for the commands below. Temporary files, isolated
configuration and reports live under `tmp/libgit2/`.

## Select and check cases

Use `--suite all --list` to list all 92 cases. Listing needs neither Git
nor the adapter. Filter by case-sensitive name or comma-separated patterns.
Use the same selection for the manifest, smoke check and both runs.

```sh
selection=(--suite all --filter 'packed-ReleasePair-*,refs10000-EndpointPair-*')
compare_readers "${selection[@]}" --list > "$work/selected.txt"
compare_readers "${selection[@]}" --smoke
compare_readers "${selection[@]}" > "$work/pairs.csv"
compare_readers "${selection[@]}" --reverse > "$work/repeat.csv"
python3 benchmarks/libgit2/summarize.py --gaps "$work/selected.txt" "$work/pairs.csv" "$work/repeat.csv"
```

Choose cases that match your application. A win count gives a rare
stress case and a frequent request equal weight.

| Suite | Coverage |
| --- | --- |
| `baseline` (default) | 28 loose and packed reads including opens, release reports, history, file lookup, diffs and streamed blobs. |
| `refs` | Open, look up branches and read commit pairs with 10 and 10,000 names. The larger fixture adds tag peeling, overrides, misses and nested names up to 64 directories deep. |
| `repack` | Git-generated compression and delta layouts for first-parent walks and short ranges. Requires Git. |
| `graph` | First 100 or all commits, topological order and two-dot ranges. Compare linear and merged histories, 1,000 to 100,000 commits, reordered objects and a long fork in one or two packs. |
| `trees` | First and last hits, a miss, 3,000 shuffled paths and equal, scattered or fully replaced trees of 10,000 files. |
| `storage` | Copy 64 shuffled 2 KiB blobs across 1, 8 or 64 packs. Check an absent ID separately. |
| `blobs` | Verified reads of text and high-entropy data from 64 KiB to 64 MiB. Delta cases include a single offset delta, mixed chains up to depth 50 and versions that spill to disk. |

## Keep Git repacks reproducible

Use the same pack bytes for both runs. Export the three walk layouts
to a new directory before running a selection that includes `git-*`.

```sh
dotnet "$bin/Lokad.Git.Benchmarks.dll" --prepare-packs "$work/packs"
export LOKAD_GIT_BENCH_PACKS="$work/packs"
```

Without that variable the runner repacks during setup. It checks the
object set, `git fsck --strict`, walk order and DEFLATE block types.
Level 1 and default compression with delta search disabled serve as
controls for the default Git repack. Compression output depends on Git
and zlib versions.

The three `compression-*` cases return 100 commits from a 10,000-commit
merge history. The controls can reuse [prepared range packs](../Lokad.Git.Workloads/README.md#reuse-git-generated-packs)
through `LOKAD_GIT_RANGE_PACKS`. The standard layout runs Git locally.
Compare the reported pack names and block counts across runs.

## Interpret the results

**Fresh** includes repository open and native cleanup. **Warm** reuses
one repository per reader for that case. Setup, process startup, output
buffers and reporting are outside the timer. The adapter loops in C
with one interop call per batch.

The runner checks byte equality before calibration and checks the final
result of each batch. Each reader calibrates to roughly 120 ms per batch.
After three warmups it measures 11 pairs, alternating which reader starts.
`--reverse` reverses the order of cases. The CSV reports time and managed
thread allocations per operation. A series of reads counts as one operation.

| Query | Compared output |
| --- | --- |
| Open, Commit, Find | Bare flag, commit ID with tree ID and raw message, or blob ID at the path |
| Reference, Resolve | Presence and direct ID, or peeled commit ID |
| Endpoints, EndpointPair | Both commit records, resolved separately or with `ReadCommitPair` |
| Release, ReleasePair | Both commits plus tip file bytes, changed paths and first-parent IDs |
| Walk, History, Range | Ordered IDs. Walk loads first parents via object APIs. History and Range compare decoded managed commits with native revwalk IDs. |
| Diff, FullDiff | Git-ordered paths without rename detection. FullDiff also includes both modes and IDs. |
| Blob, RawSeries | All bytes copied to the destination. Native allocations are unmeasured. |

Each reader uses its own default caching and verification. Keep runs with
`--full-verification` separate. That flag changes only [Lokad.Git’s checks](../../README.md#verification-and-freshness).

For one run, use

```sh
python3 benchmarks/libgit2/summarize.py "$work/selected.txt" "$work/pairs.csv" > "$work/summary.csv"
```

The summary rejects missing, duplicate, unexpected, unverified or
incomplete cases. It reports medians and the middle nine paired ratios.
Ratios above 1 mean Lokad.Git took longer. `--gaps` uses a 1.10× diagnostic
cutoff. It lists the five largest gaps and every case that exceeds the
cutoff in just one run. The [performance review](../../docs/libgit2-performance.md)
focuses on workloads above 1.30× in both runs.
