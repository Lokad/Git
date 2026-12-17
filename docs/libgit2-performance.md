# Reader performance against libgit2

In **55 of 110 cases**, Lokad.Git was faster than libgit2 or within 10%
of its time in both full runs. The largest gap was a two-dot range
returning 100 commits from a history of 100,000. It took 57.78 ms with
Lokad.Git and 0.33 ms with libgit2. Lokad.Git checks the entire
reachable graph for the first range.

On a fresh repository with 10,000 commits and regular merges, walking
the full history took 15.0 ms with Lokad.Git and 24.5 ms with libgit2.
Selecting the last 100 by a two-dot range took 5.21 ms with Lokad.Git
and 0.32 ms with libgit2.

Of the 51 cases that exceeded the limit in both runs, 25 were reference
lookups, including every lookup by name on the 10,000-reference fixture.
Four cached commit lookups met the limit in only one full run.

| Family | Met in both | Total | Cases over the limit in at least one run |
| --- | ---: | ---: | --- |
| Basic reader operations (`baseline`) | 25 | 28 | Warm packed release with two independent lookups and both cached commit lookups |
| Git repacks | 3 | 6 | All three two-dot ranges |
| References | 1 | 28 | All except the miss on 10 names |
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
| Open loose repository | 16.991 | 29.206 | 0.581 | 0.579–0.583 | 0.592 | 6,792 |
| Open packed repository | 23.804 | 29.130 | 0.816 | 0.808–0.822 | 0.830 | 8,544 |
| Loose release, independent, warm | 34.156 | 35.201 | 0.970 | 0.967–0.980 | 0.975 | 8,600 |
| Packed release, independent, warm | 33.833 | 22.623 | 1.509 | 1.469–1.517 | 1.498 | 7,608 |
| Packed release, paired, warm | 21.277 | 21.589 | 0.985 | 0.969–0.993 | 0.982 | 6,496 |
| Short branch, 10,000 refs, warm | 46.410 | 8.802 | 5.279 | 5.264–5.474 | 5.359 | 2,528 |
| 1,000 commits, first-parent walk, warm | 27.914 | 28.537 | 0.979 | 0.973–0.989 | 0.989 | 376 |
| 1,000 commits, first-parent walk, fresh | 1,138.225 | 2,139.823 | 0.532 | 0.529–0.544 | 0.533 | 1,280,626 |
| Same IDs, Git level 1, fresh | 1,127.248 | 2,135.238 | 0.526 | 0.522–0.531 | 0.534 | 1,280,626 |
| Same IDs, Git default without deltas, fresh | 1,950.116 | 3,237.311 | 0.602 | 0.599–0.610 | 0.610 | 1,280,628 |
| Same IDs, Git default with delta search, fresh | 1,954.306 | 3,231.586 | 0.604 | 0.602–0.607 | 0.606 | 1,280,628 |
| 10,000 commits with merges, fresh | 15,023.513 | 24,518.220 | 0.612 | 0.603–0.621 | 0.567 | 14,119,944 |
| First 100 in time order, fresh | 808.766 | 23,516.640 | 0.034 | 0.034–0.035 | 0.029 | 1,479,427 |
| Full topological walk, fresh | 14,989.737 | 24,168.300 | 0.618 | 0.611–0.625 | 0.600 | 15,669,064 |
| Range of 100, 1,000 commits with merges, fresh | 624.074 | 319.080 | 1.960 | 1.935–1.966 | 1.933 | 329,041 |
| Range of 100, 10,000 commits with merges, fresh | 5,210.078 | 321.210 | 16.216 | 16.063–16.428 | 15.428 | 1,518,815 |
| Range of 100, 20,000 commits with merges, fresh | 10,179.450 | 334.084 | 30.420 | 30.302–31.855 | 29.628 | 2,844,851 |
| Range of 100, 25,000 commits with merges, fresh | 13,587.367 | 324.079 | 41.818 | 41.552–42.203 | 39.857 | 2,822,331 |
| Range of 100, 100,000 commits with merges, fresh | 57,781.950 | 333.782 | 166.798 | 163.401–179.807 | 170.208 | 10,697,072 |
| Range of 100, 10,000 commits, newest first, fresh | 5,074.229 | 320.185 | 15.849 | 15.831–16.080 | 15.425 | 1,518,827 |
| Range of 100, 10,000 commits, grouped by type, fresh | 5,046.275 | 323.674 | 15.588 | 15.538–15.978 | 15.159 | 1,518,827 |
| Range of 100, 10,000 commits, even and odd halves, fresh | 5,208.191 | 324.747 | 16.029 | 15.908–16.048 | 15.605 | 1,518,887 |
| Range of 100, 10,000 commits, shuffled, fresh | 11,515.700 | 330.791 | 34.661 | 34.016–35.585 | 34.423 | 1,518,875 |
| Range of 100, 10,000 commits, long fork, fresh | 5,038.000 | 327.010 | 15.441 | 15.351–15.532 | 15.044 | 1,517,011 |
| Range of 100, 10,000 commits, long fork in two packs, fresh | 5,784.010 | 350.256 | 16.473 | 16.365–16.514 | 15.977 | 2,343,923 |
| Range of 100, 10,000 commits, Git level 1, fresh | 5,039.167 | 334.487 | 15.038 | 14.993–15.189 | 15.129 | 1,518,827 |
| Range of 100, 10,000 commits, Git default without deltas, fresh | 13,586.233 | 462.809 | 29.433 | 29.066–29.926 | 29.201 | 1,518,839 |
| Range of 100, 10,000 commits, Git default with delta search, fresh | 16,552.643 | 532.478 | 31.203 | 30.891–31.416 | 31.054 | 5,168,472 |
| 64 raw reads across 64 packs, warm | 1,657.588 | 687.799 | 2.410 | 2.407–2.415 | 2.444 | 235,523 |
| Absent ID in 64 packs, warm | 151.707 | 64.683 | 2.346 | 2.335–2.354 | 2.334 | 1,936 |
| Path 32 directories deep, fresh | 107.248 | 105.336 | 1.017 | 0.980–1.024 | 1.017 | 167,516 |
| Last of 10,000 files, fresh | 1,298.907 | 1,473.665 | 0.875 | 0.852–0.884 | 0.909 | 863,342 |
| 3,000 shuffled paths, warm | 1,607.956 | 4,161,140.600 | <0.001 | <0.001 | <0.001 | 984,000 |
| Equal roots, warm | 0.050 | 3,154.689 | <0.001 | <0.001 | <0.001 | 0 |
| 100 scattered edits, warm | 1,214.310 | 3,183.108 | 0.381 | 0.379–0.384 | 0.380 | 22,352 |
| Whole tree, 12,500 changes, both modes and IDs, warm | 2,013.756 | 3,870.742 | 0.519 | 0.518–0.534 | 0.474 | 2,700,752 |
| 4 KiB packed blob, warm | 0.175 | 7.284 | 0.024 | 0.024–0.024 | 0.028 | 4,184 |
| 4 KiB packed blob, fresh | 41.876 | 71.446 | 0.586 | 0.585–0.588 | 0.592 | 19,360 |
| 8 MiB loose blob, warm | 19,698.117 | 22,701.320 | 0.866 | 0.853–0.874 | 0.869 | 10,192 |
| 512 KiB text, verified, warm | 450.222 | 1,081.601 | 0.415 | 0.414–0.419 | 0.352 | 526,451 |
| 512 KiB random bytes, verified, warm | 1,329.082 | 2,073.679 | 0.640 | 0.638–0.678 | 0.633 | 526,451 |
| 64 MiB text, verified, warm | 85,533.300 | 171,557.800 | 0.495 | 0.492–0.502 | 0.495 | 2,640 |
| 32 mixed deltas, fresh | 129.154 | 85.833 | 1.505 | 1.500–1.508 | 1.513 | 45,833 |
| 8 mixed deltas, 256 KiB, verified, warm | 34.938 | 345.937 | 0.101 | 0.100–0.102 | 0.088 | 263,795 |
| 50 mixed deltas, 256 KiB text, verified, warm | 35.265 | 345.916 | 0.102 | 0.101–0.103 | 0.089 | 263,803 |
| 50 mixed deltas, 256 KiB binary, verified, warm | 50.885 | 348.662 | 0.146 | 0.145–0.146 | 0.130 | 263,795 |
| 8 mixed deltas, 2 MiB, verified, warm | 13,654.667 | 4,697.524 | 2.907 | 2.901–2.914 | 2.860 | 37,688 |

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
| `loose-Commit-warm` | 0.025 | 0.030 | 0.829 | 0.828–0.833 | 1.184 | 0 |
| `loose-Diff-warm` | 1.192 | 6.178 | 0.193 | 0.192–0.194 | 0.193 | 1,952 |
| `loose-Release-fresh` | 131.080 | 144.255 | 0.907 | 0.905–0.910 | 0.922 | 69,937 |
| `loose-ReleasePair-warm` | 28.337 | 35.120 | 0.807 | 0.804–0.812 | 0.815 | 7,416 |
| `loose-ReleasePair-fresh` | 124.806 | 143.912 | 0.867 | 0.850–0.868 | 0.885 | 68,753 |
| `packed-Commit-warm` | 0.025 | 0.030 | 0.827 | 0.825–0.830 | 1.194 | 0 |
| `packed-Diff-warm` | 1.199 | 6.236 | 0.191 | 0.188–0.194 | 0.193 | 1,952 |
| `packed-Release-fresh` | 87.505 | 111.708 | 0.784 | 0.778–0.790 | 0.802 | 30,153 |
| `packed-ReleasePair-fresh` | 76.222 | 111.819 | 0.681 | 0.677–0.683 | 0.698 | 29,041 |
| `wide-Find-warm` | 0.090 | 120.367 | <0.001 | <0.001 | <0.001 | 0 |
| `deep-Find-warm` | 0.106 | 1.101 | 0.096 | 0.095–0.099 | 0.093 | 0 |
| `history-Diff-warm` | 120.764 | 299.269 | 0.404 | 0.403–0.410 | 0.397 | 1,328 |
| `wide-Find-fresh` | 184.192 | 197.389 | 0.934 | 0.927–0.939 | 0.929 | 183,069 |
| `history-Diff-fresh` | 381.856 | 419.418 | 0.910 | 0.897–0.914 | 0.897 | 224,758 |
| `Loose4MiB-Blob-warm` | 9,736.408 | 11,269.255 | 0.863 | 0.861–0.866 | 0.864 | 6,072 |
| `Delta32x4KiB-Blob-warm` | 0.173 | 5.850 | 0.030 | 0.029–0.030 | 0.034 | 4,184 |
| `Delta32x4KiB-Blob-fresh` | 73.533 | 84.332 | 0.870 | 0.858–0.884 | 0.874 | 47,569 |
| `refs10-branch-Reference-warm` | 14.870 | 8.464 | 1.757 | 1.715–1.767 | 1.787 | 2,528 |
| `refs10-branch-Resolve-warm` | 15.718 | 8.612 | 1.826 | 1.820–1.836 | 1.843 | 3,168 |
| `refs10-tag-Reference-warm` | 14.710 | 5.621 | 2.618 | 2.607–2.626 | 2.629 | 2,488 |
| `refs10-tag-Resolve-warm` | 15.643 | 5.846 | 2.672 | 2.665–2.683 | 2.701 | 3,072 |
| `refs10-full-branch-Reference-warm` | 10.233 | 2.867 | 3.569 | 3.559–3.581 | 3.618 | 1,360 |
| `refs10-full-branch-Resolve-warm` | 11.185 | 3.095 | 3.614 | 3.605–3.623 | 3.693 | 2,000 |
| `refs10-full-tag-Reference-warm` | 10.223 | 2.884 | 3.549 | 3.533–3.699 | 3.628 | 1,344 |
| `refs10-full-tag-Resolve-warm` | 11.150 | 3.100 | 3.603 | 3.596–3.612 | 3.655 | 1,960 |
| `refs10-override-Reference-warm` | 20.927 | 10.503 | 1.993 | 1.983–2.001 | 2.010 | 2,976 |
| `refs10-override-Resolve-warm` | 21.865 | 10.661 | 2.049 | 2.044–2.060 | 2.080 | 3,592 |
| `refs10-miss-Reference-warm` | 14.782 | 13.861 | 1.067 | 1.061–1.070 | 1.081 | 2,576 |
| `refs10-Commit-warm` | 0.025 | 0.030 | 0.837 | 0.821–0.860 | 1.252 | 0 |
| `refs10-Endpoints-warm` | 29.639 | 14.541 | 2.040 | 2.028–2.045 | 2.061 | 5,160 |
| `refs10-EndpointPair-warm` | 18.669 | 14.490 | 1.288 | 1.285–1.292 | 1.296 | 4,048 |
| `refs10000-branch-Resolve-warm` | 48.159 | 8.989 | 5.365 | 5.342–5.490 | 5.392 | 3,168 |
| `refs10000-tag-Reference-warm` | 46.238 | 5.897 | 7.852 | 7.819–7.879 | 7.993 | 2,488 |
| `refs10000-tag-Resolve-warm` | 47.842 | 6.125 | 7.791 | 7.732–7.829 | 7.976 | 3,072 |
| `refs10000-full-branch-Reference-warm` | 41.914 | 2.979 | 14.099 | 13.894–14.305 | 14.184 | 1,360 |
| `refs10000-full-branch-Resolve-warm` | 43.084 | 3.187 | 13.498 | 13.367–13.590 | 13.782 | 2,000 |
| `refs10000-full-tag-Reference-warm` | 41.850 | 3.015 | 13.887 | 13.820–13.985 | 14.139 | 1,344 |
| `refs10000-full-tag-Resolve-warm` | 44.103 | 3.240 | 13.607 | 13.343–13.730 | 13.714 | 1,960 |
| `refs10000-override-Reference-warm` | 53.177 | 10.820 | 4.883 | 4.850–5.049 | 4.959 | 2,976 |
| `refs10000-override-Resolve-warm` | 54.306 | 10.974 | 4.940 | 4.891–4.997 | 5.007 | 3,592 |
| `refs10000-miss-Reference-warm` | 46.536 | 14.402 | 3.222 | 3.207–3.242 | 3.286 | 2,576 |
| `refs10000-Commit-warm` | 0.025 | 0.030 | 0.836 | 0.830–0.838 | 1.183 | 0 |
| `refs10000-Endpoints-warm` | 93.188 | 15.211 | 6.127 | 6.093–6.203 | 6.202 | 5,160 |
| `refs10000-EndpointPair-warm` | 50.432 | 15.301 | 3.297 | 3.268–3.440 | 3.387 | 4,048 |
| `linear10000-History-fresh` | 13,907.086 | 23,994.000 | 0.583 | 0.573–0.591 | 0.586 | 14,031,944 |
| `linear10000-100-History-fresh` | 798.518 | 23,094.380 | 0.035 | 0.034–0.035 | 0.029 | 1,478,547 |
| `linear10000-Range-fresh` | 5,120.746 | 323.364 | 15.836 | 15.541–15.958 | 15.224 | 1,516,891 |
| `packs1-RawSeries-warm` | 1,640.362 | 556.235 | 2.951 | 2.939–2.966 | 2.960 | 235,523 |
| `packs1-Missing-warm` | 10.210 | 10.027 | 1.021 | 1.002–1.024 | 1.029 | 1,936 |
| `packs8-RawSeries-warm` | 1,641.971 | 573.431 | 2.861 | 2.858–2.873 | 2.890 | 235,523 |
| `packs8-Missing-warm` | 25.658 | 15.312 | 1.673 | 1.670–1.679 | 1.687 | 1,936 |
| `text64k-RawSeries-warm` | 55.340 | 122.604 | 0.451 | 0.448–0.452 | 0.451 | 67,626 |
| `entropy64k-RawSeries-warm` | 174.271 | 253.884 | 0.687 | 0.684–0.688 | 0.685 | 67,626 |
| `looseEntropy2m-RawSeries-warm` | 6,670.728 | 8,485.914 | 0.786 | 0.785–0.789 | 0.788 | 10,136 |
| `entropy2m-RawSeries-warm` | 6,756.741 | 8,400.050 | 0.804 | 0.801–0.805 | 0.798 | 6,760 |
| `ofs1-RawSeries-warm` | 12.731 | 5.538 | 2.295 | 2.265–2.302 | 2.277 | 5,728 |
| `ofs1-Blob-fresh` | 46.465 | 72.748 | 0.640 | 0.635–0.659 | 0.646 | 24,897 |
| `ofs8-RawSeries-warm` | 12.661 | 5.577 | 2.268 | 2.264–2.279 | 2.275 | 5,728 |
| `ofs8-Blob-fresh` | 65.414 | 74.981 | 0.873 | 0.870–0.876 | 0.881 | 29,657 |
| `mixed32-RawSeries-warm` | 12.698 | 5.806 | 2.187 | 2.171–2.218 | 2.187 | 5,728 |
| `tree10000-first-Find-fresh` | 1,298.044 | 1,473.626 | 0.881 | 0.875–0.891 | 0.905 | 863,346 |
| `tree10000-middle-Find-fresh` | 1,297.513 | 1,473.818 | 0.880 | 0.874–0.883 | 0.911 | 863,346 |
| `tree10000-MissingPath-warm` | 0.352 | 1,383.336 | <0.001 | <0.001 | <0.001 | 128 |

</details>

The release check resolves an annotated tag and a branch, reads both
commits, copies a file, compares changed paths and walks first parents.
`ReadCommitPair("v1", "main")` shares a packed-ref snapshot within the
operation. Independent calls each check the current table and can observe
different versions. The native operation is identical for both comparisons.

The four cached lookups by commit ID took about 25 ns with Lokad.Git
in the first full run and 35–38 ns in the second. Libgit2 took about
30 ns in both. All four met the limit in two independent repeats, with
ratios of 0.819–0.963. Six more processes measuring just these lookups
and the warm first-parent walk put all four at 24.8–26.2 ns. The
counts above use the full runs.

The 1,000-commit walks use commit lookups and first parents on both sides.
The warm walk took 27.9 and 28.3 µs with Lokad.Git and 28.5 and 28.6 µs with
libgit2. In the six processes focused on cached reads, one warm walk
took 37.5 µs and exceeded the limit. The other five took 27.9–28.6 µs.
Two additional processes measured ratios of 0.991 and 0.983.
For fresh walks on Git repacks they measured 0.539 and 0.531 at level 1,
0.612 and 0.601 at default compression without delta search and
0.608 and 0.605 with delta search.

The missing name among ten references came in at 1.067 and 1.081.
Two extra runs put it at 1.079 and 1.093. Full branch names on
the 10,000-reference fixture measured 14.127 and 14.209
for the direct ID.

The 10,000-commit cases compare Lokad.Git's decoded commits with libgit2
revwalk IDs. Limiting a walk to 100 results and excluding all ancestors
of a specified commit are different queries. The fixture has unique
increasing dates. The readers can order other graphs differently,
especially with skewed clocks. Two further runs put fresh two-dot
ranges at 15.560 and 15.245 times libgit2's time on the linear graph
and 15.781 and 15.509 times on the merge graph. For the 100,000-commit
merge graph the ratios were 173.867 and 172.525.

The same runs measured 0.609 and 0.592 for the full topological
walk on the merge graph. The first 100 commits in time order
gave ratios of 0.030 and 0.028.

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
copy delivered 748 MiB/s with Lokad.Git and 373 MiB/s with libgit2.
The depth-50 binary workload edits byte zero on every version.
The depth-eight spill took 13.7 and 13.6 ms with Lokad.Git and
4.7 and 4.8 ms with libgit2. The paired median ratios were 2.907 and 2.860.
Additional runs measured 2.250 and 2.265 for the spill and 0.369 and 0.348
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
| First report, 1 | 5,534.2 | 232.2 | 24.105 | 22.084–25.240 | 23.672 | 1,377,112 |
| Later updates, 7 | 179.1 | 184.8 | 0.969 | 0.937–0.994 | 0.965 | 51,841 |
| Unchanged tips, 56 | 90.7 | 107.6 | 0.843 | 0.831–0.858 | 0.835 | 20,264 |
| All updates including first, 8 | 848.5 | 190.5 | 4.506 | 4.206–4.653 | 4.372 | 217,500 |

The first request pays for checking the complete ancestry of 10,000
commits. A prior verified tip lets Lokad.Git skip older history when all paths
from both endpoints reach it. A side branch that forked earlier can force
a full traversal.

Each row uses the median of 11 pass means. Ratios compare matching groups
within each pass. The repeat reversed which caller ran first. Both seeds
met the target for unchanged tips in every run. First reports took
22.7–24.1 times libgit2's time across the two seeds and four runs.

**Later updates met the limit in all four runs on each seed.**
The two additional runs measured 0.966 and 0.964 on the default seed.
The held-out seed (731204) measured 0.962, 0.933, 0.955 and 0.944.

With default runtime settings and the held-out seed, .NET 11 took 16.7 ms
for the first request and averaged 233 µs across the seven later updates.
.NET 10 took 16.6 ms and 237 µs. Each runtime ran this sequence once.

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
32-byte blob. Above 65,535 objects, a dense pack can use one bit per
eight bytes to locate entry starts. Each 256-byte block records the
number of earlier starts. Counting the set bits up to an entry gives
its position in pack order. The reader checks the exact offset and
uses sorted offsets for sparse packs, large offsets or bucket collisions.

| Format | Objects | ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: | ---: |
| SHA-1 | 65,534 | 1.841 | 1.834 | 2,894,104 |
| SHA-1 | 65,535 | 1.071 | 1.070 | 2,894,152 |
| SHA-1 | 65,536 | 1.354 | 1.347 | 2,196,720 |
| SHA-256 | 65,534 | 2.492 | 2.500 | 3,681,304 |
| SHA-256 | 65,535 | 2.543 | 2.531 | 3,681,360 |
| SHA-256 | 65,536 | 1.867 | 1.819 | 2,983,944 |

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
| Start process and read a file | 153.427 | 153.835 | 35,928 |
| Confirm an ancestor | 4.061 | 4.087 | 3,366,632 |
| Rule out an unrelated root | 3.003 | 3.037 | 3,367,424 |
| Find both merge bases | 3.065 | 3.103 | 3,690,408 |
| Walk the symmetric difference | 3.188 | 3.199 | 4,092,368 |
| Read the first commit | 0.097 | 0.088 | 127,808 |
| Walk in time order | 2.985 | 2.980 | 3,447,192 |
| Walk in topological order | 3.020 | 3.110 | 3,771,336 |
| Walk to a shallow boundary | 1.505 | 1.526 | 1,891,088 |
| Stop at the first recursive file | 0.239 | 0.229 | 250,832 |
| Find the last shared file across 128 roots | 0.676 | 0.678 | 617,768 |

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
| Lightweight | Increasing, fresh | 1,558.6 | 1,571.0 | 1,540,944 |
| Lightweight | Increasing, warm | 1,263.1 | 1,262.2 | 972,232 |
| Lightweight | Skewed, fresh | 1,509.3 | 1,511.2 | 1,540,832 |
| Lightweight | Skewed, warm | 1,247.3 | 1,254.5 | 971,696 |
| Lightweight and two annotations | Increasing, fresh | 1,534.2 | 1,557.2 | 1,547,880 |
| Lightweight and two annotations | Increasing, warm | 1,264.6 | 1,272.0 | 972,584 |
| Lightweight and two annotations | Skewed, fresh | 1,511.8 | 1,520.7 | 1,547,736 |
| Lightweight and two annotations | Skewed, warm | 1,260.4 | 1,279.6 | 972,048 |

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
| SHA-1 | 1,000 | 0.76 | 0.78 | 329,032 | 0.77 | 0.75 | 328,976 |
| SHA-1 | 10,000 | 5.42 | 5.54 | 1,518,640 | 5.40 | 5.24 | 1,518,584 |
| SHA-1 | 20,000 | 10.78 | 11.14 | 2,844,552 | 10.91 | 10.62 | 2,844,496 |
| SHA-1 | 25,000 | 13.70 | 14.01 | 2,822,256 | 13.57 | 13.20 | 2,822,200 |
| SHA-1 | 100,000 | 56.20 | 56.80 | 10,696,960 | 55.27 | 56.80 | 10,696,904 |
| SHA-256 | 1,000 | 1.24 | 1.20 | 370,936 | 1.07 | 1.06 | 370,880 |
| SHA-256 | 10,000 | 10.43 | 9.95 | 1,884,544 | 9.89 | 9.73 | 1,884,488 |
| SHA-256 | 20,000 | 20.31 | 19.76 | 3,570,456 | 19.28 | 18.99 | 3,570,400 |
| SHA-256 | 25,000 | 25.25 | 24.52 | 3,777,656 | 24.15 | 23.71 | 3,777,600 |
| SHA-256 | 100,000 | 102.97 | 101.16 | 14,501,760 | 101.47 | 97.65 | 14,501,704 |

The full .NET 11 walk opens the repository and decodes all 100,000
commits in time order. The runner checks the generated sequence outside
the timings.

| Format | Full walk ms | Repeat ms | Allocated B |
| --- | ---: | ---: | ---: |
| SHA-1 | 161.67 | 164.05 | 130,023,080 |
| SHA-256 | 170.53 | 172.47 | 138,862,744 |

The full walk uses a separate traversal from the two-dot range. The
table uses 11 requests per process in isolation. Two more SHA-256
processes that also measured short ranges gave medians of 181.52 and
181.07 ms over 13 full walks each. The first allocated 138,862,744 bytes per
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
| SHA-1 | Newest first | 5.49 | 5.18 | 1,518,640 | 5.03 | 4.91 | 1,518,584 |
| SHA-1 | Grouped by type | 5.05 | 5.13 | 1,518,640 | 4.99 | 5.05 | 1,518,584 |
| SHA-1 | Even and odd halves | 5.75 | 5.29 | 1,518,712 | 5.20 | 5.01 | 1,518,656 |
| SHA-1 | Shuffled | 11.87 | 11.40 | 1,518,712 | 11.18 | 10.92 | 1,518,656 |
| SHA-1 | Long fork | 5.73 | 5.52 | 1,516,824 | 5.39 | 5.23 | 1,516,768 |
| SHA-1 | Long fork in two packs | 5.98 | 5.76 | 2,343,728 | 5.70 | 5.55 | 2,343,600 |
| SHA-256 | Newest first | 10.82 | 9.44 | 1,884,544 | 10.39 | 9.21 | 1,884,488 |
| SHA-256 | Grouped by type | 9.50 | 9.54 | 1,884,544 | 9.33 | 9.14 | 1,884,488 |
| SHA-256 | Even and odd halves | 9.64 | 9.60 | 1,884,616 | 9.47 | 9.37 | 1,884,560 |
| SHA-256 | Shuffled | 18.18 | 17.02 | 1,884,616 | 17.96 | 16.54 | 1,884,560 |
| SHA-256 | Long fork | 9.68 | 9.38 | 1,882,488 | 9.73 | 9.05 | 1,882,432 |
| SHA-256 | Long fork in two packs | 10.08 | 10.23 | 2,710,544 | 10.00 | 9.80 | 2,710,416 |

The reader checks the other parent of a merge before following a
single-parent chain. It can check short branches in the same 16 KiB
window and still follow long branches depth first. When a request
crosses a nearby edge, the reader puts seven eighths of the remaining
space in the direction of travel. A distant jump can use a second
16 KiB window on the same handle. It reads just the entry if it fits
and the window has no nearby data. Both buffers return to the pool
when the traversal changes packs or ends.

The table counts `pread64` calls and bytes returned for pack files in
one separate local Linux trace per SHA-1 request on .NET 11. The counts exclude
index files, fixture setup and the Git checks. They describe the bytes
returned by the OS. Physical disk traffic can differ. Each history has 10,000
commits unless stated otherwise.

| Layout | Pack reads | Bytes read |
| --- | ---: | ---: |
| Oldest first | 200 | 3,228,369 |
| Oldest first, 100,000 commits | 1,930 | 31,572,776 |
| Newest first | 198 | 3,200,572 |
| Grouped by type | 149 | 2,408,480 |
| Even and odd halves | 274 | 4,347,104 |
| Shuffled | 9,939 | 4,632,663 |
| Long fork | 197 | 3,154,515 |
| Long fork in two packs | 207 | 3,194,205 |
| Git repack with delta search | 476 | 4,361,726 |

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
In two independent repeats, the ratios were 15.022 and 14.941 for
fixed blocks, 29.476 and 29.432 for dynamic blocks and 31.107 and
31.446 with delta search. Check the reported block counts when
reproducing these cases. Git can select different encodings at the
same compression level.

| Runtime | Format | Blocks | Lokad.Git ms | Repeat ms | Lokad.Git B |
| --- | --- | --- | ---: | ---: | ---: |
| .NET 10 | SHA-1 | Fixed | 5.20 | 5.10 | 1,518,640 |
| .NET 10 | SHA-1 | Dynamic | 13.73 | 13.51 | 1,518,640 |
| .NET 11 | SHA-1 | Fixed | 4.98 | 4.97 | 1,518,584 |
| .NET 11 | SHA-1 | Dynamic | 13.48 | 13.36 | 1,518,584 |
| .NET 10 | SHA-256 | Fixed | 9.74 | 9.58 | 1,884,544 |
| .NET 10 | SHA-256 | Dynamic | 19.22 | 19.65 | 1,884,768 |
| .NET 11 | SHA-256 | Fixed | 9.12 | 9.20 | 1,884,488 |
| .NET 11 | SHA-256 | Dynamic | 18.69 | 18.71 | 1,884,936 |

Two longer .NET 11 runs of 91 SHA-1 requests per layout measured
4.93 and 4.95 ms for fixed blocks, 13.46 and 13.42 ms for dynamic blocks.

Both layouts verify older ancestry before returning the range. On AVX2
processors the reader checks up to 16 SHA-1 commits at a time on the
calling thread. It groups payloads of up to 300 bytes separately from
those of 301 to 1,515 bytes. Larger ones are checked individually.
Each commit has its own hash state. The benchmark VM
uses AVX-512 instructions to rotate all 16 words together. Other
processors can have different costs for these vector operations.

The reader decodes consecutive fixed Huffman blocks in one output
buffer. On AVX2 it can decode up to 32 consecutive eight-bit literals
at once. It also handles single dynamic blocks in zlib streams up to
1,024 bytes with literal and length codes up to ten bits and distance
codes up to six bits. It reads up to eight code lengths from one load.
With 256-bit vector support it checks 32 lengths at a time to find the
symbols in use. Other encodings go through the framework zlib reader.

For long ranges the reader borrows a 256 KiB array from the pool. In
packs of 2,048 to 65,535 objects it does so after 512 lookups. From
65,536 through 1,048,576 objects it waits for one lookup per 32 objects.
Each slot points to the last ID with a given two-byte prefix. The
reader checks up to 12 adjacent IDs in reverse order, then falls back
to binary search. A hit requires an exact match of the entire ID.

The walk returns the array on exit. The allocation columns reflect
warm pools. On a local Linux machine the first 100-result range over
100,000 commits allocated 10.99 MB on both runtimes. Opening a new
reader for the next request in the same process allocated 10.70 MB on each.

### Cost of checking ancestry

The cost depends on how the pack stores the commits. On the shuffled
pack, refilling the read buffers took about a quarter of the time spent
checking ancestry. With Git's default compression and delta search
disabled, decompression took 73%.

| SHA-1 history | Requests | Commit hash checks | Decompression | Parent ID lookup | Header parsing | Pack buffer refills |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 100,000 commits, oldest first | 90 | 30% | 23% | 12% | 8% | 4% |
| 10,000 commits, shuffled | 440 | 22% | 22% | 5% | 8% | 24% |
| 10,000 commits, Git default compression | 310 | 13% | 73% | 2% | 3% | <1% |

These are shares of sampled thread time inside `CheckTwoDotRange` in
separate local Linux profiles with `dotnet-trace` on .NET 11. The
profiles include validation and warmup calls in addition to the listed
requests. Hash checks include preparing and flushing batches and checking
individual payloads. Parent lookup covers the primary pack's ancestry
index. The columns omit setup, including opening the index, and other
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
| SHA-1 | Fresh | 16,752.30 | 16,647.63 | 5,168,224 |
| SHA-1 | Identical | 2.92 | 2.88 | 552 |
| SHA-1 | Alternating | 21.71 | 21.78 | 76,176 |
| SHA-256 | Fresh | 21,243.81 | 21,494.07 | 5,591,064 |
| SHA-256 | Identical | 2.75 | 2.69 | 552 |
| SHA-256 | Alternating | 21.03 | 20.96 | 76,176 |

While a pack is open, a walk can reuse small verified commit delta bases
within an estimated 1 MiB budget.
An identical completed query can reuse the result.
The alternating queries still need to establish the common boundary.
Two longer SHA-1 runs of 55 requests per case both measured 2.85 µs
for identical queries. Alternating endpoints took 20.74 and 21.02 µs.
Fresh queries took 16.35 and 16.86 ms.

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
| libgit2, first parents | 24.91 | 24.37 | 11,128,976 |
| libgit2, all parents | 75.52 | 78.40 | 29,633,248 |
| libgit2, range of 243 commits | 57.59 | 57.20 | 6,130,384 |
| libgit2, 15,631 files | 20.46 | 20.53 | 13,881,656 |
| libgit2, 4,096 shuffled paths | 23.82 | 21.95 | 4,448,600 |
| libgit2, four blobs | 4.56 | 4.48 | 1,817,656 |
| GitHub Explore, first parents | 19.73 | 19.38 | 8,310,464 |
| GitHub Explore, all parents | 58.61 | 58.21 | 23,546,976 |
| GitHub Explore, range of 321 commits | 44.44 | 44.59 | 4,041,984 |
| GitHub Explore, 2,254 files | 6.25 | 6.28 | 4,417,912 |
| GitHub Explore, 2,254 shuffled paths | 3.54 | 3.49 | 1,544,448 |
| GitHub Explore, four blobs | 1.43 | 1.44 | 655,928 |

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

On 16–17 December 2026 we used Release builds on an Ubuntu 24.04 x64 VM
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
100-commit limit and the first-parent walks. Each release seed ran
four times.

Five load samples before and after each full run showed at most 0.25%
busy CPU time. One sample before a focused run reached 4.51%. During
the paired comparisons the other three vCPUs were at most 0.09% busy,
with no reported steal time.

The three Git repacks for first-parent walks preserve the same 3,035
objects. Git 2.54 produced fixed blocks at level 1 and dynamic blocks at
default compression. Only default delta search produced deltas, two
trees. The three repacks for ranges preserve a separate set of 30,000
objects. At level 1 and default compression without deltas, the full
runs used the same prepared packs as the managed comparison. With
delta search, 9,145 commits used dynamic blocks. The pack had 855 deltas.
Git checked each pack and both readers returned the same ordered IDs.

The two additional runs of all 15 ranges used the same prepared packs.
Their ratios were 15.050 and 14.994 for fixed blocks, 28.595 and 29.467
for dynamic blocks without delta search and 30.772 and 30.868 with
delta search.

These measurements cover warm OS pages on Linux. Cold storage, Windows
performance and network throughput remain unmeasured. Raw measurements,
traces and snapshot identifiers stay local.
