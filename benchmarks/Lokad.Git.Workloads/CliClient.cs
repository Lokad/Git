using System.Diagnostics;
using System.Text.Json;

namespace Lokad.Git.Benchmarks;

// cli.py owns the disposable repositories. Keep the client alive across
// commands so an unchanged poll measures the retained Repository.
internal static class CliClient
{
    internal static async Task Run(string root, bool full)
    {
        var actor = new GitIdentity("A", "a@example.org", DateTimeOffset.FromUnixTimeSeconds(1770000000));
        var repositories = new Dictionary<string, Repository>();
        var mirror = new GitFetchOptions { RefSpecs = ["+refs/*:refs/*"], Prune = true, Tags = GitFetchTags.All };
        using var process = Process.GetCurrentProcess();
        Console.WriteLine("ready");
        while (Console.ReadLine() is { } line)
        {
            string[] args = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string op = args[0], name = args[1], path = Path.Combine(root, name);
            string source = Path.Combine(root, args[2]);
            string url = args[3] == "v2" ? "ssh://git@example.invalid/source" : new Uri(source).AbsoluteUri;
            var transfer = new GitTransferOptions { SshTransport = new LocalTransport(source), VerifyCloneConnectivity = full };
            ObjectId id = args.Length == 5 ? ObjectId.Parse(args[4]) : default;
            GitFetchResult? fetch = null;
            int? count = null;
            if (op is "bare" or "clone" or "snapshot" or "reopen") repositories.Remove(name);
            long allocated = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            if (!repositories.TryGetValue(name, out var repo))
            {
                repositories[name] = repo = op switch
                {
                    "bare" or "clone" => await Repository.CloneAsync(url, path, bare: op == "bare", transfer: transfer),
                    "snapshot" => Repository.Init(path),
                    _ => Repository.Open(path, new RepositoryOptions { FullVerification = full })
                };
            }
            switch (op)
            {
                case "bare" or "clone": break;
                case "snapshot" or "shallow":
                    if (op == "snapshot") repo.AddRemote("origin", url);
                    fetch = await repo.FetchAsync("origin", actor, new() { ExactCommit = id, Depth = 1 }, transfer);
                    if (fetch.FetchHead != id) throw new InvalidDataException("Incorrect exact fetch.");
                    repo.CheckoutDetached(id, actor);
                    break;
                case "reset": repo.HardReset(id, actor, url); break;
                case "clean":
                    count = repo.Clean(new() { Delete = true, Directories = true, IncludeIgnored = true,
                        ExpectedOrigin = url }).Count;
                    break;
                case "diff": count = repo.CompareUnstaged(ignoreCrAtEol: true).Count; break;
                case "checkout": repo.CheckoutDetached(id, actor); break;
                case "refs": count = repo.EnumerateReferences().Count(); break;
                case "tags": count = repo.EnumerateTags(mergedInto: id).Count(); break;
                case "fetch" or "reopen":
                    fetch = await repo.FetchAsync("origin", actor, name.StartsWith("mirror", StringComparison.Ordinal)
                        ? mirror : new GitFetchOptions { Prune = true }, transfer);
                    break;
                default: throw new ArgumentException(op);
            }
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ms, allocated, peak = process.PeakWorkingSet64, count,
                objects = fetch?.ReceivedObjects, bytes = fetch?.ReceivedBytes
            }));
        }
    }

    private sealed class LocalTransport(string source) : IGitSshTransport
    {
        public ValueTask<IGitSshSession> OpenAsync(GitSshRequest request, CancellationToken token) =>
            new(new Session(source));
    }

    private sealed class Session(string source) : IGitSshSession
    {
        private readonly Process _server = Process.Start(new ProcessStartInfo("git")
        {
            ArgumentList = { "upload-pack", source },
            Environment = { ["GIT_PROTOCOL"] = "version=2" },
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;

        public Stream StandardInput => _server.StandardInput.BaseStream;
        public Stream StandardOutput => _server.StandardOutput.BaseStream;
        public Stream StandardError => _server.StandardError.BaseStream;

        public ValueTask CompleteInputAsync(CancellationToken token)
        {
            _server.StandardInput.Close();
            return default;
        }

        public async ValueTask<int> WaitForExitAsync(CancellationToken token)
        {
            await _server.WaitForExitAsync(token);
            return _server.ExitCode;
        }

        public ValueTask DisposeAsync()
        {
            _server.Dispose();
            return default;
        }
    }
}
