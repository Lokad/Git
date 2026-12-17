# Original 28 reader cases

These measurements predate the [expanded comparison](libgit2-performance.md).

**Lokad.Git met the 10% threshold for all 24 workloads in both runs when
release inspection used `ReadCommitPair`.** In each run Lokad.Git took over
10% less time in 19 workloads and was within 10% in five. The largest
slowdown was looking up a file 32 directories deep from a fresh open.
Lokad.Git took 5.2% longer in the first run and 5.4% longer in the repeat.
Two of the 11 individual pairs in the first run exceeded 10% for that
lookup. The threshold applies to the median.

**One of the 24 original cases remains outside the band.** On an open
packed repository, inspecting a release with two independent revision
lookups took 32.48 µs against 21.55 µs. Reading both commits in one
operation took 21.26 µs against 21.51 µs. All 28 cases, including all
four original release measurements, are shown below.

## Reading two revisions

```csharp
var (release, tip) = repo.ReadCommitPair("v1", "main");
var changes = repo.Compare(release.Id, tip.Id);
```

The paired call checks both short names for ambiguity, follows tags and
returns both commits. It checks common reference directories once and
reads one current copy of `packed-refs` after looking for loose refs.
Two independent `ResolveCommit` calls must each check for updates. A
replacement can keep the same length and modification time, so Lokad.Git
only reuses the parsed table after checking its contents.

## Other changes

- A fresh 1,000-commit walk fell from 4.73 ms to 1.69 ms. Managed
  allocations fell from 2.48 MB to 1.28 MB. The reader buffers nearby
  pack entries, decodes small fixed-Huffman blocks in memory and reuses
  identical author and committer metadata.
- A fresh deep lookup fell from 268 µs to 111 µs. Dense packs can use
  a direct offset map. Small SHA-1 objects with a canonical representation
  of up to 55 bytes fit a single hash block. Directory scans validate
  every entry and decode the requested ID. A warm lookup can reuse the
  validated result.
- The fresh 32-delta read fell from 207 µs to 75 µs. The fixture changes
  only the end of each blob, allowing the reader to reuse the hash state
  of a verified common prefix. This saving depends on the delta contents.
- Loose blob copies reached 412 and 406 MiB/s for 4 and 8 MiB inputs,
  compared with 357 and 352 MiB/s for libgit2. Managed allocations for
  these copies grew by 32 bytes since the previous report. The fresh
  wide-tree lookup used about 1.2 KiB more managed memory.

## What the numbers mean

On 16 December 2026 we ran the full comparison twice at `a5c9b5a` with
libgit2 1.9.7. The table shows the first run and the median ratio from
the repeat. **Before** is Lokad.Git at `f870c8c` from the previous report.
That version had no paired API. Each run checked 28 outputs against the
same libgit2 C adapter. The [benchmark instructions](../benchmarks/libgit2/README.md)
cover the build, fixtures, output checks and calculations.

The host was an Ubuntu 24.04 x64 VM with an AMD EPYC 9V45, four vCPUs,
16 GB RAM and ext4 storage. One process on CPU 2 ran both readers.
We used SDK 11.0.100, .NET 11.0.0, workstation GC, concurrent GC and
tiered compilation disabled, and GCC 13.3 with a Release build of
libgit2 using system zlib and its default collision-detecting SHA-1.
The native binaries were rebuilt from the same sources for this comparison.
Both runs used identical binaries and held the host's benchmark locks.
Five one-second samples before and after each run showed at most 0.50%
CPU busy. During each run the other three CPUs were each below 0.1% busy
and the host recorded no steal time. The combined process peaked at
about 105 MiB resident in both runs.

**Fresh** includes opening a new bare repository each time. **Warm** repeats
the query on an open repository. The OS page cache stayed warm throughout.
Each reader ran three warmup batches. We measured 11 pairs of timed batches
per case, alternating which reader went first. Times and managed bytes per
operation are independent medians. **Ratio** is the median of Lokad.Git time
divided by libgit2 time within each pair. Lower favors Lokad.Git. **Range**
omits the lowest and highest ratios. The 0.90–1.10 band from the previous
report is a practical threshold for these fixtures. It does not establish
statistical equivalence or predict performance on other repositories.

| SHA-1 query | Cache | Before µs | Lokad.Git µs | libgit2 µs | Ratio | Range | Repeat ratio | Lokad.Git B/op |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Loose, open | fresh | 28.90 | 16.85 | 28.84 | 0.582 | 0.564–0.601 | 0.589 | 6,400 |
| Loose, read tip | warm | 0.033 | 0.020 | 0.030 | 0.662 | 0.661–0.663 | 0.664 | 0 |
| Loose, diff | warm | 1.487 | 1.156 | 6.175 | 0.188 | 0.186–0.188 | 0.191 | 1,864 |
| Loose, release, separate | warm | 58.53 | 33.96 | 34.97 | 0.968 | 0.943–0.974 | 0.973 | 10,304 |
| Loose, release, separate | fresh | 190.51 | 134.34 | 143.60 | 0.934 | 0.931–0.942 | 0.936 | 71,482 |
| Loose, release, paired | warm | — | 28.13 | 34.71 | 0.809 | 0.793–0.814 | 0.811 | 8,360 |
| Loose, release, paired | fresh | — | 128.05 | 143.87 | 0.891 | 0.886–0.894 | 0.896 | 69,538 |
| Packed, open | fresh | 36.25 | 23.62 | 28.95 | 0.816 | 0.813–0.817 | 0.817 | 7,872 |
| Packed, read tip | warm | 0.033 | 0.022 | 0.030 | 0.735 | 0.731–0.739 | 0.668 | 0 |
| Packed, diff | warm | 1.497 | 1.159 | 6.106 | 0.190 | 0.189–0.193 | 0.191 | 1,864 |
| Packed, release, separate | warm | 55.59 | 32.48 | 21.55 | 1.507 | 1.503–1.510 | 1.498 | 10,384 |
| Packed, release, separate | fresh | 284.61 | 90.35 | 111.65 | 0.808 | 0.804–0.811 | 0.815 | 39,785 |
| Packed, release, paired | warm | — | 21.26 | 21.51 | 0.989 | 0.986–0.991 | 0.981 | 7,976 |
| Packed, release, paired | fresh | — | 78.95 | 111.66 | 0.707 | 0.705–0.709 | 0.712 | 37,377 |
| 1,000 commits, walk | warm | 39.66 | 28.27 | 29.36 | 0.969 | 0.949–0.985 | 0.983 | 344 |
| Wide tree, find | warm | 59.27 | 0.082 | 121.06 | 0.0007 | 0.0007–0.0007 | 0.0007 | 32 |
| Deep tree, find | warm | 3.163 | 0.097 | 1.098 | 0.088 | 0.088–0.089 | 0.089 | 32 |
| One change, diff | warm | 151.70 | 119.01 | 298.73 | 0.398 | 0.397–0.400 | 0.395 | 1,264 |
| 1,000 commits, walk | fresh | 4,734.9 | 1,687.5 | 2,136.0 | 0.787 | 0.773–0.798 | 0.797 | 1,276,528 |
| Wide tree, find | fresh | 288.56 | 188.39 | 198.01 | 0.951 | 0.943–0.959 | 0.959 | 186,877 |
| Deep tree, find | fresh | 267.99 | 110.93 | 105.60 | 1.052 | 1.045–1.104 | 1.054 | 169,836 |
| One change, diff | fresh | 498.64 | 398.56 | 420.60 | 0.947 | 0.944–0.963 | 0.952 | 230,118 |
| Loose 4 MiB, copy | warm | 9,751.8 | 9,701.5 | 11,212.3 | 0.865 | 0.862–0.872 | 0.861 | 6,040 |
| Loose 8 MiB, copy | warm | 19,708.2 | 19,687.9 | 22,702.0 | 0.867 | 0.861–0.869 | 0.872 | 10,160 |
| Packed 4 KiB, copy | warm | 0.176 | 0.161 | 7.235 | 0.022 | 0.022–0.022 | 0.022 | 4,184 |
| Packed 4 KiB, copy | fresh | 55.77 | 42.59 | 70.11 | 0.607 | 0.593–0.609 | 0.612 | 27,849 |
| 32 deltas, 4 KiB, copy | warm | 0.178 | 0.164 | 5.849 | 0.028 | 0.028–0.028 | 0.027 | 4,184 |
| 32 deltas, 4 KiB, copy | fresh | 207.23 | 74.78 | 84.02 | 0.891 | 0.887–0.893 | 0.887 | 187,885 |

## Workloads and verification

- The small graph contains 15 objects and three commits, loose or packed
  without deltas. A release inspection resolves an annotated tag and a
  branch, reads both commits, copies the tip file, reports four changed
  paths and walks three first parents. Both variants resolve `v1` and
  `main` on every operation. They use the same C workload and return
  the same bytes. Loose refs may change independently during either call.
- The history contains 3,035 objects in a single v2 pack without deltas.
  The walk reads 1,000 commits. Lookups select the last file of 1,000 or a
  file 32 directories deep. The diff changes one of 1,002 files.
- Each blob lives in its own repository. The large loose blobs contain
  a repeating byte pattern. The two 4 KiB cases are a single packed
  blob and the last of 32 reference deltas against a 4 KiB base.
  Each side delivers every byte to a preallocated destination.
- Repeating a warm path lookup can reuse a validated result by root tree
  and raw path. Warm small-blob copies include a private stream over
  a copy of verified bytes. Use fresh results to assess decoding.
  `ReadObject` still checks current storage. Delta reconstruction verifies
  every intermediate ID even when it reuses a prefix hash.

The allocation column counts managed bytes on the calling thread. It
excludes native memory, temporary files, filesystem cache and the destination
buffer. The cases have different costs and frequencies, so their ratios
cannot be averaged to estimate application throughput.
