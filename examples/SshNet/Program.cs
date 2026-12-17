using Lokad.Git;

if (args.Length != 4 && !(args.Length == 5 && args[4] == "--verify-loopback"))
{
    Console.Error.WriteLine("Usage: SshNetExample ssh://user@host:port/path destination private-key-file SHA256:fingerprint");
    return 2;
}

var source = new Uri(args[0]);
if (source.Scheme != "ssh" || source.UserInfo.Length == 0 || source.UserInfo.Contains(':'))
    throw new ArgumentException("Specify an SSH URI with a user name and no password.");
var provider = new PinnedSshTransport(source.IdnHost, source.IsDefaultPort ? 22 : source.Port,
    Uri.UnescapeDataString(source.UserInfo), args[2], args[3]);
var options = new GitTransferOptions().WithSshTransport(provider);
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
var repo = await Repository.CloneAsync(args[0], args[1], transfer: options, cancellationToken: timeout.Token);
if (args.Length == 5)
{
    var temp = Directory.CreateTempSubdirectory("lokad-ssh-check-");
    try
    {
        if (source.Host != "127.0.0.1") throw new ArgumentException("Verification requires the disposable loopback server.");
        await Lokad.Git.Fixtures.TransferChecks.VerifyAsync(args[0], temp.FullName, repo, options, timeout.Token);
        await Lokad.Git.Fixtures.TransferChecks.VerifyPushAsync(args[0], temp.FullName, repo, options, timeout.Token);
    }
    finally { temp.Delete(recursive: true); }
}
Console.WriteLine(repo.FindReference("HEAD")?.Id);
return 0;
