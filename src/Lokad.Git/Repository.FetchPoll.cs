using System.Security.Cryptography;
using System.Text;

namespace Lokad.Git;

public sealed partial class Repository
{
    // One prior connectivity proof per handle. Never rely on file times,
    // advertised checksums or names to detect a modified pack.
    private volatile byte[]? _verifiedPoll;

    private byte[]? PollFingerprint(Repository? source, FetchSelection selection,
        Dictionary<string, GitReference> local, IReadOnlySet<ObjectId> boundaries, CancellationToken token)
    {
        if (_layout.FullVerification || boundaries.Count != 0 || !selection.CanReuseConnectivity(local)) return null;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(selection.Wants.Count));
        Span<byte> bytes = stackalloc byte[Format.ByteLength()];
        foreach (var id in selection.Wants.Values)
        {
            id.CopyTo(bytes);
            hash.AppendData(bytes);
        }
        try
        {
            if (!Include(this) || source != null && !Include(source)) return null;
            return hash.GetHashAndReset();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // A concurrent repack or unreadable file requires an ordinary walk.
            return null;
        }

        bool Include(Repository repo)
        {
            string objects = Path.Combine(repo.CommonDirectory, "objects");
            foreach (var dir in Directory.EnumerateDirectories(objects, "??"))
                if (Directory.EnumerateFileSystemEntries(dir).Any()) return false;
            var indexes = Directory.GetFiles(Path.Combine(objects, "pack"), "pack-*.idx");
            if (indexes.Length == 0) return false;
            hash.AppendData(BitConverter.GetBytes(indexes.Length));
            foreach (string index in indexes.Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (new FileInfo(index).LinkTarget != null ||
                    new FileInfo(Path.ChangeExtension(index, ".pack")).LinkTarget != null) return false;
                hash.AppendData(Encoding.UTF8.GetBytes(index + "\0"));
                Append(index);
                Append(Path.ChangeExtension(index, ".pack"));
            }
            return true;
        }

        void Append(string path)
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            long length = file.Length;
            hash.AppendData(BitConverter.GetBytes(length));
            GitObject.CopyAndHash(file, Stream.Null, length, hash, token);
        }
    }
}
