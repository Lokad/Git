# Compare the reader with libgit2

This optional Linux benchmark calls libgit2 directly in C. Only the benchmark
executables load the adapter, with `--compare-libgit2` or the separate
[release replay](../Lokad.Git.Workloads/README.md#paired-release-report-on-linux). Both sides
use the same deterministic bare SHA-1 repositories. The normal smoke test
and BenchmarkDotNet jobs need no C compiler or native Git installation.

From the repository root, set `LIBGIT2_SOURCE` to an independent checkout of
libgit2 v1.9.7. Install GCC, CMake, zlib development headers and the .NET
11 SDK. Use the stable API and default collision-detecting SHA-1 provider.

```sh
set -eu
bench=benchmarks/Lokad.Git.Benchmarks
work="$PWD/tmp/libgit2"
mkdir -p "$work/home" "$work/tmp"
dotnet restore Lokad.Git.slnx --locked-mode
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
  -o "$bin/liblokad_git_bench.so" benchmarks/libgit2/reader.c -lgit2
export HOME="$work/home" XDG_CONFIG_HOME="$work/home" TMPDIR="$work/tmp"
export GIT_CONFIG_NOSYSTEM=1 DOTNET_EnableDiagnostics=0 DOTNET_TieredCompilation=0
export DOTNET_gcServer=0 DOTNET_gcConcurrent=0
compare() {
  taskset -c "${CPU:-2}" dotnet "$bin/Lokad.Git.Benchmarks.dll" --compare-libgit2 "$@"
}
compare --smoke
compare > "$work/pairs.csv"
```

Choose an idle CPU in the allowed affinity set. Keep temporary files on the
filesystem under test. Leave the OS page cache warm. Run alone on the host.

Use `--full-verification` to measure Lokad.Git with
`RepositoryOptions.FullVerification` enabled. This checks older excluded
ancestors during fresh ranges, validates whole pack indexes and compares
the entire packed reference table before reuse, including short names
and pairs. The native call stays the same. Keep these results
separate from the default runs.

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
  allocations are per operation. The ratio is Lokad.Git time divided by libgit2
  time within a pair. Summarize the times, allocation and ratio independently
  by their medians per case. A ratio above 1 means Lokad.Git took longer.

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
caching behavior. Lokad.Git verifies object hashes and returns seekable snapshots.
libgit2 exposes a contiguous blob buffer. The benchmark measures the total
time to deliver the bytes. It does not measure native allocation or isolate
the cost of hashing and temporary I/O.

## Select and check cases

The default `--suite baseline` runs 28 cases covering loose and packed
repositories, release inspection, history, trees and blobs. Select `refs` for
short and qualified branch and tag lookups, a loose override, a missing
reference, known commit reads and separate versus paired endpoints. These
fixtures have 10 and 10,000 names including remote branches. The lookup
returns a presence byte followed by the direct ID on success. Resolution
returns the peeled commit ID. Endpoint reads return both commit records.
Fresh cases include opening the repository in each timed operation.
Measure open alone and a qualified tag with both table sizes. With
10,000 names, also measure short and qualified branches, the short
tag, a loose override, a miss and a pair of endpoints on fresh readers.

The usual fresh cases reopen the same directory. The
`refs10000-rotate3-*` cases cycle through three independent directories,
exceeding the two slots that can recycle unclaimed buffers. Each layout
measures open alone and open followed by a qualified tag lookup. The
lookup makes the table immutable. Up to 16 published tables can be
found through weak references and reused after a full byte comparison.
These cases release readers between operations, so collection can
affect both timings and allocations.

| Layout | Remote names | ID pattern |
| --- | --- | --- |
| `rotate3` | Fixed length | One remote differs from the rest. Its position changes with the repository. |
| `rotate3-cycle` | Fixed length | The ID changes every record. |
| `rotate3-cluster` | Fixed length | The ID changes every four records. |
| `rotate3-mixed` | Variable length, grouped by team | The ID changes every record. |

The last three layouts cycle through three commit IDs, starting at a
different ID in each repository. The runner checks all 9,996 remote names
and IDs, then checks each query against libgit2 before timing. Each
operation opens one repository with a single native call to select the
directory. All cases use warm filesystem pages.

The four `refs10000-pruned-*` cases keep all 10,000 names packed and
remove the empty `refs/heads` and `refs/tags` directories. They check
direct lookups of the same branch and tag by short and full name.
The `refs10000-no-heads-*` and `refs10000-no-tags-*` cases remove only
the named directory. Before timing, both readers look up the short
name `v1` and compare the tag ID. This exercises a mix of short and
qualified lookups after one namespace has been pruned.
In the four `refs10000-restored-*` cases, both readers look up the
packed tag while both directories are absent. Recreate the empty
directories before validating and timing each short or full name on
the same open readers. Directory changes are outside the timed loop.

The `refs10000-nested-*` cases use the same packed table in two
layouts. Look up `feature/work`, `release/2026/v1` and
`origin/feature000123` by short and fully qualified name. The
`present` layout keeps the loose parent directories empty. The
`missing` layout omits the nested directories. Neither layout has a
loose copy of the requested reference.

The 20 `refs10000-depth-*` cases vary the number of directories below
`refs/tags` while keeping the short name at 66 ASCII bytes. Each packed
tag has a distinct first directory. Look up both spellings at depths
2, 8, 9, 16 and 32 with every parent present or with the entire suffix
missing on disk. The 12 warm `refs10000-long-*` cases use the same layouts
with 242-byte suffixes at depths 32, 48 and 64. Depth 32 is shared
so the effect of name length can be measured at fixed depth. Eight
fresh cases use both spellings at depth 64 with 0, 2, 63 or 64
directories present. The packed names stay the same in all four layouts.
Long paths can exceed the reader's budget for retaining directory paths.
The checkout path contributes to this budget. Each stress case carries
the same weight as other cases in the aggregate count.

The `repack` suite requires an installed Git. It copies the generated history
into three disposable repositories, then runs `git repack -adfF` with one
thread. The level 1 and default-compression controls disable delta search.
The third uses default compression and delta search. Setup checks the full
object set, `git fsck --strict`, the ordered walk and the observed DEFLATE
block types. The level 1 compressor can select different encodings on
different systems. Use the same prepared packs for both runs.

The other three `repack` cases (`--filter 'compression-*'`) return the
last 100 commits of a 10,000-commit merge graph on fresh readers.
The `level1` and `default` layouts disable delta search and accept the
[managed runner's prepared packs](../Lokad.Git.Workloads/README.md)
via `LOKAD_GIT_RANGE_PACKS`. The `standard` layout runs Git's default
compression and delta search locally. Check the printed pack names and
block counts across runs. Setup compares the ordered IDs with Git.

```sh
dotnet "$bin/Lokad.Git.Benchmarks.dll" --prepare-packs "$work/packs"
export LOKAD_GIT_BENCH_PACKS="$work/packs"
compare --suite all --list > "$work/selected.txt"
compare --suite all --smoke
compare --suite all > "$work/all.csv"
compare --suite all --reverse > "$work/repeat.csv"
python3 benchmarks/libgit2/summarize.py --gaps "$work/selected.txt" "$work/all.csv" "$work/repeat.csv"
```

Choose an empty export directory. Without `LOKAD_GIT_BENCH_PACKS`, repacking
takes place during setup. Use `--filter 'git-*,history-Walk-fresh'` with
`--suite all` for the four walk layouts. Apply the same case-sensitive
patterns to `--list` and the timed run. Listing needs neither Git nor the
adapter. The summary rejects missing, duplicate, unexpected, unverified
or incomplete cases. It reports medians and the middle nine paired ratios.

For all rows in a single run, use

```sh
python3 benchmarks/libgit2/summarize.py "$work/selected.txt" "$work/all.csv" > "$work/all-summary.csv"
```

The `--gaps` report validates both files, counts cases within
1.10 in both runs and shows the five largest remaining ratios plus
every split decision. The geometric mean orders the rows. Each run
must meet the limit independently. Keep the full CSVs for review.

## Scaling cases

The generator uses seed 1729. Each series is **one operation** and writes
the entire ordered sequence into a preallocated destination. The same
sequence repeats during calibration and measurement. Native failure codes
and managed exception types must match the requested missing-object and
missing-path outcomes. A successful empty diff has zero output bytes.

- `graph` compares `WalkHistory` and `WalkRange` with libgit2's revwalk on
  10,000 commits. There are linear histories and histories with a merge
  every ten commits. Both use distinct increasing dates, varied messages
  and a different tree per commit. Compare the first 100, a full walk
  (200,000 output bytes), the last 100 by two-dot range and a topological
  walk with time as the tiebreaker. Lokad.Git returns decoded commits while
  revwalk yields IDs. Keep this separate from the object API `Walk`.
  Use `--suite graph --filter 'merge*-Range-fresh'` for the same 100-result
  range on 1,000, 10,000, 20,000, 25,000 and 100,000 commits. Each commit
  adds a tree and a blob. The middle two large packs have 60,000 and
  75,000 objects, on either side of the 16-bit pack ordinal limit.
  Use `--suite graph --filter 'order-*'` to vary the storage order at
  10,000 commits. Four layouts use identical IDs with the newest first,
  objects grouped by type, even and odd commits in opposite halves, or
  all objects shuffled. Two more put a long fork in one or two packs.
  The range excludes the merge of the two branches. Each request opens
  a fresh reader and returns the same 100 IDs for its graph.
- `trees` checks first, middle and last reads from fresh opens, a warm
  miss and 3,000 shuffled distinct paths among 10,000 files. This exceeds
  the reader's 2,048-entry path limit. Compare an equal root with 100
  scattered changes alternating between content and executable bits.
  `replace10000` changes every entry. Its 12,500 changes include new
  content, mode changes, regular files becoming symbolic links and
  separate deletions and additions. Compare each side's mode, raw ID
  and NUL-terminated path in order. A zero mode denotes an absent side.
- `storage` splits the same 512 high-entropy 2 KiB blobs over 1, 8 or
  64 packs. Read 64 shuffled objects with `ReadObject` and `git_odb_read`,
  copying all 128 KiB. A separate query requests an absent ID. The
  implementations differ in raw object caching and verification.
- `blobs` uses verified raw reads of source-like text and seeded
  high-entropy bytes from 64 KiB to 64 MiB. It includes a loose and packed
  pair at 2 MiB. OFS chains of depth 1 and 8 and alternating OFS/REF
  chains of depth 8, 32 and 50 edit the first, middle and last bytes,
  insert and delete. A second 50-deep chain edits byte zero of a 256 KiB
  binary file every time. An eight-deep chain edits 2 MiB versions that
  use temporary storage. Each intermediate object is verified before
  timing. Warm `ReadObject` calls can reuse a verified chain after
  reopening storage and matching all encoded bytes. The smaller deltas
  also have fresh `OpenBlob` comparisons. The [managed runner](../Lokad.Git.Workloads/README.md)
  separates the first and second raw reads from subsequent reads.
