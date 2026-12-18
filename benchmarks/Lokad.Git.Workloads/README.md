# Reader scenarios

This executable measures individual managed requests on .NET 10 and 11.
It has no package dependencies. For the separate native comparison, see
[the libgit2 adapter](../libgit2/README.md).

From the repository root, build Release once. Check reduced inputs with
`--smoke` before measuring. The offline checks do not use Git or collect
timings. Use a quiet machine for measurements.

```sh
dotnet restore Lokad.Git.slnx --locked-mode
dotnet build Lokad.Git.slnx -c Release --no-restore
mkdir -p tmp/scenarios
app=benchmarks/Lokad.Git.Workloads/bin/Release/net11.0/Lokad.Git.Workloads.dll
dotnet "$app" --smoke
dotnet "$app" --sha256 --smoke
dotnet "$app" > tmp/scenarios/default.csv
dotnet "$app" --large --filter 'refs-*,graph-*' --samples 5 > tmp/scenarios/large.csv
dotnet "$app" --parallel --samples 2000 > tmp/scenarios/workers.csv
# Opt in to an installed Git for a separate graph experiment.
dotnet "$app" --git --filter commit-graph --samples 11 > tmp/scenarios/graphs.csv
dotnet "$app" --git --large --filter 'multi-pack-index,index-*' --samples 11 > tmp/scenarios/indexes.csv
```

Change `net11.0` to `net10.0` to compare runtimes. Use `--sha256` for the
other object format and `--seed` for a different deterministic input.
The default seed is 1729. Put private output under ignored `tmp/`.
Specify a comma-separated case-sensitive `--filter` on workload names.

| Workload | Request and controls |
| --- | --- |
| `release-replay` | Read 64 reports on one repository with a 10,000-commit merge history. Publish a pack, update main and move the annotated v1 every eighth request. Each update adds a release, a bump, a rename, a revert and a merge. Alternate tag targets between release and revert. Resolve both names separately, describe the tip, exclude merges from the two-dot range, diff each remaining commit and find the start of the current version run. The caller caches version text by blob ID across requests. |
| `tags-10`, `tags-1000` | Describe the tip and enumerate merged tags matching a glob. Include nested annotations, a second tag on the same commit and an unreachable tag. |
| `tags-competing` | Describe an untagged merge with 1,000 reachable tags on fresh and warm readers. Compare increasing dates with skew that pushes the longer branch outside the first ten candidates. Check the winning tag against Git with `--git`. |
| `tags-annotated` | Repeat both merge histories with two additional annotations on each branch tip. Check that the newer annotation wins over the older annotation and the lightweight tag. |
| `startup` | Launch a fresh copy of this runner per request on a prepared pack. Open, resolve and read main, then read a tracked file. Check its bytes and the tip ID. Elapsed time includes process startup, harness JIT, output and shutdown. Allocations cover the worker's read only. The last column gives the worker's peak RSS. |
| `open-*` | Discover a bare repo, nested directory, gitfile or linked checkout. |
| `write-init-*`, `write-blob-*`, `write-remote` | Initialize a bare or working repository. Publish 4 KiB or 2 MiB of high-entropy bytes as a new verified loose blob. Replace two URLs on a local remote. Include flushing and publication. Check HEAD, object bytes or settings and remove fixture output outside timing. |
| `write-refs` | Alternate the checked-out branch and a remote-tracking ref between two packed commits. Include expected-value and connectivity checks, three reflogs, flushing and publication. Verify both refs and HEAD after each batch. |
| `clone-bare`, `clone-working` | Clone a packed three-commit repository to an absent directory. Check HEAD, the annotated tag, origin and every object payload before discarding each copy outside the timer. |
| `checkout-64`, `checkout-4096` | Alternate between two commits with a content or mode change every 100th path. Validate every file and executable bit. Use `--large` for the larger tree. |
| `checkout-dirty` | Hard-reset an edited file, clean an ignored build directory and detach at the other commit. Recreate local edits outside the timer. |
| `worktree-index-*` with `--large` | Alternate mixed resets between two 4,096-file commits on one reader. Check HEAD, the index version, all stages, paths, IDs and modes. Record on-disk bytes for versions 2, 3 and 4. With `--git`, compare both initial listings with `git ls-files --stage -z` outside timing. |
| `status-clean-*`, `status-dirty-*` | Scan 64 or 4,096 tracked files, either clean or with an edit, deletion and untracked file. Use `--large` for the larger tree. |
| `stage-all`, `commit-tracked` | Stage all three changes or commit just the tracked edit and deletion in the 64-file fixture. Check results and reset the index and branch outside the timer. |
| `fetch-first`, `fetch-noop`, `fetch-incremental` | Refresh an empty mirror, a current mirror or one needing a single new commit. Use a fixed parent and force the branch update. Count compressed pack bytes including three preflight calls. |
| `fetch-reader` | Release a reader and writer together on each cycle. Time 128 commit resolutions while the writer fetches one commit. Verify results against both permitted tips. Record process handles and managed bytes after full collections before and after the cycles. Use two cores. |
| `push-first`, `push-noop`, `push-incremental` | Publish a branch and annotated tag atomically to a local bare repository, repeat unchanged, or replace one commit under a lease. Validate refs, peeled target and packed object count. Count pack bytes including three preflights. |
| `bulk-clone`, `bulk-fetch`, `bulk-push` with `--large` | Transfer the same 8 MiB seeded binary file, tree and commit into an empty bare repository over a local path. Check refs, pack length, entry and every output byte. The runner reports payload and compressed pack bytes per request. Use a separate process for each workload to record peak RSS including setup and verification. |
| `bulk-binary` with `--large` | Replace all 8 MiB of a seeded binary file. Compare paths and IDs alone, then classify the patch. Verify the binary result against Git with `--git`. |
| `diff-hunks`, `merge-text`, `merge-conflict`, `rebase-one` | Compare two edits in 2,048 lines, merge separate or overlapping changes, or replay one commit. Verify counts, parents, resulting blob or conflict stages, then reset or abort outside the timer. |
| `repack` | Consolidate a packed history with eight loose commits. Check every ID after retiring the old pack and preserving unreachable objects. |
| `refs-prefix` | Resolve a unique four-digit prefix in a pack of 2,048 blobs. Check an ambiguous prefix separately, including the cost of the exception. |
| `ref-storage-*` | Compare files and reftable with the same 10 or 10,000 names and packed object bytes. Open and resolve a short name, look it up warm, enumerate all refs, alternate two refs and three logs, then time the first lookup after each additional publication. Updates include periodic reftable compaction. Use 33 samples. |
| `refs-live-10`, `refs-live-10000` | Look up a short branch on a warm reader. Compare a stable table with atomic replacement before each call. Alternate the branch ID while preserving length and timestamp. Exclude publication time and allocations. |
| `refs-endpoints`, `refs-endpoints-sorted` | Resolve an annotated tag and a branch to commits in a 10,000-name table by short or full name. Use identical entries without a header and with Git's sorted header. Compare two independent calls with `ReadCommitPair` using one table snapshot. Check both endpoints on stable tables and after an atomic replacement preserving size and timestamp. |
| `refs-resident-*` with `--large` | Look up main once in each of 1, 8 or 32 open repositories with distinct tips and 10,000 packed refs each. Compare process handles and managed heap size after full collections before opening and after the first lookup in every reader. For retained memory use a fresh process for each size. Timings and allocations are per warm batch. |
| `moves-*` | Compare two directories with 128 files, including 64 exact moves, 32 edited moves and 32 replacements. Check ordered raw paths, both modes, IDs and scores in each detection mode. Similarity scores 4,096 pairs after exact matching and reads 128 different blobs. |
| `moves-limit` with `--large` | Compare 632 and 636 files, leaving 99,856 and 101,124 candidate pairs after exact matching. Check all changes with sufficient limits and confirm the exact blob budget first. Time successful similarity scoring or rejection before the first change at the default 100,000-pair limit. |
| `history-shapes` | Fresh queries on a 2,048-commit stem, two children with older timestamps, independent merges of those children in opposite orders, and an unrelated root. Check positive and negative ancestry, both merge bases, symmetric range, first commit, complete time and topological order, and the visible sequence plus exception at a shallow boundary halfway down the stem. |
| `shared-subtree` | Stop at the first recursive entry or look up the last file under a common 4,096-entry directory across 128 changing roots. Each sample starts with a fresh reader. |
| `subtree-resident-*` with `--large` | Keep one reader and repeat the same lookup across 128, 2,048, 2,049 or 4,096 distinct roots sharing a 4,096-entry directory. Measure additional live managed memory between loading the pack index and finishing the first pass, including commits, directories and path cache. Use a fresh process for each size. |
| `subtree-access` with `--large` | Look up one path 2,049 times on one root, in order on distinct roots or with 16 rotating seeded permutations. The mixed pass adds one lookup among 16 hot roots after each sequential lookup. The switch case scans two disjoint sets of 2,048 roots twice apiece in rotation. Separately model total misses after warmup for 2,048 slots with FIFO, random eviction or FIFO admitting one in 16 misses at capacity. Only the production reader is timed. |
| `commit-graph` with `--git` | Read 100 and 5,000 commits by range from a fresh 10,000-commit repository. Use identical packs with no graph, a graph missing the last 200 commits, two split layers and one complete graph. Verify both sequences against generated IDs. Compare layouts within each reader. |
| `range-depth-*` with `--large` | Read the last 100 commits on a fresh repository with 1,000, 10,000, 20,000, 25,000 or 100,000 commits and regular merges. The pack holds three objects per commit. Check the entire ordered answer against generated IDs. Add `--git` to check Git’s answer before timing. |
| `range-order-*` with `--large` | Read the last 100 commits of a 10,000-commit history. Keep IDs fixed across newest-first, clustered by type, interleaved and shuffled packs. Check a long fork in one pack or split into two. Each request opens a fresh reader. Add `--git` to check the sequence with Git. |
| `range-repack-*` with `--git` | Walk the last 100 commits by two-dot range on a fresh reader. Git repacks the same 10,000-commit merge history at level 1 and default compression with delta search disabled. Check each pack with Git, record the observed fixed and dynamic DEFLATE block counts and verify every ID in order. Setup and Git checks run outside timing. |
| `range-repeat` with `--git` | Repack the same graph with Git's default compression and delta search. Compare a fresh reader with a repeated 100-commit request and an alternating 98/100-commit request sharing the left endpoint. Check both sequences against Git and record the actual pack encoding. |
| `multi-pack-index` with `--git` | Use a single managed reader across 256 packs with individual indexes, with a verified multi-pack-index and after publishing another pack. Copy one shuffled 2 KiB object per pack. Time an absent ID separately and verify discovery after publication. Git's batch includes the final probe and process startup. |
| `capacity` with `--large` | Read one eight-byte blob per pack in directory order on one reader. Compare repeated passes below and above the 256 MiB index cache. SHA-1 grows from 96 to 104 packs and SHA-256 from 76 to 82 packs, each with 60,000 distinct blobs. The mixed pass repeats the larger scan and alternates each probe with a lookup rotating over four packs. Run separately because setup creates millions of objects. |
| `index-*` with `--large` | Open a fresh reader and copy the last blob in a pack of 65,534, 65,535 or 65,536 distinct 32-byte blobs. These sizes cross the limit of the 16-bit offset map. The largest uses a bitmap of entry starts. |
| `payload-*` | Verify a packed blob and copy every byte. Sweep payload sizes around 47 bytes (55 canonical SHA-1 bytes), 8 KiB, 16 KiB, 64 KiB and the 1 MiB scratch spill. Check the actual stream type. |
| `compressed-*`, `pack-*` | Open a fresh repository and copy a blob. Generate and check the exact compressed member length around 16 KiB or the exact whole pack length around 64 KiB. |
| `seek-*` | Read the first and last 64 bytes on a warm repository. Cross the blob cache limit and the spill limit. |
| `raw-passes` with `--large` | Read 64 or 1,024 shuffled 2 KiB blobs from eight packs. Time the first, second and repeated passes separately. Open and prepare previous passes outside the timer. Verify every byte. |
| `delta-mixed*` | Verify each intermediate object before measuring. Repeatedly read and copy a depth-50 text or binary delta chain or a depth-eight chain with 2 MiB versions. The three equal-length binary chains change one byte at the start, middle or end of the same seeded payload. Verify the spill path and every byte. |
| `delta-stages-*` with `--large` | Measure first and second raw reads of the same chains separately. Open a new repository before each sample. For the second read, complete and check the first outside the timer. The second read includes retaining eligible verified bytes. Use `--large --filter 'delta-*'` to include warm repeats. |
| `--large` | Add `graph-100000` (300,000 objects, full merge walk from fresh open) and `refs-100000` (remote lookup and full enumeration with a loose override). |
| `concurrent-refs`, `concurrent-repack` with `--parallel --large` | Release a reader and writer together. Check 128 short lookups per atomic replacement of 10,000 packed refs with size and timestamp preserved, or 128 verified raw commit reads per consolidation of a 1,000-commit merge history with one new loose commit per cycle. Check the publication after each barrier and record process handles at both ends. |
| `concurrent-spill` with `--parallel --large` | Four dedicated workers share a reader and each repeatedly verify and copy the same 2 MiB high-entropy blob from a private temporary file. Report throughput including byte checks, per-call allocations and process peak RSS. |
| `concurrent-delta` with `--parallel --large` | The same four workers reconstruct the depth-eight mixed delta chain with 2 MiB versions. Each reader needs temporary files for both the current basis and its replacement. Check every returned byte. |
| `concurrent-cancel` with `--parallel --large` | Three workers keep reading and checking the same 2 MiB blob. A controller waits 1 ms after a fourth reader signals its start, then calls `Cancel`. Measure from that call to catching cancellation. Allocations cover the fourth read through the exception. Count and check completions separately. Smoke checks only complete reads and pre-cancelled tokens. |
| `--parallel` | Run the worker suite separately. Use 1, 2 and 4 dedicated threads reading either the same object or disjoint sets of 2 KiB blobs across eight packs. Compare one shared repository with one per worker. Give these runs a dedicated CPU set. |

The graph experiment measures Git's optional acceleration and checks
Lokad.Git's fallback to object reads in every layout. The Git rows include
process startup and output collection. Their allocation figures cover
only the calling thread of the harness. Both readers can skip excluded
ancestry on a short range. For an in-process comparison of the default
and full verification modes, use the [libgit2 runner](../libgit2/README.md).

Git and zlib versions can select different encodings at the same
compression level. To compare machines or runtimes, prepare both
hash formats once with the default seed in a new directory. Copy
that directory unchanged to each machine.

```sh
dotnet "$app" --prepare-range-packs tmp/scenarios/range-packs
export LOKAD_GIT_RANGE_PACKS="$PWD/tmp/scenarios/range-packs"
dotnet "$app" --git --filter 'range-repack-*' --samples 11
dotnet "$app" --git --filter 'range-repack-*' --samples 11 --sha256
```

Check the pack names and block counts in the output. A level 1 pack
with dynamic blocks cannot serve as a fixed-block control. Each run
checks the full object set against generated IDs. Smoke checks always
repack the smaller fixture locally.

The default is 32 requests after three checked warmups. `--samples` controls
this count, per worker in parallel runs. Replay always uses its fixed
sequence, preflights every update, then resets the packs, reader and caller
cache before measuring. Publication, result checks and output are outside
each timed interval. Split request numbers divisible by eight from the
unchanged requests. Use `--git` to cross-check each preflight release range
and its paths against an installed Git. It runs only in the generated
repository. For workers, the reported elapsed throughput includes checks,
thread scheduling and barrier release. Each worker records latency and
allocated bytes on its own thread, with checks outside its request timer.

The CSV includes comment lines starting with `#`. Time is in nanoseconds.
GC columns count process collections during each serial request. Working
set is a process sample in bytes after the request, including the fixture
and runtime. Use a fresh process and one filter for peak RSS. Omit tail
percentiles for short sequences. Use at least 1,000 individual requests for
latency distributions. Keep OS page caches warm.

## Opt-in local snapshots

`--snapshot /path/to/repository` needs Git and a trusted, complete repository.
It checks the pinned first-parent order, reachable commit set and recursive
tree against Git, including raw names, IDs and modes. It also checks up to
4,096 shuffled file lookups and all bytes of the four largest distinct blobs
at the tip that fit within 8 MiB each. When the tip has at least 100
first-parent steps, `snapshot-range` checks the count and full set of
commits in `HEAD~100..HEAD` against Git. Merges can add more commits
to that range. The walks, range and enumeration include opening the
repository. Path lookups and verified raw blob reads use a warm reader.
The command records local tip and pack IDs, counts, object size distributions
and delta depth. Keep the entire output local. Compare identical manifests,
and report only aggregate shapes. Use a separate input or seed for a final
check after tuning. No repository path is required by CI.

## Paired release report on Linux

Build `liblokad_git_bench.so` as in the [adapter instructions](../libgit2/README.md)
and put it beside the workload DLL or add its directory to `LD_LIBRARY_PATH`.

```sh
dotnet "$app" --compare-replay --git --smoke
dotnet "$app" --compare-replay > tmp/scenarios/replay.csv
dotnet "$app" --compare-replay --reverse > tmp/scenarios/repeat.csv
```

This separate SHA-1 comparison uses three warmup passes and 11 paired passes,
alternating which reader runs first. The repeat starts with the other reader.
Use the same isolation, CPU affinity and runtime settings as the adapter.
Both readers keep a repository and caller-side version cache per pass. The
C reader resolves the same names, uses describe with tags, time-ordered
revwalk, tree diffs without rename detection and first-parent lookup. Each
side writes the complete report to a reusable buffer. Check both endpoints,
description, every commit and path, version run, text and cache size after
each request. For each pass, sum the times separately for the eight updates
and 56 unchanged reports. Divide by the corresponding count for per-request
times. Compare the two totals for each group within the same pass, then take
the median of those 11 ratios.

Use `python3 benchmarks/libgit2/replay.py replay.csv repeat.csv` with the
paths to your two runs. In addition to all eight updates, it separates
the first request on a new reader from the seven later updates. The low
and high columns omit the most extreme ratio at each end.
