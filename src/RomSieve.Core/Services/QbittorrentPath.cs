namespace RomSieve.Core.Services;

/// <summary>
/// The paths of the computer qBittorrent runs on, which may have another system than this one: <see cref="Path"/> would read
/// them wrong. A path from <c>/</c> has this separator only, and its names may contain a <c>\</c>.
/// </summary>
internal static class QbittorrentPath
{
    private static readonly char[] UnixSeparators = ['/'];
    private static readonly char[] WindowsSeparators = ['/', '\\'];

    private static char[] SeparatorsOf(string path) => path.StartsWith('/') ? UnixSeparators : WindowsSeparators;

    /// <summary><c>/</c> or <c>C:\</c>; none for a network path, whose share may be what is missing.</summary>
    public static string? RootOf(string path) =>
        path.StartsWith('/') ? "/"
        : path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\' ? path[..3]
        : null;

    /// <summary>The folder that holds this one; <c>null</c> for a root, and for the share of a network path.</summary>
    public static string? ParentOf(string path)
    {
        var separators = SeparatorsOf(path);
        var trimmed = path.TrimEnd(separators);
        var cut = trimmed.LastIndexOfAny(separators);
        if (RootOf(path) is { } root)
        {
            return trimmed.Length < root.Length ? null : path[..Math.Max(cut, root.Length)];
        }

        // \\server\share\folder: the server alone is no folder
        return cut > 2 && path.IndexOfAny(separators, 2) < cut ? path[..cut] : null;
    }

    /// <summary>A folder of this one, with the separator the path already has.</summary>
    public static string Combine(string path, string name)
    {
        var separator = !path.StartsWith('/') && path.Contains('\\') ? "\\" : "/";
        return SeparatorsOf(path).Contains(path[^1]) ? path + name : path + separator + name;
    }
}
