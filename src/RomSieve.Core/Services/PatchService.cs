using System.IO;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Reads and applies IPS, IPS32, UPS and BPS patches (<see cref="IPatchService"/>). The decoders are
/// <see cref="IpsPatch"/>, <see cref="UpsPatch"/> and <see cref="BpsPatch"/>; their rules and sources are in their
/// comments. Stateless: one instance serves every run.
/// </summary>
public sealed class PatchService : IPatchService
{
    /// <summary>Largest patch read, in bytes: a patch only holds the differences, and is read in memory.</summary>
    public const int MaxPatchSize = 256 * 1024 * 1024;

    /// <summary>
    /// Largest source or result a patch may announce, in bytes (4 GiB): the result is written to a file, so this only
    /// refuses a hostile size before anything is written.
    /// </summary>
    public const long MaxTargetSize = 4L * 1024 * 1024 * 1024;

    /// <summary>Extensions of the patch files read (<see cref="DetectFormat"/>).</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".ips", ".ips32", ".ups", ".bps"];

    /// <summary>Whether <paramref name="fileName"/> has the extension of a patch, case ignored.</summary>
    public static bool HasPatchExtension(string fileName) =>
        Extensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Extensions of the patch files of a format RomSieve does not apply, with the name of their format, never
    /// translated: they are read only to be reported (<see cref="UnsupportedFormatOf"/>).
    /// </summary>
    private static readonly Dictionary<string, string> UnsupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".xdelta"] = "xdelta",
        [".xdelta3"] = "xdelta",
        [".xd3"] = "xdelta",
        [".vcdiff"] = "xdelta",
        [".delta"] = "xdelta",
        [".ppf"] = "PPF",
        [".aps"] = "APS",
        [".ebp"] = "EBP",
        [".rup"] = "RUP",
        [".bdf"] = "BSDiff",
        [".bsdiff"] = "BSDiff",
        [".pmsr"] = "PMSR",
        [".dps"] = "DPS"
    };

    /// <summary>
    /// Signatures of the formats RomSieve does not apply, with the name of their format: they name the format of a file
    /// whatever its extension (an xdelta 1.x file has the extension of an xdelta 3 one).
    /// </summary>
    private static readonly (byte[] Signature, string Format)[] UnsupportedSignatures =
    [
        ([0xD6, 0xC3, 0xC4], "xdelta"),
        ("%XDZ"u8.ToArray(), "xdelta 1"),
        ("PPF"u8.ToArray(), "PPF"),
        ("APS1"u8.ToArray(), "APS"),
        ("NINJA2"u8.ToArray(), "RUP"),
        ("BSDIFF40"u8.ToArray(), "BSDiff"),
        ("PMSR"u8.ToArray(), "PMSR")
    ];

    /// <summary>Number of bytes <see cref="UnsupportedFormatOf"/> needs to recognize a signature.</summary>
    public const int UnsupportedSignatureLength = 8;

    /// <summary>
    /// Whether <paramref name="fileName"/> is a patch file, of a format RomSieve applies or not, case ignored: the files
    /// the patch folder lists (<see cref="Pipeline.SourceScanner.ScanPatchFolder"/>), and those a scan of a source that
    /// is the patch folder leaves out.
    /// </summary>
    public static bool IsPatchFileName(string fileName) =>
        HasPatchExtension(fileName) || UnsupportedExtensions.ContainsKey(Path.GetExtension(fileName));

    /// <summary>
    /// Name of the format of a patch RomSieve does not apply (<c>xdelta</c>, <c>PPF</c>…), from the first bytes of the file
    /// (<see cref="UnsupportedSignatureLength"/>), then from its extension; <see langword="null"/> for a file of neither,
    /// such as an IPS whose signature is damaged.
    /// </summary>
    public static string? UnsupportedFormatOf(string fileName, ReadOnlySpan<byte> start)
    {
        foreach (var (signature, format) in UnsupportedSignatures)
        {
            if (start.StartsWith(signature))
            {
                return format;
            }
        }

        return UnsupportedExtensions.GetValueOrDefault(Path.GetExtension(fileName));
    }

    /// <summary>
    /// Extensions of the texts that may come with a patch and give the CRC32 of its origin, a readme
    /// (<see cref="Pipeline.PatchMatcher"/>).
    /// </summary>
    public static IReadOnlyList<string> NoteExtensions { get; } = [".txt", ".nfo"];

    /// <summary>Whether <paramref name="fileName"/> has the extension of a text that may come with a patch, case ignored.</summary>
    public static bool HasNoteExtension(string fileName) =>
        NoteExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    /// <summary>Largest text that comes with a patch read, in bytes: a readme is small, a larger text is ignored.</summary>
    public const int MaxNoteSize = 1024 * 1024;

    /// <summary>Number of bytes <see cref="DetectFormat"/> needs to recognize a signature.</summary>
    public const int SignatureLength = 5;

    public PatchFormat? DetectFormat(string fileName, ReadOnlySpan<byte> start)
    {
        if (!HasPatchExtension(fileName))
        {
            return null;
        }

        if (IpsPatch.TryGetFormat(start, out var ips))
        {
            return ips;
        }

        return UpsPatch.IsSignature(start) ? PatchFormat.Ups
            : BpsPatch.IsSignature(start) ? PatchFormat.Bps
            : null;
    }

    public async Task<byte[]> ReadPatchAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream.CanSeek && stream.Length - stream.Position > MaxPatchSize)
        {
            throw PatchErrors.PatchTooLarge();
        }

        using var memory = stream.CanSeek ? new MemoryStream((int)(stream.Length - stream.Position)) : new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            // The size announced for an archive member may be false: the limit holds while reading
            if (memory.Length + read > MaxPatchSize)
            {
                throw PatchErrors.PatchTooLarge();
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    public PatchHeader ReadHeader(ReadOnlySpan<byte> patch)
    {
        if (patch.Length > MaxPatchSize)
        {
            throw PatchErrors.PatchTooLarge();
        }

        if (IpsPatch.TryGetFormat(patch, out _))
        {
            return IpsPatch.ReadHeader(patch);
        }

        if (UpsPatch.IsSignature(patch))
        {
            return UpsPatch.ReadHeader(patch);
        }

        if (BpsPatch.IsSignature(patch))
        {
            return BpsPatch.ReadHeader(patch);
        }

        throw patch.Length < 4 ? PatchErrors.Truncated() : PatchErrors.UnknownSignature();
    }

    public Task<PatchResult> ApplyAsync(
        ReadOnlyMemory<byte> patch,
        Stream source,
        long sourceOffset,
        long sourceLength,
        Stream target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceLength);
        if (!source.CanSeek || !source.CanRead)
        {
            throw new ArgumentException("The source of a patch must allow reading and seeking.", nameof(source));
        }

        if (!target.CanSeek || !target.CanRead || !target.CanWrite)
        {
            throw new ArgumentException("The target of a patch must allow reading, writing and seeking.", nameof(target));
        }

        if (patch.Length > MaxPatchSize)
        {
            throw PatchErrors.PatchTooLarge();
        }

        // The decoder is chosen by the signature; it reads and checks the header itself
        var span = patch.Span;
        if (IpsPatch.TryGetFormat(span, out _))
        {
            return IpsPatch.ApplyAsync(patch, source, sourceOffset, sourceLength, target, cancellationToken);
        }

        if (UpsPatch.IsSignature(span))
        {
            return UpsPatch.ApplyAsync(patch, source, sourceOffset, sourceLength, target, cancellationToken);
        }

        return BpsPatch.IsSignature(span)
            ? BpsPatch.ApplyAsync(patch, source, sourceOffset, sourceLength, target, cancellationToken)
            : throw (patch.Length < 4 ? PatchErrors.Truncated() : PatchErrors.UnknownSignature());
    }
}
