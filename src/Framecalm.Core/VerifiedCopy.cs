using System.Security.Cryptography;

namespace Framecalm.Core;

/// <summary>
/// Copies a download to disk while checking it, so a file is only ever kept if it is exactly what was expected.
/// The SHA-256 is computed from the same bytes as they are written (no second read of the file, and no
/// copy of the whole file in memory), the size can never run past what was promised, and a failed or
/// rejected download leaves nothing behind.
/// </summary>
public static class VerifiedCopy
{
    public sealed class RejectedException(string message) : IOException(message);

    /// <param name="expectedSize">Exact size in bytes, or 0 if unknown.</param>
    /// <param name="maxSize">Hard ceiling when the size is unknown.</param>
    /// <param name="sha256">Expected SHA-256 as hex, or null to skip that check.</param>
    /// <param name="mustStartWith">Bytes the file has to begin with (for example "MZ" for a Windows program).</param>
    public static async Task CopyAsync(Stream source, string destination, long expectedSize, long maxSize, string? sha256,
        byte[]? mustStartWith = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var limit = expectedSize > 0 ? expectedSize : maxSize;
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var dst = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buf = new byte[81920];
                var head = mustStartWith ?? [];
                int n;
                while ((n = await source.ReadAsync(buf, ct)) > 0)
                {
                    // the first bytes may arrive split across reads, so compare them by position
                    for (int i = 0; i < n && done + i < head.Length; i++)
                        if (buf[i] != head[done + i]) throw new RejectedException("The download isn't a valid installer.");
                    done += n;
                    if (done > limit) throw new RejectedException("The download is larger than expected.");
                    hash.AppendData(buf, 0, n);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    if (limit > 0) progress?.Report(Math.Min(1, (double)done / limit));
                }
            }
            if (mustStartWith is { Length: > 0 } && done < mustStartWith.Length) throw new RejectedException("The download isn't a valid installer.");
            if (expectedSize > 0 && done != expectedSize) throw new RejectedException("The download is incomplete.");
            if (sha256 is { Length: > 0 } && !Convert.ToHexString(hash.GetHashAndReset()).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new RejectedException("The download doesn't match the published checksum.");
        }
        catch
        {
            try { File.Delete(destination); } catch { }
            throw;
        }
    }
}
