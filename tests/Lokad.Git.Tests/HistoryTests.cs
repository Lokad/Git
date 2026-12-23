using System.IO.Compression;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class HistoryTests
{
    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyOrdinaryReadQueriesCanUseGraphAncestryAcrossMissingObjects(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var root = fixture.DirectoryPath;
        await GitCli.RunAsync(root, "commit-graph", "write", "--reachable");
        var first = ObjectId.Parse(fixture.FirstCommitId);
        var tip = ObjectId.Parse(fixture.TipId);
        string middle = fixture.TaggedCommitId;
        File.Delete(Path.Combine(root, "objects", middle[..2], middle[2..]));
        var repo = Repository.Open(root);
        Assert.True(repo.IsAncestor(first, tip));
        Assert.Single(repo.EnumerateTags(["light"], tip));
        Assert.Throws<GitObjectNotFoundException>(() => repo.IsAncestor(first, tip, default, useCommitGraph: false));
        var strict = Repository.Open(root, new() { FullVerification = true });
        Assert.Throws<GitObjectNotFoundException>(() => strict.IsAncestor(first, tip));
        File.WriteAllText(Path.Combine(root, "shallow"), tip + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.IsAncestor(first, tip));
        File.Delete(Path.Combine(root, "shallow"));
        await GitCli.RunAsync(root, "config", "core.commitGraph", "false");
        Assert.Throws<GitObjectNotFoundException>(() => Repository.Open(root).IsAncestor(first, tip));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullVerificationFindsMissingExcludedAncestryEvenWithACommitGraph(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var root = fixture.DirectoryPath;
        await GitCli.RunAsync(root, "commit-graph", "write", "--reachable");
        await GitCli.RunAsync(root, "commit-graph", "verify");
        var left = ObjectId.Parse(fixture.TaggedCommitId);
        var tip = ObjectId.Parse(fixture.TipId);
        var reader = Repository.Open(root);
        Assert.Throws<NotSupportedException>(() => reader.Repack(pruneUnreachable: true));
        Assert.Equal([tip], reader.WalkRange(left, tip).Select(c => c.Id));
        var id = fixture.FirstCommitId;
        File.Delete(Path.Combine(root, "objects", id[..2], id[2..]));
        Assert.Equal([tip], Ids(Repository.Open(root).WalkRange(left, tip)));
        var full = Repository.Open(root, new RepositoryOptions { FullVerification = true });
        var e = Assert.Throws<GitObjectNotFoundException>(() => full.WalkRange(left, tip).First());
        Assert.Equal(id, e.Id.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClockSkewCanChangeTimeOrderButCannotBreakTopologicalOrder(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        var repo = g.Repo;
        var time = repo.WalkHistory(g.FirstMerge);
        var topo = repo.WalkHistory(g.FirstMerge, GitHistoryOrder.Topological);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal([g.FirstMerge, g.Left, g.Root, g.Right], Ids(time));
            Assert.Equal([g.FirstMerge, g.Left, g.Right, g.Root], Ids(topo));
        }
        Assert.Equal([g.FirstMerge, g.Left, g.Root], Ids(repo.WalkFirstParent(g.FirstMerge, 10)));
        Assert.Equal([g.Left, g.Right], repo.ReadCommit(g.FirstMerge).Parents);
        Assert.Equal([g.Right, g.Left], repo.ReadCommit(g.SecondMerge).Parents);
        Assert.Equal(g.Right, repo.ResolveCommit("HEAD^1^2"));
    }

    [Theory]
    [InlineData(GitHistoryOrder.Time)]
    [InlineData(GitHistoryOrder.Topological)]
    public void TiedCommitDatesUseStableDiscoveryOrder(GitHistoryOrder order)
    {
        using var g = new MergeGraph(false);
        var peer = g.Commit("peer", 30, g.Root);
        var other = g.Commit("other", 30, g.Root);
        var merge = g.Commit("octopus", 80, peer, other, g.Left);
        Assert.Equal([merge, peer, other, g.Left], Ids(g.Repo.WalkHistory(merge, order)).Where(id => id != g.Root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CrissCrossMergesHaveMultipleBestCommonAncestors(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        var repo = g.Repo;
        Assert.True(repo.IsAncestor(g.Right, g.FirstMerge));
        Assert.True(repo.IsAncestor(g.Left, g.Left));
        Assert.False(repo.IsAncestor(g.Left, g.Right));
        Assert.False(repo.IsAncestor(g.FirstMerge, g.SecondMerge));
        Assert.Equal([g.Left, g.Right], repo.MergeBases(g.FirstMerge, g.SecondMerge));
        Assert.Equal([g.Root], repo.MergeBases(g.Left, g.Right));
        Assert.Equal([g.Left], repo.MergeBases(g.Left, g.Left));
        Assert.Equal([g.FirstMerge], repo.MergeBases(g.Tip, g.FirstMerge));
        Assert.Empty(repo.MergeBases(g.Isolated, g.Tip));
    }

    [Theory]
    [InlineData(GitHistoryOrder.Time)]
    [InlineData(GitHistoryOrder.Topological)]
    public void RangesExcludeEverySharedAncestor(GitHistoryOrder order)
    {
        using var g = new MergeGraph(true);
        var repo = g.Repo;
        Assert.Equal([g.SecondMerge, g.Right], Ids(repo.WalkRange(g.Left, g.SecondMerge, order: order)));
        Assert.Equal([g.SecondMerge], Ids(repo.WalkRange(g.FirstMerge, g.SecondMerge, order: order)));
        Assert.Equal([g.SecondMerge, g.FirstMerge], Ids(repo.WalkRange(g.FirstMerge, g.SecondMerge, true, order)));
        Assert.Empty(repo.WalkRange(g.Tip, g.FirstMerge, order: order));
        Assert.Empty(repo.WalkRange(g.Tip, g.Tip, true, order));
        Assert.Equal([g.Isolated], Ids(repo.WalkRange(g.Tip, g.Isolated, order: order)));
    }

    [Theory]
    [InlineData(GitHistoryOrder.Time)]
    [InlineData(GitHistoryOrder.Topological)]
    public void ShallowWalkReportsIncompleteHistoryAfterVisibleCommits(GitHistoryOrder order)
    {
        using var g = new MergeGraph(false);
        File.WriteAllText(Path.Combine(g.DirectoryPath, "shallow"), g.Left + "\n");
        var repo = g.Repo;
        using var walk = repo.WalkHistory(g.Left, order).GetEnumerator();
        Assert.True(walk.MoveNext());
        Assert.Equal(g.Left, walk.Current.Id);
        Assert.Equal(g.Left, Assert.Throws<ShallowHistoryException>(() => walk.MoveNext()).Id);
        Assert.Throws<ShallowHistoryException>(() => repo.IsAncestor(g.Root, g.Left));
        Assert.True(repo.IsAncestor(g.Root, g.FirstMerge)); // The second parent still reaches the root.
        Assert.Throws<ShallowHistoryException>(() => repo.MergeBases(g.Left, g.Right));
        Assert.Throws<ShallowHistoryException>(() => repo.WalkRange(g.Right, g.Left, true, order).ToArray());
        Assert.Empty(repo.WalkRange(g.Left, g.Left, true, order));
    }

    [Theory]
    [InlineData(GitHistoryOrder.Time)]
    [InlineData(GitHistoryOrder.Topological)]
    public void CancellationIsCheckedAtStartAndDuringEnumeration(GitHistoryOrder order)
    {
        using var g = new MergeGraph(false);
        var repo = g.Repo;
        using var source = new CancellationTokenSource();
        var token = source.Token;
        using var walk = repo.WalkHistory(g.Tip, order, token).GetEnumerator();
        Assert.True(walk.MoveNext());
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => walk.MoveNext());
        Assert.Throws<OperationCanceledException>(() => repo.WalkRange(g.FirstMerge, g.Tip, false, order, token).ToArray());
        Assert.Throws<OperationCanceledException>(() => repo.IsAncestor(g.Left, g.Tip, token));
        Assert.Throws<OperationCanceledException>(() => repo.MergeBases(g.Left, g.Right, token));
    }

    [Theory]
    [InlineData(GitHistoryOrder.Time)]
    [InlineData(GitHistoryOrder.Topological)]
    public void RepeatedRangesRespectBoundariesKeysAndPartialConsumption(GitHistoryOrder order)
    {
        using var g = new MergeGraph(false);
        var repo = g.Repo;
        var range = repo.WalkRange(g.Left, g.SecondMerge, order: order);
        Assert.Equal(g.SecondMerge, range.First().Id);
        Assert.Equal([g.SecondMerge, g.Right], Ids(range));
        Assert.Equal([g.SecondMerge, g.Right], Ids(range));
        var shallow = Path.Combine(g.DirectoryPath, "shallow");
        File.WriteAllText(shallow, g.Left + "\n");
        Assert.Throws<ShallowHistoryException>(() => range.ToArray());
        File.Delete(shallow);
        Assert.Equal([g.SecondMerge, g.Right], Ids(range));
        using var stop = new CancellationTokenSource();
        using var iterator = repo.WalkRange(g.Left, g.SecondMerge, false, order, stop.Token).GetEnumerator();
        Assert.True(iterator.MoveNext());
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => iterator.MoveNext());
        Assert.Empty(repo.WalkRange(g.SecondMerge, g.Left, order: order));
        Assert.Equal([g.SecondMerge, g.Right], Ids(repo.WalkRange(g.SecondMerge, g.Left, true, order)));
        Assert.Equal([g.SecondMerge], Ids(repo.WalkRange(g.FirstMerge, g.SecondMerge, order: order)));
    }

    [Theory]
    [InlineData(GitHistoryOrder.Time, false)]
    [InlineData(GitHistoryOrder.Time, true)]
    [InlineData(GitHistoryOrder.Topological, false)]
    [InlineData(GitHistoryOrder.Topological, true)]
    public void MovingRangesCheckEveryPathBeforeExcludingPriorAncestry(GitHistoryOrder order, bool symmetric)
    {
        using var g = new MergeGraph(false);
        var next = g.Commit("next", 80, g.Tip);
        var other = g.Commit("side", 80, g.Tip);
        var joined = g.Commit("joined", 40, next, other);
        var bypass = g.Commit("older fork", 90, g.Left);
        var rerouted = g.Commit("rerouted", 110, joined, bypass);
        var unrelated = g.Commit("unrelated", 100, rerouted, g.Isolated);
        var ranges = new[]
        {
            (g.Left, g.Tip), (next, joined), (next, rerouted), (g.Right, unrelated),
            (g.FirstMerge, g.SecondMerge), (g.Tip, g.Isolated), (g.Tip, joined)
        };
        foreach (var (left, right) in ranges)
        {
            var cold = Repository.Open(g.DirectoryPath).WalkRange(left, right, symmetric, order);
            Assert.Equal(Ids(cold), Ids(g.Repo.WalkRange(left, right, symmetric, order)));
        }

        // A new shallow boundary below a prior tip invalidates the proof.
        File.WriteAllText(Path.Combine(g.DirectoryPath, "shallow"), g.Left + "\n");
        var future = g.Commit("future", 120, joined);
        Assert.Throws<ShallowHistoryException>(() => g.Repo.WalkRange(joined, future, symmetric, order).ToArray());
        File.Delete(Path.Combine(g.DirectoryPath, "shallow"));
        var broken = g.Commit("broken", 130, future, ObjectId.Parse(new string('f', 40)));
        Assert.Throws<GitObjectNotFoundException>(() => g.Repo.WalkRange(future, broken, symmetric, order).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmRangesMatchFreshWalksOnSkewedAndDivergentHistories(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        var random = new Random(139);
        var commits = new List<ObjectId> { g.Tip, g.Isolated };
        for (int i = 0; i < 80; i++)
        {
            var parent = commits[^1];
            var other = commits[random.Next(commits.Count - 1)];
            commits.Add(g.Commit($"revision-{i}", random.Next(8),
                i % 4 == 2 ? [parent, other] : [parent]));
        }
        foreach (var order in new[] { GitHistoryOrder.Time, GitHistoryOrder.Topological })
        for (int i = 2; i < commits.Count; i++)
        {
            var left = commits[i % 3 == 0 ? random.Next(i) : i - 1];
            var right = commits[i];
            bool symmetric = i % 2 == 1;
            var expected = Repository.Open(g.DirectoryPath).WalkRange(left, right, symmetric, order);
            var actual = g.Repo.WalkRange(left, right, symmetric, order);
            Assert.Equal(Ids(expected), Ids(actual));
        }
    }

    [Fact]
    public void MissingCommitIsDifferentFromUnrelatedHistory()
    {
        using var g = new MergeGraph(false);
        var missing = ObjectId.Parse(new string('e', 40));
        var broken = g.Commit("broken", 80, missing);
        Assert.Throws<GitObjectNotFoundException>(() => g.Repo.IsAncestor(missing, missing));
        Assert.Throws<GitObjectNotFoundException>(() => g.Repo.MergeBases(broken, g.Root));
        Assert.Throws<GitObjectNotFoundException>(() => g.Repo.WalkHistory(broken).ToArray());
        Assert.Throws<InvalidDataException>(() => g.Repo.WalkHistory(g.Repo.ReadCommit(g.Left).TreeId).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortRangesCheckEveryPathBeforeReturningAnyCommits(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        // Both children predate the excluded tip. The order of ties
        // follows parent discovery, regardless of the verification mode.
        var left = g.Commit("release", 120, g.Root);
        var a = g.Commit("a", 30, left);
        var b = g.Commit("b", 30, left);
        var merge = g.Commit("merge", 100, a, b);
        var other = g.Commit("other", 110, g.Root);
        var fork = g.Commit("older fork", 90, merge, other);
        foreach (bool full in new[] { false, true })
        {
            Repository Open() => Repository.Open(g.DirectoryPath, new RepositoryOptions { FullVerification = full });
            Assert.Equal([merge, a, b], Ids(Open().WalkRange(left, merge)));
            Assert.Equal([fork, other, merge, a, b], Ids(Open().WalkRange(left, fork)));
            Assert.Empty(Open().WalkRange(merge, left));

            // A missing endpoint cannot serve as a stopping point.
            var missing = ObjectId.Parse(new string('e', sha256 ? 64 : 40));
            var tip = g.Commit("broken", 140, missing);
            Assert.Equal(missing, Assert.Throws<GitObjectNotFoundException>(() =>
                Open().WalkRange(missing, tip).First()).Id);

            using var source = new CancellationTokenSource();
            using var walk = Open().WalkRange(left, merge, cancellationToken: source.Token).GetEnumerator();
            Assert.True(walk.MoveNext());
            source.Cancel();
            Assert.Throws<OperationCanceledException>(() => walk.MoveNext());
        }
    }

    [Fact]
    public void ShortRangeFallbackKeepsAllResultsBeyondTheBufferLimit()
    {
        using var g = new MergeGraph(false);
        var chain = new List<ObjectId> { g.Left };
        for (int i = 1; i <= 1025; i++)
            chain.Add(g.Commit("next", i, chain[^1]));
        foreach (int count in new[] { 1024, 1025 })
            Assert.Equal(chain.Skip(1).Take(count).Reverse(),
                Ids(Repository.Open(g.DirectoryPath).WalkRange(g.Left, chain[count])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FreshTwoDotRangeChecksBothHistoriesBeforeReturningTheTip(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        var missing = ObjectId.Parse(new string('e', sha256 ? 64 : 40));
        var left = g.Commit("excluded", 100, g.Root, missing);
        var right = g.Commit("included", 110, g.Left, missing);
        Assert.Equal(missing, Assert.Throws<GitObjectNotFoundException>(() =>
            g.Repo.WalkRange(left, g.Tip).First()).Id);
        Assert.Equal(missing, Assert.Throws<GitObjectNotFoundException>(() =>
            g.Repo.WalkRange(g.Left, right).First()).Id);

        var shallow = Path.Combine(g.DirectoryPath, "shallow");
        foreach (var boundary in new[] { g.Left, g.Right, g.Root })
        {
            File.WriteAllText(shallow, boundary + "\n");
            Assert.Equal(boundary, Assert.Throws<ShallowHistoryException>(() =>
                g.Repo.WalkRange(g.Left, g.Tip).First()).Id);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExclusionsCheckEveryParentOfNestedAndRepeatedMerges(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        var branch = g.Commit("branch", 80, g.Left);
        var other = g.Commit("other", 85, g.Right);
        var fork = g.Commit("fork", 90, branch, other);
        var left = g.Commit("many parents", 100, g.Isolated, g.Tip, fork, fork);
        var right = g.Commit("visible", 110, left, other);
        Assert.Equal([right], Ids(g.Repo.WalkRange(left, right)));

        string shallow = Path.Combine(g.DirectoryPath, "shallow");
        foreach (var id in new[] { g.Root, g.Left, g.Right, g.FirstMerge, g.SecondMerge,
            g.Tip, g.Isolated, branch, other, fork, left })
        {
            File.WriteAllText(shallow, id + "\n");
            var repo = Repository.Open(g.DirectoryPath);
            Assert.Equal(id, Assert.Throws<ShallowHistoryException>(() => repo.WalkRange(left, right).First()).Id);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExclusionsFollowObjectIdsAcrossPacksAndLooseMerges(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        // The left history crosses into a second pack and returns to the
        // first one. The loose tip reaches it via both sides of a merge.
        Pack(g.Root, g.FirstMerge, g.Left);
        Pack(g.Right, g.SecondMerge);
        Assert.Equal([g.Tip, g.SecondMerge], Ids(g.Repo.WalkRange(g.FirstMerge, g.Tip)));
        var warm = Repository.Open(g.DirectoryPath);
        warm.ReadCommit(g.FirstMerge);
        Assert.Equal([g.Tip, g.SecondMerge], Ids(warm.WalkRange(g.FirstMerge, g.Tip)));
        Assert.Equal([g.Tip, g.FirstMerge],
            Ids(Repository.Open(g.DirectoryPath).WalkRange(g.SecondMerge, g.Tip)));
        var loose = g.Commit("loose parent", 90, g.Right, g.Isolated);
        Assert.Equal([loose, g.Isolated],
            Ids(Repository.Open(g.DirectoryPath).WalkRange(g.FirstMerge, loose)));
        File.WriteAllText(Path.Combine(g.DirectoryPath, "shallow"), g.Root + "\n");
        Assert.Equal(g.Root, Assert.Throws<ShallowHistoryException>(() =>
            Repository.Open(g.DirectoryPath).WalkRange(g.FirstMerge, g.Tip).First()).Id);

        void Pack(params ObjectId[] ids)
        {
            string objects = Path.Combine(g.DirectoryPath, "objects");
            var rows = ids.Select(id =>
            {
                using var obj = g.Repo.ReadObject(id);
                var bytes = new byte[obj.Length];
                obj.Content.ReadExactly(bytes);
                return (id.ToString(), "commit", bytes);
            }).ToArray();
            PackFixture.Write(Path.Combine(objects, "pack"), sha256, rows);
            foreach (var (id, _, _) in rows)
                File.Delete(Path.Combine(objects, id[..2], id[2..]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullVerificationChecksExcludedPackedParentHashes(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        // Change just the message, keeping the originally advertised commit
        // name while recomputing the enclosing pack and index checksums.
        var root = fixture.Objects.Single(o => o.Id == fixture.FirstCommitId);
        root.Data[^1] ^= 1;
        fixture.Repack();
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        var left = ObjectId.Parse(fixture.TaggedCommitId);
        var right = ObjectId.Parse(fixture.TipId);
        Assert.Equal([right], Ids(Repository.Open(fixture.DirectoryPath).WalkRange(left, right)));
        var error = Assert.Throws<InvalidDataException>(() => repo.WalkRange(left, right).First());
        Assert.Contains("hash mismatch", error.Message);

        // A shallow boundary must not mask a pending hash failure.
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "shallow"), root.Id + "\n");
        var shallow = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<InvalidDataException>(() => shallow.WalkRange(left, right).First());
    }

    [Theory]
    [InlineData(false, 768)]
    [InlineData(false, 1280)]
    [InlineData(true, 768)]
    public void FullVerificationChecksScatteredExcludedCommitsAfterBuffering(bool sha256, int messageBytes)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var tree = fixture.Tree();
        var random = new Random(553);
        var message = new byte[messageBytes];
        string? parent = null;
        for (int i = 0; i < 180; i++)
        {
            random.NextBytes(message);
            parent = fixture.Commit(tree, parent, 1000 + i, Convert.ToBase64String(message));
        }

        // Put successive parents in three distant regions of the same
        // pack. The two normal read windows cannot follow all three.
        var commits = fixture.Objects.Where(o => o.Type == "commit").ToArray();
        var left = ObjectId.Parse(commits[^2].Id);
        var right = ObjectId.Parse(commits[^1].Id);
        string objects = Path.Combine(fixture.DirectoryPath, "objects");
        foreach (var (id, _, _) in commits)
            File.Delete(Path.Combine(objects, id[..2], id[2..]));
        var rows = Enumerable.Range(0, commits.Length).OrderBy(i => i % 3).Select(i => commits[i]).ToArray();
        string packs = Path.Combine(objects, "pack");
        string pack = PackFixture.Write(packs, sha256, rows);
        Assert.Equal(right, Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true }).WalkRange(left, right).Single().Id);

        File.Delete(pack);
        File.Delete(Path.ChangeExtension(pack, ".idx"));
        commits[0].Data[^1] ^= 1;
        PackFixture.Write(packs, sha256, rows);
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        Assert.Equal([right], Ids(Repository.Open(fixture.DirectoryPath).WalkRange(left, right)));
        var error = Assert.Throws<InvalidDataException>(() => repo.WalkRange(left, right).First());
        Assert.Contains("hash mismatch", error.Message);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("truncated")]
    [InlineData("checksum")]
    [InlineData("trailing")]
    public void ExcludedAncestryRequiresOneCompleteZlibStream(string variant)
    {
        using var fixture = new ReaderFixture(false, false);
        var rows = fixture.Objects.Where(o => o.Type == "commit").ToArray();
        var objects = Path.Combine(fixture.DirectoryPath, "objects");
        PackFixture.Write(Path.Combine(objects, "pack"), false, rows, (file, i) =>
        {
            var (id, _, bytes) = rows[i];
            if (id != fixture.FirstCommitId)
            {
                PackFixture.WriteEntry(file, 1, bytes);
                return;
            }

            // Stored blocks always take the framework inflater path.
            using var buffer = new MemoryStream();
            using (var stream = new ZLibStream(buffer, CompressionLevel.NoCompression, leaveOpen: true))
                stream.Write(bytes);
            var encoded = buffer.ToArray();
            if (variant == "truncated") encoded = encoded[..^1];
            if (variant == "checksum") encoded[^1] ^= 1;
            if (variant == "trailing") encoded = [.. encoded, 0];
            int length = bytes.Length + (variant switch { "short" => -1, "long" => 1, _ => 0 });
            Assert.InRange(length, 16, 2047);
            file.WriteByte((byte)(0x90 | (length & 15)));
            file.WriteByte((byte)(length >> 4));
            file.Write(encoded);
        });
        foreach (var (id, _, _) in rows)
            File.Delete(Path.Combine(objects, id[..2], id[2..]));
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        var right = ObjectId.Parse(fixture.TipId);
        var range = repo.WalkRange(ObjectId.Parse(fixture.TaggedCommitId), right);
        if (variant == "valid") Assert.Equal(right, range.Single().Id);
        else Assert.Throws<InvalidDataException>(() => range.First());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcludedCommitsRequireValidTreeParentsIdentitiesAndHeaders(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = ObjectId.Parse(fixture.TipId);
        string header = $"tree {fixture.TipTreeId}\nparent {fixture.FirstCommitId}\n" +
            "author A <a@example.org> 100 +0000\ncommitter B <b@example.org> 200 +0100\n";
        foreach (var malformed in new[]
        {
            header.Replace(fixture.TipTreeId, "bad"),
            header.Replace(fixture.TipTreeId, new string('0', fixture.TipTreeId.Length)),
            header.Replace(fixture.TipTreeId, fixture.TipTreeId[..^1] + "g"),
            header.Replace(fixture.TipTreeId, fixture.TipTreeId[..^1] + "\0"),
            header.Replace(fixture.TipTreeId + "\n", fixture.TipTreeId + " "),
            header.Replace(fixture.FirstCommitId, "bad"),
            header.Replace(fixture.FirstCommitId, "\n" + fixture.FirstCommitId[1..]),
            header.Replace(fixture.FirstCommitId, fixture.FirstCommitId[..^1] + "\0"),
            header.Replace(fixture.FirstCommitId + "\n", fixture.FirstCommitId + " "),
            header.Replace("A <", "A\0<"),
            header.Replace("100 +0000", "abc +0000"),
            header.Replace("200 +0100", "200 +0160"),
            header.Replace("100 +0000", "-62135596801 +1400"),
            header.Replace("200 +0100", "253402300800 -1400"),
            header.Replace("100 +0000", "-62135546401 -1400"),
            header.Replace("200 +0100", "253402250400 +1400"),
            header.Replace("100 +0000", "-9223372036854775808 +0000"),
            header.Replace("200 +0100", "9223372036854775807 +0000"),
            header + $"parent {fixture.TipId}\n",
            header + "extra\n"
        })
        {
            var bad = Write(malformed);
            Assert.Throws<InvalidDataException>(() => repo.WalkRange(bad, tip).First());
            Assert.Throws<InvalidDataException>(() => repo.ReadCommit(bad));
        }
        // Both local times land exactly at the limits of DateTimeOffset.
        var valid = Write(header.Replace(fixture.TipTreeId, fixture.TipTreeId.ToUpperInvariant())
            .Replace("100 +0000", "-62135546400 -1400")
            .Replace("200 +0100", "253402250399 +1400") + "encoding UTF-8\ngpgsig data\n more data\n");
        Assert.Equal([tip, ObjectId.Parse(fixture.TaggedCommitId)], Ids(repo.WalkRange(valid, tip)));
        Assert.Equal(ObjectId.Parse(fixture.TipTreeId), repo.ReadCommit(valid).TreeId);

        ObjectId Write(string headers) =>
            ObjectId.Parse(fixture.WriteLoose("commit", Encoding.UTF8.GetBytes(headers + "\nmessage\n")));
    }

    [Theory]
    [InlineData("0000000000 +0000", 0L, 0)]
    [InlineData("9999999999 -0900", 9999999999L, -540)]
    [InlineData("1700000000 +0930", 1700000000L, 570)]
    [InlineData("1700000000 +1400", 1700000000L, 840)]
    [InlineData("-999999999 -1400", -999999999L, -840)]
    [InlineData("10000000000 +0000", 10000000000L, 0)]
    public void ExcludedIdentitiesAcceptTheSameTimestampsAsFullReads(string time, long seconds, int minutes)
    {
        var value = Encoding.ASCII.GetBytes("A <a@example.org> " + time);
        GitIdentity.Validate(value);
        var parsed = GitIdentity.Parse(value);
        Assert.Equal(seconds, parsed.When.ToUnixTimeSeconds());
        Assert.Equal(TimeSpan.FromMinutes(minutes), parsed.When.Offset);
    }

    [Fact]
    public void ExcludedIdentitiesCheckEveryTimestampByte()
    {
        const string prefix = "A <a@example.org> ";
        var valid = Encoding.ASCII.GetBytes(prefix + "1700000000 +0000");
        for (int i = prefix.Length; i < valid.Length; i++)
        {
            var value = valid.ToArray();
            value[i] = (byte)'x';
            Assert.Throws<InvalidDataException>(() => GitIdentity.Validate(value));
            Assert.Throws<InvalidDataException>(() => GitIdentity.Parse(value));
        }
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackedHistoryAndRangesMatchGit(bool sha256)
    {
        using var g = new MergeGraph(sha256);
        var repo = g.Repo;
        await GitCli.RunAsync(g.DirectoryPath, "repack", "-ad");
        Assert.Equal(await RevList(g.FirstMerge.ToString()), Ids(repo.WalkHistory(g.FirstMerge)));
        Assert.Equal(await RevList("--date-order", g.FirstMerge.ToString()),
            Ids(repo.WalkHistory(g.FirstMerge, GitHistoryOrder.Topological)));
        Assert.Equal(await RevList($"{g.Left}..{g.SecondMerge}"), Ids(repo.WalkRange(g.Left, g.SecondMerge)));
        Assert.Equal(await RevList($"{g.FirstMerge}...{g.SecondMerge}"),
            Ids(repo.WalkRange(g.FirstMerge, g.SecondMerge, true)));
        var bases = await GitCli.RunAsync(g.DirectoryPath, "merge-base", "--all",
            g.FirstMerge.ToString(), g.SecondMerge.ToString());
        Assert.Equal(Parse(bases).ToHashSet(), repo.MergeBases(g.FirstMerge, g.SecondMerge).ToHashSet());
        await GitCli.RunAsync(g.DirectoryPath, "merge-base", "--is-ancestor", g.Right.ToString(), g.FirstMerge.ToString());
        Assert.True(repo.IsAncestor(g.Right, g.FirstMerge));

        async Task<ObjectId[]> RevList(params string[] args) =>
            Parse(await GitCli.RunAsync(g.DirectoryPath, ["rev-list", .. args]));
        static ObjectId[] Parse(byte[] bytes) => Encoding.ASCII.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(ObjectId.Parse).ToArray();
    }

    [Fact]
    public void TopologicalWalkRereadsOversizedMessagesWithoutLosingParentOrder()
    {
        using var g = new MergeGraph(false);
        var large = g.Commit(new string('x', 4 << 20), 80, g.Left, g.Right, g.Isolated);
        var tip = g.Commit("tip", 90, large);
        var result = g.Repo.WalkHistory(tip, GitHistoryOrder.Topological).ToArray();
        Assert.Equal([tip, large, g.Left, g.Right, g.Root, g.Isolated], result.Select(c => c.Id));
        Assert.Equal((4 << 20) + 1, result[1].RawMessage.Length);
        Assert.Equal([g.Left, g.Right, g.Isolated], result[1].Parents);
    }

    private static IEnumerable<ObjectId> Ids(IEnumerable<GitCommit> commits) => commits.Select(c => c.Id);

    // Independent merges of the same two branches, then a final merge of the merges.
    // The root has a newer committer timestamp than both its children.
    private sealed class MergeGraph : IDisposable
    {
        private readonly ReaderFixture _fixture;
        internal string DirectoryPath => _fixture.DirectoryPath;
        internal readonly Repository Repo;
        internal readonly ObjectId Root, Left, Right, FirstMerge, SecondMerge, Tip, Isolated;

        internal MergeGraph(bool sha256)
        {
            _fixture = new ReaderFixture(sha256, false);
            Root = Commit("root", 60);
            Left = Commit("left", 30, Root);
            Right = Commit("right", 20, Root);
            FirstMerge = Commit("merge right", 40, Left, Right);
            SecondMerge = Commit("merge left", 50, Right, Left);
            Tip = Commit("final", 70, FirstMerge, SecondMerge);
            Isolated = Commit("isolated", 10);
            File.WriteAllText(Path.Combine(DirectoryPath, "refs", "heads", "main"), Tip + "\n");
            Repo = Repository.Open(DirectoryPath);
        }

        internal ObjectId Commit(string subject, int timestamp, params ObjectId[] parents)
        {
            var parentLines = string.Concat(parents.Select(p => $"parent {p}\n"));
            var identity = FormattableString.Invariant($"Test <test@example.org> {1700000000 + timestamp} +0000");
            var data = $"tree {_fixture.TipTreeId}\n{parentLines}author {identity}\ncommitter {identity}\n\n{subject}\n";
            return ObjectId.Parse(_fixture.WriteLoose("commit", Encoding.UTF8.GetBytes(data)));
        }

        public void Dispose() => _fixture.Dispose();
    }
}
