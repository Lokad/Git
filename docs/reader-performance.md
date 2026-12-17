# Reader measurements

For the subsequent paired benchmarks on a quiet VM, see
[Reader performance against libgit2](libgit2-performance.md).
The samples below predate pack reuse and the small-blob cache.

These are development samples on Linux x64 (NixOS 26.05, Intel Core i7-14700KF,
.NET SDK 11.0.100, runtime 11.0.0, workstation GC) at `1ebc236`. Reproduce the
workloads from a Release build with the commands below.

```sh
dotnet run -c Release --project benchmarks/Lokad.Git.Benchmarks --no-build -- --smoke
dotnet run -c Release --project benchmarks/Lokad.Git.Benchmarks --no-build -- --filter '*' --job short --iterationTime 200
```

Setup verifies the outputs and warms the reader. Each fresh-open operation
creates a new repository and starts with empty Lokad.Git caches. The OS page
cache stays warm. The table gives means and managed allocations per operation
from three measurement iterations after three warmups. Process startup and
fixture creation are outside the timed operations. Timings on this shared host
varied enough that small differences are inconclusive.

## Packed history

The generated SHA-1 history has 3,035 objects in one v2 pack without deltas.
The tip `114223420452758140ece0ee5de2c73804177074` differs from its first
parent at only `wide/file0999`. Git 2.54 verified the pack, the 1,000-commit
walk and the changed path. The whole history fits the reader caches.

| Query | Reader | Mean | Allocated |
| --- | --- | ---: | ---: |
| Walk 1,000 first parents | Fresh open | 16.15 ms | 9,292,843 B |
| Walk 1,000 first parents | Warm | 29.7 µs | 232 B |
| Find the last of 1,000 files | Warm | 21.2 µs | 224 B |
| Find a file 32 directories deep | Warm | 1.68 µs | 3,696 B |
| Count changes among 1,002 files | Fresh open | 452 µs | 260,277 B |
| Count changes among 1,002 files | Warm | 55.5 µs | 1,416 B |

Before caching commits and trees, the warm walk at `a11c388` took 14.9 ms
and allocated 8,633 KiB. The warm diff took 276 µs and allocated 120 KiB.
That baseline used the same short job with the default iteration duration.
The fresh-open measurements include the cost of loading and validating
the index and populating the caches. Long walks with little reuse will
still pay the cost of decoding the object history.

## Blob reads

These SHA-1 workloads verify the complete blob, rewind the snapshot and
copy it to a null sink. The two large inputs use the same repeating byte
pattern. Each packed input lives in its own v2 pack.

| Input | Mean | Allocated |
| --- | ---: | ---: |
| Loose 4 MiB | 8.56 ms (467 MiB/s) | 5.58 KiB |
| Loose 8 MiB | 17.72 ms (451 MiB/s) | 9.63 KiB |
| Packed 4 KiB | 15.3 µs | 11.74 KiB |
| Packed 4 KiB through 32 reference deltas | 130 µs | 173.62 KiB |

The large inputs use disk-backed snapshots. The allocation column excludes
the temporary files, native buffers and filesystem cache.
In a separate check, one fresh process per size verified the content against
a SHA-256 digest and then streamed it 20 times. Peak process working set,
including the runtime, was 44.4 MiB for 4 MiB blobs and 45.9 MiB for 8 MiB
blobs. These figures exclude the process that generated the inputs.

## Inspecting a release

The small graph contains 15 objects and three commits, loose or in one
v2 pack without deltas. A warm inspection resolves the `v1` annotation
and `main`, reads both commits, streams `docs/read me.txt` at the tip,
counts four changes and walks three first parents.

| Format | Layout | Mean | Allocated |
| --- | --- | ---: | ---: |
| SHA-1 | Loose | 38.2 µs | 44,857 B |
| SHA-1 | Packed | 73.6 µs | 57,530 B |
| SHA-256 | Loose | 36.9 µs | 45,793 B |
| SHA-256 | Packed | 83.2 µs | 59,378 B |

For a separate path-only comparison on the packed SHA-1 graph, a local
probe sent the same pair of commit IDs 3,000 times to one Git 2.54
`diff-tree -r --stdin --no-renames --no-commit-id --name-only -z` process.
Lokad.Git wrote each path and its NUL terminator to a memory stream. Both sides
returned the same 41 bytes. After a warmup query, the Git round trip
averaged 5.52 µs and the in-process Lokad.Git query averaged 5.76 µs with
2,432 B allocated per operation. This includes pipe I/O for Git and
serialization for Lokad.Git. It excludes process startup and covers a single
repeated comparison.
