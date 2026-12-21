# Reader performance against libgit2

## What this means for an application

A release report, a history walk and a tree diff all ran faster with
Lokad.Git on these Linux inputs. Opening a repository with many packed
references and querying individual names can cost more. The largest
ratio comes from checking 64 nested directories for links. Use the
request mix and absolute times for your application.

The paired tables show the two runs’ medians as a range. A time ratio above
1 means Lokad.Git took longer. Managed bytes are per request in the first
run, rounded to the nearest byte. They exclude native allocations.

## Release reports

Each [replay](../benchmarks/Lokad.Git.Workloads/README.md#paired-release-report-on-linux)
starts with 10,000 commits. It adds a pack, moves the branch and retags
every eighth request. Readers resolve both endpoints, describe the tip,
walk the range, diff changes and locate the start of the current version.
Each side maintains its own cache of version text. Publication time is
excluded. The first request counts as one of the eight updates.

| Request | Lokad.Git µs | libgit2 µs | Time ratio | Managed B |
| --- | ---: | ---: | ---: | ---: |
| After publication | 175.1–180.0 | 194.4–200.1 | 0.90 | 45,200 |
| Unchanged refs | 68.1–70.0 | 109.0–111.5 | 0.62–0.63 | 12,031 |

## Individual operations

Fresh requests include opening the repository. Warm requests reuse one
reader per case. The small release fixture reads an annotated tag and a
branch together, then reads a file, diffs the two commits and walks first
parents. The Git-repacked inputs use default compression and delta search.

| Request | Lokad.Git µs | libgit2 µs | Time ratio | Managed B |
| --- | ---: | ---: | ---: | ---: |
| Packed release, fresh | 76.8–76.9 | 111.2–112.4 | 0.69 | 29,905 |
| Packed release, warm | 15.6–15.8 | 21.7–21.8 | 0.72–0.73 | 2,448 |
| 1,000 first parents, fresh | 1,078–1,085 | 2,160–2,199 | 0.49–0.50 | 1,280,600 |
| Same walk after Git repack, fresh | 1,735 | 3,255–3,278 | 0.53 | 1,280,601 |
| All parents, 10,000 commits, fresh | 13,311–14,769 | 24,672–24,703 | 0.54–0.60 | 14,119,608 |
| 100 results from 100,000 commits, fresh | 302.7–308.7 | 334.3–335.0 | 0.91–0.92 | 179,666 |
| 100 results from 10,000 after Git repack, fresh | 371.4–374.4 | 530.1–537.2 | 0.70 | 326,372 |
| 100 results after a long fork, fresh | 178.8–180.4 | 328.5–329.6 | 0.54–0.55 | 176,034 |
| Find a file 32 directories deep, fresh | 113.1–114.1 | 108.7–110.6 | 1.03–1.04 | 167,493 |
| 100 changes among 10,000 files, warm | 1,210–1,240 | 3,175–3,187 | 0.38–0.39 | 22,352 |
| 64 blobs of 2 KiB across 64 packs, warm | 608.7–612.5 | 688.8–690.6 | 0.88 | 171,906 |
| Open a 4 KiB blob after 32 deltas, fresh | 69.9–70.6 | 85.5–88.4 | 0.80–0.82 | 38,233 |
| Raw read of that blob, warm | 7.67–7.68 | 5.81–5.85 | 1.31–1.32 | 4,392 |
| Raw 2 MiB blob after eight deltas, warm | 2,510–2,542 | 4,713–6,093 | 0.42–0.53 | 1,168 |

For full walks the managed API decodes commits while libgit2’s revwalk
returns IDs. Both write the same IDs to the output. Blob calls include
copying every byte. A repeated raw read can reuse a verified delta chain
after reopening the pack and matching the encoded bytes.

## References

All rows except the small control use 10,000 packed names. Warm loose
overrides still require a filesystem check. Use `ReadCommitPair` when a
report needs two commits. It shares packed table checks within a request.

| Request | Lokad.Git µs | libgit2 µs | Time ratio | Managed B |
| --- | ---: | ---: | ---: | ---: |
| Open with 10 refs | 25.3–25.5 | 28.8–29.3 | 0.88 | 12,376 |
| Open with 10,000 refs | 55.3–55.9 | 28.8–29.0 | 1.92–1.93 | 7,104 |
| Qualified tag, fresh | 65.9–66.2 | 68.5–71.4 | 0.93–0.96 | 8,240 |
| Qualified tag, warm | 5.80 | 2.99–3.02 | 1.92–1.94 | 0 |
| Short tag, warm | 9.59–9.74 | 5.88–6.07 | 1.62–1.64 | 0 |
| Loose override, warm | 15.8 | 10.7–10.9 | 1.45–1.47 | 56 |
| Read tag and branch commits, fresh | 106.5–107.5 | 127.1–128.5 | 0.83–0.85 | 22,272 |
| Read tag and branch commits, warm | 12.9–13.1 | 15.1–15.4 | 0.84–0.87 | 0 |
| 64 existing tag directories, warm | 189.6–192.4 | 7.51–7.58 | 25.4–25.5 | 21,616 |

The last row is a stress case. Lokad.Git checks each existing parent for
filesystem links and bounds how many path prefixes a reader keeps. Git
and libgit2 can probe the loose path directly. The extra checks and
temporary path allocations matter most on unusually deep names.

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

The libgit2 snapshot has 16,593 commits and 15,631 files. GitHub Explore
has 11,282 commits and 2,254 files. Shuffled lookups cover up to 4,096
paths per request. Blob reads copy the four largest distinct blobs up to
8 MiB each.

**Range shape matters.** The generated short ranges can stop once all
paths reach the excluded tip. The real `HEAD~100..HEAD` ranges pull in
side branches and return 243 and 321 commits respectively. Checking the
excluded ancestry can cost almost as much as a full walk. Lokad.Git reads
objects directly and does not use a commit graph. Timestamps alone cannot
prove reachability. [Full verification](../README.md#inspect-a-release-without-a-checkout) also checks excluded
history on a fresh walk when the short path would have sufficed.

## Scaling reads across cores

A local read runs on one thread. For independent requests, callers can
share one repository across workers. In two runs, four workers sharing
a reader delivered 348,000–351,000 disjoint reads per second. Two workers
delivered 183,000–188,000. Each worker copied and checked 2,000 blobs of
2 KiB across eight packs. These rates include checks and scheduling.
Use `--parallel --samples 2000` on four dedicated CPUs. Results depend
on the mix of repeated IDs, cache misses and storage latency.

## Scope and reproduction

On 21 December 2026 the [paired runner](../benchmarks/libgit2/README.md)
checked all 92 cases for byte equality. We timed the 23 individual cases
above and the release replay twice with the starting order reversed.
Each run used three warmups and 11 pairs with alternating order.
Ratios are medians of paired ratios. The selection covers common reads
and known gaps. It gives no overall parity percentage.

The quiet Ubuntu 24.04 x64 VM had four AMD EPYC 9V45 vCPUs, 16 GB of RAM
and ext4 storage. Serial runs used CPU 2 and a warm filesystem cache.
Release builds used .NET 11.0.0, workstation GC, background GC and tiering
disabled, and libgit2 1.9.7 with its default SHA-1 provider. The native
comparison uses SHA-1 and default verification. The
[managed runner](../benchmarks/Lokad.Git.Workloads/README.md) also supports
.NET 10 and SHA-256. Use its [snapshot mode](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
with a complete local repository and `--seed 731204 --samples 11`.
