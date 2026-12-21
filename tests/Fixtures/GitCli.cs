using System.Diagnostics;

namespace Lokad.Git.Fixtures;

// Only opt-in interop tests and pack comparison setup use the Git executable.
internal static class GitCli
{
    // Native Git creates read-only objects on Windows. Do not follow links
    // into repositories outside the disposable fixture during cleanup.
    internal static void DeleteFixture(this DirectoryInfo directory)
    {
        if (OperatingSystem.IsWindows())
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
            };
            foreach (var file in directory.EnumerateFiles("*", options))
                if (file.IsReadOnly) file.IsReadOnly = false;
        }
        directory.Delete(recursive: true);
    }

    internal static Task<byte[]> RunAsync(string directory, params string[] arguments) =>
        RunWithInputAsync(directory, default, arguments);

    internal static async Task<byte[]> RunWithInputAsync(string directory, ReadOnlyMemory<byte> input,
        params string[] arguments)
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
        if (arguments[0] == "upload-pack") start.Environment["GIT_PROTOCOL"] = "version=2";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(directory);
        start.Environment["LC_ALL"] = "C";

        using var git = Process.Start(start) ?? throw new InvalidOperationException("Could not start Git.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var output = new MemoryStream();
        var copy = git.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
        var error = git.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            if (!input.IsEmpty) await git.StandardInput.BaseStream.WriteAsync(input, timeout.Token);
            git.StandardInput.Close();
            await git.WaitForExitAsync(timeout.Token);
            await copy;
            var message = await error;
            // upload-pack can return a protocol-level refusal and a nonzero
            // process status. Deliver its ERR packet to the client under test.
            if (git.ExitCode != 0 && !(arguments[0] == "upload-pack" && output.Length >= 8 &&
                output.GetBuffer().AsSpan(4, 4).SequenceEqual("ERR "u8)))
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
