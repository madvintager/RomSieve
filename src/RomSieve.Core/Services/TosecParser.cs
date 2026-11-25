using System.IO;
using System.Text.RegularExpressions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Two-level TOSEC Naming Convention (TNC) parsing engine:
/// - Level 1: Macro structural regex
/// - Level 2: Specialized semantic parsers (Title/Version, Opt Parens, Brackets)
/// Implementation using <c>[GeneratedRegex]</c>.
/// </summary>
public sealed partial class TosecParser : ITosecParser
{
    /// <summary>
    /// The extension that ends a TOSEC name: letters and digits, or a Hobeta extension of the ZX Spectrum, <c>$</c> and
    /// one character (<c>.$b</c>, <c>.$c</c>, <c>.$0</c>, <c>.$!</c>), the type of a file taken out of a TR-DOS disk.
    /// Without it, the names of the <c>[$B]</c> and <c>[Multipart]</c> DATs, which follow the convention, were
    /// non-conforming: 3,005 ROMs and 1,922 games of the TOSEC pack.
    /// </summary>
    private const string ExtensionPattern = @"(?<extension>\.(?:[a-zA-Z0-9]+|\$[^\s.\\/]))";

    // Level 1 Macro Structural Regex according to TNC specification
    [GeneratedRegex(
        @"^(?<base_title>.+?)(?:\s+\((?<demo>demo(?:-[a-z]+)?)\))?\s+\((?<date>(?:19|20|xx|\d{2})[0-9x\-]{2,8})\)\s*\((?<publisher>[^)]+)\)(?<opt_parens>(?:\s*\([^)]+\))*)(?<brackets>(?:\s*\[[^\]]+\])*)" + ExtensionPattern + "$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MacroTncRegex();

    // An extension alone, as a TOSEC name ends (IsNameExtension)
    [GeneratedRegex("^" + ExtensionPattern + "$", RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionOnlyRegex();

    /// <summary>
    /// Whether an extension (<c>.adf</c>, <c>.$b</c>) is one that ends a TOSEC name: <c>.NO_</c> or <c>.0-f</c> is not,
    /// and a name ending with it follows no convention.
    /// </summary>
    public static bool IsNameExtension(string extension) => ExtensionOnlyRegex().IsMatch(extension);

    // A name and its extension, as the minimal form ends
    [GeneratedRegex(@"^(?<name>.+?)" + ExtensionPattern + "$", RegexOptions.CultureInvariant)]
    private static partial Regex NameAndExtensionRegex();

    // A parenthesis or a bracket that ends a name, after a space
    [GeneratedRegex(@"\s+(?<group>\([^()]*\)|\[[^\[\]]*\])$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingGroupRegex();

    // A compilation whose last title is followed by a dash and the flags of the whole image ("…(Elite)-[m Fuzion].st")
    [GeneratedRegex(
        @"^(?<body>.+[)\]])-(?<global>(?:\s*(?:\([^()]+\)|\[[^\[\]]+\]))+)" + ExtensionPattern + "$",
        RegexOptions.CultureInvariant)]
    private static partial Regex CompilationGlobalRegex();

    // The " & " that separates two titles of a compilation, right after the parenthesis or bracket that ends the first
    [GeneratedRegex(@"(?<=[)\]]) & ", RegexOptions.CultureInvariant)]
    private static partial Regex CompilationSeparatorRegex();

    // Level 2.1 Title and Version Regex. A version starts with "v" followed by a digit, possibly after a dot or a
    // letter (v1.0, v.2, vP1.00), with a lowercase "r" followed by a digit (r59), or with "Rev " / "build ": a title
    // word such as "Valley", "Vice" or "VI" is not a version
    [GeneratedRegex(
        @"^(?<title>.+?)(?:\s+(?<version>(?:(?:v(?=\.?[a-z]?\d)|(?-i:r)(?=\d)|Rev\s+|build\s+)[0-9a-zA-Z\.\-_]+)(?:\s+(?:v(?=\.?[a-z]?\d)|(?-i:r)(?=\d)|Rev\s+|build\s+)[0-9a-zA-Z\.\-_]+)*))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleVersionRegex();

    // Regex for systems matching common computer model patterns
    [GeneratedRegex(
        @"^(?:A\d{3,4}\+?|CD\d{2}|OCS(?:-AGA)?|ECS(?:-AGA)?|AGA|ST|STE|TT|Falcon\d*|\+[23][a-z]?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemRegex();

    // ZX Spectrum models joined by a hyphen, as TOSEC joins the machines a release runs on ("48K-128K", "16K-48K",
    // "+2A-+3"), the Timex machines ("TC2048-TS2068", "Timex Tx2068") and the Pentagon: without them, the machine of a
    // release was lost, and its versions for two machines taken for two dumps of one tape
    [GeneratedRegex(
        @"^(?:(?:16K|48K|128K|\+2A?|\+3)(?:-(?:16K|48K|128K|\+2A?|\+3))+|(?:TC|TS)20[46]8(?:-(?:TC|TS)20[46]8)*|Timex\s.+|Pentagon(?:\s+\d+K)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpectrumSystemRegex();

    // A ZX Spectrum machine at the end of a TOSEC title ("Apulija 13 v2.01 - 128K"), the system field keeping the range
    // of the game ("(48K-128K)"): the title names the machine of the file. Left in the title, it made the 48K and 128K
    // editions two games, neither of them excluded on a 48K
    [GeneratedRegex(@"^(?<title>.+?)\s+-\s+(?<machine>16K|48K|128K|\+2A?|\+3)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleMachineRegex();

    // Development statuses
    [GeneratedRegex(
        @"^(?:alpha|beta|proto|preview|pre-release)(?:\s+.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DevStatusRegex();

    // A re-release of the game, as TOSEC names it in the brackets ("[re-release]", "[rerelease]", "[re-release 2]")
    [GeneratedRegex(@"^re-?release\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RereleaseRegex();

    // Media physical pagination regexes. A disk, disc, tape or part may name its side in the same parenthesis
    // ("Disk 1 of 3 Side B"), as the TOSEC sets of the floppy and tape computers do
    [GeneratedRegex(@"^Disk\s+\d+(?:\s+of\s+\d+)?(?:\s+Side\s+[A-Z0-9])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaDiskRegex();

    [GeneratedRegex(@"^Side\s+[A-Z0-9]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaSideRegex();

    [GeneratedRegex(@"^Part\s+\d+(?:\s+of\s+\d+)?(?:\s+Side\s+[A-Z0-9])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaPartRegex();

    [GeneratedRegex(@"^Tape\s+\d+(?:\s+of\s+\d+)?(?:\s+Side\s+[A-Z0-9])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaTapeRegex();

    [GeneratedRegex(@"^Disc\s+\d+(?:\s+of\s+\d+)?(?:\s+Side\s+[A-Z0-9])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaDiscRegex();

    [GeneratedRegex(@"\b(\d+)\s+of\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaNumberOfTotalRegex();

    [GeneratedRegex(@"^(?:Disk|Disc|Tape|Part)\s+(\d+)(?:\s+Side\s+[A-Z0-9])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MediaSingleNumberRegex();

    // The other numberings of a medium in the TOSEC names: a file of a program in several files ("File 1 of 3"), a disk
    // of an unknown total ("Disk 1 of y"), a disk numbered by a letter ("Disk A", "Disk B Side 1": A is disk 1; not I, V
    // nor X, which number disks in Roman numerals), a side numbered among the sides of a tape ("Side 1 of 2"). Without
    // them, the files of a set shared one release, and the 1G1R kept one of them
    [GeneratedRegex(
        @"^(?:File\s+(?<num>\d+)(?:\s+of\s+(?<total>\d+))?(?:\s+Side\s+[A-Z0-9])?|(?:Disk|Disc|Tape|Part)\s+(?<num>\d+)\s+of\s+y(?:\s+Side\s+[A-Z0-9])?|(?:Disk|Disc)\s+(?<letter>[A-HJ-UWYZ])(?:\s+Side\s+[A-Z0-9])?|Side\s+(?<num>\d+)\s+of\s+(?<total>\d+))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherMediaRegex();

    // Language regex (ISO 639-1 lowercase or M / M1-M9)
    [GeneratedRegex(@"^(?:[a-z]{2}(?:-[a-z]{2})*|[Mm]\d*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageRegex();

    // Country regex (ISO 3166-1 alpha-2 uppercase)
    [GeneratedRegex(@"^[A-Z]{2}(?:-[A-Z]{2})*$", RegexOptions.CultureInvariant)]
    private static partial Regex CountryRegex();

    // Parentheses & Brackets extractors
    [GeneratedRegex(@"\(([^)]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex OptParensGroupRegex();

    [GeneratedRegex(@"\[([^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex BracketsGroupRegex();

    // Brackets regexes
    [GeneratedRegex(@"^cr(?:\d+)?(?:\s+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModCrackRegex();

    [GeneratedRegex(@"^f(?:\d+)?(?:\s+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModFixRegex();

    [GeneratedRegex(@"^h(?:\d+)?(?:\s+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModHackRegex();

    [GeneratedRegex(@"^m(?:\d+)?(?:\s+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModModifiedRegex();

    [GeneratedRegex(@"^p(?:\d+)?(?:\s+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModPirateRegex();

    [GeneratedRegex(@"^t(?:\d+)?(?:\s+.*|\+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModTrainerRegex();

    [GeneratedRegex(@"^tr(?:\s+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModTranslationRegex();

    [GeneratedRegex(@"^!.*$", RegexOptions.CultureInvariant)]
    private static partial Regex DumpVerifiedRegex();

    [GeneratedRegex(@"^b(?:\d+)?(?:[\s\-]+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DumpBadRegex();

    [GeneratedRegex(@"\bbad\s*dump\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DumpBadKeywordRegex();

    [GeneratedRegex(@"^a(?:\d+)?(?:[\s\-]+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DumpAlternateRegex();

    [GeneratedRegex(@"^[ou](?:\d+)?(?:[\s\-]+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DumpOverUnderRegex();

    [GeneratedRegex(@"^v(?:\d+)?(?:[\s\-]+.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DumpVirusRegex();

    private static readonly string[] ArticlesWithSpace =
    [
        "The",
        "A",
        "An",
        "Le",
        "La",
        "Les",
        "Un",
        "Une",
        "Der",
        "Die",
        "Das",
        "Ein",
        "Eine",
        "El",
        "Los",
        "Las",
        "Il",
        "Lo",
        "I",
        "Gli",
        "Una",
        "Het",
        "De",
        "Een"
    ];

    private static readonly string[] ArticlesWithApostrophe =
    [
        "L'",
        "L’",
        "D'",
        "D’"
    ];

    private static readonly HashSet<string> VideoStandards = new(StringComparer.OrdinalIgnoreCase)
    {
        "PAL", "NTSC", "PAL-60", "NTSC-PAL", "PAL-NTSC",
        "VGA", "SVGA", "XGA", "CGA", "EGA", "HGC", "MCGA", "MDA"
    };

    private static readonly HashSet<string> KnownSystems = new(StringComparer.OrdinalIgnoreCase)
    {
        // Amiga
        "A500", "A500+", "A600", "A1000", "A1200", "A2000", "A2500", "A3000", "A3000T",
        "A4000", "A4000T", "CDTV", "CD32", "OCS", "ECS", "AGA", "OCS-AGA", "ECS-AGA",
        // Atari
        "ST", "STE", "Mega ST", "Mega-STE", "Mega STE", "TT", "TT030", "Falcon", "Falcon030",
        // Sinclair
        "+2", "+2a", "+3", "16k", "48k", "128k", "TC2048", "TC2068",
        // Others
        "130XE", "65XE", "800XL", "TURBO-R GT", "TURBO-R ST", "Aladdin Deck Enhancer",
        "MSX", "MSX2", "MSX2+", "MSX turbo R",
        "C64", "C128", "VIC-20", "Plus-4", "C16",
        "CPC464", "CPC664", "CPC6128", "GX4000"
    };

    // The copyright statuses of the TOSEC naming convention, the registered ("-R") ones and licenceware included, and
    // their long forms
    private static readonly HashSet<string> CopyrightStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "PD", "CW", "CW-R", "SW", "SW-R", "FW", "GW", "GW-R", "LW",
        "Freeware", "Shareware", "Public Domain", "Cardware", "Giftware"
    };

    // A free software licence, which TOSEC writes in the copyright field of recent homebrews: "(MIT)", "(GPLv3)",
    // "(LGPL-3.0)", "(BSD-2)", "(Zlib)", "(MPL 2.0)", "(Apache 2.0)", "(CC BY-NC-SA 4.0)", "(CC0)", "(Unlicense)", "(ISC)".
    // A name of its own ("BSD Compatibility Package 1", the label of a disk) is none
    [GeneratedRegex(
        @"^(?:L?GPL(?:v?\d(?:\.\d)?|-\d\.\d)?|MIT|BSD-?[234]|Zlib|MPL[ -]?\d\.\d|Apache[ -]\d\.\d|CC0(?: \d\.\d)?|CC[ -](?:BY|SA)(?:-(?:NC|ND|SA))*(?: \d\.\d)?|Unlicense|ISC)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FreeLicenceRegex();

    /// <summary>Whether a copyright field names a free software licence (<c>MIT</c>, <c>GPLv3</c>, <c>CC0</c>...).</summary>
    public static bool IsFreeLicence(string? copyright) => copyright is not null && FreeLicenceRegex().IsMatch(copyright);

    public string RestoreTitleArticles(string title) => RestoreTitleArticlesStatic(title);

    public static string RestoreTitleArticlesStatic(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var cleaned = title.Trim();
        if (cleaned.Contains(" - ", StringComparison.Ordinal))
        {
            var segments = cleaned.Split(" - ");
            MoveTitleArticleToFirstSegment(segments);
            return string.Join(" - ", segments.Select(RestoreSingleSegmentArticle));
        }

        return RestoreSingleSegmentArticle(cleaned);
    }

    /// <summary>
    /// The article of the whole title, which TOSEC may put at the end of a later segment that starts with an article of
    /// its own ("Question of Scruples - The Computer Edition, A", "Bard's Tale II - The Destiny Knight, The"): a segment
    /// never takes two articles, so that it belongs to the first one, before which it is put back. An article at the end
    /// of a segment without one stays with it ("Barrier-System - Muro, El", the Spanish title "El Muro"), and so do the
    /// articles of a title whose first segment has its own, or that several segments end with: nothing tells then.
    /// </summary>
    private static void MoveTitleArticleToFirstSegment(string[] segments)
    {
        if (TrySplitTrailingArticle(segments[0], out _, out _))
        {
            return;
        }

        var owners = Enumerable.Range(1, segments.Length - 1)
            .Where(i => StartsWithArticle(segments[i]) && TrySplitTrailingArticle(segments[i], out _, out _))
            .ToList();
        if (owners.Count == 1 && TrySplitTrailingArticle(segments[owners[0]], out var basePart, out var article))
        {
            segments[owners[0]] = basePart;
            segments[0] = $"{segments[0].Trim()}, {article.Trim()}";
        }
    }

    private static bool StartsWithArticle(string segment)
    {
        var cleaned = segment.Trim();
        return ArticlesWithSpace.Any(art => cleaned.StartsWith(art + " ", StringComparison.Ordinal)) ||
               ArticlesWithApostrophe.Any(art => cleaned.StartsWith(art, StringComparison.Ordinal) && cleaned.Length > art.Length);
    }

    /// <summary>
    /// Splits a segment that ends with an article ("Legend of TOSEC, The") into its base and the article as it goes
    /// before it ("The ", or "L'" without space).
    /// </summary>
    private static bool TrySplitTrailingArticle(string segment, out string basePart, out string article)
    {
        var cleaned = segment.Trim();

        foreach (var art in ArticlesWithApostrophe)
        {
            var suffix = $", {art}";
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                basePart = cleaned[..^suffix.Length].Trim();
                article = art;
                return true;
            }
        }

        foreach (var art in ArticlesWithSpace)
        {
            var suffix = $", {art}";
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                basePart = cleaned[..^suffix.Length].Trim();
                article = art + " ";
                return true;
            }
        }

        basePart = cleaned;
        article = string.Empty;
        return false;
    }

    private static string RestoreSingleSegmentArticle(string segment) =>
        TrySplitTrailingArticle(segment, out var basePart, out var article) ? $"{article}{basePart}" : segment.Trim();

    private static bool IsMediaToken(string token) =>
        MediaDiskRegex().IsMatch(token) ||
        MediaSideRegex().IsMatch(token) ||
        MediaPartRegex().IsMatch(token) ||
        MediaTapeRegex().IsMatch(token) ||
        MediaDiscRegex().IsMatch(token);

    public ParsedRomName ParseTosecFilename(string filename, string? filePath = null, long fileSize = 0) =>
        ParseTosecFilenameStatic(filename, filePath, fileSize);

    public static ParsedRomName ParseTosecFilenameStatic(string filename, string? filePath = null, long fileSize = 0)
    {
        var isUnknown = IsUnknownName(filename);
        if (!isUnknown && TryParseCompilation(filename, filePath, fileSize) is { } compilation)
        {
            return compilation;
        }

        var match = MacroTncRegex().Match(filename);
        if (match.Success)
        {
            return ParseMatch(match, filename, filePath, fileSize);
        }

        if (isUnknown && TryParseUnknown(filename, filePath, fileSize) is { } unknown)
        {
            return unknown;
        }

        return new ParsedRomName
        {
            RawFilename = filename,
            FilePath = filePath,
            FileSize = fileSize,
            IsTosecConform = false,
            Title = Path.GetFileNameWithoutExtension(filename),
            Extension = Path.GetExtension(filename)
        };
    }

    private static ParsedRomName ParseMatch(Match match, string filename, string? filePath, long fileSize)
    {
        var baseTitle = match.Groups["base_title"].Value.Trim();
        var demo = match.Groups["demo"].Success ? match.Groups["demo"].Value : null;
        var date = match.Groups["date"].Value.Trim();
        var publisher = match.Groups["publisher"].Value.Trim();
        var optParensStr = match.Groups["opt_parens"].Value;
        var bracketsStr = match.Groups["brackets"].Value;
        var extension = match.Groups["extension"].Value;

        var opt = new OptParensFields();
        PopulateOptParens(opt, optParensStr);
        (baseTitle, opt.System) = SplitTitleMachine(baseTitle, opt.System);

        string title;
        string version;
        var tvMatch = TitleVersionRegex().Match(baseTitle);
        if (tvMatch.Success)
        {
            title = tvMatch.Groups["title"].Success ? tvMatch.Groups["title"].Value.Trim() : baseTitle;
            version = tvMatch.Groups["version"].Success ? tvMatch.Groups["version"].Value.Trim() : string.Empty;
        }
        else
        {
            title = baseTitle;
            version = string.Empty;
        }

        var brackets = new BracketFields();
        PopulateBrackets(brackets, bracketsStr);

        return Build(filename, filePath, fileSize, baseTitle, title, version, demo, date, publisher, extension, optParensStr, bracketsStr, opt, brackets);
    }

    private static ParsedRomName Build(
        string filename,
        string? filePath,
        long fileSize,
        string baseTitle,
        string title,
        string version,
        string? demo,
        string date,
        string publisher,
        string extension,
        string optParensStr,
        string bracketsStr,
        OptParensFields opt,
        BracketFields brackets) =>
        new()
        {
            RawFilename = filename,
            FilePath = filePath,
            FileSize = fileSize,
            IsTosecConform = true,
            BaseTitle = baseTitle,
            Demo = demo,
            Date = date,
            Publisher = publisher,
            Extension = extension,
            RawOptParens = optParensStr,
            RawBrackets = bracketsStr,
            Title = title,
            Version = version,
            Convention = NamingConvention.Tosec,
            Video = opt.Video,
            MediaType = opt.MediaType,
            MediaLabel = opt.MediaLabel,
            DiscLabel = opt.DiscLabel,
            DiscNumber = opt.DiscNumber,
            DiscTotal = opt.DiscTotal,
            // "(PD)" in the place of the publisher ("ZZZ-UNK-Demo 1 by Schick, Bastian (1996) (PD)", "Vioris (19xx)(PD)")
            // says the status of a release whose publisher is unknown
            Copyright = opt.Copyright ?? (publisher.Equals("PD", StringComparison.OrdinalIgnoreCase) ? "PD" : null),
            DevStatus = opt.DevStatus,
            System = opt.System,
            Language = opt.Language,
            IsMultilingual = opt.IsMultilingual,
            MultilingualCount = opt.MultilingualCount,
            LanguageCodes = opt.LanguageCodes,
            Country = opt.Country,
            CountryCodes = opt.CountryCodes,
            DumpFlags = brackets.DumpFlags,
            SoftwareMods = brackets.SoftwareMods,
            MoreInfo = brackets.MoreInfo,
            RereleaseTag = brackets.RereleaseTag,
            IsVerified = brackets.IsVerified,
            IsBadDump = brackets.IsBadDump,
            IsAlternate = brackets.IsAlternate,
            IsOverdump = brackets.IsOverdump,
            IsUnderdump = brackets.IsUnderdump,
            IsVirus = brackets.IsVirus,
            IsCrack = brackets.IsCrack,
            IsFix = brackets.IsFix,
            IsHack = brackets.IsHack,
            IsModified = brackets.IsModified,
            IsPirate = brackets.IsPirate,
            IsTrainer = brackets.IsTrainer,
            IsTranslation = brackets.IsTranslation
        };

    /// <summary>
    /// Whether a name is one TOSEC gives to a file it has not identified (<c>ZZZ-UNK-…</c>), which may not follow the
    /// minimal form.
    /// </summary>
    private static bool IsUnknownName(string filename) => filename.StartsWith("ZZZ-UNK", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A name of a file TOSEC has not identified that lacks the minimal form (<c>ZZZ-UNK-10</c>,
    /// <c>ZZZ-UNK-Choplifter by Jum High (PD)</c>), read as TOSEC writes the others, <c>ZZZ-UNK-Jeux (19xx)(-)</c>: a game
    /// of its own, titled by its name, without a year, of an unknown publisher (<c>-</c>). The parentheses and brackets
    /// that end it, after a space, are read when known (<c>(PD)</c>, <c>(Disk 3 of 3)</c>, <c>[o]</c>); the first
    /// parenthesis from the end that is not (<c>(alt)</c>, <c>(1996)</c>) stays in the title with what comes before it.
    /// Such a file was non-conforming: 216 games of the TOSEC DATs of a user, 2,237 names of the pack. <c>null</c> when
    /// nothing is left for the title.
    /// </summary>
    private static ParsedRomName? TryParseUnknown(string filename, string? filePath, long fileSize)
    {
        var nameMatch = NameAndExtensionRegex().Match(filename);
        if (!nameMatch.Success)
        {
            return null;
        }

        var stem = nameMatch.Groups["name"].Value;
        var parens = new List<string>();
        var brackets = new List<string>();
        while (TrailingGroupRegex().Match(stem) is { Success: true } group)
        {
            var text = group.Groups["group"].Value;
            if (text[0] == '[')
            {
                brackets.Insert(0, text);
            }
            else if (IsKnownParenthesis(text[1..^1].Trim()))
            {
                parens.Insert(0, text);
            }
            else
            {
                break;
            }

            stem = stem[..group.Index];
        }

        var title = stem.Trim();
        if (title.Length == 0)
        {
            return null;
        }

        var optParensStr = string.Concat(parens);
        var bracketsStr = string.Concat(brackets);
        var opt = new OptParensFields();
        PopulateOptParens(opt, optParensStr);
        var bracketFields = new BracketFields();
        PopulateBrackets(bracketFields, bracketsStr);
        return Build(
            filename, filePath, fileSize, title, title, string.Empty, null, string.Empty, "-", nameMatch.Groups["extension"].Value,
            optParensStr, bracketsStr, opt, bracketFields);
    }

    // Whether a parenthesis is one that the optional parentheses read (PopulateOptParens), other than a media label
    private static bool IsKnownParenthesis(string token) =>
        VideoStandards.Contains(token)
        || IsMediaToken(token)
        || OtherMediaRegex().IsMatch(token)
        || CopyrightStatuses.Contains(token)
        || FreeLicenceRegex().IsMatch(token)
        || DevStatusRegex().IsMatch(token)
        || KnownSystems.Contains(token)
        || SystemRegex().IsMatch(token)
        || SpectrumSystemRegex().IsMatch(token)
        || LanguageRegex().IsMatch(token)
        || CountryRegex().IsMatch(token);

    /// <summary>
    /// A name of a compilation that names each of its titles in full, as the compilation DATs of TOSEC do:
    /// <c>Buggy Boy (1988)(Elite)[No Title Screen] &amp; Tetris (1987)(MirrorSoft)</c>, or with flags of the whole image
    /// after a dash, <c>Crush, Crumble And Chomp! (1983)(Epyx)(US) &amp; Gruds In Space (1983)(Sirius Software)(US)-(Side A)</c>.
    /// The titles are cut at <c> &amp; </c> right after a parenthesis or a bracket, so that a title that holds one
    /// (<c>Spy Vs Spy 1 &amp; 2</c>) is not cut, and each must be a full name, with its date and its publisher: otherwise,
    /// <c>null</c>, and the name is read as one title. Each title is read on its own, then the release of the compilation
    /// is made of theirs (<see cref="Compose"/>). Without this, the minimal form read the whole name up to the last date
    /// as the title, with the flags of the last title only, or found the name non-conforming after a dash: 370 games of
    /// the TOSEC DATs of a user, 35 of them non-conforming.
    /// </summary>
    private static ParsedRomName? TryParseCompilation(string filename, string? filePath, long fileSize)
    {
        if (!filename.Contains(" & ", StringComparison.Ordinal))
        {
            return null;
        }

        string body;
        string global;
        string extension;
        if (CompilationGlobalRegex().Match(filename) is { Success: true } withGlobal)
        {
            body = withGlobal.Groups["body"].Value;
            global = withGlobal.Groups["global"].Value;
            extension = withGlobal.Groups["extension"].Value;
        }
        else if (NameAndExtensionRegex().Match(filename) is { Success: true } plain)
        {
            body = plain.Groups["name"].Value;
            global = string.Empty;
            extension = plain.Groups["extension"].Value;
        }
        else
        {
            return null;
        }

        var segments = CompilationSeparatorRegex().Split(body);
        if (segments.Length < 2)
        {
            return null;
        }

        var parts = new List<ParsedRomName>(segments.Length);
        foreach (var segment in segments)
        {
            var name = segment.Trim() + extension;
            var match = MacroTncRegex().Match(name);
            if (!match.Success)
            {
                return null;
            }

            parts.Add(ParseMatch(match, name, filePath, fileSize));
        }

        return Compose(parts, global, filename, filePath, fileSize, extension);
    }

    /// <summary>
    /// The release of a compilation, from the releases of its titles and the flags of the whole image (<paramref name="global"/>):
    /// <list type="bullet">
    /// <item>its title joins theirs, version kept and article put back (<c>The Light Corridor &amp; No Exit</c>), so that
    /// two compilations of other versions of a game are not one;</item>
    /// <item>its date is that of the most recent title, as a compilation comes after its newest title, otherwise that of
    /// the first; its publisher the one of every title, otherwise unknown (<c>-</c>);</item>
    /// <item>its languages and countries join theirs when each title gives some, otherwise it has none: a title without
    /// one counts as English and World, so that the compilation stays admitted as that title would be;</item>
    /// <item>a demo, a copyright status or a development status only when every title has it: a disk that holds a real
    /// game is neither a demo nor in the public domain;</item>
    /// <item>the dump flags and modifications of every title and of the image; but only a bad dump of the image
    /// (<c>-[b]</c>) makes it one, which the filter of bad dumps excludes: a bad dump of one title
    /// (<see cref="ParsedRomName.HasBadDumpTitle"/>) only ranks it after the same compilation without one, as the other
    /// titles are good and the disk most often has no other release (36 disks of the TOSEC DATs of a user); verified
    /// only when every title is;</item>
    /// <item>its media only from the flags of the image (<c>-(Side A)</c>): a cracker's disk that holds the first disk of
    /// a game (<c>Cougar Force (Disk 1 of 3) &amp; Spindizzy Worlds</c>) is not an incomplete set;</item>
    /// <item>its system and video standard those of the image, otherwise those of the first title that gives one.</item>
    /// </list>
    /// </summary>
    private static ParsedRomName Compose(
        List<ParsedRomName> parts,
        string global,
        string filename,
        string? filePath,
        long fileSize,
        string extension)
    {
        var globalParensStr = string.Concat(OptParensGroupRegex().Matches(global).Select(m => m.Value));
        var globalBracketsStr = string.Concat(BracketsGroupRegex().Matches(global).Select(m => m.Value));
        var image = new OptParensFields();
        PopulateOptParens(image, globalParensStr);
        var imageFlags = new BracketFields();
        PopulateBrackets(imageFlags, globalBracketsStr);

        var title = string.Join(" & ", parts.Select(p => RestoreTitleArticlesStatic(p.BaseTitle)));
        var date = parts
            .Where(p => p.Date.Length >= 4 && p.Date.AsSpan(0, 4).IndexOfAnyExceptInRange('0', '9') < 0)
            .OrderByDescending(p => p.Date[..4], StringComparer.Ordinal)
            .FirstOrDefault()?.Date ?? parts[0].Date;
        var publisher = parts.All(p => string.Equals(p.Publisher, parts[0].Publisher, StringComparison.OrdinalIgnoreCase))
            ? parts[0].Publisher
            : "-";

        // Languages and countries: those of the image, with the titles' when each gives some
        var givesLanguage = image.LanguageCodes.Count > 0 || image.CountryCodes.Count > 0
            || parts.All(p => p.LanguageCodes.Count > 0 || p.CountryCodes.Count > 0);
        var languageSources = givesLanguage ? parts : [];
        var languages = languageSources.SelectMany(p => p.LanguageCodes).Concat(image.LanguageCodes)
            .Where(code => !IsMultilingualCode(code)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var countries = languageSources.SelectMany(p => p.CountryCodes).Concat(image.CountryCodes)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var isMultilingual = image.IsMultilingual || languageSources.Any(p => p.IsMultilingual) || languages.Count > 1;
        List<string> languageCodes = isMultilingual ? ["M", .. languages] : languages;
        int? multilingualCount = isMultilingual
            ? languageSources.Select(p => p.MultilingualCount ?? 0).Append(image.MultilingualCount ?? 0).Append(languages.Count).Max()
            : null;

        return new ParsedRomName
        {
            RawFilename = filename,
            FilePath = filePath,
            FileSize = fileSize,
            IsTosecConform = true,
            IsCompilation = true,
            BaseTitle = title,
            Title = title,
            Version = string.Empty,
            Demo = parts.All(p => p.Demo is not null) ? parts[0].Demo : null,
            Date = date,
            Publisher = publisher,
            Extension = extension,
            RawOptParens = globalParensStr,
            RawBrackets = string.Concat(parts.Select(p => p.RawBrackets)) + globalBracketsStr,
            Convention = NamingConvention.Tosec,
            Video = image.Video ?? parts.Select(p => p.Video).FirstOrDefault(v => v is not null),
            MediaType = image.MediaType,
            MediaLabel = image.MediaLabel,
            DiscLabel = image.DiscLabel,
            DiscNumber = image.DiscNumber,
            DiscTotal = image.DiscTotal,
            Copyright = image.Copyright ?? (parts.All(p => p.Copyright is not null) ? parts[0].Copyright : null),
            DevStatus = image.DevStatus ?? (parts.All(p => p.DevStatus is not null) ? parts[0].DevStatus : null),
            System = image.System ?? parts.Select(p => p.System).FirstOrDefault(s => s is not null),
            Language = givesLanguage ? image.Language ?? parts.Select(p => p.Language).FirstOrDefault(l => l is not null) : null,
            IsMultilingual = isMultilingual,
            MultilingualCount = multilingualCount,
            LanguageCodes = languageCodes,
            Country = givesLanguage ? image.Country ?? parts.Select(p => p.Country).FirstOrDefault(c => c is not null) : null,
            CountryCodes = countries,
            DumpFlags = [.. parts.SelectMany(p => p.DumpFlags).Concat(imageFlags.DumpFlags).Distinct(StringComparer.Ordinal)],
            SoftwareMods = [.. parts.SelectMany(p => p.SoftwareMods).Concat(imageFlags.SoftwareMods).Distinct(StringComparer.Ordinal)],
            MoreInfo = [.. parts.SelectMany(p => p.MoreInfo).Concat(imageFlags.MoreInfo).Distinct(StringComparer.Ordinal)],
            RereleaseTag = imageFlags.RereleaseTag ?? parts.Select(p => p.RereleaseTag).FirstOrDefault(t => t is not null),
            IsVerified = imageFlags.IsVerified || parts.All(p => p.IsVerified),
            IsBadDump = imageFlags.IsBadDump,
            HasBadDumpTitle = parts.Any(p => p.IsBadDump),
            IsAlternate = imageFlags.IsAlternate || parts.Any(p => p.IsAlternate),
            IsOverdump = imageFlags.IsOverdump || parts.Any(p => p.IsOverdump),
            IsUnderdump = imageFlags.IsUnderdump || parts.Any(p => p.IsUnderdump),
            IsVirus = imageFlags.IsVirus || parts.Any(p => p.IsVirus),
            IsCrack = imageFlags.IsCrack || parts.Any(p => p.IsCrack),
            IsFix = imageFlags.IsFix || parts.Any(p => p.IsFix),
            IsHack = imageFlags.IsHack || parts.Any(p => p.IsHack),
            IsModified = imageFlags.IsModified || parts.Any(p => p.IsModified),
            IsPirate = imageFlags.IsPirate || parts.Any(p => p.IsPirate),
            IsTrainer = imageFlags.IsTrainer || parts.Any(p => p.IsTrainer),
            IsTranslation = imageFlags.IsTranslation || parts.Any(p => p.IsTranslation)
        };
    }

    // M, or M followed by a number of languages (M3), as PopulateOptParens writes the multilingual flags
    private static bool IsMultilingualCode(string code) =>
        code.Length > 0 && code[0] == 'M' && code.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>Fields read from the optional parentheses, gathered before the immutable result is built.</summary>
    private sealed class OptParensFields
    {
        public string? Video { get; set; }
        public string? MediaType { get; set; }
        public string? MediaLabel { get; set; }
        public string? DiscLabel { get; set; }
        public int? DiscNumber { get; set; }
        public int? DiscTotal { get; set; }
        public string? Copyright { get; set; }
        public string? DevStatus { get; set; }
        public string? System { get; set; }
        public string? Language { get; set; }
        public bool IsMultilingual { get; set; }
        public int? MultilingualCount { get; set; }
        public List<string> LanguageCodes { get; } = [];
        public string? Country { get; set; }
        public List<string> CountryCodes { get; } = [];
    }

    /// <summary>Fields read from the brackets, gathered before the immutable result is built.</summary>
    private sealed class BracketFields
    {
        public List<string> DumpFlags { get; } = [];
        public List<string> SoftwareMods { get; } = [];
        public List<string> MoreInfo { get; } = [];
        public string? RereleaseTag { get; set; }
        public bool IsVerified { get; set; }
        public bool IsBadDump { get; set; }
        public bool IsAlternate { get; set; }
        public bool IsOverdump { get; set; }
        public bool IsUnderdump { get; set; }
        public bool IsVirus { get; set; }
        public bool IsCrack { get; set; }
        public bool IsFix { get; set; }
        public bool IsHack { get; set; }
        public bool IsModified { get; set; }
        public bool IsPirate { get; set; }
        public bool IsTrainer { get; set; }
        public bool IsTranslation { get; set; }
    }

    /// <summary>
    /// Takes the ZX Spectrum machine that ends a TOSEC title out of it (<see cref="TitleMachineRegex"/>) when the system
    /// field names it, alone or in a range (<c>"Apulija 13 v2.01 - 128K (2013)(Grussu, Alessandro)(48K-128K)"</c>): the
    /// machine becomes the system of the release, and the title is that of the other editions of the game. Any other
    /// title, or a machine that the system field does not name, is left as it is.
    /// </summary>
    private static (string BaseTitle, string? System) SplitTitleMachine(string baseTitle, string? system)
    {
        if (string.IsNullOrEmpty(system))
        {
            return (baseTitle, system);
        }

        var match = TitleMachineRegex().Match(baseTitle);
        if (!match.Success)
        {
            return (baseTitle, system);
        }

        var machine = match.Groups["machine"].Value.ToUpperInvariant();
        return system.Split('-').Contains(machine, StringComparer.OrdinalIgnoreCase)
            ? (match.Groups["title"].Value.TrimEnd(), machine)
            : (baseTitle, system);
    }

    private static void PopulateOptParens(OptParensFields fields, string optParensStr)
    {
        if (string.IsNullOrEmpty(optParensStr))
        {
            return;
        }

        foreach (Match m in OptParensGroupRegex().Matches(optParensStr))
        {
            var token = m.Groups[1].Value.Trim();
            var upperToken = token.ToUpperInvariant();

            // 1. Video Standard
            if (VideoStandards.Contains(upperToken))
            {
                fields.Video ??= upperToken;
                continue;
            }

            // 2. Media pagination
            if (IsMediaToken(token))
            {
                if (fields.MediaType is null ||
                    (token.Contains(" of ", StringComparison.OrdinalIgnoreCase) &&
                     !fields.MediaType.Contains(" of ", StringComparison.OrdinalIgnoreCase)))
                {
                    fields.MediaType = token;
                }

                if (fields.MediaLabel is null ||
                    (token.Contains(" of ", StringComparison.OrdinalIgnoreCase) &&
                     !fields.MediaLabel.Contains(" of ", StringComparison.OrdinalIgnoreCase)))
                {
                    fields.MediaLabel = token;
                }

                var mOf = MediaNumberOfTotalRegex().Match(token);
                if (mOf.Success &&
                    int.TryParse(mOf.Groups[1].ValueSpan, out var dNum) &&
                    int.TryParse(mOf.Groups[2].ValueSpan, out var dTot))
                {
                    fields.DiscNumber = dNum;
                    fields.DiscTotal = dTot;
                }
                else if (!fields.DiscNumber.HasValue)
                {
                    var mNum = MediaSingleNumberRegex().Match(token);
                    if (mNum.Success && int.TryParse(mNum.Groups[1].ValueSpan, out var singleNum))
                    {
                        fields.DiscNumber = singleNum;
                    }
                }

                continue;
            }

            // 2b. Another numbering of the medium ("File 1 of 3", "Disk 1 of y", "Disk A", "Side 1 of 2"), when no medium
            // comes before it: after one, it is the label of that disk ("(Disk 1 of 3)(Disc A)")
            if (fields.MediaType is null && OtherMediaRegex().Match(token) is { Success: true } other)
            {
                fields.MediaType = token;
                fields.MediaLabel = token;
                if (other.Groups["num"].Success && int.TryParse(other.Groups["num"].ValueSpan, out var otherNum))
                {
                    fields.DiscNumber = otherNum;
                }
                else if (other.Groups["letter"].Success)
                {
                    fields.DiscNumber = char.ToUpperInvariant(other.Groups["letter"].Value[0]) - 'A' + 1;
                }

                if (other.Groups["total"].Success && int.TryParse(other.Groups["total"].ValueSpan, out var otherTotal))
                {
                    fields.DiscTotal = otherTotal;
                }

                continue;
            }

            // 3. Copyright / Distribution status
            if (CopyrightStatuses.Contains(token) || FreeLicenceRegex().IsMatch(token))
            {
                fields.Copyright ??= token;
                continue;
            }

            // 4. Development status
            if (DevStatusRegex().IsMatch(token))
            {
                fields.DevStatus ??= token;
                continue;
            }

            // 5. Hardware System
            if (KnownSystems.Contains(token) || SystemRegex().IsMatch(token) || SpectrumSystemRegex().IsMatch(token))
            {
                fields.System ??= token;
                continue;
            }

            // 6. Language code (ISO 639-1 lowercase or M / M1-M9)
            if (LanguageRegex().IsMatch(token))
            {
                fields.Language ??= token;

                if (upperToken.StartsWith('M') && (upperToken.Length == 1 || upperToken[1..].All(char.IsDigit)))
                {
                    fields.IsMultilingual = true;
                    fields.LanguageCodes.Add("M");
                    fields.LanguageCodes.Add(upperToken);
                    if (upperToken.Length > 1 && int.TryParse(upperToken.AsSpan(1), out var mCount))
                    {
                        fields.MultilingualCount = mCount;
                    }
                }
                else
                {
                    var langParts = token.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                         .Select(p => p.ToLowerInvariant())
                                         .ToList();
                    if (langParts.Count > 1)
                    {
                        fields.IsMultilingual = true;
                        fields.MultilingualCount = langParts.Count;
                        fields.LanguageCodes.Add("M");
                    }

                    fields.LanguageCodes.AddRange(langParts);
                }

                continue;
            }

            // 7. Country code (ISO 3166-1 alpha-2 uppercase)
            if (CountryRegex().IsMatch(token))
            {
                fields.Country ??= token;
                foreach (var countryPart in token.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    fields.CountryCodes.Add(countryPart.ToUpperInvariant());
                }
                continue;
            }

            // 8. Media label: the TOSEC naming puts it right after the media ("(Disk 1 of 2 Side A)(Boot)",
            // "(Disk 4 of 4)(Castle)"). It names that disk alone, so that the playlist of a set and its folder read as a
            // game are named without it
            if (fields.MediaLabel is not null)
            {
                fields.DiscLabel ??= $"({token})";
            }
        }
    }

    private static void PopulateBrackets(BracketFields fields, string bracketsStr)
    {
        if (string.IsNullOrEmpty(bracketsStr))
        {
            return;
        }

        foreach (Match m in BracketsGroupRegex().Matches(bracketsStr))
        {
            var token = m.Groups[1].Value.Trim();
            var bracketDisplay = $"[{token}]";

            // Dump flags
            if (DumpVerifiedRegex().IsMatch(token))
            {
                fields.DumpFlags.Add(bracketDisplay);
                fields.IsVerified = true;
                continue;
            }

            if (DumpBadRegex().IsMatch(token))
            {
                fields.DumpFlags.Add(bracketDisplay);
                fields.IsBadDump = true;
                continue;
            }

            if (DumpAlternateRegex().IsMatch(token))
            {
                fields.DumpFlags.Add(bracketDisplay);
                fields.IsAlternate = true;
                continue;
            }

            if (DumpOverUnderRegex().IsMatch(token))
            {
                fields.DumpFlags.Add(bracketDisplay);
                if (token.StartsWith("o", StringComparison.OrdinalIgnoreCase))
                {
                    fields.IsOverdump = true;
                }
                else
                {
                    fields.IsUnderdump = true;
                }
                continue;
            }

            if (DumpVirusRegex().IsMatch(token))
            {
                fields.DumpFlags.Add(bracketDisplay);
                fields.IsVirus = true;
                continue;
            }

            if (DumpBadKeywordRegex().IsMatch(token))
            {
                if (!fields.DumpFlags.Contains(bracketDisplay))
                {
                    fields.DumpFlags.Add(bracketDisplay);
                }
                fields.IsBadDump = true;
            }

            // Software modifications
            if (ModCrackRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsCrack = true;
                continue;
            }

            if (ModFixRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsFix = true;
                continue;
            }

            if (ModHackRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsHack = true;
                continue;
            }

            if (ModModifiedRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsModified = true;
                continue;
            }

            if (ModPirateRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsPirate = true;
                continue;
            }

            if (ModTrainerRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsTrainer = true;
                continue;
            }

            if (ModTranslationRegex().IsMatch(token))
            {
                fields.SoftwareMods.Add(bracketDisplay);
                fields.IsTranslation = true;
                continue;
            }

            // A re-release ("[re-release]", Erbe or Kixx editions of a game) stays an information of the release, and is
            // a re-release for the original release criterion, as the No-Intro "(Rerelease)" is: without it, a re-release
            // whose country gives the PAL standard won over the original release without a country
            if (RereleaseRegex().IsMatch(token))
            {
                fields.RereleaseTag ??= token;
            }

            // Default to more info
            fields.MoreInfo.Add(bracketDisplay);
        }
    }

    public ParsedRomName ParseFilename(string filename, string? filePath = null, long fileSize = 0) =>
        ParseTosecFilename(filename, filePath, fileSize);
}
