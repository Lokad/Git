# Reader performance against libgit2

In **54 of 97 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
23.2 ms with Lokad.Git and 24.8 ms with libgit2. Selecting the last 100
by a two-dot range took 19.6 ms and 0.33 ms respectively. Lokad.Git
checks the entire reachable graph for the first range.

| Family | Met in both | Total | Cases over the limit |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 3 | None |
| References | 3 | 28 | All except the two known-ID reads and the miss on 10 names |
| History | 4 | 7 | Both two-dot ranges and the topological walk |
| Storage | 0 | 6 | Shuffled raw reads and absent IDs at 1, 8 and 64 packs |
| Trees | 8 | 8 | None |
| Blobs | 9 | 17 | Verified raw reads of all seven delta chains and a fresh open of the mixed 32-delta chain |

The count gives each case equal weight. For example, 28 cases exercise
reference lookups. The success rate depends on that selection and says
little about the mix of operations in any one application. We measured
the moving release report separately.

## Selected measurements

Times are in **µs per operation**. A sequence of 3,000 paths or 64 raw
reads counts as one operation. Managed allocations are bytes on the
calling thread, excluding the reusable destination. Fresh includes
opening the repository. Warm reuses an open reader. The filesystem
page cache stayed warm.

Each reader performed three warmup batches and 11 timed batches per case.
The order within each pair alternated. The second process reversed case
order. We checked the full output, including every item in each sequence.

Times, allocations and ratios are independent medians. **Ratio** is
Lokad.Git time divided by libgit2 time within a pair. **Middle nine**
excludes the highest and lowest paired ratios. **Repeat** gives the
second run’s median ratio. The target is 1.10 or lower in each run.

| Operation | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Open loose repository | 16.775 | 28.652 | 0.585 | 0.584–0.587 | 0.591 | 6,648 |
| Open packed repository | 23.653 | 28.939 | 0.818 | 0.815–0.833 | 0.820 | 8,400 |
| Loose release, independent, warm | 33.661 | 34.989 | 0.964 | 0.962–0.979 | 0.970 | 8,504 |
| Packed release, independent, warm | 31.939 | 21.568 | 1.482 | 1.478–1.488 | 1.475 | 7,512 |
| Packed release, paired, warm | 20.970 | 21.598 | 0.968 | 0.949–0.973 | 0.979 | 6,400 |
| Short branch, 10,000 refs, warm | 50.665 | 8.787 | 5.778 | 5.747–5.970 | 5.691 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.013 | 28.475 | 0.984 | 0.980–0.989 | 0.983 | 352 |
| 1,000 commits, first-parent walk, fresh | 1,680.235 | 2,168.611 | 0.774 | 0.754–0.782 | 0.780 | 1,276,871 |
| Same IDs, Git level 1, fresh | 1,662.300 | 2,161.161 | 0.775 | 0.765–0.783 | 0.781 | 1,276,871 |
| Same IDs, Git default without deltas, fresh | 3,460.574 | 3,269.624 | 1.055 | 1.035–1.066 | 1.097 | 1,596,880 |
| Same IDs, Git default with delta search, fresh | 3,446.600 | 3,264.576 | 1.054 | 1.049–1.062 | 1.097 | 1,596,878 |
| 10,000 commits with merges, fresh | 23,210.980 | 24,776.280 | 0.931 | 0.921–0.952 | 0.931 | 14,847,072 |
| First 100 in time order, fresh | 1,132.319 | 23,845.440 | 0.047 | 0.047–0.048 | 0.046 | 1,491,115 |
| Last 100 by two-dot range, fresh | 19,640.067 | 326.094 | 60.047 | 59.515–60.512 | 61.099 | 9,836,429 |
| Full topological walk, fresh | 47,617.000 | 24,789.280 | 1.927 | 1.874–1.969 | 2.198 | 27,011,984 |
| 64 raw reads across 64 packs, warm | 1,419.050 | 691.081 | 2.053 | 2.029–2.079 | 2.072 | 279,555 |
| Absent ID in 64 packs, warm | 235.777 | 64.563 | 3.650 | 3.581–3.697 | 3.605 | 38,288 |
| Path 32 directories deep, fresh | 109.622 | 105.451 | 1.038 | 1.032–1.041 | 1.017 | 171,756 |
| Last of 10,000 files, fresh | 1,286.273 | 1,484.231 | 0.867 | 0.861–0.871 | 0.910 | 867,576 |
| 3,000 shuffled paths, warm | 1,607.261 | 4,175,313.900 | <0.001 | <0.001 | <0.001 | 912,000 |
| Equal roots, warm | 0.051 | 3,178.834 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,233.844 | 3,337.717 | 0.373 | 0.370–0.378 | 0.385 | 22,328 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,003.237 | 3,877.474 | 0.517 | 0.510–0.519 | 0.493 | 2,700,728 |
| 4 KiB packed blob, warm | 0.175 | 7.240 | 0.024 | 0.024–0.024 | 0.024 | 4,184 |
| 4 KiB packed blob, fresh | 42.995 | 70.835 | 0.607 | 0.605–0.610 | 0.609 | 28,049 |
| 8 MiB loose blob, warm | 19,744.817 | 22,716.260 | 0.869 | 0.853–0.873 | 0.875 | 10,168 |
| 512 KiB text, verified, warm | 452.956 | 1,081.446 | 0.418 | 0.416–0.420 | 0.353 | 526,818 |
| 512 KiB random bytes, verified, warm | 1,322.284 | 2,071.852 | 0.638 | 0.628–0.640 | 0.631 | 526,818 |
| 64 MiB text, verified, warm | 85,668.000 | 171,106.200 | 0.501 | 0.498–0.507 | 0.499 | 3,008 |
| 32 mixed deltas, fresh | 133.068 | 86.781 | 1.532 | 1.525–1.544 | 1.520 | 87,482 |
| 8 mixed deltas, 256 KiB, verified, warm | 1,145.577 | 345.452 | 3.317 | 3.311–3.330 | 3.279 | 532,513 |
| 50 mixed deltas, 256 KiB text, verified, warm | 6,009.015 | 346.854 | 17.331 | 17.256–17.353 | 17.285 | 563,390 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 6,469.737 | 348.487 | 18.556 | 18.522–18.780 | 18.521 | 563,175 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,646.078 | 4,698.124 | 2.903 | 2.897–2.911 | 2.244 | 38,056 |

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The 1,000-commit walks use commit lookups and first parents on both sides.
The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. The verified rows use `ReadObject`, which reads current
storage and checks each intermediate delta version. The native reader
uses `git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 747 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
At depth 50 the output was about 256 KiB, but verification covered all
51 versions. The binary workload edits byte zero on every version.

The full replacement changes all 10,000 entries. Both readers copied
660,000 bytes of ordered paths, modes and IDs across 12,500 changes.
The mix includes content changes, executable bits, transitions from
files to symlinks, deletions and additions. Rename detection is off.

## What happens when a release moves

A caller kept one repository open for 64 requests. Every eighth request
followed a pack publication, branch update and tag move. Each report
resolved the names independently, described the tip, walked the range,
skipped merges, compared paths and found where the current version began.
The version file had been changed and reverted. Both callers cached its
text by blob ID. The [replay](../benchmarks/Lokad.Git.Workloads/README.md#paired-release-report-on-linux)
checked both endpoints, every non-merge commit and path, the description,
version, start of the run and caller cache size on every request.

| Requests per pass | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B/request |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| First report, 1 | 20,069.6 | 240.6 | 84.371 | 80.900–90.352 | 84.614 | 9,776,968 |
| Later updates, 7 | 200.7 | 185.3 | 1.110 | 1.041–1.154 | 1.086 | 63,198 |
| Unchanged tips, 56 | 92.4 | 107.5 | 0.861 | 0.838–0.874 | 0.857 | 20,200 |
| All updates including first, 8 | 2,692.3 | 191.6 | 14.137 | 13.439–14.924 | 13.951 | 1,277,447 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. A held-out
seed (731204) gave later-update ratios of 1.092 and 1.034. The default
seed (1729) split across the 1.10 threshold. A third process gave 1.062,
so updates remain close to the limit. The first request missed by a
wide margin on both seeds.

With default runtime settings and the held-out seed, .NET 11 took 40.1 ms
for the first request and averaged 259 µs across the seven later updates.
.NET 10 took 37.3 ms and 255 µs. Each runtime ran this sequence once.

## Additional managed workloads

These are separate .NET 11 SHA-1 measurements on the same VM. Each
column of times gives the median of 11 checked requests in one process.
The [scenario runner](../benchmarks/Lokad.Git.Workloads/README.md)
also verified these inputs on .NET 10 and with SHA-256. The allocation
column gives bytes on the calling thread in the first run.

| Request | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | ---: | ---: | ---: |
| 128 files, path-only diff | 51.7 | 55.8 | 58,680 |
| Same files, exact renames | 131.3 | 132.2 | 160,392 |
| Same files, similarity at 50% | 513.5 | 556.5 | 269,368 |
| Unique four-digit prefix | 51.4 | 55.8 | 8,456 |
| Ambiguous four-digit prefix, including exception | 37.9 | 39.3 | 6,992 |
| Short name, 10,000 stable packed refs | 42.2 | 46.0 | 2,528 |
| Same lookup after replacing one ID | 404.3 | 416.0 | 1,035,768 |
| 256 shuffled raw reads, 256 packs | 6,311.7 | 6,370.5 | 1,118,208 |
| Absent ID in those packs | 937.4 | 939.9 | 147,344 |
| Initialize a bare repository | 9,472.4 | 9,503.5 | 21,640 |
| Initialize a working repository | 9,481.0 | 9,330.6 | 22,528 |
| Write a new 4 KiB blob | 3,965.7 | 3,857.5 | 6,680 |
| Write a new 2 MiB blob | 34,325.1 | 33,997.7 | 6,680 |
| Replace two remote URLs | 3,707.5 | 3,779.5 | 22,800 |

The move fixture contains 64 exact moves, 32 edited moves and 32
replacements. The similarity pass scores 4,096 pairs. Ref publication
happens outside the lookup timings and preserves length and timestamp.
The write rows include flushing to disk. A 2 MiB high-entropy blob
delivered 58 MiB/s including compression, readback and ID verification.

An additional size sweep timed opening a reader and copying the last
32-byte blob. At 65,534, 65,535 and 65,536 entries the medians were
1.86, 1.10 and 4.23 ms for SHA-1 and 2.53, 2.51 and 4.79 ms for SHA-256.
The last size exceeds the dense reverse map's 16-bit ordinal limit.
Each size ran in one process.

### Local repository workflows

Each column reports the median of 11 checked operations on .NET 11 with
SHA-1. The two processes used the same quiet VM and separate fixtures.
Allocation is measured on the calling thread in the first process.

| Workload | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| `clone-bare` | 36.67 | 36.10 | 208,216 |
| `clone-working` | 61.29 | 59.01 | 348,920 |
| `checkout-64` | 15.34 | 13.97 | 347,408 |
| `checkout-4096` | 36.45 | 36.38 | 18,581,912 |
| `checkout-dirty` | 21.32 | 19.94 | 348,320 |
| `write-refs` | 20.97 | 19.86 | 98,944 |
| `fetch-first` | 21.37 | 21.41 | 243,856 |
| `fetch-noop` | 0.59 | 0.58 | 142,568 |
| `fetch-incremental` | 15.36 | 15.10 | 238,032 |
| `status-clean-64` | 1.05 | 1.05 | 191,816 |
| `status-dirty-64` | 1.04 | 1.06 | 193,264 |
| `status-clean-4096` | 54.51 | 54.37 | 10,048,320 |
| `status-dirty-4096` | 54.61 | 54.14 | 10,049,768 |
| `stage-all` | 13.66 | 13.98 | 238,936 |
| `commit-tracked` | 30.58 | 30.59 | 539,040 |
| `push-first` | 17.36 | 17.95 | 232,984 |
| `push-noop` | 0.08 | 0.08 | 18,352 |
| `push-incremental` | 14.55 | 15.92 | 275,848 |
| `diff-hunks` | 0.10 | 0.10 | 163,320 |
| `merge-text` | 36.16 | 37.36 | 920,384 |
| `merge-conflict` | 28.71 | 26.73 | 675,168 |
| `rebase-one` | 36.56 | 35.76 | 883,384 |
| `repack` | 10.62 | 10.45 | 157,752 |

The clones copy three commits into a new pack. The checkout sizes count
tracked files, with one content or executable-bit change every 100 paths.
Dirty reuse resets a tracked edit, removes an ignored build directory and
checks out the other commit. The ref update changes two refs and writes
three reflogs. These operations include verification and disk flushes.
The local mirror receives a 1,377-byte pack on first fetch, no pack when
unchanged and about 222 bytes per forced update adding one commit.
Run with `--large --samples 11 --filter 'write-*,clone-*,checkout-*'` and
`--samples 11 --filter 'fetch-first,fetch-noop,fetch-incremental'`.

With two CPUs, one reader resolved `main` 128 times per update over 100
updates (`--samples 100 --filter fetch-reader`). On .NET 11 with SHA-1,
the 12,800 reads took 17.6 µs at the median, 22.0 µs at p95 and 27.2 µs at
p99. Median allocation was 3,664 B. The process held 56 handles at both
endpoints. Its live managed heap after collection grew from 400,016 B to
606,032 B, including the fixture and caches. Every read returned the old
or new commit and every post-fetch check returned the new one.

Status reads every tracked file. The dirty tree has one edit, one deletion
and one untracked file. In the 64-file fixture, staging includes all three
changes and committing tracked files includes the first two. Reset runs
outside the timer. Use `--large --samples 11 --filter 'status-*,stage-all,commit-tracked'`.

The local push publishes a branch and annotated tag atomically. Its initial
pack is 1,377 bytes. An unchanged push sends no pack. Each leased update
replaces the tip with a sibling commit and sends about 222 bytes.
Use `--samples 11 --filter 'push-*'`.

The text fixture has 2,048 lines. A clean merge commits two independent
edits. Overlapping edits leave conflict stages in the index. The rebase
replays one commit. Abort and reset run outside the timer. Repacking
combines an existing pack with eight loose commits and retains unreachable
objects. Use `--samples 11 --filter 'diff-hunks,merge-*,rebase-one,repack'`.

### File-based refs and reftable

These are Lokad.Git measurements on the quiet VM with SHA-1 and .NET 11.
Each cell gives the median of 33 requests in two separate processes,
in µs. Bytes are median managed allocations per request in the first
process. Both formats use identical packed objects and the same names
and targets. Run `--samples 33 --filter 'ref-storage-*'`.

| Refs | Operation | Files µs | Reftable µs | Files B | Reftable B |
| ---: | --- | ---: | ---: | ---: | ---: |
| 10 | Open and look up main | 46.73 / 46.24 | 54.95 / 55.01 | 15,512 | 15,592 |
| 10 | Warm lookup | 14.79 / 14.84 | 7.99 / 8.03 | 2,536 | 776 |
| 10 | Enumerate | 30.57 / 33.30 | 8.93 / 9.00 | 3,608 | 1,352 |
| 10 | Update two refs | 22,165.73 / 21,401.46 | 9,084.76 / 9,626.46 | 93,920 | 107,056 |
| 10 | First lookup after update | 28.15 / 28.53 | 23.87 / 24.97 | 3,352 | 5,608 |
| 10,000 | Open and look up main | 2,648.95 / 2,655.14 | 1,569.94 / 1,588.73 | 4,673,032 | 3,608,048 |
| 10,000 | Warm lookup | 41.95 / 41.67 | 8.00 / 8.04 | 2,536 | 776 |
| 10,000 | Enumerate | 2,300.49 / 2,294.44 | 2,478.36 / 2,437.10 | 563,208 | 560,952 |
| 10,000 | Update two refs | 22,929.06 / 23,082.91 | 12,793.61 / 11,732.71 | 1,166,032 | 5,712,792 |
| 10,000 | First lookup after update | 59.99 / 57.20 | 66.00 / 66.35 | 3,352 | 288,184 |

Updates move a local and a remote-tracking branch and record three
reflogs. Files start packed and updates write loose overrides. Reftable
publishes refs and logs together. Readers check the table list on each
lookup and reuse unchanged tables after an append. A compaction replaces
the list and requires a full scan. With 10,000 refs the slowest first
lookup after an update took 3.04 ms in the first reftable run.

### Optional Git indexes

Git 2.43 read a 5,000-commit range in 11.96 and 11.92 ms with plain
packs and in 5.13 and 5.26 ms with a two-layer commit graph. For a
100-commit range, plain packs, stale, split and complete graphs all
took 1.2–1.4 ms including process startup. A Git batch across 256
packs took 10.19 and 9.94 ms with individual indexes and 11.18 and
11.47 ms with a multi-pack-index. Batch times include startup, output
collection and a final probe for an absent object.

Lokad.Git uses the underlying objects and individual pack indexes in
each layout. A graph cannot establish that all excluded commits are
present and valid. The tests check that case and discovery of a new
pack after publication of a multi-pack-index. These process timings
measure Git's sensitivity to layout. The paired comparison above uses
libgit2 in process.

## Public repositories

These timings measure Lokad.Git on two complete repositories. Here
libgit2 is the source repository. Git supplies the expected results.
Each run reports medians of 11 requests. The walks and recursive
listings include opening the repository. Paths and blobs use an open
reader. The allocation column reports managed bytes for the first run.

| Repository and operation | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| libgit2, first parents | 31.52 | 31.43 | 12,941,184 |
| libgit2, all parents | 104.47 | 105.20 | 35,198,192 |
| libgit2, 15,631 files | 18.62 | 17.96 | 13,760,792 |
| libgit2, 4,096 shuffled paths | 23.64 | 23.62 | 4,350,296 |
| libgit2, four blobs | 5.11 | 5.13 | 1,819,128 |
| GitHub Explore, first parents | 23.91 | 23.82 | 9,899,288 |
| GitHub Explore, all parents | 76.78 | 76.52 | 27,997,800 |
| GitHub Explore, 2,254 files | 5.97 | 5.92 | 4,405,480 |
| GitHub Explore, 2,254 shuffled paths | 3.48 | 3.49 | 1,490,352 |
| GitHub Explore, four blobs | 1.22 | 1.20 | 657,400 |

The libgit2 history had 16,593 commits, 3,991 merges and a maximum
delta depth of 50. GitHub Explore had 11,282 commits, 4,956 merges
and a maximum depth of 27.

The [snapshot runner](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
checked first-parent order, the full reachable set, every file's path,
mode and ID, and shuffled lookups with seed 731204. It verified all
bytes of the four largest distinct blobs up to 8 MiB each at the tip,
3,191,233 bytes combined for libgit2 and 647,622 for GitHub Explore.

## Reference, storage and concurrency costs

- A warm reference lookup compares the current packed-ref bytes on a
  newly opened handle. This detects same-size updates with preserved
  timestamps. If only direct IDs changed, the reader reuses verified
  names and copies the lookup table. Other edits require a full parse.
  On 100,000 refs, a remote lookup took 400 µs for SHA-1 and 591 µs for
  SHA-256 on .NET 11.
- A 10,000-commit walk checked one pack index. The 64 shuffled raw reads
  across 64 packs checked 64 indexes. A miss searches the pack directory.
- The 3,000-path sequence exceeds the 2,048-entry path cache. A bounded
  index on the validated directory lets Lokad.Git search for each name.
  libgit2 looks up the tree from the commit on every query.
- With four workers sharing a reader, disjoint 2 KiB reads across eight
  packs reached 138,000 reads/s. Across 8,000 requests the median was
  23 µs, p95 was 27 µs and p99 was 32 µs. Median allocation was 4,352
  bytes per read, measured on the calling worker. A separate .NET 10
  SHA-256 run reached 146,000 reads/s.

## Scope and reproduction

On 16–17 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

Both full runs used the same binaries and prepared Git 2.54 packs.
Five load samples before and after each run showed at most 0.25% busy
CPU time. During each run the other three vCPUs were at most 0.07%
busy, with no reported steal time.
The three repacks preserve the same 3,035 objects. Level 1 used fixed
Huffman blocks for all commits. Both default-compression packs used
dynamic blocks for all commits. Only the default delta search produced
deltas, two trees. Git checked the packs and both readers returned
the same ordered commit IDs.

These measurements cover warm OS pages on Linux. They leave open the
cost of large binary replacements, cold storage, Windows performance and lock
contention. Raw measurements, traces and snapshot identifiers stay local.
