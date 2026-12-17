# Reader performance against libgit2

The wider benchmark changes the answer. Lokad.Git met the 10% target on
**53 of 93 cases** in two runs. That includes **27 of the original 28**.
A fresh full walk of 10,000 commits is competitive. Asking for the last
100 via a two-dot range can be much more expensive because the reader
checks the entire reachable graph on its first request.

| Family | Met in both | Total | Cases over the limit |
| --- | ---: | ---: | --- |
| [Original suite](libgit2-original.md) | 27 | 28 | Warm packed release with two independent lookups |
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

Compared with Lokad.Git's own baseline, 30 operations took at least 10% less
time in both runs. For 24 of those, elapsed time fell by at least half.
The baseline had one run per case, so small changes merit a repeat.

## Selected measurements

**Before** is Lokad.Git at `180b0d1` on the same fixtures. Both final runs
used `47db861`. All times are in **µs per operation**. A sequence of
3,000 paths or 64 raw reads counts as one operation. Managed allocations
are bytes on the calling thread, excluding the reusable destination.
Each reader performed three warmup batches and 11 timed batches per case.
The order within each pair alternated. The second process reversed case
order. We checked the full output, including every item in each sequence.

Times, allocations and ratios are independent medians. **Ratio** is Lokad.Git
time divided by libgit2 time within a pair. The middle nine exclude
the highest and lowest paired ratios. The limit is a median of 1.10
or lower in each run. Fresh includes opening a repository. Warm reuses
a reader. The filesystem page cache stayed warm.

| Operation | Before | Lokad.Git | libgit2 | Ratio | Middle nine | Repeat | Before B | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Packed release, independent, warm | 32.720 | 32.530 | 21.662 | 1.502 | 1.495–1.510 | 1.501 | 10,360 | 9,288 |
| Packed release, paired, warm | 21.476 | 21.290 | 21.767 | 0.980 | 0.977–0.987 | 0.986 | 7,960 | 7,424 |
| Short branch, 10,000 refs, warm | 2,745.537 | 51.228 | 8.983 | 5.724 | 5.656–5.835 | 5.717 | 5,355,753 | 3,432 |
| 1,000 commits, generated, fresh | 1,690.912 | 1,696.103 | 2,159.814 | 0.783 | 0.777–0.792 | 0.783 | 1,276,511 | 1,276,527 |
| Same IDs, Git level 1 | 1,704.582 | 1,711.601 | 2,155.905 | 0.792 | 0.783–0.799 | 0.773 | 1,276,511 | 1,276,528 |
| Same IDs, Git default without deltas | 3,825.928 | 3,538.121 | 3,270.270 | 1.084 | 1.068–1.103 | 1.079 | 1,732,522 | 1,596,537 |
| Same IDs, Git default with delta search | 3,772.945 | 3,513.621 | 3,255.957 | 1.079 | 1.072–1.087 | 1.086 | 1,732,523 | 1,596,537 |
| 10,000 commits with merges, fresh | 233,543.000 | 23,612.840 | 24,510.020 | 0.964 | 0.951–0.973 | 0.931 | 38,533,808 | 14,846,728 |
| Last 100 by two-dot range, fresh | 235,715.000 | 25,857.880 | 325.177 | 78.900 | 76.127–79.861 | 80.197 | 42,097,984 | 18,191,251 |
| Full topological walk, fresh | 475,112.000 | 46,136.950 | 24,304.920 | 1.911 | 1.851–1.990 | 1.918 | 74,388,440 | 27,011,640 |
| 64 raw reads across 64 packs, warm | 18,917.100 | 1,442.807 | 701.938 | 2.059 | 2.009–2.076 | 2.029 | 2,374,515 | 278,531 |
| Absent ID in 64 packs, warm | 483.444 | 492.115 | 68.131 | 7.213 | 7.067–7.284 | 7.361 | 31,616 | 31,624 |
| Last of 10,000 files, fresh | 1,405.324 | 1,294.767 | 1,480.430 | 0.874 | 0.871–0.879 | 0.929 | 867,208 | 867,274 |
| 3,000 shuffled paths, warm | 756,006.300 | 1,614.324 | 4,168,839.400 | <0.001 | <0.001 | <0.001 | 888,000 | 912,000 |
| Equal roots, warm | 0.045 | 0.030 | 3,172.505 | <0.001 | <0.001 | <0.001 | 280 | 0 |
| 512 KiB text, verified, warm | 544.020 | 483.906 | 1,081.816 | 0.448 | 0.444–0.449 | 0.375 | 583,947 | 526,803 |
| 512 KiB random bytes, verified, warm | 1,326.681 | 1,453.459 | 2,070.243 | 0.703 | 0.700–0.704 | 0.631 | 527,331 | 526,804 |
| 32 mixed deltas, fresh | 135.624 | 132.687 | 86.407 | 1.534 | 1.529–1.585 | 1.533 | 215,102 | 87,146 |
| 8 mixed deltas, 256 KiB, verified, warm | 1,228.233 | 1,144.495 | 345.761 | 3.310 | 3.298–3.324 | 3.287 | 2,397,257 | 532,497 |

The 1,000-commit walks use commit lookups and first parents on both sides.
The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. The fixture has unique increasing dates. The readers can
order other graphs differently, especially with skewed clocks. A raw
delta read verifies every intermediate version in Lokad.Git. Its native
counterpart uses `git_odb_read` with libgit2's normal cache.

The random 512 KiB read took 9.6% longer than the old reader on the
first run and 1,311 µs on the repeat. To check for a regression, we ran
this case alone in eight fresh processes, switching build order. The old
reader took 1,464–1,471 µs and the new one 1,435–1,437 µs. A cached 4 KiB
blob copy rose from 166 ns to 171 and 172 ns with unchanged allocations.

`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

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
Before this pruning, later updates also required a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. A held-out
seed (731204) gave later-update ratios of 1.063 and 1.075. The original seed
(1729) missed 1.10 twice, so performance on updates is sensitive to input.
The first request missed by a wide margin on both seeds. With default
runtime settings in a separate held-out run, .NET 11 took 46.1 ms for the
first request and 275 µs for later updates. With the same settings .NET 10
took 46.8 ms and 278 µs. These are single-run checks.

## Checks on real histories

We compared the two Lokad.Git builds on complete public histories held back
until after tuning. Here libgit2 is the *repository* being read. Git
supplied the expected results. Each cell reports the median of 11
requests in milliseconds or managed bytes. In the repeat we ran the
new build first. The walks and recursive listings include opening the
repository. Paths and blobs use an open reader.

| Repository and operation | Before ms | Lokad.Git ms | Repeat before ms | Repeat Lokad.Git ms | Before B | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| libgit2, first parents | 32.18 | 31.52 | 32.54 | 31.43 | 13,509,112 | 12,941,184 |
| libgit2, all parents | 465.19 | 104.47 | 468.17 | 105.20 | 76,670,120 | 35,198,192 |
| libgit2, 15,631 files | 17.69 | 18.62 | 17.70 | 17.96 | 13,719,776 | 13,760,792 |
| libgit2, 4,096 shuffled paths | 30.24 | 23.64 | 29.45 | 23.62 | 4,148,728 | 4,350,296 |
| libgit2, four blobs | 5.23 | 5.11 | 5.17 | 5.13 | 1,821,272 | 1,819,128 |
| GitHub Explore, first parents | 25.23 | 23.91 | 24.89 | 23.82 | 10,319,512 | 9,899,288 |
| GitHub Explore, all parents | 326.70 | 76.78 | 326.49 | 76.52 | 56,105,416 | 27,997,800 |
| GitHub Explore, 2,254 files | 6.22 | 5.97 | 6.22 | 5.92 | 4,341,328 | 4,405,480 |
| GitHub Explore, 2,254 shuffled paths | 73.82 | 3.48 | 73.99 | 3.49 | 1,436,616 | 1,490,352 |
| GitHub Explore, four blobs | 1.48 | 1.22 | 1.48 | 1.20 | 659,544 | 657,400 |

The libgit2 history had 16,593 commits, 3,991 merges and a maximum
delta depth of 50. GitHub Explore had 11,282 commits, 4,956 merges
and a maximum depth of 27. Walking all parents took about a quarter
of the previous time in both. The path improvement depended heavily
on directory layout. Both path batches allocated 4–5% more memory.
Listing the entire libgit2 tree took slightly longer in both runs.
Two further checks with 33 requests each gave mixed results, from
17.94 to 17.83 ms and from 17.73 to 18.87 ms. The listing consistently
allocated about 41 KB more.

The [snapshot runner](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
checked first-parent order, the full reachable set, every file's path,
mode and ID, and shuffled lookups with seed 731204. It verified all
bytes of the four largest distinct blobs up to 8 MiB each at the tip,
3,191,233 bytes combined for libgit2 and 647,622 for GitHub Explore.

## Where the costs move

- **References.** A warm read compares every current packed-ref byte on a
  newly opened handle. This avoids decoding and parsing unchanged tables
  while detecting same-size updates with preserved timestamps. On 100,000
  refs, the .NET 11 remote lookup took 400 µs for SHA-1 and 591 µs for
  SHA-256. Allowing 24 extra bytes per SHA-256 entry reduced the .NET 10
  SHA-256 lookup from 30.2 ms and 59.8 MB allocated to 736 µs and 4.6 KB.
  Rewriting the table still requires a full parse.
- **Pack access.** In instrumented runs the 10,000-commit walk checked
  one index instead of 10,000. For 64 shuffled raw reads across 64 packs,
  index checks fell from 2,080 to 64. Lokad.Git reopens storage and verifies
  the requested chain on each raw read. libgit2 uses its own caching policy.
  A miss still searches the pack directory.
- **Paths.** A 3,000-path sequence exceeds the 2,048-entry path cache.
  A bounded index on the validated directory reduced entries examined
  from 30 million to 37,097 on the next pass. libgit2 also pays for
  looking up the tree from the commit on every query.
- **Memory.** A short seek on a cached 65,536-byte blob took 1.62 µs
  versus 173 µs one byte above the cache limit. A verified 1 MiB raw
  copy took 2.58 ms and allocated about 1 MiB. One byte above the spill
  limit it took 3.62 ms and allocated 7.1 KB. In separate processes reading
  repeating loose blobs, peak RSS above the prefilled output buffer and
  runtime baseline increased by about 10 MiB for both 32 and 64 MiB inputs
  in Lokad.Git. libgit2 used about 33 and 65 MiB extra. Lokad.Git wrote one payload
  to temporary storage in each case and removed it on disposal. The memory
  figures include runtime startup effects. These separate diagnostics used
  `710b4bf`, before the equal-root and SHA-256 reference changes.
- **Concurrency.** With four workers sharing a reader, the held-out
  disjoint 2 KiB reads across eight packs rose from 56,000 to 138,000
  reads/s. For 8,000 individual requests the median fell from 62 to 23 µs,
  p95 from 93 to 27 µs and p99 from 98 to 32 µs. Each worker measured
  its own allocations, down from a median 6,864 to 4,352 bytes per read.
  A separate .NET 10 SHA-256 run rose from 54,000 to 146,000 reads/s.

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

Three complete local snapshots independently checked against Git had
56–1,627 commits, 85–641 files at the tip and delta depths up to 50.
None had merges. The two larger snapshots had median blobs near 12 KB
and 95th percentiles of 64–80 KB. They justify testing around cache
boundaries. Even with the two public histories, large binary edits,
cold storage, Windows timings, lock wait attribution and native SHA-256
comparisons remain open. Raw measurements, traces and snapshot identifiers
stay local.
