# Reader performance against libgit2

In **82 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. All 15 short ranges ran faster than
libgit2. The largest gap was a full branch name among ten references.
Reading its direct ID took 2.386 and 2.408 times the native time.

On a two-dot range returning 100 commits from a history of 100,000,
Lokad.Git took 0.30–0.31 ms and libgit2 took 0.33 ms including repository
open. Lokad.Git reads the 100 visible commits and the excluded tip
on this graph. It probes names in the index of 300,000 objects and
reads the CRCs and offsets together.

With 10,000 commits and regular merges, walking the full history on a
fresh reader took 15.01 ms with Lokad.Git and 24.86 ms with libgit2.
Selecting the last 100 by two-dot range took 0.19 ms and 0.32 ms respectively.

Reference lookups accounted for 22 of the 28 cases above the limit in
at least one full run. See [verification modes](#cost-of-checking-ancestry)
for separate measurements with full verification enabled.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 27 | 28 | Warm packed release with two independent lookups |
| Git repacks | 6 | 6 | None |
| References | 6 | 28 | All except misses, cached lookups by commit ID and paired commit reads |
| History | 17 | 17 | None |
| Storage | 5 | 6 | One pack, shuffled raw reads (split) |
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
| Open loose repository | 17.050 | 28.967 | 0.589 | 0.587–0.598 | 0.595 | 6,808 |
| Open packed repository | 23.558 | 28.829 | 0.818 | 0.810–0.825 | 0.833 | 8,584 |
| Loose release, independent, warm | 33.852 | 34.773 | 0.974 | 0.972–0.977 | 0.976 | 8,632 |
| Packed release, independent, warm | 25.309 | 21.597 | 1.172 | 1.170–1.222 | 1.187 | 7,624 |
| Packed release, paired, warm | 17.771 | 21.552 | 0.825 | 0.822–0.836 | 0.832 | 6,520 |
| Short branch, 10,000 refs, warm | 11.319 | 8.836 | 1.283 | 1.269–1.329 | 1.311 | 2,520 |
| 1,000 commits, first-parent walk, warm | 28.197 | 28.510 | 0.992 | 0.983–0.997 | 0.974 | 384 |
| 1,000 commits, first-parent walk, fresh | 1,123.091 | 2,135.232 | 0.526 | 0.522–0.534 | 0.489 | 1,280,737 |
| Same IDs, Git level 1, fresh | 1,119.612 | 2,138.529 | 0.523 | 0.513–0.533 | 0.490 | 1,280,737 |
| Same IDs, Git default without deltas, fresh | 1,772.257 | 3,242.130 | 0.546 | 0.541–0.549 | 0.532 | 1,280,737 |
| Same IDs, Git default with delta search, fresh | 1,768.593 | 3,243.251 | 0.543 | 0.539–0.548 | 0.530 | 1,280,737 |
| 10,000 commits with merges, fresh | 15,010.678 | 24,857.000 | 0.606 | 0.587–0.616 | 0.536 | 14,119,856 |
| First 100 in time order, fresh | 677.698 | 23,883.600 | 0.028 | 0.027–0.029 | 0.043 | 1,479,454 |
| Full topological walk, fresh | 15,377.013 | 24,569.820 | 0.616 | 0.610–0.638 | 0.550 | 15,669,036 |
| Range of 100, 1,000 commits with merges, fresh | 173.321 | 318.522 | 0.530 | 0.525–0.544 | 0.509 | 178,826 |
| Range of 100, 10,000 commits with merges, fresh | 188.754 | 323.799 | 0.580 | 0.568–0.589 | 0.549 | 177,050 |
| Range of 100, 20,000 commits with merges, fresh | 261.547 | 360.264 | 0.731 | 0.701–0.746 | 0.758 | 179,218 |
| Range of 100, 25,000 commits with merges, fresh | 260.367 | 324.666 | 0.802 | 0.780–0.804 | 0.788 | 180,130 |
| Range of 100, 100,000 commits with merges, fresh | 307.149 | 331.844 | 0.925 | 0.889–0.948 | 0.909 | 179,802 |
| Range of 100, 10,000 commits, newest first, fresh | 184.616 | 322.946 | 0.573 | 0.568–0.575 | 0.551 | 177,050 |
| Range of 100, 10,000 commits, grouped by type, fresh | 185.937 | 324.322 | 0.573 | 0.569–0.580 | 0.547 | 177,050 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 264.750 | 324.804 | 0.815 | 0.810–0.820 | 0.792 | 177,050 |
| Range of 100, 10,000 commits, shuffled, fresh | 273.142 | 331.344 | 0.824 | 0.821–0.830 | 0.779 | 177,051 |
| Range of 100, 10,000 commits, long fork, fresh | 193.656 | 327.919 | 0.591 | 0.579–0.596 | 0.542 | 176,170 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 174.252 | 353.130 | 0.495 | 0.491–0.507 | 0.483 | 176,170 |
| Range of 100, 10,000 commits, Git level 1, fresh | 185.529 | 336.582 | 0.552 | 0.548–0.566 | 0.540 | 177,050 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 255.529 | 460.564 | 0.553 | 0.544–0.560 | 0.549 | 177,050 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 373.042 | 534.237 | 0.698 | 0.696–0.711 | 0.698 | 326,508 |
| 64 raw reads across 64 packs, warm | 621.780 | 687.435 | 0.904 | 0.900–0.906 | 0.919 | 204,290 |
| Absent ID in 64 packs, warm | 58.318 | 64.688 | 0.902 | 0.901–0.905 | 0.901 | 1,960 |
| Path 32 directories deep, fresh | 107.637 | 106.149 | 1.013 | 1.010–1.019 | 1.017 | 167,628 |
| Last of 10,000 files, fresh | 1,315.933 | 1,542.901 | 0.863 | 0.846–0.868 | 0.912 | 863,430 |
| 3,000 shuffled paths, warm | 1,625.196 | 4,213,223.100 | <0.001 | <0.001 | <0.001 | 1,008,000 |
| Equal roots, warm | 0.051 | 3,161.134 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,200.532 | 3,194.589 | 0.376 | 0.372–0.377 | 0.383 | 22,360 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,008.480 | 3,868.890 | 0.518 | 0.516–0.524 | 0.461 | 2,700,760 |
| 4 KiB packed blob, warm | 0.174 | 7.341 | 0.024 | 0.024–0.024 | 0.025 | 4,184 |
| 4 KiB packed blob, fresh | 42.813 | 71.708 | 0.597 | 0.596–0.599 | 0.602 | 19,472 |
| 8 MiB loose blob, warm | 19,739.350 | 22,687.780 | 0.870 | 0.863–0.876 | 0.879 | 10,200 |
| 512 KiB text, verified, warm | 507.344 | 1,080.296 | 0.469 | 0.465–0.471 | 0.346 | 525,963 |
| 512 KiB random bytes, verified, warm | 1,375.789 | 2,073.779 | 0.664 | 0.661–0.666 | 0.630 | 525,960 |
| 64 MiB text, verified, warm | 85,795.100 | 171,280.700 | 0.501 | 0.496–0.513 | 0.502 | 2,152 |
| 32 mixed deltas, fresh | 131.582 | 85.256 | 1.546 | 1.523–1.553 | 1.500 | 45,945 |
| 8 mixed deltas, 256 KiB, verified, warm | 30.483 | 345.370 | 0.088 | 0.087–0.089 | 0.075 | 263,307 |
| 50 mixed deltas, 256 KiB text, verified, warm | 30.607 | 346.722 | 0.088 | 0.088–0.089 | 0.075 | 263,315 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 45.549 | 351.294 | 0.130 | 0.128–0.132 | 0.115 | 263,307 |
| 8 mixed deltas, 2 MiB, verified, warm | 2,598.674 | 4,743.648 | 0.547 | 0.542–0.556 | 0.416 | 2,016 |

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
| `loose-Commit-warm` | 0.025 | 0.030 | 0.823 | 0.821–0.829 | 0.841 | 0 |
| `loose-Diff-warm` | 1.182 | 6.142 | 0.192 | 0.192–0.195 | 0.195 | 1,960 |
| `loose-Release-fresh` | 133.501 | 144.120 | 0.926 | 0.920–0.937 | 0.928 | 70,001 |
| `loose-ReleasePair-warm` | 28.295 | 34.879 | 0.812 | 0.809–0.812 | 0.817 | 7,448 |
| `loose-ReleasePair-fresh` | 126.190 | 143.282 | 0.879 | 0.860–0.883 | 0.886 | 68,817 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.829 | 0.822–0.845 | 0.836 | 0 |
| `packed-Diff-warm` | 1.176 | 6.132 | 0.191 | 0.190–0.192 | 0.195 | 1,960 |
| `packed-Release-fresh` | 88.143 | 111.129 | 0.794 | 0.787–0.805 | 0.799 | 30,329 |
| `packed-ReleasePair-fresh` | 76.957 | 111.141 | 0.693 | 0.688–0.694 | 0.700 | 29,217 |
| `wide-Find-warm` | 0.085 | 120.551 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.103 | 1.092 | 0.094 | 0.094–0.095 | 0.092 | 0 |
| `history-Diff-warm` | 119.435 | 299.331 | 0.399 | 0.396–0.402 | 0.402 | 1,336 |
| `wide-Find-fresh` | 185.273 | 197.633 | 0.938 | 0.933–0.959 | 0.931 | 183,181 |
| `history-Diff-fresh` | 379.944 | 420.195 | 0.905 | 0.882–0.907 | 0.901 | 224,918 |
| `Loose4MiB-Blob-warm` | 9,753.492 | 11,222.673 | 0.869 | 0.864–0.876 | 0.866 | 6,080 |
| `Delta32x4KiB-Blob-warm` | 0.172 | 5.848 | 0.029 | 0.029–0.030 | 0.030 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 74.565 | 84.433 | 0.882 | 0.872–0.891 | 0.880 | 47,681 |
| `refs10-branch-Reference-warm` | 11.184 | 8.329 | 1.344 | 1.339–1.374 | 1.360 | 2,520 |
| `refs10-branch-Resolve-warm` | 11.319 | 8.523 | 1.329 | 1.326–1.392 | 1.333 | 2,616 |
| `refs10-tag-Reference-warm` | 11.150 | 5.554 | 2.008 | 1.995–2.022 | 2.033 | 2,480 |
| `refs10-tag-Resolve-warm` | 11.257 | 5.804 | 1.939 | 1.936–1.947 | 1.950 | 2,544 |
| `refs10-full-branch-Reference-warm` | 6.720 | 2.818 | 2.386 | 2.379–2.482 | 2.408 | 1,352 |
| `refs10-full-branch-Resolve-warm` | 6.846 | 3.045 | 2.249 | 2.221–2.252 | 2.262 | 1,448 |
| `refs10-full-tag-Reference-warm` | 6.695 | 2.840 | 2.360 | 2.349–2.447 | 2.396 | 1,336 |
| `refs10-full-tag-Resolve-warm` | 6.863 | 3.087 | 2.219 | 2.201–2.230 | 2.261 | 1,432 |
| `refs10-override-Reference-warm` | 17.410 | 10.397 | 1.672 | 1.641–1.684 | 1.685 | 2,968 |
| `refs10-override-Resolve-warm` | 17.515 | 10.720 | 1.644 | 1.632–1.667 | 1.663 | 3,064 |
| `refs10-miss-Reference-warm` | 11.254 | 13.634 | 0.823 | 0.817–0.844 | 0.837 | 2,568 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.818 | 0.806–0.819 | 0.834 | 0 |
| `refs10-Endpoints-warm` | 22.575 | 14.387 | 1.569 | 1.566–1.578 | 1.595 | 5,160 |
| `refs10-EndpointPair-warm` | 15.064 | 14.356 | 1.049 | 1.046–1.058 | 1.056 | 4,056 |
| `refs10000-branch-Resolve-warm` | 11.436 | 9.028 | 1.267 | 1.261–1.270 | 1.286 | 2,616 |
| `refs10000-tag-Reference-warm` | 11.162 | 5.826 | 1.916 | 1.903–1.928 | 1.940 | 2,480 |
| `refs10000-tag-Resolve-warm` | 11.385 | 6.107 | 1.867 | 1.854–1.871 | 1.887 | 2,544 |
| `refs10000-full-branch-Reference-warm` | 6.789 | 2.974 | 2.284 | 2.269–2.403 | 2.303 | 1,352 |
| `refs10000-full-branch-Resolve-warm` | 6.841 | 3.189 | 2.144 | 2.139–2.158 | 2.181 | 1,448 |
| `refs10000-full-tag-Reference-warm` | 6.775 | 2.976 | 2.275 | 2.252–2.317 | 2.278 | 1,336 |
| `refs10000-full-tag-Resolve-warm` | 6.875 | 3.235 | 2.125 | 2.116–2.133 | 2.141 | 1,432 |
| `refs10000-override-Reference-warm` | 17.387 | 10.713 | 1.623 | 1.618–1.650 | 1.634 | 2,968 |
| `refs10000-override-Resolve-warm` | 17.584 | 10.914 | 1.610 | 1.602–1.615 | 1.621 | 3,064 |
| `refs10000-miss-Reference-warm` | 11.211 | 14.361 | 0.779 | 0.773–0.785 | 0.795 | 2,568 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.819 | 0.817–0.823 | 0.825 | 0 |
| `refs10000-Endpoints-warm` | 22.751 | 15.111 | 1.503 | 1.499–1.578 | 1.524 | 5,160 |
| `refs10000-EndpointPair-warm` | 15.177 | 15.143 | 1.002 | 0.999–1.007 | 1.021 | 4,056 |
| `linear10000-History-fresh` | 14,430.420 | 24,123.980 | 0.598 | 0.570–0.659 | 0.530 | 14,031,811 |
| `linear10000-100-History-fresh` | 669.384 | 23,262.900 | 0.029 | 0.029–0.029 | 0.043 | 1,478,586 |
| `linear10000-Range-fresh` | 188.407 | 324.415 | 0.577 | 0.564–0.593 | 0.548 | 176,082 |
| `packs1-RawSeries-warm` | 633.994 | 572.992 | 1.113 | 1.088–1.123 | 1.081 | 204,290 |
| `packs1-Missing-warm` | 10.029 | 9.980 | 1.007 | 1.001–1.015 | 1.020 | 1,960 |
| `packs8-RawSeries-warm` | 612.754 | 573.797 | 1.068 | 1.051–1.070 | 1.050 | 204,290 |
| `packs8-Missing-warm` | 15.107 | 15.415 | 0.980 | 0.959–0.991 | 0.999 | 1,960 |
| `text64k-RawSeries-warm` | 50.822 | 122.428 | 0.415 | 0.415–0.416 | 0.412 | 67,138 |
| `entropy64k-RawSeries-warm` | 169.010 | 253.536 | 0.666 | 0.657–0.671 | 0.665 | 67,138 |
| `looseEntropy2m-RawSeries-warm` | 6,660.483 | 8,451.729 | 0.788 | 0.787–0.795 | 0.674 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,748.050 | 8,424.329 | 0.801 | 0.796–0.802 | 0.801 | 6,272 |
| `ofs1-RawSeries-warm` | 8.011 | 5.542 | 1.444 | 1.429–1.449 | 1.443 | 5,240 |
| `ofs1-Blob-fresh` | 46.704 | 72.203 | 0.647 | 0.645–0.649 | 0.648 | 25,009 |
| `ofs8-RawSeries-warm` | 7.988 | 5.576 | 1.432 | 1.416–1.434 | 1.457 | 5,240 |
| `ofs8-Blob-fresh` | 66.192 | 74.786 | 0.886 | 0.884–0.893 | 0.874 | 29,769 |
| `mixed32-RawSeries-warm` | 8.043 | 5.802 | 1.385 | 1.382–1.389 | 1.380 | 5,240 |
| `tree10000-first-Find-fresh` | 1,276.843 | 1,476.233 | 0.863 | 0.857–0.869 | 0.913 | 863,429 |
| `tree10000-middle-Find-fresh` | 1,319.611 | 1,525.038 | 0.869 | 0.860–0.883 | 0.911 | 863,430 |
| `tree10000-MissingPath-warm` | 0.348 | 1,401.462 | <0.001 | <0.001 | <0.001 | 136 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took 24.8–25.1 ns with Lokad.Git
and 29.8–30.3 ns with libgit2 across the two full runs. Two further runs
measured 24.8–30.3 ns and 29.8–30.4 ns respectively.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 28.2 and 27.8 µs with Lokad.Git and 28.5 and 28.6 µs with
libgit2. Two additional processes measured ratios of 0.991 and 0.987.

For fresh walks on Git repacks the two additional processes measured
ratios of 0.505 and 0.486 at level 1, 0.532 and 0.532 at default
compression without delta search and 0.536 and 0.530 with delta search.

A missing name among ten references gave ratios of 0.823 and 0.837.
Two extra runs put it at 0.817 and 0.826. In those extra runs,
looking up the direct ID by full branch name on the 10,000-reference
fixture took 2.271 and 2.297 times as long as with libgit2.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 0.554 and 0.550 times libgit2's time on the linear graph
and 0.558 and 0.556 times on the merge graph. For the 100,000-commit
merge graph the ratios were 0.909 and 0.904.

In the separate 58-case repeats, the ratios for 100,000 commits
were 0.907 and 0.917. Lokad.Git took 0.30–0.31 ms across those two processes.
The 20,000-commit case gave ratios of 0.765 and 0.748.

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
copy delivered 746 MiB/s with Lokad.Git and 374 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 2.6 and 2.5 ms with Lokad.Git and
4.7 and 6.1 ms with libgit2. The paired median ratios were 0.547 and 0.416.
Additional runs measured 0.534 and 0.415 for the spill and 0.361 and 0.346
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
| First report, 1 | 171.9 | 228.8 | 0.750 | 0.701–0.797 | 0.759 | 46,768 |
| Later updates, 7 | 177.6 | 186.3 | 0.953 | 0.937–0.965 | 0.944 | 49,872 |
| Unchanged tips, 56 | 73.9 | 109.0 | 0.676 | 0.664–0.691 | 0.673 | 17,232 |
| All updates including first, 8 | 177.9 | 192.3 | 0.923 | 0.906–0.933 | 0.917 | 49,484 |

On the first report, every path from the new tip reaches the release
commit. The default range walk stops there. Full verification also
checks the 10,000 older commits. A later report can reuse a previous
tip when every path from both endpoints reaches it.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Across
four runs per seed the ratios were 0.72–0.76 on first reports,
0.944–0.974 on later updates and 0.665–0.676 on unchanged requests.

Four more repeats per seed put the first report at 0.17–0.18 ms with
Lokad.Git, or 0.73–0.75 times libgit2's time. Ratios were 0.950–0.976
for later updates and 0.664–0.683 for unchanged tips.

On a cold search, a traversal looks ahead by one pack index and
tries the smaller of the two first. Tag discovery scans loose files under
`refs/tags` and expands the search if it finds a symbolic tag. The first
request took 170–172 µs with seed 1729 and 171–179 µs with seed 731204.
Across all eight updates including the first, the ratios were 0.917–0.937.

Summing each 64-request pass gives the following totals. Each value
is the median of four process medians, with 11 passes per process.

| Seed | Lokad.Git ms | libgit2 ms | Ratio | Allocated B per pass |
| --- | ---: | ---: | ---: | ---: |
| 1729 | 5.59 | 7.75 | 0.719 | 1,360,864 |
| 731204 | 5.65 | 7.87 | 0.719 | 1,360,856 |

With default runtime settings and the held-out seed, .NET 11 took 0.2 ms
for the first request and averaged 217 µs across the seven later updates.
.NET 10 took 0.2 ms and 215 µs. Each runtime ran this sequence once.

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
| Short name, 10,000 stable refs without a header | 40.0 | 39.6 | 2,528 |
| Same lookup after replacing one ID | 296.9 | 300.9 | 1,035,792 |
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
| Start process and read a file | 169.976 | 170.710 | 44,008 |
| Confirm an ancestor | 2.540 | 2.617 | 3,366,848 |
| Rule out an unrelated root | 2.451 | 2.494 | 3,367,640 |
| Find both merge bases | 2.545 | 2.568 | 3,690,568 |
| Walk the symmetric difference | 2.598 | 2.611 | 4,092,592 |
| Read the first commit | 0.090 | 0.090 | 127,992 |
| Walk in time order | 2.463 | 2.473 | 3,447,376 |
| Walk in topological order | 2.537 | 2.570 | 3,771,496 |
| Walk to a shallow boundary | 1.364 | 1.359 | 1,891,272 |
| Stop at the first recursive file | 0.192 | 0.191 | 251,008 |
| Find the last shared file across 128 roots | 0.642 | 0.648 | 619,960 |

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
| Lightweight | Increasing, fresh | 1,947.8 | 1,911.4 | 1,537,912 |
| Lightweight | Increasing, warm | 1,358.9 | 1,365.1 | 969,032 |
| Lightweight | Skewed, fresh | 1,436.1 | 1,424.5 | 1,537,800 |
| Lightweight | Skewed, warm | 1,134.0 | 1,131.6 | 968,496 |
| Lightweight and two annotations | Increasing, fresh | 1,453.7 | 1,430.6 | 1,544,848 |
| Lightweight and two annotations | Increasing, warm | 1,137.5 | 1,131.8 | 969,384 |
| Lightweight and two annotations | Skewed, fresh | 1,481.0 | 1,442.3 | 1,544,704 |
| Lightweight and two annotations | Skewed, warm | 1,220.6 | 1,115.8 | 968,848 |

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
| SHA-1 | 1,000 | 0.25 | 0.25 | 178,824 | 0.24 | 0.25 | 178,768 |
| SHA-1 | 10,000 | 0.18 | 0.18 | 177,048 | 0.18 | 0.18 | 176,992 |
| SHA-1 | 20,000 | 0.34 | 0.33 | 179,216 | 0.32 | 0.33 | 179,160 |
| SHA-1 | 25,000 | 0.26 | 0.26 | 180,128 | 0.25 | 0.26 | 180,072 |
| SHA-1 | 100,000 | 0.30 | 0.31 | 179,800 | 0.30 | 0.30 | 179,744 |
| SHA-256 | 1,000 | 0.25 | 0.25 | 184,704 | 0.25 | 0.25 | 184,648 |
| SHA-256 | 10,000 | 0.20 | 0.20 | 182,928 | 0.19 | 0.19 | 182,872 |
| SHA-256 | 20,000 | 0.27 | 0.26 | 185,096 | 0.26 | 0.26 | 185,040 |
| SHA-256 | 25,000 | 0.28 | 0.27 | 186,008 | 0.34 | 0.34 | 185,952 |
| SHA-256 | 100,000 | 0.35 | 0.35 | 185,680 | 0.35 | 0.35 | 185,624 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 161.22 | 164.92 | 130,023,216 |
| SHA-256 | 168.87 | 166.01 | 138,862,880 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 165.80 and
168.67 ms over 13 full walks each. The first allocated 138,862,880 bytes per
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
| SHA-1 | Newest first | 0.18 | 0.18 | 177,048 | 0.18 | 0.18 | 176,992 |
| SHA-1 | Grouped by type | 0.18 | 0.18 | 177,048 | 0.18 | 0.18 | 176,992 |
| SHA-1 | Even and odd halves | 0.26 | 0.26 | 177,048 | 0.26 | 0.26 | 176,992 |
| SHA-1 | Shuffled | 0.27 | 0.26 | 177,048 | 0.25 | 0.26 | 176,992 |
| SHA-1 | Long fork | 0.18 | 0.18 | 176,168 | 0.18 | 0.18 | 176,112 |
| SHA-1 | Long fork in two packs | 0.17 | 0.17 | 176,168 | 0.17 | 0.17 | 176,112 |
| SHA-256 | Newest first | 0.27 | 0.28 | 182,928 | 0.27 | 0.28 | 182,872 |
| SHA-256 | Grouped by type | 0.20 | 0.20 | 182,928 | 0.19 | 0.19 | 182,872 |
| SHA-256 | Even and odd halves | 0.27 | 0.27 | 182,928 | 0.27 | 0.27 | 182,872 |
| SHA-256 | Shuffled | 0.27 | 0.28 | 182,928 | 0.27 | 0.27 | 182,872 |
| SHA-256 | Long fork | 0.20 | 0.20 | 181,808 | 0.19 | 0.19 | 181,752 |
| SHA-256 | Long fork in two packs | 0.19 | 0.19 | 181,808 | 0.18 | 0.19 | 181,752 |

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
Two independent repeats gave ratios of 0.545 and 0.541 for fixed
blocks, 0.546 and 0.551 for dynamic blocks and 0.702 and 0.698
with delta search. Check the reported block counts when reproducing
these cases. Git can select different encodings at the same compression
level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 0.27 | 0.26 | 177,048 |
| .NET 10 | SHA-1 | Dynamic | 0.26 | 0.26 | 177,048 |
| .NET 11 | SHA-1 | Fixed | 0.26 | 0.26 | 176,992 |
| .NET 11 | SHA-1 | Dynamic | 0.25 | 0.25 | 176,992 |
| .NET 10 | SHA-256 | Fixed | 0.28 | 0.27 | 182,928 |
| .NET 10 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,928 |
| .NET 11 | SHA-256 | Fixed | 0.28 | 0.27 | 182,872 |
| .NET 11 | SHA-256 | Dynamic | 0.28 | 0.28 | 182,872 |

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
and CRC columns occupy 4 MiB. The first query allocated 4.40–4.41 MB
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
tip. The full walk took 26.30–26.43 ms, or 263–264 ns per checked commit.
Both times include opening the repository.

The [paired runner](../benchmarks/libgit2/README.md) accepts
`--full-verification`. These ratios use the same libgit2 operation
in both modes. The default columns come from the full suite. Two
separate processes ran these 19 cases with full verification.

| Case | Default | Repeat | Full verification | Repeat | Full verification B |
| --- | ---: | ---: | ---: | ---: | ---: |
| `merge100000-Range-fresh` | 0.925 | 0.909 | 79.804 | 79.968 | 10,697,285 |
| `compression-standard-Range-fresh` | 0.698 | 0.698 | 24.722 | 24.783 | 5,168,655 |
| `compression-default-Range-fresh` | 0.553 | 0.549 | 21.510 | 21.752 | 1,519,003 |
| `merge25000-Range-fresh` | 0.802 | 0.788 | 19.185 | 18.416 | 2,822,503 |
| `merge20000-Range-fresh` | 0.731 | 0.758 | 16.714 | 16.252 | 2,845,034 |
| `refs10000-full-branch-Reference-warm` | 2.284 | 2.303 | 13.347 | 14.283 | 1,360 |
| `refs10000-full-tag-Reference-warm` | 2.275 | 2.278 | 13.286 | 14.226 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 2.125 | 2.141 | 12.254 | 13.261 | 1,440 |
| `refs10000-full-branch-Resolve-warm` | 2.144 | 2.181 | 12.279 | 13.127 | 1,456 |
| `compression-level1-Range-fresh` | 0.552 | 0.540 | 8.144 | 8.307 | 1,518,993 |
| `refs10000-tag-Reference-warm` | 1.916 | 1.940 | 7.627 | 8.103 | 2,488 |
| `refs10000-tag-Resolve-warm` | 1.867 | 1.887 | 7.298 | 7.728 | 2,552 |
| `refs10000-Endpoints-warm` | 1.503 | 1.524 | 5.955 | 6.159 | 5,176 |
| `refs10000-branch-Reference-warm` | 1.283 | 1.311 | 5.085 | 5.405 | 2,528 |
| `refs10000-branch-Resolve-warm` | 1.267 | 1.286 | 4.986 | 5.257 | 2,624 |
| `refs10000-override-Reference-warm` | 1.623 | 1.634 | 4.864 | 4.951 | 2,976 |
| `refs10000-override-Resolve-warm` | 1.610 | 1.621 | 4.811 | 4.892 | 3,072 |
| `refs10000-EndpointPair-warm` | 1.002 | 1.021 | 3.230 | 3.388 | 4,064 |
| `refs10000-miss-Reference-warm` | 0.779 | 0.795 | 3.198 | 3.286 | 2,576 |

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
packs took 10.812 and 10.944 ms with individual indexes and
11.069 and 11.127 ms with a multi-pack-index. Batch times include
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
| SHA-1 | Fresh | 377.12 | 376.39 | 326,448 |
| SHA-1 | Identical | 3.04 | 2.79 | 560 |
| SHA-1 | Alternating | 21.79 | 21.94 | 76,240 |
| SHA-256 | Fresh | 392.46 | 396.16 | 321,200 |
| SHA-256 | Identical | 2.74 | 2.77 | 560 |
| SHA-256 | Alternating | 21.91 | 21.70 | 76,240 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case measured 2.79 and 2.78 µs
for identical queries, 22.04 and 21.73 µs for alternating endpoints and
0.38 and 0.37 ms for fresh queries.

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
| Short | Independent | Sorted | Stable | 33.9 | 34.8 | 41.1 | 33.1 | 5,176 |
| Short | Independent | No header | Stable | 79.6 | 87.9 | 92.9 | 78.0 | 5,176 |
| Short | Independent | Sorted | Changed | 40.6 | 48.9 | 57.2 | 39.6 | 5,416 |
| Short | Independent | No header | Changed | 352.0 | 1,013.7 | 1,143.8 | 350.8 | 1,038,424 |
| Short | Pair | Sorted | Stable | 21.3 | 21.7 | 27.2 | 21.3 | 4,064 |
| Short | Pair | No header | Stable | 44.3 | 51.3 | 55.5 | 41.8 | 4,064 |
| Short | Pair | Sorted | Changed | 27.4 | 33.2 | 41.2 | 27.4 | 4,304 |
| Short | Pair | No header | Changed | 309.0 | 984.6 | 1,063.6 | 310.6 | 1,037,312 |
| Full | Independent | Sorted | Stable | 21.4 | 24.2 | 28.5 | 21.0 | 2,896 |
| Full | Independent | No header | Stable | 21.2 | 21.5 | 26.9 | 21.2 | 2,896 |
| Full | Independent | Sorted | Changed | 26.5 | 32.4 | 39.2 | 26.4 | 3,136 |
| Full | Independent | No header | Changed | 27.4 | 35.6 | 39.6 | 27.1 | 2,896 |
| Full | Pair | Sorted | Stable | 14.9 | 15.3 | 21.1 | 14.8 | 2,592 |
| Full | Pair | No header | Stable | 14.8 | 15.2 | 20.5 | 14.8 | 2,592 |
| Full | Pair | Sorted | Changed | 20.5 | 24.2 | 29.4 | 21.1 | 2,832 |
| Full | Pair | No header | Changed | 20.1 | 25.3 | 33.0 | 20.6 | 2,592 |

On sorted tables, changed short-name pairs triggered generation 2
collections on 0 requests per run. With SHA-256 the stable pair
took 21.2 and 21.4 µs at the median and allocated 4,064 B. The changed
pair took 27.0 and 27.4 µs and allocated 4,304 B. Changed short pairs
averaged 4,265 and 4,265 B for SHA-1 and 4,265 and 4,265 B for SHA-256.
In four shorter runs of 321 requests, the SHA-1 median for that case
was 29.3–29.8 µs with only sorted tables and 29.0–30.1 µs after
the headerless queries.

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
| SHA-1 | 64 | First | 1.193 | 1.184 | 243,872 |
| SHA-1 | 64 | Second | 1.000 | 0.996 | 488,696 |
| SHA-1 | 64 | Repeated | 0.614 | 0.609 | 204,288 |
| SHA-1 | 1,024 | First | 17.953 | 18.024 | 3,747,440 |
| SHA-1 | 1,024 | Second | 15.972 | 16.976 | 3,961,776 |
| SHA-1 | 1,024 | Repeated | 14.917 | 15.010 | 3,268,608 |
| SHA-256 | 64 | First | 1.192 | 1.201 | 256,096 |
| SHA-256 | 64 | Second | 0.999 | 1.003 | 451,024 |
| SHA-256 | 64 | Repeated | 0.671 | 0.678 | 210,432 |
| SHA-256 | 1,024 | First | 17.999 | 18.232 | 3,945,056 |
| SHA-256 | 1,024 | Second | 15.871 | 16.185 | 3,976,736 |
| SHA-256 | 1,024 | Repeated | 15.046 | 15.092 | 3,366,912 |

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
| SHA-1 | First byte | First | 6,431.2 | 6,431.3 | 567,120 |
| SHA-1 | First byte | Second | 6,498.7 | 6,501.4 | 1,103,208 |
| SHA-1 | First byte | Repeated | 117.1 | 115.1 | 263,288 |
| SHA-1 | Middle byte | First | 3,813.3 | 3,826.8 | 567,656 |
| SHA-1 | Middle byte | Second | 3,773.7 | 3,774.4 | 1,103,768 |
| SHA-1 | Middle byte | Repeated | 36.4 | 37.0 | 263,288 |
| SHA-1 | Last byte | First | 1,132.5 | 1,221.8 | 567,256 |
| SHA-1 | Last byte | Second | 1,100.3 | 1,191.4 | 1,103,120 |
| SHA-1 | Last byte | Repeated | 36.1 | 36.3 | 263,288 |
| SHA-1 | Variable text | First | 6,051.1 | 6,099.3 | 568,960 |
| SHA-1 | Variable text | Second | 6,017.5 | 6,017.2 | 856,760 |
| SHA-1 | Variable text | Repeated | 107.0 | 100.1 | 263,296 |
| SHA-1 | 2 MiB spill | First | 13,785.5 | 13,704.6 | 40,392 |
| SHA-1 | 2 MiB spill | Second | 15,156.5 | 15,061.3 | 459,680 |
| SHA-1 | 2 MiB spill | Repeated | 2,541.5 | 2,528.8 | 2,016 |
| SHA-256 | First byte | First | 6,741.0 | 6,751.2 | 568,040 |
| SHA-256 | First byte | Second | 6,815.9 | 7,072.6 | 1,103,600 |
| SHA-256 | First byte | Repeated | 118.8 | 116.4 | 263,384 |
| SHA-256 | Middle byte | First | 3,976.8 | 4,163.7 | 568,576 |
| SHA-256 | Middle byte | Second | 3,943.8 | 4,044.3 | 1,104,160 |
| SHA-256 | Middle byte | Repeated | 36.5 | 38.1 | 263,384 |
| SHA-256 | Last byte | First | 1,162.7 | 1,240.2 | 568,176 |
| SHA-256 | Last byte | Second | 1,138.9 | 1,191.0 | 1,103,512 |
| SHA-256 | Last byte | Repeated | 34.1 | 36.9 | 263,384 |
| SHA-256 | Variable text | First | 6,364.3 | 6,381.3 | 569,880 |
| SHA-256 | Variable text | Second | 6,317.9 | 6,330.4 | 857,160 |
| SHA-256 | Variable text | Repeated | 101.3 | 100.9 | 263,392 |
| SHA-256 | 2 MiB spill | First | 14,176.9 | 14,226.7 | 40,808 |
| SHA-256 | 2 MiB spill | Second | 15,514.3 | 15,565.6 | 459,824 |
| SHA-256 | 2 MiB spill | Repeated | 2,575.3 | 2,586.0 | 2,112 |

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
| libgit2, first parents | 22.76 | 22.63 | 11,129,088 |
| libgit2, all parents | 67.37 | 64.32 | 29,633,160 |
| libgit2, range of 243 commits | 45.13 | 45.67 | 6,197,264 |
| libgit2, 15,631 files | 16.36 | 16.52 | 13,882,016 |
| libgit2, 4,096 shuffled paths | 22.16 | 22.61 | 4,481,368 |
| libgit2, four blobs | 4.61 | 5.08 | 1,815,704 |
| GitHub Explore, first parents | 19.18 | 16.65 | 8,310,352 |
| GitHub Explore, all parents | 53.90 | 54.98 | 23,546,888 |
| GitHub Explore, range of 321 commits | 35.88 | 35.65 | 4,119,816 |
| GitHub Explore, 2,254 files | 6.43 | 6.19 | 4,417,600 |
| GitHub Explore, 2,254 shuffled paths | 3.48 | 3.48 | 1,562,480 |
| GitHub Explore, four blobs | 1.20 | 1.19 | 654,008 |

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
  directory timestamp. Loose probes and link checks remain live.
  On a sorted table of 100,000 refs, two .NET 11 processes measured
  55 remote lookups each. Medians were 21.0 and 20.4 µs for SHA-1
  and 21.5 and 22.0 µs for SHA-256.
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
| SHA-1 | 1 | 3,400,592 | 0.053 | 0.049 | 2,528 |
| SHA-1 | 8 | 27,234,080 | 0.425 | 0.412 | 20,224 |
| SHA-1 | 32 | 108,948,896 | 2.943 | 2.894 | 80,896 |
| SHA-256 | 1 | 3,644,968 | 0.060 | 0.061 | 2,528 |
| SHA-256 | 8 | 29,155,552 | 0.488 | 0.521 | 20,224 |
| SHA-256 | 32 | 116,634,784 | 3.889 | 4.441 | 80,896 |

### Scaling reads across cores

One local read runs on one thread. With four callers sharing a repository,
disjoint reads reached 310,276 reads/s, about 3.1 times the single-worker rate.

Each worker verified and copied 2 KiB blobs from eight packs, checking
the bytes after each read. Workers either read the same ID or cycled
through disjoint IDs. Rates cover all workers, including the byte checks.
Latencies and median allocations are per read in the first process.
Each worker performed 2,000 reads on .NET 11 with SHA-1, with a second
process for the repeat (`--parallel --samples 2000`).

| Repository | IDs | Workers | Reads/s | Repeat reads/s | p50 µs | p95 µs | p99 µs | B/read |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Shared | Disjoint | 1 | 100,297 | 94,431 | 9.3 | 15.3 | 16.6 | 3,192 |
| Shared | Disjoint | 2 | 157,627 | 161,439 | 10.7 | 14.3 | 18.7 | 3,192 |
| Shared | Disjoint | 4 | 310,276 | 341,673 | 10.7 | 12.3 | 18.3 | 3,192 |
| Shared | Same | 1 | 93,415 | 89,279 | 9.1 | 14.9 | 17.8 | 3,192 |
| Shared | Same | 2 | 184,625 | 184,396 | 10.3 | 11.1 | 16.1 | 3,192 |
| Shared | Same | 4 | 345,499 | 343,398 | 10.9 | 12.5 | 16.7 | 3,192 |
| Per worker | Disjoint | 1 | 74,625 | 76,072 | 9.4 | 16.9 | 22.7 | 3,192 |
| Per worker | Disjoint | 2 | 194,103 | 194,966 | 9.8 | 10.6 | 16.8 | 3,192 |
| Per worker | Disjoint | 4 | 352,903 | 355,322 | 9.8 | 13.8 | 19.0 | 3,192 |
| Per worker | Same | 1 | 108,547 | 103,805 | 8.8 | 9.3 | 14.7 | 3,192 |
| Per worker | Same | 2 | 184,644 | 178,760 | 10.2 | 11.0 | 15.8 | 3,192 |
| Per worker | Same | 4 | 352,452 | 346,220 | 10.7 | 12.0 | 16.9 | 3,192 |

### Readers during publication

One reader and one writer started together 100 times. Each cycle
checked 128 reads, then verified the repository after publication.
The writer either replaced 10,000 packed refs while preserving file
size and timestamp, or added one commit and repacked a 1,000-commit
merge history. Each row covers 12,800 requests on .NET 11 with SHA-1.
Handles count the whole process after warmup and at the end.

| Concurrent read | p50 µs | p95 µs | p99 µs | Median B | Handles |
| --- | ---: | ---: | ---: | ---: | ---: |
| Resolve main during packed-ref replacement | 39.6 | 48.4 | 115.0 | 2,528 | 52 / 52 |
| Verify a raw commit during repack | 9.8 | 11.2 | 25.5 | 1,384 | 58 / 58 |

### Concurrent spills and cancellation

Four workers shared a repository and read the same 2 MiB blob
100 times each. The whole blob contains high-entropy data. The delta
case reads text through eight mixed deltas and can reuse a verified
compressed copy. Throughput includes
checking all returned bytes. Peak RSS covers the whole first process.

| Blob | MiB/s | Repeat MiB/s | Median B/read | Peak RSS MiB |
| --- | ---: | ---: | ---: | ---: |
| Whole | 1,026.2 | 1,116.0 | 6,272 | 74.8 |
| Depth eight | 2,838.6 | 2,947.2 | 2,016 | 101.1 |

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
repeated 58 cases, including those near the limit or with wide spreads.
The single-pack shuffled batch was split in the full runs at
1.113 and 1.081. Both repeats were within the limit at 1.088 and 1.085.
Four more measurements of that batch ranged from 1.077 to 1.090.
The other 57 decisions agreed in every run.
Each release seed ran four times alongside the reader comparisons
and four more times separately.

Five load samples before and after each paired run showed at most
0.50% busy CPU time. During those comparisons the other three vCPUs
averaged at most 0.08% busy each, with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs covering all 15 ranges used the same prepared
packs. Their ratios were 0.547 and 0.536 for fixed blocks, 0.553 and 0.545
for dynamic blocks without delta search and 0.708 and 0.697 with delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
