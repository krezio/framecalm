using System.Security.Cryptography;
using Framecalm.Core;

namespace Framecalm.Tests;

public class VerifiedCopyTests
{
    static readonly byte[] Mz = "MZ"u8.ToArray();

    static byte[] Installer(int size)
    {
        var b = new byte[size];
        new Random(4).NextBytes(b);
        b[0] = (byte)'M'; b[1] = (byte)'Z';
        return b;
    }

    static string Temp() => Path.Combine(Path.GetTempPath(), "fc-test-" + Guid.NewGuid().ToString("N") + ".exe");

    /// <summary>Hands out data in tiny pieces, like a slow network, so checks can't rely on one big read.</summary>
    sealed class Trickle(byte[] data, int chunk) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], ct);
    }

    [Fact]
    public async Task Good_download_is_kept_and_identical()
    {
        var data = Installer(300_000);
        var sha = Convert.ToHexString(SHA256.HashData(data));
        var file = Temp();
        var last = 0.0;
        await VerifiedCopy.CopyAsync(new Trickle(data, 1), file, data.Length, 0, sha, Mz, new SyncProgress(p => last = p));
        Assert.Equal(data, await File.ReadAllBytesAsync(file));
        Assert.Equal(1.0, last, 3);
        File.Delete(file);
    }

    [Fact]
    public async Task Wrong_checksum_is_rejected_and_nothing_is_left()
    {
        var data = Installer(50_000);
        var file = Temp();
        await Assert.ThrowsAsync<VerifiedCopy.RejectedException>(() =>
            VerifiedCopy.CopyAsync(new MemoryStream(data), file, data.Length, 0, new string('0', 64), Mz));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Short_download_is_rejected()
    {
        var data = Installer(50_000);
        var file = Temp();
        await Assert.ThrowsAsync<VerifiedCopy.RejectedException>(() =>
            VerifiedCopy.CopyAsync(new MemoryStream(data[..40_000]), file, data.Length, 0, null, Mz));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Download_cannot_run_past_the_limit()
    {
        var data = Installer(50_000);
        var file = Temp();
        await Assert.ThrowsAsync<VerifiedCopy.RejectedException>(() =>
            VerifiedCopy.CopyAsync(new MemoryStream(data), file, expectedSize: 0, maxSize: 10_000, null, Mz));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Non_program_is_rejected_even_when_it_arrives_a_byte_at_a_time()
    {
        var data = Installer(5_000);
        data[1] = (byte)'X';
        var file = Temp();
        await Assert.ThrowsAsync<VerifiedCopy.RejectedException>(() =>
            VerifiedCopy.CopyAsync(new Trickle(data, 1), file, data.Length, 0, null, Mz));
        Assert.False(File.Exists(file));
    }

    sealed class SyncProgress(Action<double> a) : IProgress<double> { public void Report(double v) => a(v); }
}
