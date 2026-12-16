using System.Diagnostics;

namespace Lokad.NGit.Tests;

// Only these opt-in interoperability tests need an installed Git.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class GitTheoryAttribute : TheoryAttribute
{
    public GitTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("LOKAD_NGIT_TEST_GIT") != "1")
            Skip = "Set LOKAD_NGIT_TEST_GIT=1 to compare against Git.";
    }
}

internal static class Git
{
    internal static async Task<byte[]> RunAsync(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        // Drop inherited GIT_DIR, config overrides, credentials and alternate object stores.
        start.Environment.Clear();
        foreach (var key in new[] { "PATH", "SystemRoot", "TEMP", "TMP", "TMPDIR" })
            if (Environment.GetEnvironmentVariable(key) is { } value)
                start.Environment[key] = value;
        start.Environment["HOME"] = directory;
        start.Environment["XDG_CONFIG_HOME"] = directory;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(directory, "absent.gitconfig");
        start.Environment["GIT_ATTR_NOSYSTEM"] = "1";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "file";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(directory);
        start.Environment["LC_ALL"] = "C";

        using var git = Process.Start(start) ?? throw new InvalidOperationException("Could not start Git.");
        git.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var output = new MemoryStream();
        var copy = git.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
        var error = git.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await git.WaitForExitAsync(timeout.Token);
            await copy;
            var message = await error;
            if (git.ExitCode != 0)
                throw new InvalidOperationException($"git {arguments[0]} exited with code {git.ExitCode}. {message}");
            return output.ToArray();
        }
        catch (OperationCanceledException)
        {
            git.Kill(entireProcessTree: true);
            throw;
        }
    }
}
