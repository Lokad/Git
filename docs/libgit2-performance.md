# Reader performance against libgit2

In **84 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. All 15 short ranges ran faster than
libgit2. The largest gap was a lookup of a fully qualified branch among
ten references. It took 2.122 and 2.111 times the native time.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30 ms and libgit2 took 0.33 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 14.98 ms with Lokad.Git and 24.81 ms with libgit2.
Selecting the last 100 by two-dot range took 0.18 ms and 0.32 ms respectively.

Reference lookups accounted for 22 of the 26 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 28 | 28 | None |
| Git repacks | 6 | 6 | None |
| References | 6 | 28 | All except misses, cached lookups by commit ID and paired commit reads |
| History | 17 | 17 | None |
| Storage | 6 | 6 | None |
| Trees | 8 | 8 | None |
| Blobs | 13 | 17 | Raw reads of the three 4 KiB chains and a fresh open of the mixed 32-delta chain |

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
| Open loose repository | 17.062 | 28.909 | 0.590 | 0.589–0.594 | 0.593 | 6,776 |
| Open packed repository | 23.945 | 29.014 | 0.826 | 0.823–0.858 | 0.832 | 8,560 |
| Loose release, independent, warm | 32.177 | 34.901 | 0.922 | 0.917–0.925 | 0.920 | 4,112 |
| Packed release, independent, warm | 23.129 | 21.603 | 1.072 | 1.067–1.074 | 1.067 | 2,624 |
| Packed release, paired, warm | 15.821 | 21.490 | 0.736 | 0.734–0.739 | 0.742 | 2,624 |
| Short branch, 10,000 refs, warm | 9.952 | 8.691 | 1.144 | 1.136–1.150 | 1.148 | 0 |
| 1,000 commits, first-parent walk, warm | 28.307 | 28.422 | 0.996 | 0.995–1.022 | 0.996 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,091.539 | 2,138.432 | 0.508 | 0.494–0.518 | 0.498 | 1,280,705 |
| Same IDs, Git level 1, fresh | 1,081.508 | 2,131.747 | 0.508 | 0.501–0.517 | 0.497 | 1,280,704 |
| Same IDs, Git default without deltas, fresh | 1,727.860 | 3,238.300 | 0.534 | 0.527–0.541 | 0.525 | 1,280,705 |
| Same IDs, Git default with delta search, fresh | 1,730.322 | 3,239.968 | 0.534 | 0.528–0.536 | 0.529 | 1,280,705 |
| 10,000 commits with merges, fresh | 14,978.256 | 24,806.240 | 0.604 | 0.562–0.627 | 0.530 | 14,119,799 |
| First 100 in time order, fresh | 689.147 | 23,549.460 | 0.029 | 0.029–0.029 | 0.039 | 1,479,463 |
| Full topological walk, fresh | 14,990.500 | 24,385.820 | 0.622 | 0.609–0.628 | 0.579 | 15,669,016 |
| Range of 100, 1,000 commits with merges, fresh | 163.337 | 317.143 | 0.515 | 0.513–0.518 | 0.513 | 178,794 |
| Range of 100, 10,000 commits with merges, fresh | 180.000 | 323.074 | 0.558 | 0.556–0.558 | 0.554 | 177,018 |
| Range of 100, 20,000 commits with merges, fresh | 255.940 | 335.432 | 0.763 | 0.757–0.770 | 0.765 | 179,186 |
| Range of 100, 25,000 commits with merges, fresh | 257.696 | 322.998 | 0.798 | 0.794–0.807 | 0.801 | 180,098 |
| Range of 100, 100,000 commits with merges, fresh | 300.949 | 331.252 | 0.909 | 0.900–0.936 | 0.910 | 179,770 |
| Range of 100, 10,000 commits, newest first, fresh | 180.978 | 322.535 | 0.562 | 0.558–0.568 | 0.558 | 177,018 |
| Range of 100, 10,000 commits, grouped by type, fresh | 180.113 | 326.410 | 0.552 | 0.548–0.554 | 0.558 | 177,019 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 269.830 | 326.440 | 0.820 | 0.810–0.840 | 0.840 | 177,018 |
| Range of 100, 10,000 commits, shuffled, fresh | 271.682 | 331.936 | 0.818 | 0.812–0.833 | 0.788 | 177,018 |
| Range of 100, 10,000 commits, long fork, fresh | 189.242 | 327.839 | 0.576 | 0.575–0.590 | 0.557 | 176,138 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 170.390 | 350.524 | 0.485 | 0.484–0.489 | 0.486 | 176,138 |
| Range of 100, 10,000 commits, Git level 1, fresh | 181.354 | 333.762 | 0.544 | 0.540–0.546 | 0.542 | 177,018 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 251.152 | 458.893 | 0.547 | 0.545–0.553 | 0.546 | 177,018 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 369.050 | 531.616 | 0.697 | 0.688–0.703 | 0.699 | 326,476 |
| 64 raw reads across 64 packs, warm | 624.277 | 687.817 | 0.907 | 0.904–0.912 | 0.917 | 204,290 |
| Absent ID in 64 packs, warm | 58.295 | 64.652 | 0.900 | 0.877–0.903 | 0.894 | 1,960 |
| Path 32 directories deep, fresh | 108.305 | 106.710 | 1.015 | 1.007–1.021 | 1.017 | 167,596 |
| Last of 10,000 files, fresh | 1,269.803 | 1,479.415 | 0.858 | 0.835–0.861 | 0.913 | 863,395 |
| 3,000 shuffled paths, warm | 1,694.691 | 4,170,492.900 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.051 | 3,177.450 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,347.249 | 3,198.078 | 0.421 | 0.420–0.423 | 0.376 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,138.735 | 3,875.142 | 0.553 | 0.549–0.558 | 0.457 | 2,700,760 |
| 4 KiB packed blob, warm | 0.171 | 7.304 | 0.023 | 0.023–0.024 | 0.024 | 4,184 |
| 4 KiB packed blob, fresh | 42.289 | 70.279 | 0.601 | 0.593–0.603 | 0.599 | 19,440 |
| 8 MiB loose blob, warm | 19,732.400 | 22,668.760 | 0.873 | 0.862–0.879 | 0.882 | 10,200 |
| 512 KiB text, verified, warm | 506.633 | 1,081.297 | 0.469 | 0.467–0.472 | 0.349 | 525,962 |
| 512 KiB random bytes, verified, warm | 1,415.634 | 2,073.279 | 0.684 | 0.681–0.700 | 0.629 | 525,962 |
| 64 MiB text, verified, warm | 86,159.400 | 171,805.800 | 0.496 | 0.494–0.505 | 0.499 | 2,152 |
| 32 mixed deltas, fresh | 130.118 | 85.537 | 1.517 | 1.461–1.548 | 1.501 | 45,913 |
| 8 mixed deltas, 256 KiB, verified, warm | 30.513 | 345.135 | 0.088 | 0.088–0.089 | 0.074 | 263,307 |
| 50 mixed deltas, 256 KiB text, verified, warm | 30.324 | 346.665 | 0.087 | 0.087–0.090 | 0.076 | 263,315 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 45.640 | 351.480 | 0.130 | 0.128–0.131 | 0.117 | 263,307 |
| 8 mixed deltas, 2 MiB, verified, warm | 2,529.238 | 4,708.027 | 0.537 | 0.536–0.540 | 0.413 | 2,016 |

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
| `loose-Commit-warm` | 0.026 | 0.030 | 0.867 | 0.863–0.872 | 0.821 | 0 |
| `loose-Diff-warm` | 1.186 | 6.119 | 0.194 | 0.193–0.195 | 0.220 | 1,960 |
| `loose-Release-fresh` | 131.528 | 144.457 | 0.910 | 0.902–0.912 | 0.905 | 69,745 |
| `loose-ReleasePair-warm` | 26.795 | 35.122 | 0.765 | 0.755–0.768 | 0.770 | 3,792 |
| `loose-ReleasePair-fresh` | 125.033 | 143.740 | 0.870 | 0.863–0.877 | 0.873 | 69,385 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.829 | 0.828–0.835 | 0.819 | 0 |
| `packed-Diff-warm` | 1.181 | 6.182 | 0.191 | 0.190–0.192 | 0.217 | 1,960 |
| `packed-Release-fresh` | 88.336 | 112.697 | 0.784 | 0.782–0.796 | 0.787 | 30,081 |
| `packed-ReleasePair-fresh` | 77.396 | 112.658 | 0.686 | 0.677–0.689 | 0.690 | 29,793 |
| `wide-Find-warm` | 0.088 | 120.603 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.105 | 1.102 | 0.095 | 0.095–0.096 | 0.093 | 0 |
| `history-Diff-warm` | 121.448 | 299.085 | 0.406 | 0.404–0.408 | 0.472 | 1,336 |
| `wide-Find-fresh` | 185.199 | 198.300 | 0.936 | 0.927–0.939 | 0.932 | 183,149 |
| `history-Diff-fresh` | 383.008 | 421.933 | 0.909 | 0.904–0.923 | 0.947 | 224,886 |
| `Loose4MiB-Blob-warm` | 9,733.575 | 11,232.209 | 0.864 | 0.863–0.876 | 0.876 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.173 | 5.852 | 0.030 | 0.029–0.030 | 0.031 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.791 | 84.072 | 0.876 | 0.873–0.885 | 0.871 | 47,649 |
| `refs10-branch-Reference-warm` | 10.003 | 8.348 | 1.198 | 1.192–1.215 | 1.192 | 0 |
| `refs10-branch-Resolve-warm` | 10.053 | 8.578 | 1.172 | 1.163–1.176 | 1.172 | 96 |
| `refs10-tag-Reference-warm` | 9.914 | 5.538 | 1.791 | 1.788–1.826 | 1.778 | 0 |
| `refs10-tag-Resolve-warm` | 10.010 | 5.792 | 1.728 | 1.723–1.746 | 1.723 | 64 |
| `refs10-full-branch-Reference-warm` | 5.979 | 2.818 | 2.122 | 2.118–2.130 | 2.111 | 0 |
| `refs10-full-branch-Resolve-warm` | 6.111 | 3.041 | 2.008 | 2.003–2.044 | 1.999 | 96 |
| `refs10-full-tag-Reference-warm` | 5.984 | 2.841 | 2.108 | 2.102–2.127 | 2.100 | 0 |
| `refs10-full-tag-Resolve-warm` | 6.148 | 3.123 | 1.999 | 1.957–2.046 | 1.998 | 96 |
| `refs10-override-Reference-warm` | 16.242 | 10.408 | 1.562 | 1.559–1.574 | 1.558 | 424 |
| `refs10-override-Resolve-warm` | 16.320 | 10.575 | 1.543 | 1.540–1.585 | 1.545 | 520 |
| `refs10-miss-Reference-warm` | 9.890 | 13.625 | 0.726 | 0.714–0.729 | 0.726 | 0 |
| `refs10-Commit-warm` | 0.025 | 0.031 | 0.817 | 0.810–0.823 | 0.867 | 0 |
| `refs10-Endpoints-warm` | 20.187 | 14.418 | 1.400 | 1.398–1.402 | 1.393 | 160 |
| `refs10-EndpointPair-warm` | 13.278 | 14.570 | 0.912 | 0.884–0.928 | 0.917 | 160 |
| `refs10000-branch-Resolve-warm` | 10.002 | 8.888 | 1.126 | 1.122–1.135 | 1.141 | 96 |
| `refs10000-tag-Reference-warm` | 9.867 | 5.807 | 1.700 | 1.698–1.745 | 1.706 | 0 |
| `refs10000-tag-Resolve-warm` | 10.225 | 6.078 | 1.661 | 1.598–1.765 | 1.653 | 64 |
| `refs10000-full-branch-Reference-warm` | 5.991 | 2.950 | 2.031 | 2.028–2.045 | 2.033 | 0 |
| `refs10000-full-branch-Resolve-warm` | 6.166 | 3.189 | 1.934 | 1.919–1.946 | 1.925 | 96 |
| `refs10000-full-tag-Reference-warm` | 5.966 | 2.968 | 2.011 | 2.004–2.025 | 2.014 | 0 |
| `refs10000-full-tag-Resolve-warm` | 6.125 | 3.227 | 1.900 | 1.896–1.924 | 1.910 | 96 |
| `refs10000-override-Reference-warm` | 16.286 | 10.729 | 1.519 | 1.515–1.580 | 1.539 | 424 |
| `refs10000-override-Resolve-warm` | 16.494 | 10.912 | 1.509 | 1.485–1.536 | 1.509 | 520 |
| `refs10000-miss-Reference-warm` | 9.843 | 14.307 | 0.688 | 0.681–0.690 | 0.699 | 0 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.820 | 0.818–0.826 | 0.866 | 0 |
| `refs10000-Endpoints-warm` | 20.198 | 15.179 | 1.328 | 1.323–1.362 | 1.343 | 160 |
| `refs10000-EndpointPair-warm` | 13.222 | 15.065 | 0.880 | 0.874–0.920 | 0.883 | 160 |
| `linear10000-History-fresh` | 14,389.933 | 24,278.900 | 0.593 | 0.559–0.609 | 0.566 | 14,031,799 |
| `linear10000-100-History-fresh` | 675.814 | 23,376.620 | 0.029 | 0.028–0.030 | 0.040 | 1,478,554 |
| `linear10000-Range-fresh` | 178.448 | 323.119 | 0.552 | 0.547–0.556 | 0.551 | 176,050 |
| `packs1-RawSeries-warm` | 609.077 | 555.637 | 1.096 | 1.091–1.102 | 1.088 | 204,291 |
| `packs1-Missing-warm` | 10.029 | 9.893 | 1.014 | 0.999–1.015 | 1.020 | 1,960 |
| `packs8-RawSeries-warm` | 605.690 | 574.044 | 1.055 | 1.054–1.075 | 1.049 | 204,290 |
| `packs8-Missing-warm` | 15.092 | 15.195 | 0.993 | 0.992–1.007 | 0.994 | 1,960 |
| `text64k-RawSeries-warm` | 50.575 | 122.776 | 0.412 | 0.404–0.413 | 0.415 | 67,138 |
| `entropy64k-RawSeries-warm` | 169.590 | 254.892 | 0.667 | 0.654–0.671 | 0.664 | 67,138 |
| `looseEntropy2m-RawSeries-warm` | 6,690.344 | 8,483.807 | 0.789 | 0.788–0.797 | 0.669 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,732.461 | 8,402.400 | 0.802 | 0.801–0.808 | 0.800 | 6,272 |
| `ofs1-RawSeries-warm` | 8.024 | 5.542 | 1.446 | 1.418–1.450 | 1.437 | 5,240 |
| `ofs1-Blob-fresh` | 46.708 | 71.636 | 0.652 | 0.650–0.653 | 0.648 | 24,977 |
| `ofs8-RawSeries-warm` | 7.984 | 5.567 | 1.433 | 1.430–1.439 | 1.431 | 5,240 |
| `ofs8-Blob-fresh` | 65.813 | 75.898 | 0.874 | 0.855–0.885 | 0.873 | 29,737 |
| `mixed32-RawSeries-warm` | 8.308 | 6.097 | 1.369 | 1.328–1.393 | 1.392 | 5,240 |
| `tree10000-first-Find-fresh` | 1,277.667 | 1,475.675 | 0.863 | 0.855–0.874 | 0.908 | 863,396 |
| `tree10000-middle-Find-fresh` | 1,272.809 | 1,478.473 | 0.860 | 0.843–0.867 | 0.915 | 863,396 |
| `tree10000-MissingPath-warm` | 0.347 | 1,386.468 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–26.0 ns with Lokad.Git
and 29.9–30.6 ns with libgit2 across the two full runs. Two further runs
measured 24.8–25.9 ns and 29.9–30.3 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.3 and 28.8 µs with Lokad.Git and 28.4 and 28.9 µs with
libgit2. Two additional processes measured ratios of 0.990 and 0.985.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.487 and 0.496 at level 1, 0.533 and 0.532 at default
compression without delta search and 0.528 and 0.535 with delta search.

A missing name among ten references gave ratios of 0.726 and 0.726.
Two extra runs put it at 0.721 and 0.723. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 2.016 and 2.031 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.559 and 0.554 times libgit2's time on the linear graph
and 0.562 and 0.555 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.911 and 0.906.

In the separate 59-case repeats, the ratios for 100,000 commits
were 0.913 and 0.906. Lokad.Git took 0.30 ms across those two processes.
The 20,000-commit case gave ratios of 0.763 and 0.763.

A warm `OpenBlob` can copy cached bytes into a private stream for blobs
up to 64 KiB. `ReadObject` reopens the pack. For whole blobs up to
8 KiB, a 1 MiB cache can reuse previously verified payloads when the
full ID and all encoded bytes match. A short fingerprint is only a
hint to admit a blob after repeated reads.

For a delta chain the reader verifies every intermediate version.
It can retain one chain spanning up to 1 MiB under the same validated
index. It compares all current encoded bytes before reusing a result.
The separate 1 MiB payload budget can hold a compressed copy for a
spill up to 8 MiB. Each such read hashes the restored object again.
See [first, second and repeated reads](#edit-position-in-a-delta-chain)
for the cost of populating this cache. The native reader uses
`git_odb_read` with libgit2's normal cache. For payloads over 1 MiB,
Lokad.Git stores the snapshot in a temporary file. The allocation column
excludes that file and the reusable output buffer. The 64 MiB verified
copy delivered 743 MiB/s with Lokad.Git and 373 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 2.5 and 2.5 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 0.537 and 0.413.
Additional runs measured 0.534 and 0.415 for the spill and 0.359 and 0.342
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
| First report, 1 | 172.7 | 230.9 | 0.765 | 0.708–0.823 | 0.735 | 46,520 |
| Later updates, 7 | 178.0 | 186.8 | 0.962 | 0.915–0.977 | 0.936 | 45,328 |
| Unchanged tips, 56 | 69.9 | 109.3 | 0.650 | 0.624–0.652 | 0.637 | 12,688 |
| All updates including first, 8 | 177.6 | 192.7 | 0.925 | 0.893–0.947 | 0.902 | 45,477 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.73–0.77 on first reports,
0.927–0.962 on later updates and 0.622–0.650 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.73–0.78 times libgit2's time. Ratios were 0.926–0.950
for later updates and 0.626–0.641 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 172–174 µs with seed 1729 and 171–174 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.894–0.925.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.27 | 7.65 | 0.690 | 1,074,344 |
| 731204 | 5.28 | 7.67 | 0.689 | 1,074,336 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 210 µs across the seven later updates.
.NET 10 took 0.2 ms and 221 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable refs without a header | 36.5 | 37.8 | 248 |
| Same lookup after replacing one ID | 299.9 | 298.7 | 1,033,520 |
| 256 shuffled raw reads, 256 packs | 7,583.1 | 7,221.4 | 942,080 |
| Absent ID in those packs | 643.2 | 613.8 | 1,936 |
| Initialize a bare repository | 10,423.4 | 9,097.4 | 21,776 |
| Initialize a working repository | 10,138.4 | 9,786.7 | 22,664 |
| Write a new 4 KiB blob | 4,076.2 | 3,767.2 | 6,680 |
| Write a new 2 MiB blob | 34,013.4 | 33,942.1 | 6,680 |
| Replace two remote URLs | 3,972.3 | 3,791.6 | 22,896 |

The move fixture contains 64 exact moves, 32 edited moves and 32
replacements. The similarity pass scores 4,096 pairs. The reference rows use
55 requests per process. Publication happens outside the timer and
preserves length and timestamp.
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
| SHA-1 | 65,534 | 1.833 | 1.840 | 2,894,104 |
| SHA-1 | 65,535 | 1.038 | 1.045 | 2,894,152 |
| SHA-1 | 65,536 | 1.194 | 1.189 | 2,196,720 |
| SHA-256 | 65,534 | 1.744 | 1.722 | 3,681,528 |
| SHA-256 | 65,535 | 1.513 | 1.506 | 3,681,360 |
| SHA-256 | 65,536 | 1.660 | 1.664 | 2,983,944 |

Four further runs of 101 requests per size put the 65,536-object
medians at 1.182–1.251 ms for SHA-1 and 1.657–1.716 ms for SHA-256.
At 65,535 objects the SHA-256 median varied with the run length.
It was 2.516–2.587 ms across the longer runs. That difference also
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
| Start process and read a file | 172.238 | 173.767 | 43,872 |
| Confirm an ancestor | 2.585 | 2.654 | 3,366,816 |
| Rule out an unrelated root | 2.509 | 2.564 | 3,367,608 |
| Find both merge bases | 2.577 | 2.618 | 3,690,536 |
| Walk the symmetric difference | 2.636 | 2.706 | 4,092,560 |
| Read the first commit | 0.087 | 0.091 | 127,960 |
| Walk in time order | 2.537 | 2.563 | 3,447,344 |
| Walk in topological order | 2.586 | 2.665 | 3,771,464 |
| Walk to a shallow boundary | 1.396 | 1.423 | 1,891,240 |
| Stop at the first recursive file | 0.202 | 0.191 | 250,976 |
| Find the last shared file across 128 roots | 0.693 | 0.665 | 619,928 |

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
| Lightweight | Increasing, fresh | 1,937.3 | 1,934.3 | 1,537,864 |
| Lightweight | Increasing, warm | 1,388.8 | 1,364.7 | 969,008 |
| Lightweight | Skewed, fresh | 1,445.9 | 1,434.7 | 1,537,752 |
| Lightweight | Skewed, warm | 1,131.0 | 1,134.7 | 968,472 |
| Lightweight and two annotations | Increasing, fresh | 1,436.1 | 1,480.9 | 1,544,800 |
| Lightweight and two annotations | Increasing, warm | 1,133.3 | 1,180.9 | 969,360 |
| Lightweight and two annotations | Skewed, fresh | 1,427.0 | 1,465.6 | 1,544,656 |
| Lightweight and two annotations | Skewed, warm | 1,124.4 | 1,174.4 | 968,824 |

### Pack index capacity

One open reader copied one eight-byte blob per pack in directory order.
Each pack contains 60,000 blobs. The working set includes each index
and its reverse map. Once it exceeds the 256 MiB budget, a pass has to
reload and validate evicted indexes. The final pass for each
hash format adds one lookup after each probe, rotating over four packs.
Each column reports the median of 11 passes in a separate process
(`--large --filter capacity --samples 11`).

Each lookup checks index metadata and reopens the pack. Above capacity,
up to 64 successful searches can supply a path for a repeated ID after
index eviction. The reader reloads and validates evicted indexes. A stale
path falls back to directory enumeration.

| Format | Packs | Reads | Working set B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 96 | 96 | 253,542,912 | 2.586 | 2.639 | 114,584 |
| SHA-1 | 104 | 104 | 274,671,488 | 18.505 | 18.672 | 23,894,448 |
| SHA-1 | 104 | 208 | 274,671,488 | 20.540 | 20.827 | 24,015,088 |
| SHA-256 | 76 | 76 | 255,443,296 | 1.975 | 1.967 | 99,320 |
| SHA-256 | 82 | 82 | 275,609,872 | 21.252 | 21.111 | 26,996,072 |
| SHA-256 | 82 | 164 | 275,609,872 | 17.682 | 17.575 | 27,099,064 |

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
and 75,000 objects in one pack. The default walk stops at the excluded tip. Git verified the ordered
IDs outside the timings. Use `--git --large --filter 'range-depth-*'`.

| Format | Commits | .NET 10 ms | Repeat ms | Allocated B | .NET 11 ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,000 | 0.25 | 0.25 | 178,792 | 0.24 | 0.24 | 178,736 |
| SHA-1 | 10,000 | 0.18 | 0.18 | 177,016 | 0.18 | 0.18 | 176,960 |
| SHA-1 | 20,000 | 0.33 | 0.33 | 179,184 | 0.33 | 0.32 | 179,128 |
| SHA-1 | 25,000 | 0.26 | 0.26 | 180,096 | 0.25 | 0.27 | 180,040 |
| SHA-1 | 100,000 | 0.30 | 0.30 | 179,768 | 0.30 | 0.30 | 179,712 |
| SHA-256 | 1,000 | 0.27 | 0.26 | 184,672 | 0.25 | 0.25 | 184,616 |
| SHA-256 | 10,000 | 0.20 | 0.20 | 182,896 | 0.19 | 0.19 | 182,840 |
| SHA-256 | 20,000 | 0.28 | 0.27 | 185,064 | 0.25 | 0.27 | 185,008 |
| SHA-256 | 25,000 | 0.28 | 0.28 | 185,976 | 0.34 | 0.34 | 185,920 |
| SHA-256 | 100,000 | 0.37 | 0.35 | 185,648 | 0.35 | 0.35 | 185,592 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 157.40 | 156.99 | 130,023,184 |
| SHA-256 | 168.76 | 172.25 | 138,862,848 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 165.74 and
165.69 ms over 13 full walks each. The first allocated 138,862,848 bytes per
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
| SHA-1 | Newest first | 0.18 | 0.18 | 177,016 | 0.18 | 0.18 | 176,960 |
| SHA-1 | Grouped by type | 0.18 | 0.18 | 177,016 | 0.18 | 0.18 | 176,960 |
| SHA-1 | Even and odd halves | 0.26 | 0.26 | 177,016 | 0.26 | 0.26 | 176,960 |
| SHA-1 | Shuffled | 0.26 | 0.26 | 177,016 | 0.26 | 0.26 | 176,960 |
| SHA-1 | Long fork | 0.18 | 0.18 | 176,136 | 0.18 | 0.18 | 176,080 |
| SHA-1 | Long fork in two packs | 0.17 | 0.18 | 176,136 | 0.17 | 0.17 | 176,080 |
| SHA-256 | Newest first | 0.27 | 0.27 | 182,896 | 0.27 | 0.27 | 182,840 |
| SHA-256 | Grouped by type | 0.20 | 0.20 | 182,896 | 0.19 | 0.19 | 182,840 |
| SHA-256 | Even and odd halves | 0.29 | 0.28 | 182,896 | 0.27 | 0.28 | 182,840 |
| SHA-256 | Shuffled | 0.28 | 0.27 | 182,896 | 0.27 | 0.27 | 182,840 |
| SHA-256 | Long fork | 0.20 | 0.20 | 181,776 | 0.19 | 0.19 | 181,720 |
| SHA-256 | Long fork in two packs | 0.19 | 0.19 | 181,776 | 0.18 | 0.18 | 181,720 |

The following pack read counts describe **full verification**. On a
two-parent merge, the reader visits the sibling before following a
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
| 15,200 | 4,164,005 | 49 | 257 | 5.18 | 6.08 | 2,207,584 |
| 15,400 | 4,219,271 | 49 | 15,348 | 5.27 | 9.59 | 2,239,376 |
| 25,000 | 6,869,712 | 70 | 24,951 | 7.79 | 16.46 | 3,166,480 |
| 100,000 | 27,577,627 | 230 | 99,947 | 33.44 | 79.95 | 11,041,680 |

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
Two independent repeats gave ratios of 0.548 and 0.548 for fixed
blocks, 0.559 and 0.550 for dynamic blocks and 0.703 and 0.698
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.26 | 0.26 | 177,016 |
| .NET 10 | SHA-1 | Dynamic | 0.26 | 0.28 | 177,016 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.26 | 176,960 |
| .NET 11 | SHA-1 | Dynamic | 0.25 | 0.26 | 176,960 |
| .NET 10 | SHA-256 | Fixed | 0.28 | 0.28 | 182,896 |
| .NET 10 | SHA-256 | Dynamic | 0.29 | 0.28 | 182,896 |
| .NET 11 | SHA-256 | Fixed | 0.28 | 0.27 | 182,840 |
| .NET 11 | SHA-256 | Dynamic | 0.28 | 0.27 | 182,840 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
0.18 and 0.18 ms for fixed blocks, 0.25 and 0.25 ms for dynamic blocks.

### Full verification of excluded commits

The following profiles and memory measurements cover the full traversal
used with `FullVerification` enabled. On AVX2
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

On AVX2 the reader checks hexadecimal IDs in commit and tag headers
with two 32-byte loads. They cover all 64 digits of a SHA-256 ID.
For SHA-1 they overlap by 24 digits. The reader rejects non-hex
digits and all-zero IDs and decodes each pair of digits directly
into the corresponding byte of the ID. A tree ID in an excluded
commit needs only validation.

On AVX2 the reader computes Adler-32 in groups of 32 bytes. It
masks out any overlap in the first group so each byte contributes
once. We timed just the checksums of the 100,000 commit payloads
(33,658,491 bytes) in memory on .NET 11. Two processes each ran 67
passes. Medians were 1.05 and 1.07 ms on one VM core and 1.62 and 1.69 ms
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
oldest first, the peaks were 54.3 and 55.7 MiB. These
are medians over 11 local Linux processes per layout and hash format.
Each process opened four fresh readers in sequence and checked all
100 returned IDs against Git on every request.

### Cost of checking ancestry

For a short two-dot range in time order, Lokad.Git checks the excluded
tip and walks from the included tip. If every path reaches the excluded
tip, no visited descendant can also be its ancestor. The reader buffers
up to 1,024 results within an estimated 12 MiB before yielding the first
commit. Another root, shallow boundaries, five older commits or a buffer
limit triggers the full traversal. Clock skew can cause extra work
without changing the answer.

For a fresh range the reader can search a pack index by name and
check only the entries it uses. It checks the header, fan-out table
and pack trailer, then verifies each compressed entry against its
CRC and each decoded object against its full ID. For offset deltas
this includes every base. A miss or unsupported encoding falls back
to the general pack reader. Full verification checks the index
checksum and constructs a complete reverse map of entry boundaries.

The range reader rents up to 4 MiB to fetch CRCs and offsets together.
It includes the name table if that table fits in 1 MiB. Otherwise it
searches names in 1 KiB windows. If the columns exceed the budget
the reader fetches individual CRCs and offsets. These buffers return
to the pool on exit. The allocation columns measure managed allocations
after warmup and exclude rentals satisfied by the pool.

A separate local check ran the first query in a new process on
.NET 10 and 11, with SHA-1 and SHA-256. At 524,288 objects the offset
and CRC columns occupy 4 MiB. The first query allocated 4.40–4.42 MB
including the buffer. At 524,289 objects individual reads kept this to
0.21–0.22 MB. Both modes also matched Git at the name table boundary
of 52,428 and 52,429 SHA-1 objects and 32,768 and 32,769 SHA-256
objects. Each pack held 101 commits, one tree and distinct blobs.
Git checked each pack and the 100 returned commit IDs.

Libgit2 walks both sides in date order. It can stop after five consecutive
steps with only excluded commits pending and its date checks satisfied.
A separate local libgit2 1.9.7 object database callback counted 106
distinct requested IDs on the merge graphs from 1,000 through 100,000
commits, 107 on linear histories and 108 on the fork and split layouts.
All three Git repacks used 106. The callback let the normal backend
serve each request. Git checked the ordered answers. No counter ran
in the timed processes.

On the 100,000-commit graph, the default walk needs 101 commits.
With `RepositoryOptions.FullVerification` enabled, it checks all
100,000, including missing or corrupt ancestors behind the excluded
tip. The full walk took 26.07–27.37 ms, or 261–274 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 19 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `merge100000-Range-fresh` | 0.909 | 0.910 | 78.778 | 82.947 | 10,697,253 |
| `compression-standard-Range-fresh` | 0.697 | 0.699 | 24.694 | 25.084 | 5,168,623 |
| `compression-default-Range-fresh` | 0.547 | 0.546 | 21.708 | 22.257 | 1,518,971 |
| `merge25000-Range-fresh` | 0.798 | 0.801 | 18.086 | 19.136 | 2,822,471 |
| `merge20000-Range-fresh` | 0.763 | 0.765 | 16.043 | 16.833 | 2,844,995 |
| `refs10000-full-branch-Reference-warm` | 2.031 | 2.033 | 13.187 | 14.222 | 248 |
| `refs10000-full-tag-Reference-warm` | 2.011 | 2.014 | 12.924 | 14.104 | 248 |
| `refs10000-full-branch-Resolve-warm` | 1.934 | 1.925 | 12.223 | 13.248 | 344 |
| `refs10000-full-tag-Resolve-warm` | 1.900 | 1.910 | 12.285 | 13.069 | 344 |
| `compression-level1-Range-fresh` | 0.544 | 0.542 | 8.189 | 8.521 | 1,518,961 |
| `refs10000-tag-Reference-warm` | 1.700 | 1.706 | 7.415 | 7.946 | 248 |
| `refs10000-tag-Resolve-warm` | 1.661 | 1.653 | 7.043 | 7.611 | 312 |
| `refs10000-Endpoints-warm` | 1.328 | 1.343 | 5.788 | 6.123 | 656 |
| `refs10000-branch-Reference-warm` | 1.144 | 1.148 | 4.856 | 5.329 | 248 |
| `refs10000-branch-Resolve-warm` | 1.126 | 1.141 | 4.863 | 5.147 | 344 |
| `refs10000-override-Reference-warm` | 1.519 | 1.539 | 4.555 | 4.858 | 672 |
| `refs10000-override-Resolve-warm` | 1.509 | 1.509 | 4.508 | 4.803 | 768 |
| `refs10000-EndpointPair-warm` | 0.880 | 0.883 | 3.066 | 3.346 | 408 |
| `refs10000-miss-Reference-warm` | 0.688 | 0.699 | 2.986 | 3.223 | 248 |

The following samples describe full verification.
Verifying commit hashes accounted for 30% of sampled ancestry time
on the 100,000-commit graph. With Git's default compression and delta
search disabled, decompression took 70% of ancestry time, including
12% spent building Huffman tables.

| SHA-1 history | Requests | Commit hash checks | Decompression | Parent ID lookup | Header parsing | Pack buffer refills |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 100,000 commits, oldest first | 90 | 30% | 13% | 18% | 4% | 5% |
| 10,000 commits, shuffled | 440 | 26% | 13% | 18% | 4% | 4% |
| 10,000 commits, Git default compression | 310 | 10% | 70% | 4% | 2% | 1% |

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
packs took 10.826 and 10.575 ms with individual indexes and
10.795 and 10.628 ms with a multi-pack-index. Batch times include
startup, output collection and a final probe for an absent object.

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
| SHA-1 | Fresh | 376.60 | 378.40 | 326,416 |
| SHA-1 | Identical | 2.83 | 2.85 | 560 |
| SHA-1 | Alternating | 22.00 | 22.02 | 76,240 |
| SHA-256 | Fresh | 387.69 | 389.13 | 321,168 |
| SHA-256 | Identical | 2.80 | 2.78 | 560 |
| SHA-256 | Alternating | 21.10 | 21.50 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.86 and 2.97 µs
for identical queries, 22.22 and 22.98 µs for alternating endpoints and
0.38 and 0.39 ms for fresh queries.

### Resolving two names

Each request reads the commits of an annotated tag and a branch from
10,000 packed refs. The same entries appear with Git's sorted header and
without a header. Independent lookups check the current file twice.
`ReadCommitPair` uses one snapshot. On changed requests an atomic
rename moves the branch between two commits before each lookup or
pair of lookups, preserving file length and timestamp. Both IDs are
checked on every request.

Use `--filter 'refs-endpoints*' --samples 1201`. Each process measured
1,201 requests per row. Times are in µs for SHA-1. Percentiles use
nearest ranks in the first process. Allocations are medians.

| Names | Calls | Header | Table | Median | p95 | p99 | Repeat median | Allocated B |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Short | Independent | Sorted | Stable | 31.2 | 31.5 | 37.2 | 31.0 | 656 |
| Short | Independent | No header | Stable | 73.6 | 81.5 | 85.4 | 73.4 | 656 |
| Short | Independent | Sorted | Changed | 36.9 | 43.4 | 51.3 | 36.6 | 656 |
| Short | Independent | No header | Changed | 346.3 | 999.8 | 1,113.1 | 347.3 | 1,033,912 |
| Short | Pair | Sorted | Stable | 19.7 | 19.9 | 25.6 | 19.5 | 408 |
| Short | Pair | No header | Stable | 40.1 | 45.6 | 49.5 | 39.7 | 408 |
| Short | Pair | Sorted | Changed | 25.0 | 30.2 | 36.6 | 24.3 | 408 |
| Short | Pair | No header | Changed | 308.2 | 970.2 | 1,043.9 | 310.6 | 1,033,664 |
| Full | Independent | Sorted | Stable | 20.4 | 23.2 | 26.8 | 20.3 | 688 |
| Full | Independent | No header | Stable | 20.3 | 20.6 | 26.5 | 20.3 | 688 |
| Full | Independent | Sorted | Changed | 25.3 | 29.3 | 34.9 | 24.4 | 688 |
| Full | Independent | No header | Changed | 25.2 | 30.5 | 36.8 | 24.7 | 688 |
| Full | Pair | Sorted | Stable | 14.2 | 14.4 | 19.7 | 14.6 | 440 |
| Full | Pair | No header | Stable | 14.1 | 16.8 | 20.8 | 14.0 | 440 |
| Full | Pair | Sorted | Changed | 19.1 | 23.7 | 32.4 | 18.2 | 840 |
| Full | Pair | No header | Changed | 18.7 | 22.1 | 27.8 | 18.6 | 440 |

Neither SHA-1 run recorded a generation 2 collection during changed
short-name pairs on sorted tables. With SHA-256 the stable pair
took 19.5 and 20.5 µs at the median and allocated 408 B. The changed
pair took 25.4 and 24.4 µs and allocated 408 B. Changed short pairs
averaged 608 B per request in both runs for both hash formats.

Local .NET 11 Linux traces during the first second showed two
reads totaling 288 B for a short-name pair with SHA-1 or 384 B with
SHA-256. Independent short names each read that amount. A full-name
pair read 139 B or 187 B. Without a header, two full-name hits read 113 B or 161 B.
Without a header each short name or short pair read the entire table of 749,961 B or 989,961 B respectively.
After the sorted table settled, 20 consecutive full-name lookups checked
its metadata 20 times without opening it, on each runtime and hash format.

### Shuffled raw reads

Each pass copies one 2 KiB blob per eight entries from eight packs,
in shuffled order. The larger set exceeds the raw blob cache budget.
Two .NET 11 processes measured 21 passes per row. The first and second
passes start on a fresh repository, with the first pass prepared outside
the timer when measuring the second. The second pass can allocate copies
for reuse. The runner checks every byte outside the timed interval.

Use `--large --filter raw-passes --samples 21`.

| Format | Blobs | Pass | ms | Repeat ms | Allocated B/pass |
| --- | ---: | --- | ---: | ---: | ---: |
| SHA-1 | 64 | First | 1.283 | 1.218 | 243,872 |
| SHA-1 | 64 | Second | 1.071 | 1.059 | 488,696 |
| SHA-1 | 64 | Repeated | 0.661 | 0.653 | 204,288 |
| SHA-1 | 1,024 | First | 17.895 | 17.803 | 3,747,440 |
| SHA-1 | 1,024 | Second | 15.842 | 15.845 | 3,961,776 |
| SHA-1 | 1,024 | Repeated | 15.031 | 14.836 | 3,268,608 |
| SHA-256 | 64 | First | 1.191 | 1.191 | 256,096 |
| SHA-256 | 64 | Second | 1.000 | 0.995 | 451,024 |
| SHA-256 | 64 | Repeated | 0.677 | 0.673 | 210,432 |
| SHA-256 | 1,024 | First | 18.114 | 18.104 | 3,945,056 |
| SHA-256 | 1,024 | Second | 15.992 | 15.961 | 3,976,736 |
| SHA-256 | 1,024 | Repeated | 15.131 | 15.091 | 3,366,912 |

### Edit position in a delta chain

The 256 KiB binary blob receives 50 edits at a fixed position, one byte
per version. The text case varies edit position and length. Both alternate
REF and OFS deltas. The 2 MiB text case uses eight deltas and spills to
disk. Use `--large --filter 'delta-*' --samples 11`.

Each first read uses a newly opened repository. Opening it is outside
the timer. The second read verifies the chain again and can retain the
encoded range and final payload. A spill also includes the cost of
compressing the verified result. A repeated read of a retained spill
still writes a private temporary file and checks the final object ID.

These medians cover individual requests. The paired comparison above
times batches of repeated reads. At depth 50 the two methods give
different absolute times, so use the paired rows for native comparisons.

| Format | Change | Read | µs | Repeat µs | Allocated B |
| --- | --- | --- | ---: | ---: | ---: |
| SHA-1 | First byte | First | 6,437.8 | 6,441.3 | 567,120 |
| SHA-1 | First byte | Second | 6,497.0 | 6,510.7 | 1,103,208 |
| SHA-1 | First byte | Repeated | 115.1 | 114.6 | 263,288 |
| SHA-1 | Middle byte | First | 3,809.8 | 3,810.4 | 567,656 |
| SHA-1 | Middle byte | Second | 3,787.6 | 3,771.4 | 1,103,768 |
| SHA-1 | Middle byte | Repeated | 36.5 | 36.3 | 263,288 |
| SHA-1 | Last byte | First | 1,130.0 | 1,131.3 | 567,256 |
| SHA-1 | Last byte | Second | 1,119.3 | 1,119.1 | 1,103,120 |
| SHA-1 | Last byte | Repeated | 34.0 | 34.0 | 263,288 |
| SHA-1 | Variable text | First | 6,102.9 | 6,046.0 | 568,960 |
| SHA-1 | Variable text | Second | 6,021.0 | 6,013.7 | 856,760 |
| SHA-1 | Variable text | Repeated | 101.3 | 100.6 | 263,296 |
| SHA-1 | 2 MiB spill | First | 13,755.7 | 13,750.9 | 40,392 |
| SHA-1 | 2 MiB spill | Second | 15,003.3 | 15,108.5 | 459,680 |
| SHA-1 | 2 MiB spill | Repeated | 2,536.2 | 2,545.6 | 2,016 |
| SHA-256 | First byte | First | 6,781.0 | 6,768.5 | 568,040 |
| SHA-256 | First byte | Second | 6,842.5 | 6,826.2 | 1,103,600 |
| SHA-256 | First byte | Repeated | 115.3 | 115.7 | 263,384 |
| SHA-256 | Middle byte | First | 3,974.9 | 3,980.5 | 568,576 |
| SHA-256 | Middle byte | Second | 3,949.1 | 3,946.5 | 1,104,160 |
| SHA-256 | Middle byte | Repeated | 36.0 | 36.0 | 263,384 |
| SHA-256 | Last byte | First | 1,158.9 | 1,158.8 | 568,176 |
| SHA-256 | Last byte | Second | 1,130.0 | 1,133.3 | 1,103,512 |
| SHA-256 | Last byte | Repeated | 36.0 | 34.0 | 263,384 |
| SHA-256 | Variable text | First | 6,403.9 | 6,483.1 | 569,880 |
| SHA-256 | Variable text | Second | 6,337.6 | 6,334.2 | 857,160 |
| SHA-256 | Variable text | Repeated | 102.1 | 101.0 | 263,392 |
| SHA-256 | 2 MiB spill | First | 14,354.5 | 14,193.9 | 40,808 |
| SHA-256 | 2 MiB spill | Second | 15,541.5 | 15,515.7 | 459,824 |
| SHA-256 | 2 MiB spill | Repeated | 2,623.1 | 2,584.1 | 2,112 |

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
| libgit2, first parents | 22.27 | 22.13 | 11,129,056 |
| libgit2, all parents | 68.42 | 66.70 | 29,633,352 |
| libgit2, range of 243 commits | 45.55 | 45.39 | 6,197,232 |
| libgit2, 15,631 files | 17.23 | 17.48 | 13,881,760 |
| libgit2, 4,096 shuffled paths | 23.94 | 24.01 | 4,481,368 |
| libgit2, four blobs | 4.47 | 5.11 | 1,815,704 |
| GitHub Explore, first parents | 18.98 | 17.62 | 8,310,320 |
| GitHub Explore, all parents | 51.30 | 51.98 | 23,547,304 |
| GitHub Explore, range of 321 commits | 36.06 | 35.50 | 4,120,232 |
| GitHub Explore, 2,254 files | 6.27 | 6.32 | 4,418,016 |
| GitHub Explore, 2,254 shuffled paths | 3.51 | 3.49 | 1,562,480 |
| GitHub Explore, four blobs | 1.46 | 1.41 | 654,008 |

Both ranges include side branches that cross the excluded tip. The
short range check falls back to the full traversal. Encountering five
commits older than the excluded tip triggers this fallback early. A
timestamp never decides range membership.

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

- On a packed table larger than 4 KiB, a warm lookup by full name
  can check just one record, including the peeled ID. For short names
  and short pairs, the reader checks the sorted header and every spelling
  on a single new handle. Adjacent records establish a missing name.
  These checks require a previously validated ordering and Git's
  sorted header. If only direct IDs changed, the reader updates just
  the names requested for this call. Name or peeled-ID changes require
  a table check. Two qualified names can use exact hits without a
  sorted header. Enumeration and full verification compare all bytes.

  On Linux, frequent lookups can reuse a validated sorted table for up
  to one second. The reader compares the bytes on a fresh handle before
  enabling reuse. It checks size, creation time, file and directory
  modification times on each lookup. An in-place edit that restores
  these values can be invisible until expiry. Atomic renames change the
  directory timestamp.
  A reader retains paths for up to two common names on Linux.
  Each lookup still checks parent links and refreshes loose file
  metadata. On a settled table, repeated branch and tag lookups
  allocated no managed memory for the direct ID on the VM.
  For a settled packed branch, local traces showed two
  link checks and three metadata queries per full name on both
  runtimes. A short name required three link checks and six metadata
  queries on the same fixtures, including checks for ambiguity.
  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 19.8 and 21.5 µs for SHA-1
  and 19.8 and 20.1 µs for SHA-256.
- On a known raw hit the reader tries the pack before loose objects.
  Every miss still scans the live directory for new pack names. On
  Linux, after a complete negative scan, a known index can exclude an
  ID without a file metadata check for up to one second if the pack
  name matches its checksum and the directory timestamp is unchanged.
  An in-place index edit can go unnoticed until expiry. Full verification
  checks index metadata on every scan and checks loose objects first.
  On both runtimes and hash formats, 20 misses with 64 packs on local
  Linux scanned the directory 20 times and checked no individual index
  metadata during reuse. Full verification checked 1,280 indexes. Both
  modes found a new pack even with the directory timestamp restored.
  At 64 packs a SHA-1 miss allocated 1,960 B.

- The 3,000-path sequence exceeds the 2,048-entry path cache. A bounded
  index on the validated directory lets Lokad.Git search for each name.
  libgit2 looks up the tree from the commit on every query.

### Keeping multiple repositories open

Each repository had 10,000 packed refs in a headerless file and a distinct
`main` ID.
One pass looked up `main` once per repository. Retained bytes give
the change in the live managed heap after full collections before open
and after all first lookups. Process handle counts stayed constant.
Use `--large --filter refs-resident-1 --samples 11`, changing the suffix
in a fresh process for each row.

| Format | Repositories | Retained B | ms/pass | Repeat ms | Allocated B/pass |
| --- | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1 | 3,402,792 | 0.046 | 0.047 | 248 |
| SHA-1 | 8 | 27,251,680 | 0.382 | 0.398 | 1,984 |
| SHA-1 | 32 | 109,019,296 | 2.726 | 3.058 | 7,936 |
| SHA-256 | 1 | 3,647,168 | 0.057 | 0.057 | 248 |
| SHA-256 | 8 | 29,173,152 | 0.495 | 0.515 | 1,984 |
| SHA-256 | 32 | 116,705,184 | 4.180 | 4.354 | 7,936 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 325,694 reads/s, about 3.2 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 101,043 | 97,071 | 9.3 | 15.2 | 16.1 | 3,192 |
| Shared | Disjoint | 2 | 196,707 | 190,488 | 9.4 | 15.1 | 16.0 | 3,192 |
| Shared | Disjoint | 4 | 325,694 | 338,176 | 10.8 | 12.5 | 17.9 | 3,192 |
| Shared | Same | 1 | 95,016 | 91,257 | 9.0 | 14.6 | 16.1 | 3,192 |
| Shared | Same | 2 | 208,378 | 204,057 | 9.2 | 9.5 | 14.8 | 3,192 |
| Shared | Same | 4 | 343,626 | 293,704 | 11.1 | 12.6 | 17.1 | 3,192 |
| Per worker | Disjoint | 1 | 75,974 | 73,966 | 9.3 | 16.3 | 23.9 | 3,192 |
| Per worker | Disjoint | 2 | 208,240 | 190,461 | 9.3 | 9.6 | 16.0 | 3,192 |
| Per worker | Disjoint | 4 | 370,300 | 359,939 | 9.9 | 11.0 | 17.0 | 3,192 |
| Per worker | Same | 1 | 106,386 | 104,139 | 9.2 | 9.5 | 14.8 | 3,192 |
| Per worker | Same | 2 | 213,720 | 206,848 | 9.2 | 9.4 | 11.2 | 3,192 |
| Per worker | Same | 4 | 338,653 | 348,086 | 11.0 | 14.3 | 19.2 | 3,192 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 35.7 | 43.5 | 89.5 | 248 | 52 / 52 |
| Verify a raw commit during repack | 9.8 | 10.9 | 20.0 | 1,384 | 58 / 58 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reads text through eight mixed deltas and can reuse a verified
compressed copy. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,106.8 | 1,107.0 | 6,272 | 75.2 |
| Depth eight | 2,946.8 | 2,878.7 | 2,016 | 98.1 |

Three workers kept reading the whole blob as a controller cancelled
a fourth read after a 1 ms delay from its start signal. Latency runs
from calling `Cancel` to catching the exception. Each process issued
1,200 requests. Successful completions were checked and excluded from
the percentiles. Allocations cover the fourth read through cancellation.

| Format | Cancelled | p50 µs | p95 µs | p99 µs | Median B | Repeat cancelled | Repeat p50 µs |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| SHA-1 | 1,200 | 223.0 | 243.6 | 254.8 | 3,360 | 1,200 | 216.8 |
| SHA-256 | 1,200 | 222.5 | 258.6 | 341.9 | 3,456 | 1,200 | 214.2 |

Use `--parallel --large` with `--samples 100` for `concurrent-spill`
and `concurrent-delta`, or `--samples 1200` for `concurrent-cancel`.
Run each filter in its own process.

### Lock contention and temporary files

Local .NET 11 SHA-1 EventPipe traces included startup and warmup.
With four workers each reading a 2 MiB whole blob 256 times, the runtime
recorded three waits in `PackStore.GetIndex` totalling 20.0 ms and six
in the index cache totalling 1.7 ms. During 200,000 disjoint 2 KiB reads
on one shared reader it recorded six waits totalling 7.5 ms on cache
insertion and six totalling less than 0.1 ms in index access. It recorded
no library lock waits during 25,600 lookups concurrent with packed-ref
replacement. These counts exclude file I/O waits and spinning.

A local sampler counted files and their logical sizes in a dedicated
temporary directory. Four concurrent 2 MiB reads reached four files and
8 MiB. Four depth-eight delta readers reached eight files with observed
peaks of 15.7 MiB for SHA-1 and 15.6 MiB for SHA-256. A reader can
hold the basis and the next version at once. The directory was empty
after each run, including cancellation, for both hashes.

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
ranges, all 28 reference cases, the eight release cases and three
first-parent walks on Git repacks. Two further processes
repeated 59 cases, including those near the limit or with wide spreads.
All 59 classifications agreed with both full runs. In four additional
runs the single-pack shuffled read ranged from 1.07543 to 1.10009.
It crossed 1.10 once. Treat that case as borderline.
Each release seed ran four times alongside the reader comparisons
and four more times separately.

Five load samples before and after each paired run showed at most
1.25% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.10% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 0.551 and 0.538 for fixed blocks, 0.554 and 0.548
for dynamic blocks without delta search and 0.708 and 0.698 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
