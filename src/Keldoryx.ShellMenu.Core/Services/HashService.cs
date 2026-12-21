using System.Buffers;
using System.Security.Cryptography;

namespace Keldoryx.ShellMenu.Core.Services;

public enum HashAlgorithmKind { Sha256, Blake3 }

public sealed record HashVerifyResult(bool Match, HashAlgorithmKind? MatchedAlgorithm, string Expected, string ComputedSelected);

public sealed record ChecksumLine(string Hash, string FileName);

/// <summary>SHA-256 / BLAKE3 hesaplama, doğrulama ve sha256sum/b3sum biçimli kontrol dosyaları.</summary>
public sealed class HashService
{
    private const int BufferSize = 1 << 20;

    public static string Extension(HashAlgorithmKind alg) => alg == HashAlgorithmKind.Sha256 ? ".sha256" : ".b3";

    public static string DisplayName(HashAlgorithmKind alg) => alg == HashAlgorithmKind.Sha256 ? "SHA-256" : "BLAKE3";

    public static string ComputeBytes(ReadOnlySpan<byte> data, HashAlgorithmKind alg) => alg switch
    {
        HashAlgorithmKind.Sha256 => Convert.ToHexStringLower(SHA256.HashData(data)),
        _ => Blake3.Hasher.Hash(data).ToString(),
    };

    public async Task<string> ComputeAsync(string path, HashAlgorithmKind alg, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await using var fs = new FileStream(PathUtil.ToLongPath(path), new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.SequentialScan | FileOptions.Asynchronous,
            BufferSize = 0,
        });
        using IIncrementalHasher hasher = alg == HashAlgorithmKind.Sha256 ? new Sha256Hasher() : new Blake3Hasher();
        long length = fs.Length, done = 0;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            int read;
            double lastReported = -1;
            while ((read = await fs.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                hasher.Append(buffer.AsSpan(0, read));
                done += read;
                if (progress is not null && length > 0)
                {
                    double pct = (double)done / length;
                    if (pct - lastReported >= 0.01) { progress.Report(pct); lastReported = pct; }
                }
            }
            progress?.Report(1);
            return hasher.FinishHex();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private interface IIncrementalHasher : IDisposable
    {
        void Append(ReadOnlySpan<byte> data);
        string FinishHex();
    }

    private sealed class Sha256Hasher : IIncrementalHasher
    {
        private readonly IncrementalHash _h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public void Append(ReadOnlySpan<byte> data) => _h.AppendData(data);
        public string FinishHex() => Convert.ToHexStringLower(_h.GetHashAndReset());
        public void Dispose() => _h.Dispose();
    }

    private sealed class Blake3Hasher : IIncrementalHasher
    {
        private Blake3.Hasher _h = Blake3.Hasher.New();
        public void Append(ReadOnlySpan<byte> data) => _h.Update(data);
        public string FinishHex() => _h.Finalize().ToString();
        public void Dispose() => _h.Dispose();
    }

    /// <summary>
    /// Beklenen değeri doğrular. SHA-256 ve BLAKE3 çıktıları aynı uzunlukta (64 hex) olduğundan,
    /// seçili algoritma eşleşmezse diğeri de denenir ve hangisinin eşleştiği raporlanır.
    /// </summary>
    public async Task<HashVerifyResult> VerifyAsync(string path, string expected, HashAlgorithmKind preferred,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        string norm = NormalizeExpected(expected);
        string selected = await ComputeAsync(path, preferred, progress, ct).ConfigureAwait(false);
        if (FixedTimeEquals(selected, norm)) return new HashVerifyResult(true, preferred, norm, selected);

        var other = preferred == HashAlgorithmKind.Sha256 ? HashAlgorithmKind.Blake3 : HashAlgorithmKind.Sha256;
        string alt = await ComputeAsync(path, other, null, ct).ConfigureAwait(false);
        return FixedTimeEquals(alt, norm)
            ? new HashVerifyResult(true, other, norm, selected)
            : new HashVerifyResult(false, null, norm, selected);
    }

    /// <summary>"hash  dosya" satırından ya da boşluklu/büyük harfli girdiden yalın küçük harf hex üretir.</summary>
    public static string NormalizeExpected(string expected)
    {
        string t = expected.Trim();
        int sp = t.IndexOfAny([' ', '\t']);
        if (sp > 0) t = t[..sp];
        if (t.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) t = t[7..];
        return t.Replace("-", "").ToLowerInvariant();
    }

    public static IReadOnlyList<ChecksumLine> ParseChecksumFile(string content)
    {
        var list = new List<ChecksumLine>();
        foreach (var raw in content.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int sp = line.IndexOfAny([' ', '\t']);
            if (sp <= 0) continue;
            string hash = line[..sp].ToLowerInvariant();
            string name = line[sp..].TrimStart(' ', '\t');
            if (name.StartsWith('*')) name = name[1..];   // sha256sum ikili mod işareti
            if (hash.Length == 64 && hash.All(Uri.IsHexDigit) && name.Length > 0) list.Add(new ChecksumLine(hash, name));
        }
        return list;
    }

    public static string FormatChecksumLine(string hash, string fileName) => $"{hash}  {fileName}";

    /// <summary>dosya.ext.sha256 / dosya.ext.b3 yan dosyası yazar.</summary>
    public async Task<string> WriteSidecarAsync(string path, HashAlgorithmKind alg, CancellationToken ct = default)
    {
        string hash = await ComputeAsync(path, alg, null, ct).ConfigureAwait(false);
        string sidecar = path + Extension(alg);
        await File.WriteAllTextAsync(sidecar, FormatChecksumLine(hash, Path.GetFileName(path)) + "\n", ct).ConfigureAwait(false);
        return sidecar;
    }

    private static bool FixedTimeEquals(string a, string b)
        => a.Length == b.Length && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(a), System.Text.Encoding.ASCII.GetBytes(b));
}
