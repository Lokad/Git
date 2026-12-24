# Reader performance against libgit2

## What this means for an application

On this Linux VM, a release report after publication took **168–169 µs**
with Lokad.Git and **193–194 µs** with libgit2. Three of 92 cases took
over 1.30× as long in both runs. We keep these checks for early error
detection and fresh reads.

- **Opening a repository with 10,000 packed refs** costs 26–29 µs extra.
  Checking the whole table rejects malformed entries and unsupported
  replacement refs at open time. libgit2 loads packed refs on demand.
  Reuse an open repository when possible.
- **Repeated raw 4 KiB reads at delta depths 1 and 32** cost about 2 µs extra.
  Each read reopens the pack and checks the encoded bytes to detect
  replacement or damage even when timestamps match. The application
  retains control of .NET's process-wide file locking policy.

The paired tables give the range of two run medians. A ratio above 1
means Lokad.Git took longer. Managed bytes are per request in the first
run, rounded to the nearest byte. Native allocations are unmeasured.

## Release reports

The [replay](../benchmarks/Lokad.Git.Workloads/README.md#paired-release-report-on-linux)
starts with 10,000 commits. Every eighth request, including the first,
follows a new pack, branch update and retag. Each reader resolves both
names, describes the tip, walks the range, diffs changes and finds the
start of the current version. Publication time is excluded.

| Request | Lokad.Git µs | libgit2 µs | Time ratio | Managed B |
| --- | ---: | ---: | ---: | ---: |
| After publication | 167.6–168.8 | 192.7–194.3 | 0.86–0.88 | 45,118 |
| Unchanged refs | 62.2–63.4 | 108.9–112.3 | 0.55–0.58 | 11,808 |

## Individual operations

Fresh requests include opening the repository. Warm requests reuse one
reader per case. The small release fixture reads an annotated tag and a
branch together, then reads a file, diffs the two commits and walks first
parents. The Git-repacked inputs use default compression and delta search.

| Request | Lokad.Git µs | libgit2 µs | Time ratio | Managed B |
| --- | ---: | ---: | ---: | ---: |
| Packed release, fresh | 73.6–74.4 | 110.9–111.6 | 0.66–0.67 | 28,833 |
| Packed release, warm | 13.3–13.5 | 21.6 | 0.62 | 2,448 |
| 1,000 first parents, fresh | 1,078–1,085 | 2,160–2,199 | 0.49–0.50 | 1,280,600 |
| Same walk after Git repack, fresh | 1,735 | 3,255–3,278 | 0.53 | 1,280,601 |
| All parents, 10,000 commits, fresh | 13,311–14,769 | 24,672–24,703 | 0.54–0.60 | 14,119,608 |
| 100 results from 100,000 commits, fresh | 302.7–308.7 | 334.3–335.0 | 0.91–0.92 | 179,666 |
| 100 results from 10,000 after Git repack, fresh | 371.4–374.4 | 530.1–537.2 | 0.70 | 326,372 |
| 100 results after a long fork, fresh | 178.8–180.4 | 328.5–329.6 | 0.54–0.55 | 176,034 |
| Find a file 32 directories deep, fresh | 113.1–114.1 | 108.7–110.6 | 1.03–1.04 | 167,493 |
| 100 changes among 10,000 files, warm | 1,210–1,240 | 3,175–3,187 | 0.38–0.39 | 22,352 |
| 64 blobs of 2 KiB across 64 packs, warm | 608.7–612.5 | 688.8–690.6 | 0.88 | 171,906 |
| `OpenBlob`, 4 KiB after 32 REF deltas, fresh | 69.9–70.6 | 85.5–88.4 | 0.80–0.82 | 38,233 |
| `ReadObject`, 4 KiB after 32 mixed REF and OFS deltas, warm | 7.65–7.68 | 5.78–5.79 | 1.32–1.33 | 4,392 |
| `ReadObject`, 4 KiB after one OFS delta, warm | 7.61–7.62 | 5.54–5.56 | 1.37 | 4,392 |
| `ReadObject`, 2 MiB after eight mixed REF and OFS deltas, warm | 2,510–2,542 | 4,713–6,093 | 0.42–0.53 | 1,168 |

For full walks the managed API decodes commits while libgit2’s revwalk
returns IDs. Both write the same IDs to the output.

Blob calls copy every byte. The two depth-32 cases use different packs.
REF deltas identify the base by object ID and OFS deltas by offset.
Warm `OpenBlob` can reuse a verified snapshot of a small blob. Warm
`ReadObject` checks current storage. libgit2 retains mapped pack windows.
To reread the same snapshot, keep the `GitObject` alive and rewind
`obj.Content.Position` to zero.

## References

All rows except the small control use 10,000 packed names. The extra cost
of opening disappears when the request includes a qualified tag lookup.
Use `ReadCommitPair` for two commits. It shares packed table checks
within a request.

| Request | Lokad.Git µs | libgit2 µs | Time ratio | Managed B |
| --- | ---: | ---: | ---: | ---: |
| Open with 10 refs | 25.3 | 28.7–29.2 | 0.87–0.88 | 12,368 |
| Open with 10,000 refs | 55.5–57.7 | 28.9–29.1 | 1.90–2.00 | 7,096 |
| Qualified tag, fresh | 64.5–65.7 | 69.6–70.3 | 0.92–0.94 | 8,000 |
| Qualified tag, warm | 3.76–3.83 | 3.05–3.06 | 1.23–1.26 | 0 |
| Short tag, warm | 6.66–6.72 | 5.84–5.86 | 1.14–1.15 | 0 |
| Loose override, warm | 12.8 | 10.7 | 1.19–1.20 | 56 |
| Read tag and branch commits, fresh | 105.2–106.6 | 127.0–127.7 | 0.83 | 21,200 |
| Read tag and branch commits, warm | 10.7–10.8 | 15.0–15.2 | 0.71 | 0 |
| 64 existing tag directories, warm | 7.12–7.13 | 7.33–7.40 | 0.97 | 0 |

The last row measures a packed tag with 64 existing directories below
`refs/tags/`. Both readers probe the full path for a loose override.
[Full verification](../README.md#verification-and-freshness) checks each
parent for filesystem links and is excluded from these timings.

## Public repositories

These are Lokad.Git timings on two complete repositories. Git supplied
the expected results. Each column gives the median of 11 requests in a
separate process. Allocations come from the first run. Walks,
ranges and recursive listings include opening the repository. Lookups
and blob reads reuse a reader.

| Repository | Request | ms | Repeat ms | Managed B |
| --- | --- | ---: | ---: | ---: |
| libgit2 | First parents | 22.22 | 22.46 | 11,128,952 |
| libgit2 | All parents | 67.83 | 66.59 | 29,633,248 |
| libgit2 | Range from `HEAD~100` | 45.78 | 46.23 | 6,197,040 |
| libgit2 | Recursive file list | 17.30 | 17.47 | 13,881,648 |
| libgit2 | Shuffled lookups | 23.93 | 24.29 | 4,448,600 |
| libgit2 | Four blobs | 5.09 | 5.09 | 1,812,344 |
| GitHub Explore | First parents | 19.24 | 17.00 | 8,310,216 |
| GitHub Explore | All parents | 54.32 | 51.55 | 23,546,752 |
| GitHub Explore | Range from `HEAD~100` | 35.93 | 35.65 | 4,119,592 |
| GitHub Explore | Recursive file list | 6.43 | 6.18 | 4,417,456 |
| GitHub Explore | Shuffled lookups | 3.64 | 3.55 | 1,544,448 |
| GitHub Explore | Four blobs | 1.21 | 1.42 | 650,648 |

[libgit2 at 252c16ee](https://github.com/libgit2/libgit2/tree/252c16ee7a9042838435f2229d167ae9faa2163b)
has 16,593 commits and 15,631 files.
[GitHub Explore at 6ffcdaf4](https://github.com/github/explore/tree/6ffcdaf4da016a7d0b442f39bbce3f50ddffbc8a)
has 11,282 commits and 2,254 files. Shuffled lookups cover up to 4,096
paths per request. Blob reads copy the four largest distinct blobs up to
8 MiB each.

**Range shape matters.** The generated ranges can stop when all paths
reach the excluded tip. The real `HEAD~100..HEAD` ranges cross side
branches and return 243 and 321 commits respectively. Checking excluded
ancestry can cost almost as much as a full walk. Lokad.Git reads objects
directly without a commit graph. [Full verification](../README.md#verification-and-freshness)
also checks excluded history on fresh walks that could otherwise stop early.

## Scaling reads across cores

A local read runs on one thread. Sharing a repository across callers
yielded **348,000–351,000 disjoint reads/s with four workers** and
183,000–188,000 with two. Each worker copied and checked 2,000 blobs
of 2 KiB across eight packs. Rates include checks and scheduling.
Use `--parallel --samples 2000` on four dedicated CPUs.

## Scope and reproduction

On 21 December 2026 the [paired runner](../benchmarks/libgit2/README.md)
timed all 92 cases and checked byte equality. The tables show 24 individual
cases and the release replay. Four rows use a separate targeted pair of runs
under the same conditions. These cover opening 10,000 refs, the fresh
qualified tag lookup and warm raw reads of 4 KiB after one and 32 deltas.
Each run used three warmups and 11 pairs with
alternating reader order. The repeat reversed case order for individual
operations and the starting reader for replay. Ratios are medians of
paired ratios.

The Ubuntu 24.04 x64 VM had four AMD EPYC 9V45 vCPUs, 16 GB of RAM and
ext4 storage. Serial runs used CPU 2 and a warm filesystem cache. Release
builds used .NET 11.0.0 with workstation GC, background GC and tiering
disabled. Both readers used SHA-1 and default verification with libgit2
1.9.7 as the native reference.

For public repository measurements, run the
[snapshot checks](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
on a complete repository with `--seed 731204 --samples 11`.
