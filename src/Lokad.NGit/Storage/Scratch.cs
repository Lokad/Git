namespace Lokad.NGit;

internal static class Scratch
{
    // Do not allocate a buffer in proportion to an untrusted, possibly delta-expanded length.
    internal static Stream Create(long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length <= 1024 * 1024)
            return new MemoryStream((int)length);

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
    }
}
