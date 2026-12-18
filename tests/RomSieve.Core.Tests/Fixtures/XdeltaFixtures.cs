namespace RomSieve.Core.Tests.Fixtures;

/// <summary>
/// The xdelta patches written by xdelta3 3.3.0 (<c>Fixtures/Patches/Xdelta/</c>, see its README) and the synthetic files
/// they were made from, computed here as <c>generate.py</c> computes them, so that only the patches are in the repository.
/// </summary>
internal static class XdeltaFixtures
{
    /// <summary>The name of the source in the application header of the patches.</summary>
    public const string SourceName = "Game (Japan).bin";

    /// <summary>xdelta3 defaults (LZMA, Adler-32, application header with the BLAKE3 armor), windows of 16 KiB.</summary>
    public const string Lzma = "lzma.xdelta";

    /// <summary>Without secondary compression, windows of 16 KiB.</summary>
    public const string Uncompressed = "none.xdelta";

    /// <summary>A single window, without secondary compression, Adler-32, application header nor armor.</summary>
    public const string Bare = "bare.xdelta";

    /// <summary>DJW secondary compression, used by two windows.</summary>
    public const string Djw = "djw.xdelta";

    public static string PathOf(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "Patches", "Xdelta", name);

    public static byte[] Read(string name) => File.ReadAllBytes(PathOf(name));

    /// <summary>The states of xorshift32 after each of <paramref name="count"/> steps from <paramref name="seed"/>.</summary>
    private static IEnumerable<uint> Xorshift(uint seed, int count)
    {
        var x = seed;
        for (var i = 0; i < count; i++)
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            yield return x;
        }
    }

    /// <summary>200,000 bytes of xorshift32, with a repeated text from 40,000 to 60,000.</summary>
    public static byte[] Source()
    {
        var data = Xorshift(0x12345678, 200_000).Select(x => (byte)x).ToArray();
        var repeated = string.Concat(Enumerable.Repeat("RomSieve ", 2300))[..20_000];
        System.Text.Encoding.ASCII.GetBytes(repeated).CopyTo(data, 40_000);
        return data;
    }

    /// <summary>
    /// The source with 8 bytes changed every 10,000, a text inserted at 70,000, 10,000 bytes deleted at 120,000, a text
    /// added at the end, then 12,000 bytes of 16 values that the secondary compressors compress.
    /// </summary>
    public static byte[] Target()
    {
        var data = new List<byte>(Source());
        for (var offset = 0; offset < data.Count; offset += 10_000)
        {
            for (var i = offset; i < Math.Min(offset + 8, data.Count); i++)
            {
                data[i] = 0xEE;
            }
        }

        data.InsertRange(70_000, System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("inserted ", 100))));
        data.RemoveRange(120_000, 10_000);
        data.AddRange(System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("English translation ", 50))));
        data.AddRange(Xorshift(0x9E3779B9, 12_000).Select(x => (byte)(0x40 | (x & 0x0F))));
        return [.. data];
    }
}
