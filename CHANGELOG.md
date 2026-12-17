# Changelog

## Unreleased

- Set up the .NET 10 and .NET 11 library, xUnit tests, BenchmarkDotNet baselines and NuGet packaging.
- Read local SHA-1 and SHA-256 repositories, including packed objects and linked worktrees.
- Initialize bare and working repositories and publish verified loose objects.
- Clone local repositories into independent bare or working repositories with branch, tag or exact commit selection.
- Preview or clean untracked paths with origin verification and separate directory and ignore controls.
- Switch local branches, check out revisions detached and hard-reset tracked files.
- Inspect status, edit the index and working files, and perform soft and mixed resets.
- Commit staged or tracked changes, amend commits and write explicit trees and ordered parents.
- Manage branches, tracking settings, reflogs and lightweight or annotated tags.
- Fetch local remotes, follow tags and prune scoped mirrors with conditional ref updates.
- Retrieve exact commits, deepen shallow history and fetch remaining ancestors.
- Clone and fetch with Git protocol v2 over smart HTTPS or a caller-provided SSH transport.
- Push branches and tags over local paths, file URLs, smart HTTPS or SSH with leases and atomic updates.
- Merge, cherry-pick, revert, rebase and pull with conflict resolution and abort.
- Consolidate packs and optionally prune unreachable objects across linked worktrees.
- Edit local configuration and manage remote settings under Git file locks.
- Publish conditional reference updates, including symbolic refs, packed deletions and worktree reflogs.
- Initialize, read, update and compact reftable stacks for SHA-1 and SHA-256 repositories.
- Resolve revisions, upstreams and tags, inspect commits and read effective fetch URLs.
- Stream files and compare trees by raw path with optional exact or similarity-based rename detection.
- Compare text hunks, flag whitespace issues and summarize text and binary changes.
- Walk history, query ranges and merge bases, and select reachable tags.
- Add offline fixtures, optional Git comparisons, reader benchmarks and package consumer checks.
