# Managed workloads

Use this runner to measure a complete operation on .NET 10 or 11.
It generates disposable repositories and verifies results before timing.
Start with a user workflow such as checkout, a mirror refresh or a release
report. Use [local snapshots](#opt-in-local-snapshots) to check how well
the generated workload represents your repository.

## Run from the repository root

```sh
dotnet restore Lokad.Git.slnx --locked-mode
dotnet build Lokad.Git.slnx -c Release --no-restore
mkdir -p tmp/scenarios
app=benchmarks/Lokad.Git.Workloads/bin/Release/net11.0/Lokad.Git.Workloads.dll
dotnet "$app" --smoke
dotnet "$app" --sha256 --smoke
dotnet "$app" --filter 'fetch-*,release-replay' > tmp/scenarios/reports.csv
dotnet "$app" --large --filter 'checkout-4096,status-*-4096' > tmp/scenarios/worktree.csv
dotnet "$app" --parallel --samples 2000 > tmp/scenarios/workers.csv
```

Use .NET 10 for correctness checks only. `--smoke` checks smaller
inputs without timing them. `--git` enables extra checks and fixtures
using an installed Git. The default format is SHA-1 and the default
`--seed` is 1729. Keep generated reports under ignored `tmp/`.

## Compare a mirror and working clone with Git

Run the [paired workload](cli.py) with Python 3 and Git on Linux. It
generates 36,000 mainline commits, 20,003 files, three merges, over
2,000 branches and 40 old tags. The two clients use independent stores.
Protocol v2 runs a local Git upload-pack without network latency.
The managed client stays alive. Git timings include process startup.
Both clients and their subprocesses share one logical CPU. The runner
selects the first allowed CPU or accepts `--cpu N`, and records it in the
verification row. It limits .NET and Git workers to one and disables
Git's parallel index preload.

```sh
export DOTNET_TieredCompilation=0 DOTNET_gcServer=0
app=benchmarks/Lokad.Git.Workloads/bin/Release/net11.0/Lokad.Git.Workloads.dll
runner=benchmarks/Lokad.Git.Workloads/cli.py
for layout in initial copies git managed reads-git reads-managed full; do
  python3 "$runner" "$app" --layout "$layout" > "tmp/scenarios/$layout.jsonl"
done
python3 "$runner" "$app" --layout copies --verify-connectivity > tmp/scenarios/copies-verified.jsonl
for layout in mixed-git mixed-managed; do
  python3 "$runner" "$app" --layout "$layout" --samples 6 > "tmp/scenarios/$layout.jsonl"
done
```

- `initial` measures full clones and two exact depth-one checkouts.
- `copies` clones a mirror with one pack, empty fanout directories, one
  and eight packed edits, loose objects, an unselected pack and a repack.
  It also removes a tag from a single pack, then deletes a branch and
  moves an annotated tag across overlapping packs.
  Check bare and working v2 clones after one edit. Use
  `--verify-connectivity` to repeat just those v2 cases with a graph walk.
- `git` and `managed` start incremental cycles with Git or Lokad.Git
  clones respectively. Both compare against native Git clones. Each cycle
  includes worktree reuse, automatic tags, reopen and a Git repack.
- `reads-git` and `reads-managed` compare fresh and retained readers on
  mirrors with a commit graph. Each pass checks first-parent IDs, tree
  paths and IDs, filtered merged tags and three overlapping two-dot
  reports against Git. An unmerged tag points to a tree with spaces,
  tabs, newlines and Unicode in names. Reports include author, time, subject, body and
  ordered paths at 50% similarity. One range crosses a merge whose
  second parent forked before the left endpoint.
- `mixed-git` and `mixed-managed` interleave three requests on one open
  mirror. Advance a merged-tag query by one first parent, move a
  200-commit report forward by 10 and shift an unrelated report back
  by 250. The unrelated history changes ten files per commit. Compare
  every response with Git, including each immediate repeat.
- `full` runs the core polling, edit and worktree steps with
  `FullVerification` on Git clones. Allow extra time for full history walks.

Incremental cycles force each Git fetch into a pack. Use `--default-unpack`
to let Git store small updates loose. Add `--commit-graph` independently
to write commit graphs at setup and after repacks. The storage totals
exclude loose objects.

Use `--small --series 1 --samples 0` for validation only. Keep series with
a final `verified` record. Exclude sample −1, then divide median `ms` by
median `git_ms` per series, client and case. The default runs two series
of three samples in alternating order. `allocated` counts cumulative
managed bytes per operation. `peak` is the client process high-water mark
in bytes. Store pairs give pack count and total pack plus index bytes.
For full clone validation, `scratch_bytes` samples the client's temporary
files every 5 ms. It excludes staged destination files and can miss brief
peaks. Validation also checks reachability, hard links and alternates.

## Select a workload

`--filter` accepts comma-separated, case-sensitive patterns. It matches
workload names before the runner expands them into individual CSV rows.
For example, `--filter history-shapes` includes several ancestry queries.

| Filter | Work measured |
| --- | --- |
| `startup`, `open-*` | Start a new process and read a file, or discover a bare repository, nested path, gitfile or linked worktree. |
| `write-*` | Initialize bare or working repositories, write blobs, publish conditional refs and reflogs or edit remotes. |
| `clone-*`, `fetch-*`, `push-*` | Local clones and first, unchanged or incremental transfers. `fetch-reader` runs reads during publication. |
| `checkout-*`, `status-*` | Switch commits, handle a dirty checkout or scan a clean or dirty tree. Add `--large` for 4,096 files. |
| `stage-all`, `commit-tracked` | Stage a mixed set of changes or commit only tracked edits and deletions. |
| `merge-*`, `rebase-one`, `diff-hunks` | Merge disjoint or overlapping edits, replay one commit or compute text hunks. |
| `moves-*` | Compare exact and edited moves. `--large` includes scoring and rejecting requests near the candidate limit. |
| `repack` | Consolidate packs and loose objects while preserving unreachable objects. |
| `release-replay` | Read 64 reports over 10,000 commits. Publish a pack, advance main and move the annotated tag every eighth request. |
| `history-shapes`, `tags-*` | Ancestry, merge bases, ordering under clock skew, shallow boundaries, merged tags and competing descriptions. |
| `refs-prefix`, `refs-live-*` | Unique and ambiguous object prefixes, stable refs and atomic table replacements preserving length and timestamp. |
| `ref-storage-*` | Compare files and reftable with 10 or 10,000 names. Use 33 samples to include periodic compaction. |
| `shared-subtree`, `seek-*`, `delta-mixed*` | Reused directories, small reads at both ends of a blob and repeated delta reconstruction, including spills. |

| Extra flag | Filters | Work measured |
| --- | --- | --- |
| `--large` | `bulk-*`, `worktree-index-*` | Transfer or diff an 8 MiB binary file, or reset 4,096 files with index versions 2–4. |
| `--large` | `refs-100000`, `refs-resident-*`, `subtree-resident-*` | Large ref sets and retained memory across readers or tree roots. Use one process per size. |
| `--large` | `graph-100000`, `range-depth-*`, `range-order-*` | Full walks and fixed 100-result ranges across history sizes, pack orders and long forks. |
| `--large` | `raw-passes`, `delta-stages-*` | First and second reads of shuffled blobs or delta chains. Setup and prior reads run outside timing. |
| `--git` | `range-repack-*`, `range-repeat` | Git-generated compression layouts, repeated ranges and moving endpoints. |
| `--parallel` | `private-*`, `shared-*` | Same or disjoint blobs across eight packs. Compare one worker with two or four using shared or private readers. |
| `--parallel --large` | `concurrent-*` | Concurrent ref publication, repacking, spills, delta reads and cancellation. |

## Read the results

Use a quiet machine with a warm filesystem cache. Serial requests normally
run three checked warmups and 32 measured samples. `--samples` sets the
count per worker in parallel runs. Use at least 1,000 requests for latency
distributions. Give parallel runs a dedicated CPU set.

CSV fields include nanoseconds, managed allocation in bytes, collection
counts and process working set. Lines starting with `#` describe inputs
and checks. Working set includes fixtures and the runtime. Only `startup`
reports peak RSS and includes process startup in elapsed time. Worker
throughput includes scheduling and verification. Individual latencies
exclude checks.

Replay uses a fixed sequence. The runner checks each update, then resets
packs, reader and caller cache before timing. Exclude publication time
and separate requests divisible by eight from unchanged requests. Add
`--git` to verify the preflight ranges and paths.

## Reuse Git-generated packs

Git and zlib can choose different encodings at the same compression level.
Prepare both formats once with the default seed in a new directory. Copy
it unchanged between machines. Compare pack names and block counts.
Smoke checks always repack smaller fixtures locally.

```sh
dotnet "$app" --prepare-range-packs tmp/scenarios/range-packs
export LOKAD_GIT_RANGE_PACKS="$PWD/tmp/scenarios/range-packs"
dotnet "$app" --git --filter 'range-repack-*' --samples 11
dotnet "$app" --git --filter 'range-repack-*' --samples 11 --sha256
```

## Opt-in local snapshots

Run `dotnet "$app" --snapshot /path/to/repository --samples 11` on a
trusted, complete local repository with Git installed. The runner checks
first-parent order, reachable IDs and recursive file entries against Git.
When available, it also compares the full set in `HEAD~100..HEAD`.
These requests include opening the repository.

Warm reads check up to 4,096 shuffled paths and the four largest distinct
blobs up to 8 MiB each. Compare identical manifests. Keep tip IDs, pack
IDs and raw output private and report aggregate shapes only.

## Paired release report on Linux

Build the [libgit2 adapter](../libgit2/README.md) and put
`liblokad_git_bench.so` beside the workload DLL or add its directory to
`LD_LIBRARY_PATH`. Use the same CPU isolation and runtime settings.

```sh
taskset -c "${CPU:-2}" dotnet "$app" --compare-replay --git --smoke
taskset -c "${CPU:-2}" dotnet "$app" --compare-replay > tmp/scenarios/replay.csv
taskset -c "${CPU:-2}" dotnet "$app" --compare-replay --reverse > tmp/scenarios/repeat.csv
python3 benchmarks/libgit2/replay.py tmp/scenarios/replay.csv tmp/scenarios/repeat.csv
```

Both readers resolve the branch and tag, describe the tip, diff non-merge
commits in the range and locate the first commit in the current version
run. Each has a separate cache of version text keyed by blob ID. The
runner compares complete report bytes and cache sizes after each request.

The SHA-1 comparison uses three warmup passes and 11 pairs, alternating
which reader starts. The repeat reverses the order. The summary reports
median paired ratios for eight updates and 56 unchanged requests and
separates the first open from the seven later updates. Low and high omit
the most extreme ratio at each end.
