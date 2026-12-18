# Reader performance against libgit2

In **59 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs.

The largest gap was a two-dot range
returning 100 commits from a history of 100,000. It took 25.68 ms with
Lokad.Git and 0.33 ms with libgit2. Lokad.Git checked all 100,000
commits on the first request. Libgit2 requested
[106 distinct commits](#cost-of-checking-ancestry).

On a fresh repository with 10,000 commits and regular merges, walking
the full history took 13.3 ms with Lokad.Git and 24.4 ms with libgit2.
Selecting the last 100 by a two-dot range took 2.94 ms with Lokad.Git
and 0.32 ms with libgit2.

Of the 51 cases that exceeded the limit in both runs, 25 were reference
lookups, including every lookup by name on the 10,000-reference fixture.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 3 | 6 | All three two-dot ranges |
| References | 3 | 28 | All except the miss on 10 names and both cached lookups by commit ID |
| History | 5 | 17 | All 12 two-dot ranges |
| Storage | 1 | 6 | All three shuffled raw reads and absent IDs at 8 and 64 packs |
| Trees | 8 | 8 | None |
| Blobs | 12 | 17 | Raw reads of the three 4 KiB chains and the 2 MiB spill, plus a fresh open of the mixed 32-delta chain |

The count gives each case equal weight. For example, 28 cases exercise
reference lookups. The success rate depends on that selection and says
little about the mix of operations in any one application. We measured
the moving release report separately.

## Paired measurements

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
| Open loose repository | 17.050 | 29.017 | 0.588 | 0.586–0.602 | 0.586 | 6,792 |
| Open packed repository | 23.767 | 28.939 | 0.822 | 0.820–0.841 | 0.829 | 8,544 |
| Loose release, independent, warm | 33.917 | 35.027 | 0.968 | 0.967–0.969 | 0.974 | 8,600 |
| Packed release, independent, warm | 32.413 | 21.555 | 1.503 | 1.498–1.507 | 1.501 | 7,608 |
| Packed release, paired, warm | 21.353 | 21.573 | 0.989 | 0.968–1.006 | 0.992 | 6,496 |
| Short branch, 10,000 refs, warm | 47.121 | 8.736 | 5.393 | 5.375–5.499 | 5.359 | 2,528 |
| 1,000 commits, first-parent walk, warm | 28.421 | 28.464 | 0.997 | 0.995–1.005 | 0.972 | 376 |
| 1,000 commits, first-parent walk, fresh | 1,101.655 | 2,146.909 | 0.513 | 0.505–0.515 | 0.509 | 1,280,626 |
| Same IDs, Git level 1, fresh | 1,088.460 | 2,152.973 | 0.505 | 0.489–0.511 | 0.504 | 1,280,628 |
| Same IDs, Git default without deltas, fresh | 1,775.927 | 3,250.131 | 0.546 | 0.541–0.557 | 0.538 | 1,280,625 |
| Same IDs, Git default with delta search, fresh | 1,772.682 | 3,250.057 | 0.546 | 0.537–0.557 | 0.539 | 1,280,625 |
| 10,000 commits with merges, fresh | 13,263.322 | 24,436.900 | 0.542 | 0.536–0.548 | 0.552 | 14,119,944 |
| First 100 in time order, fresh | 712.915 | 23,499.440 | 0.030 | 0.029–0.031 | 0.029 | 1,479,427 |
| Full topological walk, fresh | 14,248.433 | 24,233.620 | 0.589 | 0.582–0.596 | 0.577 | 15,669,064 |
| Range of 100, 1,000 commits with merges, fresh | 435.094 | 319.264 | 1.363 | 1.357–1.367 | 1.375 | 329,048 |
| Range of 100, 10,000 commits with merges, fresh | 2,941.363 | 322.045 | 9.138 | 9.109–9.176 | 9.272 | 1,518,823 |
| Range of 100, 20,000 commits with merges, fresh | 5,777.614 | 338.746 | 17.054 | 16.652–17.484 | 17.755 | 2,844,752 |
| Range of 100, 25,000 commits with merges, fresh | 6,308.683 | 323.057 | 19.375 | 19.282–19.772 | 20.006 | 2,822,140 |
| Range of 100, 100,000 commits with merges, fresh | 25,675.925 | 331.848 | 77.000 | 75.807–79.568 | 85.736 | 10,697,416 |
| Range of 100, 10,000 commits, newest first, fresh | 3,070.122 | 336.100 | 9.145 | 9.095–9.258 | 9.199 | 1,518,823 |
| Range of 100, 10,000 commits, grouped by type, fresh | 2,915.646 | 325.270 | 8.929 | 8.793–9.082 | 9.103 | 1,518,823 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 3,136.676 | 326.016 | 9.595 | 9.440–9.653 | 9.737 | 1,518,902 |
| Range of 100, 10,000 commits, shuffled, fresh | 3,136.777 | 332.022 | 9.435 | 9.307–9.661 | 9.524 | 1,518,869 |
| Range of 100, 10,000 commits, long fork, fresh | 2,941.020 | 327.819 | 8.943 | 8.899–9.091 | 9.120 | 1,516,985 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 3,536.140 | 349.529 | 10.118 | 10.067–10.247 | 10.148 | 2,339,958 |
| Range of 100, 10,000 commits, Git level 1, fresh | 2,923.163 | 333.296 | 8.767 | 8.670–8.804 | 8.960 | 1,518,823 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 10,271.775 | 460.731 | 22.282 | 22.080–22.476 | 22.158 | 1,518,835 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 13,409.011 | 532.655 | 25.145 | 24.930–26.011 | 24.974 | 5,168,487 |
| 64 raw reads across 64 packs, warm | 1,437.607 | 687.622 | 2.092 | 2.070–2.097 | 2.127 | 235,523 |
| Absent ID in 64 packs, warm | 150.835 | 64.564 | 2.339 | 2.331–2.345 | 2.276 | 1,936 |
| Path 32 directories deep, fresh | 107.040 | 106.935 | 1.000 | 0.993–1.006 | 1.035 | 167,516 |
| Last of 10,000 files, fresh | 1,327.508 | 1,480.809 | 0.895 | 0.893–0.899 | 0.913 | 863,341 |
| 3,000 shuffled paths, warm | 1,599.763 | 4,168,816.100 | <0.001 | <0.001 | <0.001 | 984,000 |
| Equal roots, warm | 0.051 | 3,191.566 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,286.888 | 3,194.739 | 0.402 | 0.394–0.403 | 0.385 | 22,352 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,297.935 | 4,038.771 | 0.576 | 0.560–0.584 | 0.456 | 2,700,752 |
| 4 KiB packed blob, warm | 0.174 | 7.313 | 0.024 | 0.023–0.024 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 42.377 | 71.041 | 0.595 | 0.588–0.607 | 0.590 | 19,360 |
| 8 MiB loose blob, warm | 19,756.283 | 22,746.380 | 0.865 | 0.860–0.877 | 0.873 | 10,192 |
| 512 KiB text, verified, warm | 450.714 | 1,082.785 | 0.416 | 0.413–0.435 | 0.351 | 526,451 |
| 512 KiB random bytes, verified, warm | 1,351.906 | 2,073.340 | 0.652 | 0.651–0.654 | 0.634 | 526,452 |
| 64 MiB text, verified, warm | 85,783.100 | 170,650.800 | 0.502 | 0.493–0.506 | 0.498 | 2,640 |
| 32 mixed deltas, fresh | 129.417 | 85.122 | 1.520 | 1.498–1.530 | 1.506 | 45,833 |
| 8 mixed deltas, 256 KiB, verified, warm | 35.441 | 345.419 | 0.103 | 0.102–0.106 | 0.088 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 35.513 | 345.686 | 0.103 | 0.103–0.103 | 0.088 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 50.723 | 348.490 | 0.145 | 0.145–0.146 | 0.130 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,650.644 | 4,716.232 | 2.892 | 2.818–2.907 | 2.249 | 37,688 |

<details>
<summary>All 63 remaining paired measurements</summary>

Use these case names with `--suite all --filter` in the
[paired runner](../benchmarks/libgit2/README.md#select-and-check-cases).
`Reference` returns the direct ID. `Resolve` follows a tag to its commit.
`Endpoints` uses independent calls and `EndpointPair` shares a snapshot.
`RawSeries` across packs copies 64 objects. In the blob and delta cases
it verifies and copies one object.

| Case | Lokad.Git µs | libgit2 µs | Ratio | Middle nine | Repeat | Lokad.Git B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `loose-Commit-warm` | 0.025 | 0.030 | 0.825 | 0.818–0.841 | 0.840 | 0 |
| `loose-Diff-warm` | 1.182 | 6.186 | 0.191 | 0.191–0.191 | 0.200 | 1,952 |
| `loose-Release-fresh` | 130.824 | 143.297 | 0.913 | 0.912–0.922 | 0.927 | 69,937 |
| `loose-ReleasePair-warm` | 28.311 | 34.696 | 0.815 | 0.804–0.817 | 0.820 | 7,416 |
| `loose-ReleasePair-fresh` | 125.121 | 143.029 | 0.875 | 0.873–0.895 | 0.891 | 68,753 |
| `packed-Commit-warm` | 0.026 | 0.030 | 0.857 | 0.856–0.859 | 0.844 | 0 |
| `packed-Diff-warm` | 1.185 | 6.133 | 0.193 | 0.191–0.196 | 0.200 | 1,952 |
| `packed-Release-fresh` | 87.122 | 111.598 | 0.780 | 0.775–0.788 | 0.797 | 30,153 |
| `packed-ReleasePair-fresh` | 76.751 | 111.777 | 0.684 | 0.680–0.691 | 0.686 | 29,041 |
| `wide-Find-warm` | 0.085 | 121.158 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.102 | 1.099 | 0.092 | 0.092–0.094 | 0.093 | 0 |
| `history-Diff-warm` | 119.108 | 300.217 | 0.397 | 0.396–0.404 | 0.434 | 1,328 |
| `wide-Find-fresh` | 184.144 | 198.468 | 0.929 | 0.914–0.931 | 0.934 | 183,069 |
| `history-Diff-fresh` | 380.043 | 423.746 | 0.897 | 0.872–0.904 | 0.923 | 224,758 |
| `Loose4MiB-Blob-warm` | 9,756.958 | 11,257.291 | 0.868 | 0.852–0.873 | 0.864 | 6,072 |
| `Delta32x4KiB-Blob-warm` | 0.180 | 5.990 | 0.030 | 0.029–0.031 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.093 | 84.184 | 0.867 | 0.864–0.871 | 0.874 | 47,569 |
| `refs10-branch-Reference-warm` | 14.836 | 8.341 | 1.782 | 1.764–1.785 | 1.769 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.688 | 8.538 | 1.837 | 1.834–1.840 | 1.842 | 3,168 |
| `refs10-tag-Reference-warm` | 14.772 | 5.544 | 2.663 | 2.618–2.676 | 2.671 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.595 | 5.825 | 2.679 | 2.618–2.681 | 2.711 | 3,072 |
| `refs10-full-branch-Reference-warm` | 10.266 | 2.818 | 3.647 | 3.626–3.663 | 3.632 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.129 | 3.055 | 3.643 | 3.625–3.656 | 3.636 | 2,000 |
| `refs10-full-tag-Reference-warm` | 10.236 | 2.840 | 3.603 | 3.601–3.717 | 3.606 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.088 | 3.085 | 3.594 | 3.581–3.648 | 3.604 | 1,960 |
| `refs10-override-Reference-warm` | 21.082 | 10.426 | 2.021 | 2.014–2.024 | 2.031 | 2,976 |
| `refs10-override-Resolve-warm` | 21.787 | 10.605 | 2.055 | 1.971–2.058 | 2.085 | 3,592 |
| `refs10-miss-Reference-warm` | 15.061 | 14.161 | 1.083 | 1.024–1.119 | 1.097 | 2,576 |
| `refs10-Commit-warm` | 0.030 | 0.035 | 0.855 | 0.853–0.877 | 0.833 | 0 |
| `refs10-Endpoints-warm` | 29.708 | 14.424 | 2.061 | 2.042–2.066 | 2.074 | 5,160 |
| `refs10-EndpointPair-warm` | 18.657 | 14.399 | 1.298 | 1.291–1.301 | 1.309 | 4,048 |
| `refs10000-branch-Resolve-warm` | 48.450 | 8.942 | 5.423 | 5.404–5.482 | 5.339 | 3,168 |
| `refs10000-tag-Reference-warm` | 46.429 | 5.846 | 7.923 | 7.826–8.020 | 7.924 | 2,488 |
| `refs10000-tag-Resolve-warm` | 49.437 | 6.074 | 7.942 | 7.805–8.193 | 7.838 | 3,072 |
| `refs10000-full-branch-Reference-warm` | 42.321 | 2.957 | 14.348 | 14.113–14.576 | 14.098 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 42.930 | 3.189 | 13.459 | 13.357–13.585 | 13.596 | 2,000 |
| `refs10000-full-tag-Reference-warm` | 42.242 | 2.983 | 14.065 | 13.983–14.388 | 13.954 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 43.911 | 3.275 | 13.588 | 13.276–13.793 | 13.469 | 1,960 |
| `refs10000-override-Reference-warm` | 53.730 | 10.869 | 4.899 | 4.855–5.004 | 4.922 | 2,976 |
| `refs10000-override-Resolve-warm` | 54.787 | 10.945 | 4.985 | 4.861–5.016 | 4.977 | 3,592 |
| `refs10000-miss-Reference-warm` | 46.948 | 14.315 | 3.291 | 3.219–3.310 | 3.259 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.833 | 0.827–0.838 | 0.911 | 0 |
| `refs10000-Endpoints-warm` | 92.886 | 15.031 | 6.187 | 6.148–6.233 | 6.218 | 5,160 |
| `refs10000-EndpointPair-warm` | 52.724 | 15.867 | 3.345 | 3.317–3.402 | 3.386 | 4,048 |
| `linear10000-History-fresh` | 13,927.433 | 24,042.920 | 0.578 | 0.564–0.587 | 0.537 | 14,031,795 |
| `linear10000-100-History-fresh` | 706.820 | 23,075.280 | 0.031 | 0.030–0.031 | 0.029 | 1,478,548 |
| `linear10000-Range-fresh` | 2,857.971 | 322.420 | 8.845 | 8.765–8.919 | 8.955 | 1,516,893 |
| `packs1-RawSeries-warm` | 1,419.709 | 555.382 | 2.556 | 2.509–2.562 | 2.567 | 235,523 |
| `packs1-Missing-warm` | 10.222 | 9.984 | 1.023 | 1.015–1.025 | 1.038 | 1,936 |
| `packs8-RawSeries-warm` | 1,420.654 | 573.132 | 2.478 | 2.458–2.488 | 2.484 | 235,523 |
| `packs8-Missing-warm` | 25.666 | 15.280 | 1.681 | 1.648–1.687 | 1.667 | 1,936 |
| `text64k-RawSeries-warm` | 55.441 | 122.702 | 0.452 | 0.451–0.453 | 0.450 | 67,626 |
| `entropy64k-RawSeries-warm` | 174.612 | 254.073 | 0.687 | 0.683–0.705 | 0.689 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,664.361 | 8,460.057 | 0.787 | 0.778–0.788 | 0.677 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,740.722 | 8,417.464 | 0.801 | 0.787–0.822 | 0.800 | 6,760 |
| `ofs1-RawSeries-warm` | 12.656 | 5.549 | 2.276 | 2.250–2.286 | 2.299 | 5,728 |
| `ofs1-Blob-fresh` | 46.074 | 71.637 | 0.643 | 0.640–0.648 | 0.644 | 24,897 |
| `ofs8-RawSeries-warm` | 12.690 | 5.580 | 2.274 | 2.265–2.304 | 2.278 | 5,728 |
| `ofs8-Blob-fresh` | 65.268 | 74.616 | 0.873 | 0.869–0.887 | 0.876 | 29,657 |
| `mixed32-RawSeries-warm` | 12.654 | 5.799 | 2.182 | 2.175–2.185 | 2.186 | 5,728 |
| `tree10000-first-Find-fresh` | 1,328.682 | 1,481.026 | 0.899 | 0.891–0.904 | 0.909 | 863,340 |
| `tree10000-middle-Find-fresh` | 1,328.976 | 1,483.310 | 0.896 | 0.891–0.912 | 0.916 | 863,340 |
| `tree10000-MissingPath-warm` | 0.336 | 1,389.251 | <0.001 | <0.001 | <0.001 | 128 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 25.0–30.2 ns with Lokad.Git
and 29.9–35.2 ns with libgit2 across the two full runs. Two further runs
measured 24.8–26.4 ns and 29.8–30.5 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.4 and 29.2 µs with Lokad.Git and 28.5 and 30.1 µs with
libgit2. Two additional processes measured ratios of 0.983 and 0.990.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.524 and 0.504 at level 1, 0.540 and 0.531 at default
compression without delta search and 0.544 and 0.541 with delta search.

A missing name among ten references gave ratios of 1.083 and 1.097.
Two extra runs put it at 1.091 and 1.066. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 14.571 and 13.805 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 9.343 and 8.710 times libgit2's time on the linear graph
and 9.552 and 8.924 times on the merge graph. For the 100,000-commit
merge graph the ratios were 89.159 and 83.812.

The same runs measured 0.577 and 0.576 for the full topological
walk on the merge graph. The first 100 commits in time order
gave ratios of 0.030 and 0.027.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. The verified rows use `ReadObject`, which reopens storage
even on repeated reads. It checks every intermediate version during
reconstruction. For a repeated delta read, it can reuse the verified
result after matching the complete encoded chain under the same validated
index. Both the encoded range and the result must fit in 1 MiB each.
See [first, second and repeated reads](#edit-position-in-a-delta-chain)
for the cost of populating this cache. The native reader uses
`git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 746 MiB/s with Lokad.Git and 375 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 13.7 and 13.7 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 2.892 and 2.249.
Additional runs measured 2.887 and 2.240 for the spill and 0.378 and 0.351
for the 512 KiB text copy.

Separate local Linux profiles sampled .NET 11 SHA-1 reads with
`dotnet-trace`. Each chain had 150 first reads and 150 second reads,
plus the 150 reads to prepare the second case and warmups.
Within `PackStore.Read`, excluding fixture generation, cryptographic
operations occupied 91% of sampled thread time for text and 85% for
binary at depth 50. Decompression accounted for 2% and 9% respectively.
With eight deltas and 2 MiB versions, 63% went to hashing, 18% to writes,
6% to reads, 5% to closing files and 7% to decompression. These shares
include waiting in system calls.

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
| First report, 1 | 3,137.0 | 235.9 | 13.462 | 12.694–16.895 | 13.557 | 1,377,120 |
| Later updates, 7 | 177.6 | 185.3 | 0.938 | 0.924–0.994 | 0.968 | 51,841 |
| Unchanged tips, 56 | 90.3 | 108.1 | 0.839 | 0.825–0.856 | 0.832 | 20,264 |
| All updates including first, 8 | 547.1 | 192.5 | 2.897 | 2.796–3.221 | 2.915 | 217,501 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. First reports took
13.3–14.0 times libgit2's time across the two seeds and four runs.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 0.973 and 0.981 on the default seed.
The held-out seed (731204) measured 0.973, 0.941, 0.936 and 0.928.

Twelve further repeats per seed put the first report at 3.05–3.33 ms
with Lokad.Git, or 13.2–14.5 times libgit2's time. Ratios were
0.917–0.982 for later updates and 0.823–0.849 for unchanged tips.

With default runtime settings and the held-out seed, .NET 11 took 10.6 ms
for the first request and averaged 230 µs across the seven later updates.
.NET 10 took 10.7 ms and 233 µs. Each runtime ran this sequence once.

## Additional managed workloads

Unless stated otherwise, these are .NET 11 SHA-1 measurements on the
same VM. Each timing column gives the median of 11 requests in one process.
The [scenario runner](../benchmarks/Lokad.Git.Workloads/README.md)
also verified these inputs on .NET 10 and with SHA-256. The allocation
column gives bytes on the calling thread in the first run.

| Request | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | ---: | ---: | ---: |
| 128 files, path-only diff | 51.5 | 51.4 | 58,696 |
| Same files, exact renames | 134.0 | 137.8 | 160,408 |
| Same files, similarity at 50% | 517.6 | 519.9 | 269,384 |
| Unique four-digit prefix | 47.5 | 47.5 | 7,752 |
| Ambiguous four-digit prefix, including exception | 33.7 | 33.9 | 6,656 |
| Short name, 10,000 stable packed refs | 42.7 | 48.4 | 2,528 |
| Same lookup after replacing one ID | 127.2 | 120.4 | 1,035,768 |
| 256 shuffled raw reads, 256 packs | 7,583.1 | 7,221.4 | 942,080 |
| Absent ID in those packs | 643.2 | 613.8 | 1,936 |
| Initialize a bare repository | 10,423.4 | 9,097.4 | 21,776 |
| Initialize a working repository | 10,138.4 | 9,786.7 | 22,664 |
| Write a new 4 KiB blob | 4,076.2 | 3,767.2 | 6,680 |
| Write a new 2 MiB blob | 34,013.4 | 33,942.1 | 6,680 |
| Replace two remote URLs | 3,972.3 | 3,791.6 | 22,896 |

The move fixture contains 64 exact moves, 32 edited moves and 32
replacements. The similarity pass scores 4,096 pairs. Ref publication
happens outside the lookup timings and preserves length and timestamp.
The write rows include flushing to disk. A 2 MiB high-entropy blob
delivered 59 MiB/s including compression, readback and ID verification.

An additional size sweep timed opening a reader and copying the last
32-byte blob over 37 requests per process.
Above 65,535 objects, a dense pack can use one bit per
eight bytes to locate entry starts. Each 256-byte block records the
number of earlier starts. Counting the set bits up to an entry gives
its position in pack order. Once the index checksum passes, the reader
reuses the CRC32 table's space for offsets in pack order. It keeps
the original offsets in ID order and checks every lookup for an exact
match. Sparse packs, large offsets and bucket collisions use sorted
offsets.

| Format | Objects | ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: |
| SHA-1 | 65,534 | 1.832 | 1.826 | 2,894,104 |
| SHA-1 | 65,535 | 1.061 | 1.047 | 2,894,152 |
| SHA-1 | 65,536 | 1.186 | 1.197 | 2,196,720 |
| SHA-256 | 65,534 | 1.723 | 1.875 | 3,681,528 |
| SHA-256 | 65,535 | 1.505 | 1.518 | 3,681,360 |
| SHA-256 | 65,536 | 1.656 | 1.671 | 2,983,944 |

Four further runs of 101 requests per size put the 65,536-object
medians at 1.182–1.224 ms for SHA-1 and 1.655–1.662 ms for SHA-256.
At 65,535 objects the SHA-256 median varied with the run length.
It was 2.516–2.546 ms across the longer runs. That difference also
appeared among requests without a generation 2 collection.

### Rename scoring limits

With half the files matched by ID, 632 files leave 316 sources and
316 targets for similarity scoring. The preflight verified every change
and checked that one fewer blob read than the number of distinct IDs
failed. At 636 files, the default 100,000-pair limit stopped the comparison
before any change was returned. Timings include the exception in that
case. Run `--large --filter moves-limit --samples 11`.

| Files | Remaining pairs | Result | Lokad.Git ms | Repeat ms | Lokad.Git B |
| ---: | ---: | --- | ---: | ---: | ---: |
| 632 | 99,856 | Scored | 8.627 | 8.468 | 1,320,856 |
| 636 | 101,124 | Rejected | 0.388 | 0.411 | 781,728 |

### Startup, history and shared trees

Each query starts with a fresh reader. Only the startup row launches
a new process. It resolves `main` and reads a tracked file. Its elapsed
time includes the runner's JIT, output and shutdown. Its allocation
figure covers the read inside the worker. Use
`--filter startup,history-shapes,shared-subtree --samples 11`.

| Fresh query | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| Start process and read a file | 160.096 | 160.661 | 37,664 |
| Confirm an ancestor | 2.628 | 2.696 | 3,366,688 |
| Rule out an unrelated root | 2.532 | 2.615 | 3,367,480 |
| Find both merge bases | 2.606 | 2.679 | 3,690,456 |
| Walk the symmetric difference | 2.671 | 2.713 | 4,092,424 |
| Read the first commit | 0.087 | 0.087 | 127,856 |
| Walk in time order | 2.536 | 2.620 | 3,447,240 |
| Walk in topological order | 2.626 | 2.673 | 3,771,384 |
| Walk to a shallow boundary | 1.380 | 1.425 | 1,891,136 |
| Stop at the first recursive file | 0.179 | 0.185 | 250,888 |
| Find the last shared file across 128 roots | 0.647 | 0.652 | 618,832 |

Two commits branched from a 2,048-commit history and merged in both
parent orders. Both children have earlier dates than their parent.
The shallow walk checks the visible commits and the exception halfway
down the shared history. The file queries use a shared directory of
4,096 entries.

### Repeated paths across changing roots

One open reader looked up the last file of the same 4,096-entry
directory across distinct root trees in order. Retained bytes measure
the change in live managed heap after full collections between loading
the pack index and finishing the first pass. They include commits,
trees and paths. Timings are for subsequent complete passes.
Use `--large --filter subtree-resident-2048 --samples 11`, changing
the suffix in a fresh process for each row.

| Roots | Retained B | ms/pass | Repeat ms | Allocated B/pass |
| ---: | ---: | ---: | ---: | ---: |
| 128 | 422,112 | 0.009 | 0.010 | 0 |
| 2,048 | 3,298,152 | 0.177 | 0.185 | 0 |
| 2,049 | 3,400,488 | 1.175 | 1.186 | 786,816 |
| 4,096 | 4,676,600 | 71.330 | 71.639 | 13,119,936 |

A cyclic scan of 2,049 roots evicts each cached path just before reuse.
Separate Linux system call traces on .NET 11 showed no pack opens at
2,048 or 2,049 roots. At 4,096 roots the reader reopened a pack for
each lookup. Both hash formats showed the same pattern.

### Competing tags

The tip merged a one-commit branch with a two-commit branch. Both
branches had tags, with 998 more on their shared history. With increasing
dates, the longer branch won on distance. When both branches predated
their fork, the walk reached the ten-candidate limit before visiting
the longer branch. Both Git and Lokad.Git chose the shorter branch.
Adding two annotations at each branch tip selected the newer annotation
on the same winning branch in each case.
Run `--filter tags-competing,tags-annotated --git --samples 11`.

| Tags at each tip | Dates and reader | Lokad.Git µs | Repeat µs | Lokad.Git B |
| --- | --- | ---: | ---: | ---: |
| Lightweight | Increasing, fresh | 1,954.7 | 1,946.3 | 1,541,000 |
| Lightweight | Increasing, warm | 1,387.1 | 1,381.3 | 972,248 |
| Lightweight | Skewed, fresh | 1,439.8 | 1,429.4 | 1,540,888 |
| Lightweight | Skewed, warm | 1,154.0 | 1,153.6 | 971,712 |
| Lightweight and two annotations | Increasing, fresh | 1,437.4 | 1,436.8 | 1,547,936 |
| Lightweight and two annotations | Increasing, warm | 1,148.8 | 1,136.9 | 972,600 |
| Lightweight and two annotations | Skewed, fresh | 1,434.5 | 1,421.2 | 1,547,792 |
| Lightweight and two annotations | Skewed, warm | 1,130.5 | 1,117.3 | 972,064 |

### Pack index capacity

One open reader copied one eight-byte blob per pack in directory order.
Each pack contains 60,000 blobs. The working set includes each index
and its reverse map. Once it exceeds the 256 MiB budget, a pass has to
reload and validate evicted indexes. The final pass for each
hash format adds one lookup after each probe, rotating over four packs.
Each column reports the median of 11 passes in a separate process
(`--large --filter capacity --samples 11`).

Each lookup reopens the index and pack. After eviction, up to 64
successful searches can supply a path for a repeated ID. A stale
path falls back to directory enumeration. A separate local Linux
`strace` captured three warm passes per case on .NET 11. Neither
working set that fit needed index reloads. Above capacity, both
the sequential and mixed passes reloaded nine indexes for SHA-1
(15,129,648 bytes) and eight for SHA-256 (19,208,768 bytes) per pass.
None of these repeated passes enumerated the pack directory.

| Format | Packs | Reads | Working set B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 96 | 96 | 253,542,912 | 3.369 | 3.382 | 224,280 |
| SHA-1 | 104 | 104 | 274,671,488 | 20.151 | 20.305 | 24,052,864 |
| SHA-1 | 104 | 208 | 274,671,488 | 23.030 | 23.011 | 24,295,808 |
| SHA-256 | 76 | 76 | 255,443,296 | 2.706 | 2.714 | 195,800 |
| SHA-256 | 82 | 82 | 275,609,872 | 22.544 | 22.509 | 27,135,800 |
| SHA-256 | 82 | 164 | 275,609,872 | 20.009 | 19.512 | 27,347,032 |

### Local repository workflows

Each column reports the median of 11 checked operations on .NET 11 with
SHA-1. The two processes used the same quiet VM and separate fixtures.
Allocation is measured on the calling thread in the first process.

| Workload | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| `clone-bare` | 37.01 | 36.19 | 209,608 |
| `clone-working` | 61.55 | 60.66 | 348,640 |
| `checkout-64` | 14.16 | 15.23 | 349,824 |
| `checkout-4096` | 37.62 | 36.98 | 18,584,776 |
| `checkout-dirty` | 27.30 | 28.21 | 367,696 |
| `write-refs` | 20.97 | 19.86 | 98,944 |
| `fetch-first` | 21.37 | 21.41 | 243,856 |
| `fetch-noop` | 0.59 | 0.58 | 142,568 |
| `fetch-incremental` | 15.36 | 15.10 | 238,032 |
| `status-clean-64` | 0.96 | 0.96 | 192,080 |
| `status-dirty-64` | 0.96 | 0.96 | 193,528 |
| `status-clean-4096` | 54.62 | 54.49 | 10,048,584 |
| `status-dirty-4096` | 54.40 | 54.42 | 10,050,032 |
| `stage-all` | 13.54 | 14.81 | 239,192 |
| `commit-tracked` | 32.02 | 33.71 | 541,096 |
| `push-first` | 17.36 | 17.95 | 232,984 |
| `push-noop` | 0.08 | 0.08 | 18,352 |
| `push-incremental` | 14.55 | 15.92 | 275,848 |
| `diff-hunks` | 0.10 | 0.10 | 163,320 |
| `merge-text` | 36.84 | 36.62 | 920,488 |
| `merge-conflict` | 29.01 | 28.77 | 675,784 |
| `rebase-one` | 36.77 | 36.97 | 883,952 |
| `repack` | 11.80 | 11.13 | 160,896 |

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

### Worktree index formats

A mixed reset alternates between two commits with 4,096 files. The
timer includes updating HEAD and writing the index. Git checked the
complete staged listings for both commits. Every reset checked HEAD,
the index version, paths, stages, modes and IDs outside the timer.
Use `--large --git --filter 'worktree-index-*' --samples 11`.

| Object format | Index version | Index B | Reset ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 2 | 327,712 | 37.01 | 37.09 | 10,267,280 |
| SHA-1 | 3 | 327,712 | 37.91 | 37.65 | 10,267,280 |
| SHA-1 | 4 | 283,117 | 37.87 | 36.50 | 10,378,024 |
| SHA-256 | 2 | 360,492 | 38.88 | 39.75 | 11,283,400 |
| SHA-256 | 3 | 360,492 | 39.64 | 37.99 | 11,283,400 |
| SHA-256 | 4 | 332,281 | 39.12 | 42.14 | 11,414,648 |

The table gives medians from two .NET 11 processes and first-process
allocations. Version 4 compresses path prefixes. The two uncompressed
formats have identical sizes here. The savings depend on path names,
object format and entry padding.

### Large local transfers and binary diffs

Each operation transferred an 8 MiB high-entropy file, tree and commit
into an empty bare repository over a local path. Each pack was 8,847,546
bytes. Rates use the file size. Peak RSS is the higher of two processes
and includes fixture setup and byte checks. Each process measured 11
requests for one operation. Use `--large --samples 11` with
`--filter bulk-clone`, `--filter bulk-fetch` or `--filter bulk-push`.

| Transfer | Lokad.Git ms | Repeat ms | MiB/s | Repeat MiB/s | Lokad.Git B | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Clone | 225.386 | 226.648 | 35.5 | 35.3 | 143,472 | 96.2 |
| Fetch | 219.295 | 216.875 | 36.5 | 36.9 | 105,392 | 96.6 |
| Push | 213.449 | 211.823 | 37.5 | 37.8 | 88,992 | 95.9 |

Replacing all 8 MiB on a warm reader cost about 3 µs and 936 B for
paths and IDs alone. Returning a binary patch classification required
verified reads of both versions. It took 53.83 and 53.93 ms with
27,440 B of managed allocation (`--large --filter bulk-binary`).

### File-based refs and reftable

These are Lokad.Git measurements on the quiet VM with SHA-1 and .NET 11.
Each cell gives the median of 33 requests in two separate processes,
in µs. Bytes are median managed allocations per request in the first
process. Both formats use identical packed objects and the same names
and targets. Run `--samples 33 --filter 'ref-storage-*'`.

| Refs | Operation | Files µs | Reftable µs | Files B | Reftable B |
| ---: | --- | ---: | ---: | ---: | ---: |
| 10 | Open and look up main | 45.63 / 46.43 | 54.60 / 55.24 | 15,584 | 15,664 |
| 10 | Warm lookup | 14.75 / 14.92 | 8.07 / 8.14 | 2,536 | 776 |
| 10 | Enumerate | 29.91 / 32.76 | 9.00 / 9.09 | 3,608 | 1,352 |
| 10 | Update two refs | 21,106.44 / 20,544.95 | 8,751.36 / 8,277.01 | 93,200 | 106,872 |
| 10 | First lookup after update | 28.58 / 27.87 | 24.89 / 24.48 | 3,352 | 5,608 |
| 10,000 | Open and look up main | 2,354.25 / 2,360.16 | 1,612.75 / 1,593.13 | 4,673,104 | 3,608,280 |
| 10,000 | Warm lookup | 39.29 / 40.28 | 8.35 / 7.95 | 2,536 | 776 |
| 10,000 | Enumerate | 2,258.03 / 2,275.65 | 2,257.95 / 2,227.40 | 563,208 | 560,952 |
| 10,000 | Update two refs | 21,613.72 / 21,868.68 | 12,369.85 / 12,888.51 | 1,165,312 | 5,712,648 |
| 10,000 | First lookup after update | 56.95 / 55.41 | 64.64 / 66.69 | 3,352 | 288,184 |

Updates move a local and a remote-tracking branch and record three
reflogs. Files start packed and updates write loose overrides. Reftable
publishes refs and logs together. Readers check the table list on each
lookup and reuse unchanged tables after an append. A compaction replaces
the list and requires a full scan. With 10,000 refs the slowest first
lookup after an update took 3.13 ms in the first reftable run.

### History depth and short ranges

Each request opens a repository and reads the last 100 commits by
two-dot range. A merge occurs every ten commits. Each commit adds a
tree and a blob, so the 20,000- and 25,000-commit cases put 60,000
and 75,000 objects in one pack. The reader checks every excluded
ancestor before returning the first result. Git verified the ordered
IDs outside the timings. Use `--git --large --filter 'range-depth-*'`.

| Format | Commits | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,000 | 0.59 | 0.59 | 329,040 | 0.58 | 0.58 | 328,984 |
| SHA-1 | 10,000 | 3.45 | 3.42 | 1,518,648 | 3.42 | 3.34 | 1,518,592 |
| SHA-1 | 20,000 | 6.81 | 6.73 | 2,844,560 | 7.26 | 6.67 | 2,844,504 |
| SHA-1 | 25,000 | 6.69 | 7.10 | 2,822,040 | 7.24 | 7.08 | 2,821,984 |
| SHA-1 | 100,000 | 29.34 | 30.47 | 10,696,968 | 30.12 | 29.51 | 10,696,912 |
| SHA-256 | 1,000 | 1.08 | 1.07 | 370,944 | 0.96 | 0.96 | 370,888 |
| SHA-256 | 10,000 | 8.64 | 8.63 | 1,884,552 | 8.54 | 8.49 | 1,884,496 |
| SHA-256 | 20,000 | 16.63 | 16.68 | 3,570,464 | 16.50 | 17.02 | 3,570,408 |
| SHA-256 | 25,000 | 19.32 | 19.37 | 3,777,664 | 19.21 | 19.59 | 3,777,608 |
| SHA-256 | 100,000 | 82.04 | 82.73 | 14,501,768 | 79.78 | 78.95 | 14,501,712 |

With default runtime settings, the SHA-1 range over 100,000 commits
ran faster late in a process. Over eight processes per runtime, the
first 41 timed requests had medians of 95.2–126.9 ms on .NET 10 and
83.1–111.5 ms on .NET 11. The last 60 had medians of 25.3–27.0 ms and
24.1–26.8 ms respectively. Each process ran 165 timed requests after
three warmups. In four longer .NET 11 runs of 521 requests, medians
for the last 200 were 24.0–26.4 ms. The table above uses controlled
settings with tiered compilation disabled.

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 158.44 | 158.25 | 130,023,080 |
| SHA-256 | 162.13 | 163.77 | 138,862,744 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 168.35 and
166.47 ms over 13 full walks each. The first allocated 138,862,744 bytes per
walk at the median.

### Pack order and long branches

Each fresh range returns the last 100 of 10,000 commits. The first
four layouts keep the same objects as the merge graph above. The
interleaved layout puts commits with even and odd sequence numbers
in opposite halves of the pack. The last two layouts use a separate
graph with two long branches. The excluded tip merges them. One
layout puts each branch in a separate pack. Git checked the ordered
answers before timing. Use `--git --large --filter 'range-order-*'`.

| Format | Layout | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | Newest first | 3.37 | 3.40 | 1,518,648 | 3.13 | 3.02 | 1,518,592 |
| SHA-1 | Grouped by type | 3.41 | 3.00 | 1,518,648 | 3.41 | 3.32 | 1,518,592 |
| SHA-1 | Even and odd halves | 3.44 | 3.55 | 1,518,720 | 3.26 | 3.17 | 1,518,664 |
| SHA-1 | Shuffled | 3.32 | 3.25 | 1,518,720 | 3.32 | 3.24 | 1,518,664 |
| SHA-1 | Long fork | 3.50 | 3.13 | 1,516,832 | 3.03 | 2.93 | 1,516,776 |
| SHA-1 | Long fork in two packs | 3.65 | 3.54 | 2,340,120 | 3.57 | 3.48 | 2,339,800 |
| SHA-256 | Newest first | 8.65 | 8.67 | 1,884,552 | 8.56 | 8.31 | 1,884,496 |
| SHA-256 | Grouped by type | 8.10 | 8.27 | 1,884,552 | 7.98 | 8.01 | 1,884,496 |
| SHA-256 | Even and odd halves | 8.42 | 8.60 | 1,884,624 | 8.30 | 8.47 | 1,884,568 |
| SHA-256 | Shuffled | 8.84 | 8.86 | 1,884,624 | 8.65 | 8.18 | 1,884,568 |
| SHA-256 | Long fork | 8.69 | 8.67 | 1,882,496 | 8.63 | 7.96 | 1,882,440 |
| SHA-256 | Long fork in two packs | 8.70 | 8.87 | 2,706,208 | 8.67 | 8.64 | 2,706,112 |

For a two-parent merge, the reader checks the parents in the order
listed in the commit. It visits the sibling before following a
single-parent chain. This can keep short branches in the same window
while long branches still run depth first.

The reader can follow two regions of the same pack on one handle.
Each window starts at 16 KiB. On packs larger than 128 KiB, eight
consecutive refills near that window increase its read size to 128 KiB.
An ordinary refill resets that window’s count. Most of the space goes
in the direction of travel, leaving up to 2 KiB for short branches.
A jump outside both regions resets both counts. When a complete commit
with a two-byte header is already buffered, the walk decodes it directly
from the window.

For distant jumps the reader normally fetches just the entry if it fits.
On packs up to 4 MiB, it switches to a buffer for the whole pack after
32 consecutive distant window refills plus one per 32 KiB of pack.
A nearby refill resets that count. The buffers return to the pool
when the traversal changes packs or ends.

The table counts `pread64` calls and bytes returned for pack files in
one separate local Linux trace per SHA-1 request on .NET 11. The counts exclude
index files, fixture setup and the Git checks. They describe the bytes
returned by the OS. Physical disk traffic can differ. Each history has 10,000
commits unless stated otherwise.

| Layout | Pack reads | Bytes read |
| --- | ---: | ---: |
| Oldest first | 38 | 2,982,609 |
| Oldest first, 100,000 commits | 230 | 28,148,520 |
| Newest first | 36 | 2,851,577 |
| Grouped by type | 30 | 2,179,104 |
| Even and odd halves | 119 | 4,101,344 |
| Shuffled | 120 | 2,784,371 |
| Long fork | 42 | 2,924,991 |
| Long fork in two packs | 47 | 2,949,650 |
| Git repack with delta search | 476 | 4,361,731 |

Above 4 MiB a shuffled walk can still need one read per commit.
The first two rows straddle that cutoff. Each pair uses the same
objects and returns the same 100 IDs in Git order.

| SHA-1 commits | Pack bytes | Oldest first reads | Shuffled reads | Oldest first ms | Shuffled ms | Shuffled allocated B |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 15,200 | 4,164,005 | 49 | 257 | 5.40 | 6.17 | 2,207,584 |
| 15,400 | 4,219,271 | 49 | 15,348 | 5.51 | 9.54 | 2,239,376 |
| 25,000 | 6,869,712 | 70 | 24,951 | 8.18 | 16.29 | 3,166,480 |
| 100,000 | 27,577,627 | 230 | 99,947 | 34.74 | 78.24 | 11,041,680 |

These are local Linux measurements with .NET 11 and tiered compilation
disabled. Times and allocations are medians for the third request in
11 processes per layout. Each request opened a new reader. Separate
traces counted pack reads and confirmed the same counts on four requests.

### Compression and fresh ranges

Git 2.54 packed the same 10,000-commit merge graph at level 1 and
default compression with delta search disabled. Every commit at level 1
used fixed Huffman blocks. Every default-compression commit used dynamic
blocks. Each runtime reused the same pack bytes for its hash format.
The runner checked the object set, ran `git fsck --strict` and compared
the last 100 commits in order with `git rev-list`. Each timed request
opened a fresh reader and walked that two-dot range. Use
`--git --filter 'range-repack-*' --samples 11` with
[prepared packs](../benchmarks/Lokad.Git.Workloads/README.md).

The paired runs also cover this range with Git's default delta search.
Two independent repeats gave ratios of 9.196 and 8.903 for fixed
blocks, 23.056 and 22.055 for dynamic blocks and 25.681 and 24.966
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 3.04 | 3.07 | 1,518,648 |
| .NET 10 | SHA-1 | Dynamic | 10.48 | 10.44 | 1,518,648 |
| .NET 11 | SHA-1 | Fixed | 2.89 | 2.94 | 1,518,592 |
| .NET 11 | SHA-1 | Dynamic | 10.12 | 10.22 | 1,518,592 |
| .NET 10 | SHA-256 | Fixed | 8.21 | 8.04 | 1,884,552 |
| .NET 10 | SHA-256 | Dynamic | 16.73 | 16.85 | 1,884,776 |
| .NET 11 | SHA-256 | Fixed | 7.72 | 7.84 | 1,884,496 |
| .NET 11 | SHA-256 | Dynamic | 16.34 | 16.41 | 1,884,944 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
3.00 and 2.97 ms for fixed blocks, 10.63 and 10.55 ms for dynamic blocks.

With default runtime settings, the cost changes as the JIT optimizes
the code. The reader asks the JIT to optimize the two Huffman table
builders on first use. A single range can rebuild the tables thousands
of times. We ran four processes per runtime and pack, each with three
warmups and 321 fresh SHA-1 requests. These are the ranges of process
medians in milliseconds per request for Git's default compression.

| Runtime | Delta search | First 41 requests | Next 220 | Last 60 |
| --- | --- | ---: | ---: | ---: |
| .NET 10 | Off | 15.92–16.11 | 15.76–16.11 | 10.04–10.77 |
| .NET 11 | Off | 13.97–14.49 | 14.33–15.22 | 14.11–14.62 |
| .NET 10 | On | 20.12–21.35 | 17.62–19.80 | 13.01–13.59 |
| .NET 11 | On | 18.21–18.49 | 19.15–19.78 | 15.47–17.01 |

Both layouts verify older ancestry before returning the range. On AVX2
processors the reader checks up to 16 SHA-1 commits at a time on the
calling thread. One long message extends the work for every commit
in its batch. To limit that cost, the reader groups payloads by size
(up to 300 bytes, 301–492, 493–1,003 and 1,004–2,283). It checks larger
commits individually.

For 94,174 of the 99,899 batched commits in the 100,000-commit
history, the payload length has three decimal digits. The reader
writes these digits directly into the 11-byte Git header. The
corresponding shares were 95% on libgit2 and 79% on GitHub Explore.

The shortest group uses stack storage. The other three share 60 KiB
of a single pooled array. The first rental on local .NET 11 allocated
a 64 KiB array. The reader returns it when the walk ends.
Each commit has its own hash state. The reader compares the five
digest words across all lanes that finish on the current block.
On the benchmark VM, AVX-512 instructions transpose sixteen 64-byte
blocks so each vector holds the same big-endian word from all sixteen
commits. The reader also rotates all sixteen words in one instruction.
On AVX2 processors without AVX-512, it transposes four words from four
commits at a time.

The reader decodes consecutive fixed Huffman blocks in one output
buffer. For runs of eight-bit literals it can decode 32 bytes per
step with AVX2 or 16 with SSSE3. The last step can overlap bytes
already decoded. GFNI can reverse the bits in each byte in one
instruction. On the 100,000-commit graph, a separate local AVX2
trace counted 19,040,166 literal bytes decoded in vectors and 20,519
individually. Back-references supplied the other 14,597,806 bytes.

The reader also handles single dynamic blocks in zlib streams up to
1,024 bytes with literal and length codes up to ten bits and distance
codes up to six bits. The reader loads the 4 to 19 three-bit fields
in the header together. It then reads up to eight code lengths per
load. With vector instructions, it checks all lengths in each small
alphabet together, up to 19 for the code-length alphabet and 30 for
distances. After building the distance table, it clears the distance
lengths and reuses the buffer for the literal and match codes.
Five groups of 64 lengths cover all 286 possible symbols.
Each additional lookup bit doubles the table. Copying entries into
the upper half keeps shorter codes valid for either value of that
bit. Other encodings go through the framework zlib reader.

On AVX2 the reader computes Adler-32 in groups of 32 bytes. It
masks out any overlap in the first group so each byte contributes
once. We timed just the checksums of the 100,000 commit payloads
(33,658,491 bytes) in memory on .NET 11. Two processes each ran 67
passes. Medians were 1.06 and 1.05 ms on one VM core and 1.61 and 1.53 ms
on one local core, with no managed allocations after warmup.

In dense packs with more than 65,535 objects, the index can map entry
starts to positions in pack order. The reader uses the spacing between
the last two matches to predict the next parent's position. It checks
the entire ID before using the position to locate the compressed bytes.
After 32 consecutive misses it stops predicting for the rest of the walk.

Separate local traces counted 99,897 correct predictions in 99,899
lookups on the 100,000-commit graph packed oldest first. At 25,000
commits, 24,897 of 24,899 predictions succeeded with the same layout
and 23,885 succeeded after a Git repack with delta search. Neither
shuffled layout gave a hit.

Searches by ID can use a pooled 256 KiB table. The reader rents it
after 512 searches on packs of 2,048 to 65,535 objects. From 65,536
through 1,048,576 objects it waits for one search per 32 objects.
Correct predictions skip this search. Each slot points to the last ID
with a given two-byte prefix. The reader checks up to 12 adjacent IDs
in reverse order, then falls back to binary search.

The walk returns the array on exit. The allocation columns reflect
warm pools. The 100,000-commit graph packed oldest first needed no
prefix table. On local Linux the first range allocated 10.94 MB on
.NET 10 and 10.92 MB on .NET 11. Opening a fresh reader for the next
request allocated 10.70 MB on each. Shuffling that pack brought the
first request to 11.07 MB on .NET 11.

On the shuffled 10,000-commit pack, the first range rented a 4 MiB
buffer. On .NET 11 the first and third requests allocated 6.09 and
1.52 MB for SHA-1, and 6.39 and 1.88 MB for SHA-256. Peak process
working sets were 58.8 and 61.0 MiB respectively. With commits packed
oldest first, the peaks were 54.4 and 55.5 MiB. These
are medians over 11 local Linux processes per layout and hash format.
Each process opened four fresh readers in sequence and checked all
100 returned IDs against Git on every request.

### Cost of checking ancestry

For a range returning 100 commits, the readers can do different amounts
of work. On the 100,000-commit merge graph, Lokad.Git checked 99,900
excluded commits before returning the visible 100. Libgit2 read six
excluded commits. Its revision walker can stop when only excluded
commits remain and the date checks pass. Lokad.Git also detects missing
or corrupt parents deep in the excluded history.

In the two full runs, Lokad.Git took 257 and 287 ns per verified
commit on this graph. We divided the whole request time by 100,000.
That includes opening the repository and returning the results.

Separate local checks counted distinct IDs in the managed traversal
and in a libgit2 1.9.7 object database callback. The callback recorded
read requests and let the normal backend serve them. At 1,000, 10,000,
25,000 and 100,000 commits, libgit2 requested 106 distinct commits on
the merge graph and 107 on the linear graph. Each reader returned the
same 100 IDs in the same order as Git. The timed runs used neither
counter.

Verifying commit hashes accounted for 28% of sampled ancestry time
on the 100,000-commit graph. With Git's default compression and delta
search disabled, decompression took 70% of ancestry time, including
12% spent building Huffman tables.

| SHA-1 history | Requests | Commit hash checks | Decompression | Parent ID lookup | Header parsing | Pack buffer refills |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 100,000 commits, oldest first | 90 | 28% | 14% | 15% | 9% | 4% |
| 10,000 commits, shuffled | 440 | 25% | 13% | 18% | 10% | 4% |
| 10,000 commits, Git default compression | 310 | 11% | 70% | 3% | 4% | 1% |

These are shares of sampled thread time inside `CheckTwoDotRange` in
separate local Linux profiles with `dotnet-trace` on .NET 11. The
profiles include validation and warmup calls in addition to the listed
requests. Hash checks include flushing batches and verifying individual
payloads. The profiler attributes inlined batch preparation to the walk.
Parent lookup covers the primary pack's ancestry index.
The columns omit setup, including opening the index, and other
work in the traversal. Sampling includes time waiting in system calls.

### Optional Git indexes

Git 2.43 read a 5,000-commit range in 11.96 and 12.11 ms with plain
packs and in 6.59 and 5.63 ms with a two-layer commit graph. For a
100-commit range, plain packs, stale, split and complete graphs all
took 1.2–1.3 ms including process startup. A Git batch across 256
packs took 12.72 and 10.86 ms with individual indexes and 11.62 and
11.36 ms with a multi-pack-index. Batch times include startup, output
collection and a final probe for an absent object.

Lokad.Git uses the underlying objects and individual pack indexes in
each layout. A graph cannot establish that all excluded commits are
present and valid. The tests check that case and discovery of a new
pack after publication of a multi-pack-index. These process timings
measure Git's sensitivity to layout. The paired comparison above uses
libgit2 in process.

### Repeated ranges on a Git repack

Git 2.43 repacked the 10,000-commit merge graph with one pack thread,
default compression and delta search. The SHA-1 pack contained
9,145 dynamic blocks and 855 deltas. SHA-256 had
9,180 dynamic blocks and 820 deltas. Each format used the same pack
across runs. Git checked both packs and the ordered results of both
queries. Use `--git --filter range-repeat --samples 11`.

The fresh reader returns 100 commits. The next two cases use one open
reader to repeat the query or alternate between two right endpoints
returning 98 and 100 commits. The left endpoint stays fixed.

The range, reference, delta and path tables give medians from two
.NET 11 processes and allocations from the first. Each process ran
three warmups and 11 measured passes, except for the longer reference
latency check.

| Format | Query | µs | Repeat µs | Allocated B |
| --- | --- | ---: | ---: | ---: |
| SHA-1 | Fresh | 13,006.56 | 13,827.72 | 5,168,232 |
| SHA-1 | Identical | 2.88 | 2.92 | 552 |
| SHA-1 | Alternating | 21.30 | 22.22 | 76,176 |
| SHA-256 | Fresh | 18,579.41 | 18,700.80 | 5,591,072 |
| SHA-256 | Identical | 2.75 | 2.76 | 552 |
| SHA-256 | Alternating | 20.86 | 20.74 | 76,176 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.86 and 3.10 µs
for identical queries, 21.04 and 22.08 µs for alternating endpoints and
13.11 and 13.14 ms for fresh queries.

### Resolving two names

Each request reads the commits of an annotated tag and a branch from
10,000 packed refs. Independent lookups each check the current file.
`ReadCommitPair` shares one snapshot. In the replacement case an atomic
rename moves the branch between two commits before every request,
preserving file length and timestamp. Both IDs are checked each time.
Use `--filter refs-endpoints --samples 1201` for the latency check.
Each process measured 1,201 requests per row. Times are in µs for
SHA-1. Percentiles use nearest ranks in the first process.

| Names | Calls | Table | Median | p95 | p99 | Repeat median | Allocated B |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Short | Independent | Stable | 77.9 | 85.9 | 90.6 | 78.7 | 5,144 |
| Short | Independent | Changed | 346.6 | 1,013.8 | 1,117.9 | 348.4 | 1,038,368 |
| Short | Pair | Stable | 42.2 | 49.7 | 54.8 | 42.0 | 4,032 |
| Short | Pair | Changed | 307.6 | 968.6 | 1,037.9 | 309.0 | 1,037,256 |
| Full | Independent | Stable | 65.7 | 73.5 | 74.7 | 65.4 | 2,864 |
| Full | Independent | Changed | 339.0 | 906.3 | 1,082.1 | 338.8 | 1,036,088 |
| Full | Pair | Stable | 37.2 | 44.6 | 48.0 | 36.8 | 2,560 |
| Full | Pair | Changed | 303.9 | 864.0 | 1,039.8 | 303.9 | 1,035,784 |

After replacement, either approach allocates about 1 MiB to refresh
the table. For the full-name pair, 115 requests in each SHA-1 run
included a generation 2 collection. No stable request did. With
SHA-256, the same changed pair took 99.2 and 95.9 µs at the median
and allocated 1,275,784 B. The first run's p99 was 681.3 µs.

Local .NET 11 Linux system call traces counted two complete table reads
per independent request and one per pair, even after replacement. Each
table was 749,961 B with SHA-1 or 989,961 B with SHA-256. With full
names both approaches made four `readlink` calls and two `newfstatat`
calls under `refs/`. Short names required six link checks and eight
metadata probes independently, or three and seven as a pair.

### Edit position in a delta chain

The 256 KiB binary blob receives 50 edits at a fixed position, one byte
per version. The text case varies edit position and length. Both alternate
REF and OFS deltas. The 2 MiB text case uses eight deltas and spills to
disk. Use `--large --filter 'delta-*' --samples 11`.

Each first read uses a newly opened repository. Opening it is outside
the timer. The second read verifies the chain again and can retain the
encoded range and final payload if each fits in 1 MiB. Repeated reads
compare the current encoded bytes under the same validated index before
copying a verified payload. Spilled objects require full reconstruction
on every read.

These medians cover individual requests. The paired comparison above
times batches of repeated reads. At depth 50 the two methods give
different absolute times, so use the paired rows for native comparisons.

| Format | Change | Read | µs | Repeat µs | Allocated B |
| --- | --- | --- | ---: | ---: | ---: |
| SHA-1 | First byte | First | 6,437.5 | 6,428.4 | 567,048 |
| SHA-1 | First byte | Second | 6,512.2 | 6,513.8 | 1,103,688 |
| SHA-1 | First byte | Repeated | 121.6 | 121.2 | 263,776 |
| SHA-1 | Middle byte | First | 3,785.2 | 3,794.0 | 567,584 |
| SHA-1 | Middle byte | Second | 4,121.2 | 4,123.7 | 1,104,248 |
| SHA-1 | Middle byte | Repeated | 42.2 | 41.0 | 263,776 |
| SHA-1 | Last byte | First | 1,152.9 | 1,146.7 | 567,184 |
| SHA-1 | Last byte | Second | 1,104.9 | 1,103.3 | 1,103,824 |
| SHA-1 | Last byte | Repeated | 39.6 | 38.2 | 263,776 |
| SHA-1 | Variable text | First | 6,071.9 | 6,065.9 | 568,888 |
| SHA-1 | Variable text | Second | 6,025.3 | 6,027.6 | 857,240 |
| SHA-1 | Variable text | Repeated | 107.5 | 105.3 | 263,784 |
| SHA-1 | 2 MiB spill | First | 14,253.8 | 13,705.2 | 40,192 |
| SHA-1 | 2 MiB spill | Second | 13,709.6 | 13,705.7 | 37,688 |
| SHA-1 | 2 MiB spill | Repeated | 13,700.6 | 13,681.9 | 37,688 |
| SHA-256 | First byte | First | 6,758.0 | 6,764.5 | 567,968 |
| SHA-256 | First byte | Second | 6,836.9 | 7,264.8 | 1,104,224 |
| SHA-256 | First byte | Repeated | 121.1 | 120.9 | 264,016 |
| SHA-256 | Middle byte | First | 3,961.9 | 3,959.7 | 568,504 |
| SHA-256 | Middle byte | Second | 4,310.0 | 4,293.2 | 1,104,784 |
| SHA-256 | Middle byte | Repeated | 41.1 | 41.2 | 264,016 |
| SHA-256 | Last byte | First | 1,185.4 | 1,179.2 | 568,104 |
| SHA-256 | Last byte | Second | 1,201.5 | 1,140.8 | 1,104,360 |
| SHA-256 | Last byte | Repeated | 38.8 | 39.1 | 264,016 |
| SHA-256 | Variable text | First | 6,380.8 | 6,375.5 | 569,808 |
| SHA-256 | Variable text | Second | 6,334.5 | 6,332.1 | 857,784 |
| SHA-256 | Variable text | Repeated | 106.8 | 107.4 | 264,024 |
| SHA-256 | 2 MiB spill | First | 14,208.9 | 14,189.1 | 40,608 |
| SHA-256 | 2 MiB spill | Second | 14,196.5 | 14,262.3 | 37,928 |
| SHA-256 | 2 MiB spill | Repeated | 14,198.3 | 14,798.6 | 37,928 |

For equal-length versions in memory, the reader can reuse the hash
state of a matching prefix of at least 1 KiB. It compares bytes against
the verified basis and hashes the remaining bytes for each version.
In the local SHA-1 profiles, cryptography occupied 85%, 70% and 14%
of sampled reconstruction time for first, middle and last byte edits.

### Path lookup order

The [repeated path fixture](#repeated-paths-across-changing-roots)
uses short paths charged at 512 B each. Its 1 MiB path cache holds
2,048 entries. A pass looks up the same path 2,049 times under one
root or once under each of 2,049 roots in order or shuffled. The mixed
case adds a lookup among 16 hot roots after each sequential lookup.
The switch case alternates between two disjoint sets of 2,048 roots
after two passes per set. The table separates the five passes after
a switch from the six immediate repeats. Use
`--large --filter subtree-access --samples 11`.

| SHA-1 access order | µs/pass | Repeat µs | Allocated B/pass |
| --- | ---: | ---: | ---: |
| One root | 142.2 | 152.9 | 0 |
| Sequential | 1,209.1 | 1,245.0 | 819,600 |
| Shuffled | 195.9 | 241.0 | 400 |
| Mixed | 1,697.1 | 1,801.7 | 819,600 |
| Switch sets | 33,005.4 | 32,904.9 | 5,841,752 |
| Repeat set | 225.8 | 269.5 | 0 |

A separate model replayed the same 11 passes after three warmups. It
counts path misses only. FIFO admits every miss, random chooses a
uniform victim, and selective FIFO admits a miss with probability 1/16
once full. The timings above use the production FIFO policy.

| Order | Lookups | FIFO misses | Random misses | Selective FIFO misses |
| --- | ---: | ---: | ---: | ---: |
| Single | 22,539 | 0 | 0 | 0 |
| Sequential | 22,539 | 22,539 | 23 | 11 |
| Shuffled | 22,539 | 19 | 15 | 11 |
| Mixed | 45,078 | 22,539 | 23 | 11 |
| Switch | 22,528 | 10,240 | 15,119 | 11,429 |

Both alternatives avoid most misses in a sequential scan one entry
over capacity. Both miss more often after a working set change.
The model excludes the cost of managing replacement and of reloading
trees and commits. Those costs also affect the measured switch times.

## Public repositories

These timings measure Lokad.Git on two complete repositories. Here
libgit2 is the source repository. Git supplies the expected results.
Each run reports medians of 11 requests. The walks and recursive
listings include opening the repository. Paths and blobs use an open
reader. The allocation column reports managed bytes for the first run.

| Repository and operation | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | ---: | ---: | ---: |
| libgit2, first parents | 22.84 | 23.36 | 11,128,976 |
| libgit2, all parents | 67.24 | 66.26 | 29,633,248 |
| libgit2, range of 243 commits | 46.59 | 46.02 | 6,130,392 |
| libgit2, 15,631 files | 19.29 | 16.78 | 13,881,656 |
| libgit2, 4,096 shuffled paths | 22.07 | 21.91 | 4,448,600 |
| libgit2, four blobs | 4.49 | 5.53 | 1,817,656 |
| GitHub Explore, first parents | 16.78 | 19.26 | 8,310,464 |
| GitHub Explore, all parents | 54.55 | 54.72 | 23,546,752 |
| GitHub Explore, range of 321 commits | 35.28 | 35.50 | 4,041,928 |
| GitHub Explore, 2,254 files | 5.94 | 6.07 | 4,417,912 |
| GitHub Explore, 2,254 shuffled paths | 3.54 | 3.50 | 1,544,448 |
| GitHub Explore, four blobs | 1.43 | 1.43 | 655,928 |

Across four additional runs of 11 requests on GitHub Explore,
first-parent medians ranged from 17.04 to 19.23 ms and all-parent
medians from 53.20 to 54.88 ms. Two runs of 29 requests gave
16.87 and 17.02 ms for first parents and 53.37 and 51.00 ms for all parents.
Those longer runs measured 35.38 and 36.44 ms for the 321-commit range
and 46.17 and 45.83 ms for the 243-commit range on libgit2.

The libgit2 history had 16,593 commits, 3,991 merges and a maximum
delta depth of 50. GitHub Explore had 11,282 commits, 4,956 merges
and a maximum depth of 27.

The [snapshot runner](../benchmarks/Lokad.Git.Workloads/README.md#opt-in-local-snapshots)
checked first-parent order and the full reachable set against Git.
For each range it opened a fresh repository and excluded the ancestor
100 first-parent steps behind the tip. It checked the count and set
of commit IDs, including commits brought in by merges. It also checked
every file's path, mode and ID, and shuffled lookups with seed 731204.
It verified the four largest distinct blobs up to 8 MiB each at the tip,
3,191,233 bytes combined for libgit2 and 647,622 for GitHub Explore.

## Reference, storage and concurrency costs

- A warm reference lookup compares the current packed-ref bytes on a
  newly opened handle. This detects same-size updates with preserved
  timestamps. If only direct IDs changed, the reader reuses verified
  names and copies the lookup table. Other edits require a full parse.
  In a local .NET 11 Linux trace, resolving `main` on 10,000 names made
  three link checks and four metadata probes on loose paths, then one
  link check, one open and two metadata checks on the packed table.
  Each lookup read 749,982 bytes for SHA-1 or 989,982 for SHA-256,
  even after an equal-length replacement. The reader compares up to
  128 KiB per read. On the benchmark VM it checks 256 bytes per
  iteration using four 512-bit vectors.
  On 100,000 refs, two .NET 11 processes measured 55 remote lookups
  each. Medians were 351 and 353 µs for SHA-1 and 510 and 535 µs for
  SHA-256.
- A 10,000-commit walk checked one pack index. The 64 shuffled raw reads
  across 64 packs checked 64 indexes. Each repeated miss scans the live
  pack directory. A Linux trace showed 64 metadata checks for 64 packs.
  With SHA-1, a miss allocated 1,936 B at 1, 8, 64 and 256 packs.
- The 3,000-path sequence exceeds the 2,048-entry path cache. A bounded
  index on the validated directory lets Lokad.Git search for each name.
  libgit2 looks up the tree from the commit on every query.

### Keeping multiple repositories open

Each repository had 10,000 packed refs and a distinct `main` ID.
One pass looked up `main` once per repository. Retained bytes give
the change in the live managed heap after full collections before open
and after all first lookups. Process handle counts stayed constant.
Use `--large --filter refs-resident-1 --samples 11`, changing the suffix
in a fresh process for each row.

| Format | Repositories | Retained B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1 | 3,400,552 | 0.052 | 0.048 | 2,528 |
| SHA-1 | 8 | 27,233,760 | 0.421 | 0.426 | 20,224 |
| SHA-1 | 32 | 108,947,616 | 2.849 | 2.909 | 80,896 |
| SHA-256 | 1 | 3,644,928 | 0.062 | 0.064 | 2,528 |
| SHA-256 | 8 | 29,155,232 | 0.514 | 0.520 | 20,224 |
| SHA-256 | 32 | 116,633,504 | 4.083 | 3.884 | 80,896 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 149,275 reads/s, about 3.3 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 45,799 | 46,054 | 21.6 | 21.9 | 28.7 | 4,368 |
| Shared | Disjoint | 2 | 90,095 | 90,126 | 21.4 | 22.1 | 29.0 | 4,368 |
| Shared | Disjoint | 4 | 149,275 | 153,012 | 23.4 | 27.3 | 31.9 | 4,368 |
| Shared | Same | 1 | 43,266 | 43,358 | 21.4 | 28.1 | 31.2 | 4,368 |
| Shared | Same | 2 | 90,179 | 89,833 | 21.2 | 22.2 | 27.8 | 4,368 |
| Shared | Same | 4 | 158,081 | 154,167 | 24.0 | 26.8 | 31.4 | 4,368 |
| Per worker | Disjoint | 1 | 41,747 | 41,794 | 23.6 | 28.9 | 34.9 | 4,368 |
| Per worker | Disjoint | 2 | 83,350 | 89,863 | 23.0 | 24.9 | 30.8 | 4,368 |
| Per worker | Disjoint | 4 | 156,113 | 141,370 | 22.9 | 26.3 | 30.7 | 4,368 |
| Per worker | Same | 1 | 46,455 | 46,382 | 21.3 | 21.6 | 27.2 | 4,368 |
| Per worker | Same | 2 | 90,508 | 90,692 | 21.2 | 21.9 | 27.5 | 4,368 |
| Per worker | Same | 4 | 159,559 | 153,829 | 23.6 | 27.1 | 30.9 | 4,368 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 37.4 | 45.8 | 113.2 | 2,528 | 52 / 52 |
| Verify a raw commit during repack | 17.9 | 21.2 | 35.6 | 2,240 | 54 / 54 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reconstructs text through eight mixed deltas. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,100.4 | 1,089.7 | 7,128 | 75.1 |
| Depth eight | 505.7 | 508.4 | 38,056 | 110.5 |

Three workers kept reading the whole blob as a controller cancelled
a fourth read after a 1 ms delay from its start signal. Latency runs
from calling `Cancel` to catching the exception. Each process issued
1,200 requests. Successful completions were checked and excluded from
the percentiles. Allocations cover the fourth read through cancellation.

| Format | Cancelled | p50 µs | p95 µs | p99 µs | Median B | Repeat cancelled | Repeat p50 µs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,200 | 226.8 | 254.3 | 338.3 | 4,216 | 1,200 | 230.6 |
| SHA-256 | 1,200 | 219.2 | 234.4 | 243.2 | 4,456 | 1,200 | 232.0 |

Use `--parallel --large` with `--samples 100` for `concurrent-spill`
and `concurrent-delta`, or `--samples 1200` for `concurrent-cancel`.
Run each filter in its own process.

### Lock contention and temporary files

Separate .NET 11 SHA-1 EventPipe traces on local Linux included startup
and warmup. With four workers each reading a 2 MiB blob 256 times, the
runtime recorded three waits in `PackStore.GetIndex` totalling 19.3 ms
and six in `PackIndexCache.Candidate` totalling 1.3 ms. All nine began
within the first 210 ms of a 2.15 s process. No managed lock waits
were recorded during 200,000 disjoint 2 KiB reads on a shared reader,
or during 25,600 lookups concurrent with packed-ref replacement.
These events exclude file I/O waits and spinning.

For scratch usage, a separate local sampler counted files and their
logical lengths in a dedicated temporary directory. Four simultaneous
2 MiB raw reads reached four files and 8 MiB. Four depth-eight delta
reads reached eight files and 16 MiB. Each worker can hold its basis
and the next version at once. These are observed peaks. The directory
was empty after each run, including cancellation, for both hashes.

## Scope and reproduction

On 16–18 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
with four AMD EPYC 9V45 vCPUs, 16 GB of RAM and ext4 storage. The
[paired suite](../benchmarks/libgit2/README.md) ran on CPU 2 under the
VM's benchmark locks. The CPU set for workers was 0–3. The controlled
runs used .NET 11.0.0, workstation GC, background GC and tiering disabled,
GCC 13.3 and libgit2 1.9.7 with its default SHA-1 verification. The
[managed scenarios](../benchmarks/Lokad.Git.Workloads/README.md) also ran
on .NET 10.0.15 and exercised SHA-256. The native adapter is SHA-1 only.

All 110 paired cases come from the same two full runs. Both used the
same pack bytes. Two additional processes checked all 15 two-dot
ranges, the full history with merges, its topological order, the
100-commit limit and the first-parent walks. Two further processes
repeated 21 cases, including those near the limit or with wide spreads.
All 21 stayed on the same side of the limit in both repeats.
Each release seed ran four times alongside the reader comparisons
and twelve more times separately.

Five load samples before and after each paired run showed at most
0.50% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.08% busy each, with no reported steal time.
A separate check after the full suite recorded one second at 18.05%
busy. A further five-second check showed no load.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 9.242 and 8.640 for fixed blocks, 22.295 and 21.772
for dynamic blocks without delta search and 25.196 and 24.841 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
