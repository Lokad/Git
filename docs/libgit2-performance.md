# Reader performance against libgit2

In **53 of 93 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both runs. The results depend on the query. On a fresh repository
with 10,000 commits and regular merges, walking the full history took
23.6 ms with Lokad.Git and 24.5 ms with libgit2. Selecting the last 100
by a two-dot range took 25.9 ms and 0.33 ms respectively. Lokad.Git
checks the entire reachable graph for the first range.

| Family | Met in both | Total | Cases over the limit |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 3 | None |
| References | 3 | 28 | All except the two known-ID reads and the miss on 10 names |
| History | 4 | 7 | Both two-dot ranges and the topological walk |
| Storage | 0 | 6 | Shuffled raw reads and absent IDs at 1, 8 and 64 packs |
| Trees | 7 | 7 | None |
| Blobs | 9 | 14 | Verified raw reads of all four delta chains and a fresh open of the mixed 32-delta chain |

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
| Open loose repository | 17.051 | 29.671 | 0.581 | 0.566–0.588 | 0.583 | 6,400 |
| Open packed repository | 23.742 | 29.148 | 0.814 | 0.805–0.816 | 0.817 | 8,152 |
| Loose release, independent, warm | 34.285 | 35.323 | 0.971 | 0.963–0.977 | 0.972 | 10,280 |
| Packed release, independent, warm | 32.530 | 21.662 | 1.502 | 1.495–1.510 | 1.501 | 9,288 |
| Packed release, paired, warm | 21.290 | 21.767 | 0.980 | 0.977–0.987 | 0.986 | 7,424 |
| Short branch, 10,000 refs, warm | 51.228 | 8.983 | 5.724 | 5.656–5.835 | 5.717 | 3,432 |
| 1,000 commits, first-parent walk, warm | 28.380 | 28.480 | 0.996 | 0.985–1.006 | 0.975 | 344 |
| 1,000 commits, first-parent walk, fresh | 1,696.103 | 2,159.814 | 0.783 | 0.777–0.792 | 0.783 | 1,276,527 |
| Same IDs, Git level 1, fresh | 1,711.601 | 2,155.905 | 0.792 | 0.783–0.799 | 0.773 | 1,276,528 |
| Same IDs, Git default without deltas, fresh | 3,538.121 | 3,270.270 | 1.084 | 1.068–1.103 | 1.079 | 1,596,537 |
| Same IDs, Git default with delta search, fresh | 3,513.621 | 3,255.957 | 1.079 | 1.072–1.087 | 1.086 | 1,596,537 |
| 10,000 commits with merges, fresh | 23,612.840 | 24,510.020 | 0.964 | 0.951–0.973 | 0.931 | 14,846,728 |
| First 100 in time order, fresh | 1,132.273 | 23,650.580 | 0.048 | 0.048–0.048 | 0.032 | 1,490,772 |
| Last 100 by two-dot range, fresh | 25,857.880 | 325.177 | 78.900 | 76.127–79.861 | 80.197 | 18,191,251 |
| Full topological walk, fresh | 46,136.950 | 24,304.920 | 1.911 | 1.851–1.990 | 1.918 | 27,011,640 |
| 64 raw reads across 64 packs, warm | 1,442.807 | 701.938 | 2.059 | 2.009–2.076 | 2.029 | 278,531 |
| Absent ID in 64 packs, warm | 492.115 | 68.131 | 7.213 | 7.067–7.284 | 7.361 | 31,624 |
| Path 32 directories deep, fresh | 109.692 | 106.820 | 1.026 | 1.022–1.042 | 1.030 | 171,420 |
| Last of 10,000 files, fresh | 1,294.767 | 1,480.430 | 0.874 | 0.871–0.879 | 0.929 | 867,274 |
| 3,000 shuffled paths, warm | 1,614.324 | 4,168,839.400 | <0.001 | <0.001 | <0.001 | 912,000 |
| Equal roots, warm | 0.030 | 3,172.505 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,199.630 | 3,202.382 | 0.375 | 0.374–0.378 | 0.384 | 21,528 |
| 4 KiB packed blob, warm | 0.171 | 7.335 | 0.023 | 0.023–0.023 | 0.024 | 4,184 |
| 4 KiB packed blob, fresh | 43.408 | 71.595 | 0.606 | 0.599–0.610 | 0.609 | 27,713 |
| 8 MiB loose blob, warm | 19,752.033 | 22,627.440 | 0.873 | 0.866–0.878 | 0.881 | 10,160 |
| 512 KiB text, verified, warm | 483.906 | 1,081.816 | 0.448 | 0.444–0.449 | 0.375 | 526,803 |
| 512 KiB random bytes, verified, warm | 1,453.459 | 2,070.243 | 0.703 | 0.700–0.704 | 0.631 | 526,804 |
| 64 MiB text, verified, warm | 85,529.600 | 170,693.200 | 0.500 | 0.499–0.503 | 0.496 | 2,992 |
| 32 mixed deltas, fresh | 132.687 | 86.407 | 1.534 | 1.529–1.585 | 1.533 | 87,146 |
| 8 mixed deltas, 256 KiB, verified, warm | 1,144.495 | 345.761 | 3.310 | 3.298–3.324 | 3.287 | 532,497 |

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
excludes that file and the reusable output buffer.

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
| First report, 1 | 24,276 | 246 | 95.28 | 86.64–119.17 | 95.85 | 18,121,072 |
| Later updates, 7 | 211 | 189 | 1.106 | 1.077–1.171 | 1.178 | 62,866 |
| Unchanged tips, 56 | 91.6 | 107.4 | 0.851 | 0.834–0.872 | 0.858 | 22,020 |
| All updates including first, 8 | 3,220 | 197 | 16.52 | 15.18–18.26 | 16.92 | 2,320,142 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal. A diagnostic build counted 10,018 objects read on the
first request, 13 on the next update and zero on an unchanged request.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. A held-out
seed (731204) gave later-update ratios of 1.063 and 1.075. The default seed
(1729) missed 1.10 twice, so performance on updates is sensitive to input.
The first request missed by a wide margin on both seeds. With default
runtime settings in a separate held-out run, .NET 11 took 46.1 ms for the
first request and 275 µs for later updates. With the same settings .NET 10
took 46.8 ms and 278 µs. These are single-run checks.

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
  timestamps. A changed table requires a full parse. On 100,000 refs,
  a remote lookup took 400 µs for SHA-1 and 591 µs for SHA-256 on .NET 11.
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

On 16 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

Both full runs used the same binaries and prepared Git 2.54 packs.
Five load samples before and after each run showed at most 0.25% busy
CPU time. During each run the other three vCPUs were at most 0.09%
busy, with no reported steal time.
The three repacks preserve the same 3,035 objects. Level 1 used fixed
Huffman blocks for all commits. Both default-compression packs used
dynamic blocks for all commits. Only the default delta search produced
deltas, two trees. Git checked the packs and both readers returned
the same ordered commit IDs.

These measurements cover warm OS pages on Linux. They leave open the
cost of large binary edits, cold storage, Windows performance and lock
contention. Raw measurements, traces and snapshot identifiers stay local.
