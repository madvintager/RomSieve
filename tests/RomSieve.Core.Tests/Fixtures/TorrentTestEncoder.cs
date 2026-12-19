using System.Text;

namespace RomSieve.Core.Tests.Fixtures;

/// <summary>
/// Writes synthetic <c>.torrent</c> files from the description of the format, apart from the reader of the Core. A value
/// is a <see cref="long"/> or an <see cref="int"/>, a <see cref="string"/> (UTF-8), a <see cref="byte"/> array, a list
/// (<c>object[]</c>) or a dictionary (<see cref="Dict"/>), whose keys are sorted as the format asks. The piece hashes are
/// not those of any content: nothing reads them.
/// </summary>
public static class TorrentTestEncoder
{
    public static byte[] Encode(object value)
    {
        using var output = new MemoryStream();
        Write(output, value);
        return output.ToArray();
    }

    public static Dictionary<string, object> Dict(params (string Key, object Value)[] entries) =>
        entries.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

    /// <summary>A file of a torrent: its path from the root folder, with <c>/</c>, and its size.</summary>
    public static Dictionary<string, object> File(string path, long size, string? attr = null)
    {
        var file = Dict(("length", size), ("path", path.Split('/').Cast<object>().ToArray()));
        if (attr is not null)
        {
            file["attr"] = attr;
        }

        return file;
    }

    /// <summary>The dictionary of a torrent of several files; change it before <see cref="Encode"/> for another case.</summary>
    public static Dictionary<string, object> Torrent(string name, params Dictionary<string, object>[] files) => WithInfo(Dict(
        ("files", files.Cast<object>().ToArray()),
        ("name", name),
        ("piece length", 16384),
        ("pieces", new byte[20 * Math.Max(1, files.Length)])));

    public static Dictionary<string, object> WithInfo(Dictionary<string, object> info) => Dict(
        ("announce", "http://localhost/announce"),
        ("creation date", 1700000000L),
        ("info", info));

    private static void Write(Stream output, object value)
    {
        switch (value)
        {
            case int or long:
                WriteAscii(output, $"i{value}e");
                break;
            case string text:
                Write(output, Encoding.UTF8.GetBytes(text));
                break;
            case byte[] bytes:
                WriteAscii(output, $"{bytes.Length}:");
                output.Write(bytes);
                break;
            case object[] list:
                WriteAscii(output, "l");
                foreach (var item in list)
                {
                    Write(output, item);
                }

                WriteAscii(output, "e");
                break;
            case Dictionary<string, object> dictionary:
                WriteAscii(output, "d");
                foreach (var (key, item) in dictionary.OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    Write(output, key);
                    Write(output, item);
                }

                WriteAscii(output, "e");
                break;
            default:
                throw new ArgumentException($"No bencode for {value.GetType()}", nameof(value));
        }
    }

    private static void WriteAscii(Stream output, string text) => output.Write(Encoding.ASCII.GetBytes(text));
}
