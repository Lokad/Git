# Compare the reader with libgit2

This optional Linux benchmark calls libgit2 directly in C. Only the benchmark
executable loads the adapter, and only with `--compare-libgit2`. Both sides
use the same deterministic bare SHA-1 repositories. The normal smoke test
and BenchmarkDotNet jobs need no C compiler or native Git installation.

From the repository root, set `LIBGIT2_SOURCE` to an independent checkout of
libgit2 v1.9.7. Install GCC, CMake, zlib development headers and the .NET
11 SDK. Use the stable API and default collision-detecting SHA-1 provider.

```sh
set -eu
bench=benchmarks/Lokad.NGit.Benchmarks
work="$PWD/tmp/libgit2"
mkdir -p "$work/home" "$work/tmp"
dotnet restore Lokad.NGit.slnx --locked-mode
dotnet build "$bench" -c Release --no-restore
cmake -S "$LIBGIT2_SOURCE" -B "$work/build" -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_INSTALL_PREFIX="$work/prefix" -DCMAKE_INSTALL_LIBDIR=lib \
  -DBUILD_TESTS=OFF -DBUILD_CLI=OFF -DUSE_SSH=OFF -DUSE_HTTPS=OFF \
  -DREGEX_BACKEND=regcomp -DUSE_NTLMCLIENT=OFF
cmake --build "$work/build" --parallel
cmake --install "$work/build"
bin="$bench/bin/Release/net11.0"
cc -O3 -std=c11 -Wall -Wextra -Werror -fPIC -shared \
  -I"$work/prefix/include" -L"$work/prefix/lib" -Wl,-rpath,"$work/prefix/lib" \
  -o "$bin/libngitbench.so" benchmarks/libgit2/reader.c -lgit2
export HOME="$work/home" XDG_CONFIG_HOME="$work/home" TMPDIR="$work/tmp"
export GIT_CONFIG_NOSYSTEM=1 DOTNET_EnableDiagnostics=0 DOTNET_TieredCompilation=0
export DOTNET_gcServer=0 DOTNET_gcConcurrent=0
compare() {
  taskset -c "${CPU:-2}" dotnet "$bin/Lokad.NGit.Benchmarks.dll" --compare-libgit2 "$@"
}
compare --smoke
compare > "$work/pairs.csv"
```

Choose an idle CPU in the allowed affinity set. Keep temporary files on the
filesystem under test. Leave the OS page cache warm. Run alone on the host.

- **Fresh** opens a repository for every operation, including native cleanup.
  **Warm** reuses one repository per reader for that case. No process startup,
  fixture generation, console output or destination buffer allocation is timed.
- The adapter loops in C so there is one interop call per batch. For each
  reader, calibrate independently to about 120 ms per batch, warm up three
  batches and time 11 pairs, alternating which reader goes first.
- Each fixture runs its existing result checks. Before calibration, compare
  the two outputs byte for byte. Check the last result of every batch against
  the same bytes outside the timed interval. Both readers write to the same
  preallocated destination.
- The CSV has comment lines starting with `#`. Times and managed thread
  allocations are per operation. The ratio is NGit time divided by libgit2
  time within a pair. Summarize the times, allocation and ratio independently
  by their medians per case. A ratio above 1 means NGit took longer.

| Query | Matched output |
| --- | --- |
| Open | Bare flag |
| Commit | Commit ID, root tree ID and NUL-terminated raw message |
| Find | Blob ID at the selected path |
| Diff | Changed paths in Git order with NUL separators, without rename detection |
| Walk | First-parent commit IDs in order, loading each commit through the object API |
| Blob | Entire blob copied to the destination |
| Release, ReleasePair | Commit data for the peeled v1 and main, tip file bytes, changed paths and first-parent IDs |

Both release variants resolve the same two short names on every operation.
`Release` uses separate `ResolveCommit` and `ReadCommit` calls for each.
`ReleasePair` uses `ReadCommitPair` to share reference checks within the
operation. Both call the same C function and require byte-identical output.

The comparison includes each implementation's default verification and
caching behavior. NGit verifies object hashes and returns seekable snapshots.
libgit2 exposes a contiguous blob buffer. The benchmark measures the total
time to deliver the bytes. It does not measure native allocation or isolate
the cost of hashing and temporary I/O.

## Summarize a run

Use the following optional Python 3 snippet to reproduce the medians and
middle nine ratios in the [comparison report](../../docs/libgit2-performance.md).

```sh
python3 - "$work/pairs.csv" <<'PYTHON'
import csv, statistics, sys
from collections import defaultdict

cases = defaultdict(list)
with open(sys.argv[1]) as source:
    for row in csv.DictReader(line for line in source if not line.startswith("#")):
        cases[row["case"]].append(row)
if len(cases) != 28:
    raise SystemExit("Expected 28 cases")
print("case,ngit_us,libgit2_us,ngit_B,median_ratio,low,high")
for case, rows in cases.items():
    if [int(row["pair"]) for row in rows] != list(range(1, 12)):
        raise SystemExit(f"Incomplete run for {case}")
    def median(key):
        return statistics.median(float(row[key]) for row in rows)
    ratios = sorted(float(row["ratio"]) for row in rows)
    print(case, median("ngit_ns") / 1000, median("libgit2_ns") / 1000,
          median("ngit_B"), ratios[5], ratios[1], ratios[9], sep=",")
PYTHON
```
