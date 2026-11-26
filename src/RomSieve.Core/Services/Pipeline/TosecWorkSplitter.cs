using System.Globalization;
using System.Text.RegularExpressions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Tells apart the different games that share a title in a TOSEC DAT, before the releases are selected: TOSEC names a
/// game by its title, and its key (<see cref="IRomFilterService.SerializeCanonicalGameKey"/>) joined them all, so that
/// the 1G1R kept one game of each title (the <c>Defender</c> of a 1994 magazine in place of Atari's, three
/// <c>Backgammon</c> in one). The releases of one title are gathered by publisher (<see cref="GamesOf"/>):
/// <list type="bullet">
/// <item>two original publishers are one game when their names share a word (<c>Konami</c> and <c>Imagine - Konami</c>)
/// or their years are at most two years apart, from every publisher of the game; one without a year (<c>19xx</c>)
/// only by its name;</item>
/// <item>a publisher that depends on another, unknown (<c>-</c>), a re-release (<c>[re-release]</c>, <c>[aka …]</c>), a
/// label that re-releases or distributes the games of others (Kixx, Erbe, Hit Squad…: <see cref="RereleaseLabels"/>) or
/// a localized edition (in a language other than English, written or given by the country), joins one game: the one of
/// a shared word, otherwise the nearest in years;</item>
/// <item>except a localized edition three years or more away from every game of its title, before or after: it is a
/// game of its own, as two original publishers would be. Before them, a translation never is (the <c>Tank</c> of a
/// French magazine of 1984 and Ocean's of 1987: 257 publishers of the TOSEC pack, nearly all a magazine listing of the
/// 1980s beside a homebrew of the 2010s). After them, it was taken for a translation and joined the nearest game; a
/// study of the TOSEC pack (the sizes of the files of programs, calibrated on the re-releases of labels) found about 90 %
/// of these later editions to be other games (<c>Inca</c> of Coktel Vision in 1992 and Hayden's of 1985,
/// <c>Escape</c> of TimSoft in 1995 and Kelline's of 1986), whatever the gap, a crack or the way the language is given:
/// 276 editions of the pack, 10 original games of the DATs of a user lost to them, often to a French edition.</item>
/// </list>
/// A release in English of a non-English country (<c>(DE)(en)</c>, the homebrew of a German author) is no localized
/// edition (<see cref="IsLocalizedEdition"/>). Measured on the TOSEC pack: 64 more games kept, nearly all homebrews in
/// English beside a game of the 1980s (Keycode, Explorer, Battlecars); the Spanish re-releases of Z Cobra and the budget
/// ones of Mirror Image, which it left apart, are labels; about ten re-releases of distributors that also published games
/// of their own (Zafiro, United Software, ANG Software, Proxima, Ultrasoft) are kept beside their original.
/// Measured on the TOSEC DATs of a user (3,769 pairs of publishers the 1G1R joined): 583 more games kept, nearly all
/// different games, the others re-releases that nothing marks (the Thunder Bombs of Penguin, re-released by Loadstar
/// fifteen years later). The game of the most releases keeps the key of the title, the others get a work key
/// (<see cref="ParsedRomName.WorkKey"/>). Run once per selection of a run, on all its files; the recalculation of a game
/// keeps the keys the run gave.
/// </summary>
internal sealed partial class TosecWorkSplitter(IRomFilterService filterService)
{
    /// <summary>
    /// Labels that re-release or distribute the games of other publishers: budget labels, localizing distributors, the
    /// re-release disks of magazines. Compared as whole words of the publisher.
    /// </summary>
    internal static readonly string[] RereleaseLabels =
    [
        "alternative", "mastertronic", "kixx", "encore", "hit squad", "2.99 classics", "g.i. games", "prism leisure",
        "byte back", "silverbird", "ricochet", "rack-it", "zeppelin", "players", "mcm", "erbe", "dro soft", "system 4",
        "ibsa", "proein", "zafi chip", "musical 1", "hit-pak", "winner", "dixons", "micro selection", "zx data",
        "profisoft", "atlantis", "beau jolly", "schatztruhe", "rushware", "softgold", "bomico", "c.t.o", "leader",
        "courbois", "aackosoft", "serma", "iber", "load 'n' run", "bug-byte", "firebird", "budget", "tilt", "hi-tec",
        "code masters plus", "summit", "cult", "touchdown", "blue ribbon", "top ten", "pocket power", "americana",
        "tronix", "tronic verlag", "game on", "magic disk", "commodore disc", "action city", "reaktor", "leisure-soft",
        "eurogold", "kult", "z cobra", "mirror image"
    ];

    private static readonly string[] NormalizedLabels = [.. RereleaseLabels.Select(Normalize)];

    /// <summary>
    /// The labels of <see cref="RereleaseLabels"/> that only re-released the games of others: a release of one of them
    /// later than another publisher's of its game is a re-release, which the 1G1R ranks after the original
    /// (<see cref="RankedRelease.IsLaterLabelRerelease"/>). The other labels also published games of their own
    /// (Mastertronic, Firebird, Alternative, Players, Zeppelin, Atlantis, Cult...): a later release of one of them is as
    /// often a different game of the same title (the Striker of Cult Games of 1989 and a magazine's of 1985), which the
    /// rule would replace by the older one. Measured on the TOSEC DATs of a user: 188 originals kept in place of a
    /// re-release, all those checked right; 159 more with the other labels, a quarter of them wrong.
    /// </summary>
    internal static readonly string[] ReissueOnlyLabels =
    [
        "kixx", "encore", "hit squad", "2.99 classics", "g.i. games", "prism leisure", "byte back", "ricochet", "rack-it",
        "beau jolly", "tilt", "blue ribbon", "code masters plus", "mastertronic plus", "touchdown", "americana", "summit",
        "hit-pak", "eurogold", "pocket power", "mirror image"
    ];

    private static readonly string[] NormalizedReissueOnlyLabels = [.. ReissueOnlyLabels.Select(Normalize)];

    /// <summary>Whether a publisher names a label of <see cref="RereleaseLabels"/>, as whole words.</summary>
    internal static bool IsRereleaseLabel(string? publisher) => NamesOneOf(publisher, NormalizedLabels);

    /// <summary>Whether a publisher names a label of <see cref="ReissueOnlyLabels"/>, as whole words.</summary>
    internal static bool IsReissueOnlyLabel(string? publisher) => NamesOneOf(publisher, NormalizedReissueOnlyLabels);

    private static bool NamesOneOf(string? publisher, string[] normalizedLabels) =>
        !string.IsNullOrWhiteSpace(publisher)
        && normalizedLabels.Any(label => $" {Normalize(publisher)} ".Contains($" {label} ", StringComparison.Ordinal));

    // Countries and languages of a localized edition (English is the language of the original most of the time)
    private static readonly HashSet<string> LocalizedCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "ES", "IT", "DE", "FR", "NL", "PL", "HU", "CZ", "SE", "DK", "FI", "NO", "PT", "BR", "JP", "KR", "GR", "SK"
    };

    private static readonly HashSet<string> LocalizedLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "de", "it", "es", "fr", "nl", "pl", "hu", "cs", "sv", "da", "fi", "no", "pt"
    };

    /// <summary>
    /// Whether a release is a localized edition: in a language other than English. The languages its name writes decide
    /// (<c>(DE)(en)</c>, the homebrew in English of a German author, is not one; <c>(DE)(de-en)</c> is); without them,
    /// its country does, which gives its language in TOSEC (<c>(DE)</c> alone is one). The multilingual flags (<c>M</c>,
    /// <c>M3</c>) name no language: a name that writes only them is read by its country.
    /// </summary>
    private static bool IsLocalizedEdition(ParsedRomName parsed)
    {
        var languages = parsed.LanguageCodes.Where(code => !IsMultilingualFlag(code)).ToList();
        return languages.Count > 0
            ? languages.Any(LocalizedLanguages.Contains)
            : parsed.CountryCodes.Any(LocalizedCountries.Contains);
    }

    // M, or M followed by a number of languages (M3), as the TOSEC parser writes them
    private static bool IsMultilingualFlag(string code) =>
        code.Length > 0 && code[0] == 'M' && code.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;

    // Words of a publisher too common to join two of them
    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "the", "and", "soft", "software", "games", "verlag", "ltd", "inc", "productions", "publishing", "computer", "computers"
    };

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlphanumericRegex();

    private static string Normalize(string text) => NonAlphanumericRegex().Replace(text.ToLowerInvariant(), " ").Trim();

    /// <summary>The releases of one publisher of a title, and what tells whether it is the game of another publisher.</summary>
    private sealed class Publisher(string name)
    {
        public string Name { get; } = name;
        public List<ProcessItem> Items { get; } = [];
        public SortedSet<int> Years { get; } = [];
        public bool IsRerelease { get; set; }
        public bool IsLocalized { get; set; }
        public bool IsUnknown => Name.Length == 0 || Name == "-";
        public bool IsLabel { get; } = IsRereleaseLabel(name);
        public HashSet<string> Words { get; } = [.. Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2 && !CommonWords.Contains(w))];
        public int FirstYear => Years.Count > 0 ? Years.Min : int.MaxValue;
    }

    /// <summary>Gives a work key to the releases of the games that share a title with the main game of their DAT.</summary>
    public void Apply(IEnumerable<ProcessItem> items)
    {
        var titles = new Dictionary<string, Dictionary<string, Publisher>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var item in items)
        {
            if (item.Parsed is not { IsConform: true, Convention: NamingConvention.Tosec } parsed || item.MameSet is not null)
            {
                continue;
            }

            var key = filterService.SerializeCanonicalGameKey(parsed.WorkKey is null ? parsed : parsed with { WorkKey = null });
            if (!titles.TryGetValue(key, out var publishers))
            {
                titles[key] = publishers = new Dictionary<string, Publisher>(StringComparer.OrdinalIgnoreCase);
                order.Add(key);
            }

            var name = parsed.Publisher.Trim();
            if (!publishers.TryGetValue(name, out var publisher))
            {
                publishers[name] = publisher = new Publisher(name);
            }

            publisher.Items.Add(item);
            if (parsed.Year.Length == 4 && int.TryParse(parsed.Year, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
            {
                publisher.Years.Add(year);
            }

            publisher.IsRerelease |= parsed.IsRerelease || parsed.MoreInfo.Any(info => info.StartsWith("aka ", StringComparison.OrdinalIgnoreCase));
            publisher.IsLocalized |= IsLocalizedEdition(parsed);
        }

        foreach (var key in order)
        {
            var publishers = titles[key].Values.ToList();
            var games = publishers.Count < 2 ? [publishers] : GamesOf(publishers);

            // The game of the most releases keeps the key of the title, then the oldest one
            games.Sort((a, b) =>
                b.Sum(p => p.Items.Count).CompareTo(a.Sum(p => p.Items.Count)) is var byCount and not 0 ? byCount
                : a.Min(p => p.FirstYear).CompareTo(b.Min(p => p.FirstYear)) is var byYear and not 0 ? byYear
                : string.CompareOrdinal(a.Select(p => p.Name).Min(StringComparer.Ordinal), b.Select(p => p.Name).Min(StringComparer.Ordinal)));
            for (var index = 0; index < games.Count; index++)
            {
                var workKey = index == 0 ? null : WorkKeyOf(games[index]);
                foreach (var item in games[index].SelectMany(p => p.Items))
                {
                    SetWorkKey(item, workKey);
                }
            }
        }
    }

    /// <summary>
    /// The games of the publishers of a title. The original publishers, in the order of their years, join the first game
    /// whose publishers share a word of their name, or whose years are all at most two years from theirs: a game is never
    /// stretched year after year (1981, 1983, 1985 would otherwise join the Frogger of Sega and a magazine's of 1985). An
    /// original publisher without a year joins only by its name. Then each publisher that depends on another (an
    /// unknown one, a re-release, a label, a localized edition) joins one game, the one of a shared word, otherwise the
    /// nearest in years, otherwise the main one: it never joins two games together (one German edition would otherwise
    /// join every Defender). A localized edition that shares no word and is three years or more away from every game,
    /// before or after, is a game of its own.
    /// </summary>
    private static List<List<Publisher>> GamesOf(List<Publisher> publishers)
    {
        var games = new List<List<Publisher>>();
        var originals = publishers
            .Where(p => !IsDependent(p))
            .OrderBy(p => p.FirstYear)
            .ThenBy(p => p.Name, StringComparer.Ordinal);
        foreach (var publisher in originals)
        {
            var game = games.FirstOrDefault(g =>
                g.Any(p => p.Words.Overlaps(publisher.Words))
                || (publisher.Years.Count > 0 && g.All(p => p.Years.Count > 0 && Math.Abs(p.FirstYear - publisher.FirstYear) <= 2)));
            if (game is null)
            {
                games.Add([publisher]);
            }
            else
            {
                game.Add(publisher);
            }
        }

        var dependents = publishers.Where(IsDependent).OrderBy(p => p.FirstYear).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();
        if (games.Count == 0)
        {
            return [dependents];
        }

        var main = games
            .OrderByDescending(g => g.Sum(p => p.Items.Count))
            .ThenBy(g => g.Min(p => p.FirstYear))
            .First();
        foreach (var publisher in dependents)
        {
            var game = games.FirstOrDefault(g => g.Any(p => p.Words.Overlaps(publisher.Words)));

            // A localized edition three years or more away from every game of its title, before or after, is a game of
            // its own (the Tank of a French magazine of 1984 is not Ocean's of 1987, Coktel Vision's Inca of 1992 is not
            // Hayden's of 1985)
            if (game is null && IsDistantLocalizedGame(publisher, games))
            {
                games.Add([publisher]);
                continue;
            }

            if (game is null && publisher.Years.Count > 0)
            {
                game = games
                    .Where(g => g.Any(p => p.Years.Count > 0))
                    .OrderBy(g => g.Where(p => p.Years.Count > 0).Min(p => Math.Abs(p.FirstYear - publisher.FirstYear)))
                    .ThenBy(g => g.Min(p => p.FirstYear))
                    .FirstOrDefault();
            }

            (game ?? main).Add(publisher);
        }

        return games;
    }

    // A publisher that is not a game by itself: unknown, a re-release, a label, a localized edition
    private static bool IsDependent(Publisher publisher) =>
        publisher.IsUnknown || publisher.IsRerelease || publisher.IsLabel || publisher.IsLocalized;

    // A localized edition alone (neither unknown, a re-release nor a label) three years or more away from every dated
    // publisher of every game, before or after, each game dated
    private static bool IsDistantLocalizedGame(Publisher publisher, List<List<Publisher>> games) =>
        publisher is { IsLocalized: true, IsUnknown: false, IsRerelease: false, IsLabel: false }
        && publisher.Years.Count > 0
        && games.All(g => g.Any(p => p.Years.Count > 0)
                          && g.Where(p => p.Years.Count > 0).Min(p => Math.Abs(p.FirstYear - publisher.FirstYear)) >= 3);

    // The publisher and the year of the oldest release of a game, which tell it apart from the other games of its title
    private static string WorkKeyOf(List<Publisher> game)
    {
        var first = game.OrderBy(p => p.FirstYear).ThenBy(p => p.Name, StringComparer.Ordinal).First();
        var year = first.FirstYear == int.MaxValue ? "-" : first.FirstYear.ToString(CultureInfo.InvariantCulture);
        return $"{Normalize(first.Name)}|{year}";
    }

    private static void SetWorkKey(ProcessItem item, string? workKey)
    {
        foreach (var file in item.RelatedItems.Prepend(item))
        {
            if (file.Parsed.WorkKey != workKey)
            {
                file.Parsed = file.Parsed with { WorkKey = workKey };
            }
        }
    }
}
