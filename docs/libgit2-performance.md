# Reader performance against libgit2

**NGit still needs 2.56 times as long as libgit2 for a warm packed release
inspection and 2.55 times as long with a fresh repository.** All 24 cases
produced identical output. Using a 10% band around equal elapsed time,
NGit took less time in nine cases, was within the band in one and took
more time in fourteen. The cases have different costs and frequencies,
so these counts cannot predict application throughput.

## What changed

- Reusing an open pack while walking history reduced the fresh 1,000-commit
  walk from 32.0 ms to 4.73 ms. Managed allocations fell from 9.90 MB to
  2.48 MB. libgit2 completed the same walk in 2.14 ms. A fresh lookup
  through 32 directories fell from 1.10 ms to 268 µs.
- Reusing verified objects brought warm packed release inspection from
  167 µs to 55.6 µs. A local system call trace showed repeated filesystem
  probes during name resolution. Moving names still require fresh lookups.
- The 4 MiB and 8 MiB loose copies reached 410 and 406 MiB/s for NGit
  and 356 and 354 MiB/s for libgit2. The much larger advantage on repeated
  small blobs depends on retaining the verified bytes. A fresh 32-delta
  read still took 2.46 times as long in NGit. A local profile of full
  decoding showed substantial time in inflation and hashing.
- Some operations regressed. The two small warm diffs rose from 1.35 µs
  to about 1.49 µs, still roughly four times as fast as libgit2. Fresh
  loose release inspection rose from 185 µs to 191 µs. Warm commit reads
  increased by 1–2 ns and allocated no managed memory in NGit.

## How to read the measurements

On 16 December 2026, we compared the managed reader at `f870c8c` with
libgit2 1.9.7 using its C API. The **before** column is the same comparison
at `5a2f154`, before pack reuse and the new caches. The native adapter
and libgit2 binaries were identical across runs. See the
[build and run instructions](../benchmarks/libgit2/README.md) for the
adapter, fixture checks and matched outputs.

The host was an Ubuntu 24.04 x64 VM on AMD EPYC 9V45 with four vCPUs,
16 GB RAM and ext4 storage. One process on CPU 2 ran both readers.
We used SDK 11.0.100, .NET 11.0.0, workstation GC, concurrent GC and
tiered compilation disabled, and GCC 13.3 with a Release build of
libgit2 using system zlib and its default collision-detecting SHA-1.
The VM's shared benchmark locks were held. Five one-second samples before
and after each run showed at most 0.25% CPU busy. During the final run the
other three CPUs were each below 0.1% busy, with zero recorded steal time.
The combined benchmark process peaked at 111 MiB resident across all cases.

The OS page cache stayed warm. **Fresh** includes opening a new bare
repository per operation. **Warm** repeats the query on an open repository.

Each measurement used three warmup batches and 11 pairs of timed batches
in alternating order. Times in microseconds and managed bytes per operation
are independent medians. **Ratio** is the median of the 11 ratios obtained
by dividing NGit time by libgit2 time within each pair. Lower favors
NGit. **Range** drops the smallest and largest of those 11 ratios to show
the spread. Classification uses the unrounded medians. We chose a 0.90–1.10
band for a practical comparison. Formal equivalence would require an agreed
tolerance and further runs.

| SHA-1 query | Cache | Before µs | NGit µs | libgit2 µs | Ratio | Range | NGit B/op |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Loose, open | fresh | 28.78 | 28.90 | 28.70 | 1.01 | 1.00–1.03 | 10,736 |
| Loose, read tip | warm | 0.031 | 0.033 | 0.030 | 1.11 | 1.10–1.11 | 0 |
| Loose, diff | warm | 1.351 | 1.487 | 6.038 | 0.25 | 0.24–0.25 | 2,056 |
| Loose, inspect release | warm | 93.25 | 58.53 | 35.00 | 1.67 | 1.66–1.67 | 24,576 |
| Loose, inspect release | fresh | 185.21 | 190.51 | 144.96 | 1.32 | 1.31–1.32 | 101,723 |
| Packed, open | fresh | 35.89 | 36.25 | 28.91 | 1.26 | 1.25–1.26 | 16,744 |
| Packed, read tip | warm | 0.032 | 0.033 | 0.030 | 1.12 | 1.12–1.12 | 0 |
| Packed, diff | warm | 1.351 | 1.497 | 6.056 | 0.25 | 0.24–0.25 | 2,056 |
| Packed, inspect release | warm | 166.74 | 55.59 | 21.75 | 2.56 | 2.55–2.61 | 27,200 |
| Packed, inspect release | fresh | 401.28 | 284.61 | 111.57 | 2.55 | 2.55–2.56 | 119,499 |
| 1,000 commits, walk | warm | 41.32 | 39.66 | 28.49 | 1.39 | 1.36–1.41 | 344 |
| Wide tree, find | warm | 60.37 | 59.27 | 120.37 | 0.49 | 0.49–0.49 | 256 |
| Deep tree, find | warm | 3.178 | 3.163 | 1.101 | 2.87 | 2.85–2.88 | 3,728 |
| One change, diff | warm | 148.60 | 151.70 | 299.50 | 0.51 | 0.50–0.51 | 1,456 |
| 1,000 commits, walk | fresh | 32,024.0 | 4,734.9 | 2,139.5 | 2.21 | 2.12–2.34 | 2,484,946 |
| Wide tree, find | fresh | 346.74 | 288.56 | 197.61 | 1.46 | 1.45–1.47 | 185,652 |
| Deep tree, find | fresh | 1,102.9 | 267.99 | 106.05 | 2.53 | 2.51–2.55 | 198,300 |
| One change, diff | fresh | 593.48 | 498.64 | 419.12 | 1.19 | 1.18–1.20 | 240,453 |
| Loose 4 MiB, copy | warm | 9,718.9 | 9,751.8 | 11,242.9 | 0.87 | 0.86–0.87 | 6,008 |
| Loose 8 MiB, copy | warm | 19,701.8 | 19,708.2 | 22,622.9 | 0.87 | 0.86–0.87 | 10,128 |
| Packed 4 KiB, copy | warm | 28.51 | 0.176 | 7.251 | 0.02 | 0.02–0.02 | 4,184 |
| Packed 4 KiB, copy | fresh | 60.22 | 55.77 | 70.99 | 0.79 | 0.78–0.80 | 32,593 |
| 32 deltas, 4 KiB, copy | warm | 178.77 | 0.178 | 5.847 | 0.03 | 0.03–0.03 | 4,184 |
| 32 deltas, 4 KiB, copy | fresh | 211.53 | 207.23 | 84.24 | 2.46 | 2.44–2.47 | 199,701 |

## What the workloads exercise

- The small graph contains 15 objects and three commits, loose or packed
  without deltas. A release inspection resolves an annotated tag and a
  branch, reads both commits, copies the tip file, reports four changed
  paths and walks three first parents.
- The history has 3,035 objects in a single v2 pack without deltas. The
  walk reads 1,000 commits. Lookups select the last file of 1,000 or a
  file 32 directories deep. The diff changes one of 1,002 files.
- Each blob lives in its own repository. The large loose blobs contain
  a repeating byte pattern. The two 4 KiB cases are a single packed
  blob and the last of 32 reference deltas against a 4 KiB base.
  Each side delivers every byte to a preallocated destination.
- The readers have different cache policies. The warm small-blob cases
  include copying a cached snapshot to a private stream in NGit. Use
  the fresh cases or the separate `VerifyAndCopyBlob` BenchmarkDotNet
  workload to measure full decoding. Raw `ReadObject` still checks
  the stored data, including each intermediate delta hash.

These are elapsed times for the indicated API calls on generated repositories.
The allocation column counts managed bytes on the calling thread. It excludes
native memory, temporary files, filesystem cache and the destination buffer.
