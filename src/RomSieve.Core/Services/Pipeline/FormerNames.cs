using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RomSieve.Core.Services;

/// <summary>
/// The tags DATs have renamed over time, so that a file named after an older DAT still designates its game: <c>(v1.1)</c>
/// is now <c>(Rev 1)</c>, the first version <c>(v1.0)</c> and a disc <c>(No EDC)</c> have no tag, and <c>(Europe)</c> may
/// have become <c>(Europe, Australia)</c>. The spelling of a title changes too (<see cref="SpellingKeyOf"/>): its
/// punctuation, its accents, the place of its words. Nothing else of a name is compared loosely: a new title stays another
/// name.
/// </summary>
internal static partial class FormerNames
{
    /// <summary>
    /// The form that a name of today and its former ones share; a name without any of these tags is its own. Two games
    /// of a DAT may share one: the caller settles it, or gives up.
    /// </summary>
    public static string KeyOf(string name)
    {
        // Most names of a DAT have none of these tags: looked for first, at no cost
        if (name.Contains("(v1.", StringComparison.OrdinalIgnoreCase))
        {
            name = FirstVersion().Replace(name, string.Empty);
            name = LaterVersion().Replace(name, "(Rev $1)");
        }

        if (name.Contains("(No EDC)", StringComparison.OrdinalIgnoreCase))
        {
            name = NoEdc().Replace(name, string.Empty);
        }

        if (name.Contains("Europe, Australia", StringComparison.OrdinalIgnoreCase))
        {
            name = EuropeAndAustralia().Replace(name, "Europe");
        }

        return name;
    }

    /// <summary>
    /// <see cref="KeyOf"/>, the title reduced to its words whatever their order, without punctuation nor accents:
    /// <c>Pac-Man World 20th Anniversary (France)</c> is <c>Pac-Man World - 20th Anniversary (France)</c>, and
    /// <c>La Cite (France)</c> is <c>Cite, La (France)</c>. The tags stay compared as they are, and so does a name without
    /// any. The numbers keep their order (<c>Demo 04-98</c> is not <c>Demo 98-04</c>), and a <c>+</c> that ends a word is
    /// part of it (<c>Alpha+</c> is not <c>Alpha</c>).
    /// </summary>
    public static string SpellingKeyOf(string name)
    {
        name = KeyOf(name);
        var tags = name.IndexOf('(', StringComparison.Ordinal);
        if (tags <= 0)
        {
            return name;
        }

        var title = name[..tags];
        if (!Ascii.IsValid(title))
        {
            title = title.Normalize(NormalizationForm.FormD);
        }

        var words = new List<string>();
        var numbers = new List<string>();
        var word = new StringBuilder();
        var isLatin = false;
        for (var index = 0; index <= title.Length; index++)
        {
            var character = index < title.Length ? title[index] : ' ';
            if (char.IsLetterOrDigit(character))
            {
                isLatin = character < LatinEnd;
                word.Append(char.ToLowerInvariant(character));
            }
            else if (IsMark(character))
            {
                // The accent of a Latin letter; in another script (the kana), a mark makes another letter
                if (!isLatin)
                {
                    word.Append(character);
                }
            }
            else if (character == '+' && word.Length > 0 && (index + 1 >= title.Length || !char.IsLetterOrDigit(title[index + 1])))
            {
                word.Append(character);
            }
            else if (word.Length > 0 && character is not ('\'' or '’' or '‘' or '`'))
            {
                var text = word.ToString();
                (text.Any(char.IsDigit) ? numbers : words).Add(text);
                word.Clear();
            }
        }

        if (words.Count == 0 && numbers.Count == 0)
        {
            return name;
        }

        words.Sort(StringComparer.Ordinal);
        return $"{string.Join(' ', words)}|{string.Join(' ', numbers)}|{name[tags..]}";
    }

    // First character after the Latin letters (Basic Latin to Latin Extended-B)
    private const char LatinEnd = '\u0250';

    private static bool IsMark(char character) =>
        char.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    [GeneratedRegex(@" \(v1\.0\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FirstVersion();

    [GeneratedRegex(@"\(v1\.([1-9])\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaterVersion();

    [GeneratedRegex(@" \(No EDC\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoEdc();

    // In the tag of the regions only, wherever the two stand in it
    [GeneratedRegex(@"(?<=\((?:[^()]*, )?)Europe, Australia(?=(?:, [^()]*)?\))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EuropeAndAustralia();
}
