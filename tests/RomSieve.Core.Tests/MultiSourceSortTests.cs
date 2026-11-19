using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using CsCheck;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// Sort of several sources (<see cref="SortConfig.SourceDirs"/>). The invariant: sorting the sources A, B, C gives what
/// sorting one source whose subfolders would be A, B and C, in this order, gives, the paths of the sources aside
/// (property test, CsCheck). Then copies of a file in two sources in each transfer mode, the undo of a move from two
/// sources, a lot of DATs, the folders of a software list in two sources, a MAME set with its CHD, the patch folder as
/// one of the sources, the journal of the sort and its log.
/// </summary>
public sealed class MultiSourceSortTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("en");

    public void Dispose() => _temp.Dispose();

    private static string Crc(byte[] data) => Crc32.HashToUInt32(data).ToString("x8");

    private static SortConfig Config(IReadOnlyList<string> sources, string destination, string? datFile, bool oneGameOneRom = true) => new()
    {
        SourceDir = sources[0],
        ExtraSourceDirs = sources.Skip(1).ToList(),
        DestinationDir = destination,
        DatFile = datFile,
        Pattern = string.Empty,
        Recursive = true,
        Filters = new FilterConfig { OneGameOneRom = oneGameOneRom, PriorityLanguages = ["en"], PriorityCountries = ["US", "EU"] }
    };

    // =========================================================================
    // The invariant
    // =========================================================================

    // The games of a No-Intro DAT: several releases of a game, a revision, and a content no DAT knows (the last one)
    private static readonly string[] GameNames =
    [
        "Alpha (USA)", "Alpha (Europe)", "Alpha (Japan)", "Beta (USA)", "Beta (USA) (Rev 1)", "Gamma (Europe)", "Unknown"
    ];

    private static byte[] Content(int game) => Encoding.ASCII.GetBytes($"CONTENT OF {GameNames[game]}");

    private static string NoIntroDat() => $"""
        <?xml version="1.0"?>
        <datafile>
        	<header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
        {string.Concat(GameNames.SkipLast(1).Select((name, game) => $"""
        	<game name="{name}"><rom name="{name}.sfc" size="{Content(game).Length}" crc="{Crc(Content(game))}"/></game>

        """))}
        </datafile>
        """;

    /// <summary>A file of a collection: its game, its name (that of the DAT or another), its source, its folder.</summary>
    public sealed record FileSpec(int Game, int Name, int Source, int Folder)
    {
        public string RelativePath
        {
            get
            {
                var name = Name switch
                {
                    0 => $"{GameNames[Game]}.sfc",
                    1 => $"{GameNames[Game].ToLowerInvariant().Replace(" ", string.Empty)}.sfc",
                    _ => $"copy {Game}.sfc"
                };
                return Folder switch
                {
                    0 => name,
                    1 => Path.Combine("sub", name),
                    _ => Path.Combine("sub", "deep", name)
                };
            }
        }
    }

    public sealed record Collection(int SourceCount, IReadOnlyList<FileSpec> Files, bool OneGameOneRom, CollisionMode Collisions)
    {
        public override string ToString() =>
            $"{SourceCount} sources, 1G1R {OneGameOneRom}, {Collisions}: " +
            string.Join("; ", Files.Select(f => $"{f.Source}/{f.RelativePath}"));
    }

    private static readonly Gen<Collection> Collections =
        from sourceCount in Gen.Int[1, 4]
        from files in Gen.Select(Gen.Int[0, GameNames.Length - 1], Gen.Int[0, 2], Gen.Int[0, sourceCount - 1], Gen.Int[0, 2])
            .Select((game, name, source, folder) => new FileSpec(game, name, source, folder))
            .List[1, 12]
        from oneGameOneRom in Gen.Bool
        from collisions in Gen.OneOfConst(CollisionMode.Rename, CollisionMode.Skip)
        select new Collection(sourceCount, files, oneGameOneRom, collisions);

    [Fact]
    public void SeveralSources_ShouldSortAsOneSourceHoldingThemAsSubfolders()
    {
        Collections.Sample(collection => SortBothWays(collection), iter: 60, threads: 1);
    }

    private void SortBothWays(Collection collection)
    {
        using var temp = new TempDirectoryFixture();
        var dat = temp.WriteText("nointro.dat", NoIntroDat());

        // The sources are named against their order, which must not count: only the order of the list does
        var sources = Enumerable.Range(0, collection.SourceCount)
            .Select(index => temp.CreateSubdirectory(Path.Combine("multi", $"source-{(char)('z' - index)}")))
            .ToList();
        var single = temp.CreateSubdirectory("single");
        var subfolders = Enumerable.Range(0, collection.SourceCount)
            .Select(index => temp.CreateSubdirectory(Path.Combine("single", $"{index:00}")))
            .ToList();

        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in collection.Files)
        {
            if (written.Add($"{file.Source}/{file.RelativePath}"))
            {
                temp.WriteBytes(Path.Combine(sources[file.Source], file.RelativePath), Content(file.Game));
                temp.WriteBytes(Path.Combine(subfolders[file.Source], file.RelativePath), Content(file.Game));
            }
        }

        SortConfig ConfigOf(IReadOnlyList<string> roots, string destination)
        {
            var config = Config(roots, destination, dat, collection.OneGameOneRom);
            config.CollisionMode = collection.Collisions;
            config.Pattern = "{title}/";
            return config;
        }

        var destinationOfOne = temp.GetFilePath("dst-single");
        var destinationOfSeveral = temp.GetFilePath("dst-multi");
        var ofOne = _services.Processor.ExecuteAsync(ConfigOf([single], destinationOfOne)).GetAwaiter().GetResult();
        var ofSeveral = _services.Processor.ExecuteAsync(ConfigOf(sources, destinationOfSeveral)).GetAwaiter().GetResult();

        Describe(ofSeveral, sources, destinationOfSeveral).Should().Equal(
            Describe(ofOne, subfolders, destinationOfOne),
            collection.ToString());
        ofSeveral.Stats.Should().BeEquivalentTo(ofOne.Stats, collection.ToString());
    }

    // Each item of a run, in order, with the paths of its sources written <00>, <01>... and its target under the destination
    private List<string> Describe(SortExecutionResult result, IReadOnlyList<string> roots, string destination)
    {
        string Anonymize(string? text)
        {
            text ??= string.Empty;
            text = text.Replace(destination, "<dst>", StringComparison.OrdinalIgnoreCase);
            for (var index = roots.Count - 1; index >= 0; index--)
            {
                text = text.Replace(roots[index], $"<{index:00}>", StringComparison.OrdinalIgnoreCase);
            }
            return text;
        }

        return result.Items
            .Select(item => string.Join(" | ",
                Anonymize(item.SourcePath),
                item.Status,
                Anonymize(item.StatusReason is null ? null : _services.I18n.Format(item.StatusReason)),
                Anonymize(item.FinalTargetPath),
                item.Is1G1RWinner,
                item.WinnerReference))
            .ToList();
    }

    [Fact]
    public async Task SeveralSources_ShouldBeWalkedLevelByLevel_AsTheSubfoldersOfOneSource()
    {
        // The files of every source come before those of their subfolders, as in a source holding them as subfolders
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        _temp.WriteBytes(Path.Combine("a", "sub", "Alpha (USA).sfc"), Content(0));
        _temp.WriteBytes(Path.Combine("b", "Alpha (USA).sfc"), Content(0));
        var dat = _temp.WriteText("nointro.dat", NoIntroDat());

        var result = await _services.Processor.ExecuteAsync(Config([a, b], _temp.GetFilePath("dst"), dat));

        result.Items.Select(it => it.SourcePath).Should().Equal(
            Path.Combine(b, "Alpha (USA).sfc"),
            Path.Combine(a, "sub", "Alpha (USA).sfc"));
        result.Items[0].Status.Should().Be(FileStatus.Valid);
        result.Items[1].StatusReason!.Key.Should().Be("reason.duplicate_1g1r");
    }

    // =========================================================================
    // Copies of a file in two sources, real sorts
    // =========================================================================

    private (string A, string B, string Dat) TwoCopies()
    {
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        _temp.WriteBytes(Path.Combine("a", "Alpha (USA).sfc"), Content(0));
        _temp.WriteBytes(Path.Combine("b", "Alpha (USA).sfc"), Content(0));
        return (a, b, _temp.WriteText("nointro.dat", NoIntroDat()));
    }

    [Fact]
    public async Task TwoCopiesInTwoSources_ShouldBeCopiedOnce()
    {
        var (a, b, dat) = TwoCopies();
        var destination = _temp.GetFilePath("dst");

        var result = await _services.Processor.ExecuteAsync(Config([a, b], destination, dat), isDryRun: false);

        result.Stats.ValidCount.Should().Be(1);
        result.Stats.DuplicateCount.Should().Be(1);
        File.Exists(Path.Combine(destination, "Alpha (USA).sfc")).Should().BeTrue();
        Directory.EnumerateFiles(destination, "*.sfc", SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Fact]
    public async Task TwoCopiesInTwoSources_ShouldMoveTheCopyOfTheFirstSource_AndLeaveTheOther()
    {
        var (a, b, dat) = TwoCopies();
        var destination = _temp.GetFilePath("dst");
        var config = Config([a, b], destination, dat);
        config.TransferMode = TransferMode.Move;

        await _services.Processor.ExecuteAsync(config, isDryRun: false);

        File.Exists(Path.Combine(destination, "Alpha (USA).sfc")).Should().BeTrue();
        File.Exists(Path.Combine(a, "Alpha (USA).sfc")).Should().BeFalse();
        File.Exists(Path.Combine(b, "Alpha (USA).sfc")).Should().BeTrue();
    }

    [Fact]
    public async Task TwoCopiesInTwoSources_ShouldMakeOneArchive()
    {
        var (a, b, dat) = TwoCopies();
        var destination = _temp.GetFilePath("dst");
        var config = Config([a, b], destination, dat);
        config.TransferMode = TransferMode.Zip;

        await _services.Processor.ExecuteAsync(config, isDryRun: false);

        var archive = Directory.EnumerateFiles(destination, "*.zip", SearchOption.AllDirectories).Should().ContainSingle().Subject;
        using var zip = ZipFile.OpenRead(archive);
        zip.Entries.Select(e => e.FullName).Should().Equal("Alpha (USA).sfc");
    }

    [Fact]
    public async Task AMoveFromTwoSources_ShouldBeUndone_EachFileBackInItsSource()
    {
        var crcCache = new CrcCacheService(_temp.GetFilePath(Path.Combine("cache", "crc_cache.json")));
        var journal = new OperationJournalService(_temp.GetFilePath("journals"), _services.ChecksumService, crcCache);
        var processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches, crcCache, _services.PatchLinks, _services.Frontends, journal);
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        var alpha = _temp.WriteBytes(Path.Combine("a", "Alpha (USA).sfc"), Content(0));
        var beta = _temp.WriteBytes(Path.Combine("b", "sub", "Beta (USA).sfc"), Content(3));
        var destination = _temp.GetFilePath("dst");
        var config = Config([a, b], destination, _temp.WriteText("nointro.dat", NoIntroDat()));
        config.TransferMode = TransferMode.Move;

        await processor.ExecuteAsync(config, isDryRun: false);
        File.Exists(alpha).Should().BeFalse();
        File.Exists(beta).Should().BeFalse();

        var last = journal.FindLastUndoableJournal();
        last.Should().NotBeNull();
        last!.Sources.Should().Equal(Path.GetFullPath(a), Path.GetFullPath(b));
        var report = await journal.UndoAsync(last.Path);

        report.Issues.Should().BeEmpty();
        File.ReadAllBytes(alpha).Should().Equal(Content(0));
        File.ReadAllBytes(beta).Should().Equal(Content(3));
        Directory.EnumerateFiles(destination, "*.sfc", SearchOption.AllDirectories).Should().BeEmpty();
    }

    // =========================================================================
    // The journal and the log
    // =========================================================================

    private sealed class Collected<T> : IProgress<T>
    {
        private readonly List<T> _values = [];

        public IReadOnlyList<T> Values
        {
            get
            {
                lock (_values)
                {
                    return [.. _values];
                }
            }
        }

        public void Report(T value)
        {
            lock (_values)
            {
                _values.Add(value);
            }
        }
    }

    [Fact]
    public async Task TheLog_ShouldNameEverySource()
    {
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        var log = new Collected<LogMessage>();

        await _services.Processor.ExecuteAsync(Config([a, b], _temp.GetFilePath("dst"), datFile: null), logProgress: log);

        log.Values.Where(m => m.Message.Key == "log.source_path").Select(m => _services.I18n.Format(m.Message))
            .Should().Equal(_services.I18n.Tr("log.source_path", ("path", a)), _services.I18n.Tr("log.source_path", ("path", b)));
    }

    [Fact]
    public async Task TheJournal_ShouldHoldEverySource_OnlyForASortOfSeveral()
    {
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        _temp.WriteBytes(Path.Combine("a", "Alpha (USA).sfc"), Content(0));
        _temp.WriteBytes(Path.Combine("b", "Beta (USA).sfc"), Content(3));
        var dat = _temp.WriteText("nointro.dat", NoIntroDat());

        // Each sort with its own journal folder: a journal is only kept once it records an operation
        async Task<(OperationJournalService Journal, string Path)> SortAsync(IReadOnlyList<string> sources, string name)
        {
            var crcCache = new CrcCacheService(_temp.GetFilePath(Path.Combine("cache", name, "crc_cache.json")));
            var journal = new OperationJournalService(_temp.GetFilePath(Path.Combine("journals", name)), _services.ChecksumService, crcCache);
            var processor = new SortProcessorService(
                _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
                _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches, crcCache, _services.PatchLinks, _services.Frontends, journal);
            await processor.ExecuteAsync(Config(sources, _temp.GetFilePath($"dst-{name}"), dat), isDryRun: false);
            return (journal, Directory.GetFiles(_temp.GetFilePath(Path.Combine("journals", name))).Should().ContainSingle().Subject);
        }

        var (journalOfOne, pathOfOne) = await SortAsync([a], "one");
        var (journalOfTwo, pathOfTwo) = await SortAsync([a, b], "two");

        File.ReadLines(pathOfOne).First().Should().NotContain("sourceDirs", "a sort of one source writes the header of before");
        File.ReadLines(pathOfTwo).First().Should().Contain("\"sourceDir\"").And.Contain("\"sourceDirs\"");
        journalOfOne.ReadSummary(pathOfOne)!.Sources.Should().Equal(Path.GetFullPath(a));
        var summary = journalOfTwo.ReadSummary(pathOfTwo)!;
        summary.SourceDir.Should().Be(Path.GetFullPath(a), "a published version still shows the first source");
        summary.Sources.Should().Equal(Path.GetFullPath(a), Path.GetFullPath(b));
    }

    // =========================================================================
    // A lot of DATs, software lists, MAME, patches
    // =========================================================================

    [Fact]
    public async Task ALotOfDats_ShouldIdentifyTheFilesOfEverySource()
    {
        var nes = Encoding.ASCII.GetBytes("NES GAME");
        var snes = Encoding.ASCII.GetBytes("SNES GAME");
        _temp.WriteText(Path.Combine("dats", "nes.dat"), $"""
            <?xml version="1.0"?>
            <datafile><header><name>Nintendo - Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            <game name="Nes Game (USA)"><rom name="Nes Game (USA).nes" size="{nes.Length}" crc="{Crc(nes)}"/></game></datafile>
            """);
        _temp.WriteText(Path.Combine("dats", "snes.dat"), $"""
            <?xml version="1.0"?>
            <datafile><header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            <game name="Snes Game (USA)"><rom name="Snes Game (USA).sfc" size="{snes.Length}" crc="{Crc(snes)}"/></game></datafile>
            """);
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        _temp.WriteBytes(Path.Combine("a", "nes.bin"), nes);
        _temp.WriteBytes(Path.Combine("b", "snes.bin"), snes);

        var result = await _services.Processor.ExecuteAsync(Config([a, b], _temp.GetFilePath("dst"), _temp.GetFilePath("dats")));

        result.Items.Select(it => (it.Status, it.DatName, it.TargetFilename)).Should().Equal(
            (FileStatus.Valid, "Nintendo - Nintendo Entertainment System", "Nes Game (USA).nes"),
            (FileStatus.Valid, "Nintendo - Super Nintendo Entertainment System", "Snes Game (USA).sfc"));
    }

    private static string Rom(string name, byte[] data) => $"""<rom name="{name}" size="{data.Length}" crc="{Crc(data)}"/>""";

    private string Zip(string path, params (string Member, byte[] Data)[] members)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (member, data) in members)
        {
            using var stream = zip.CreateEntry(member).Open();
            stream.Write(data);
        }
        return path;
    }

    [Fact]
    public async Task TheFoldersOfAListInTwoSources_ShouldMakeOneList()
    {
        // A source that holds the folder of the list, and a source that is the folder of the list
        var mario = Encoding.ASCII.GetBytes("MARIO");
        var zelda = Encoding.ASCII.GetBytes("ZELDA");
        _temp.WriteText(Path.Combine("dats", "nes.xml"), $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>nes</name><description>nes cartridges</description><version>0.289</version><author>Pleasuredome</author></header>
            	<machine name="smb"><description>Super Mario Bros. (World)</description><year>1985</year><publisher>Nintendo</publisher>{Rom("smb.prg", mario)}</machine>
            	<machine name="zelda"><description>The Legend of Zelda (Europe)</description><year>1986</year><publisher>Nintendo</publisher>{Rom("zelda.prg", zelda)}</machine>
            </datafile>
            """);
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory(Path.Combine("b", "nes"));
        Zip(Path.Combine(a, "nes", "smb.zip"), ("smb.prg", mario));
        Zip(Path.Combine(b, "zelda.zip"), ("zelda.prg", zelda));

        var result = await _services.Processor.ExecuteAsync(Config([a, b], _temp.GetFilePath("dst"), _temp.GetFilePath("dats")));

        // The file at the root of the second source comes before that of a folder of the first one (level by level)
        result.Items.Should().HaveCount(2).And.OnlyContain(it => it.Status == FileStatus.Valid && it.MameSet!.SoftwareList == "nes");
        result.Items.Select(it => it.TargetFilename).Should().Equal(Path.Combine("nes", "zelda.zip"), Path.Combine("nes", "smb.zip"));
    }

    [Fact]
    public async Task TwoSetsOfAMachineInTwoSources_ShouldKeepTheCompleteOneWithTheDiskOfItsFolder()
    {
        var area51 = Encoding.ASCII.GetBytes("AREA 51 BOOT");
        var dat = _temp.WriteText("mame.xml", $"""
            <?xml version="1.0"?>
            <mame build="0.289 (test)">
            	<machine name="area51"><description>Area 51 (R3000)</description><year>1996</year><manufacturer>Atari Games</manufacturer>{Rom("area51.rom", area51)}<disk name="area51" sha1="{ChdTestFile.Sha1Of("area51")}"/><driver status="good"/></machine>
            </mame>
            """);
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        Zip(Path.Combine(a, "area51.zip"), ("junk.bin", Encoding.ASCII.GetBytes("JUNK")));
        var complete = Zip(Path.Combine(b, "area51.zip"), ("area51.rom", area51));
        _temp.WriteBytes(Path.Combine("b", "area51", "area51.chd"), ChdTestFile.Create("area51"));

        var result = await _services.Processor.ExecuteAsync(Config([a, b], _temp.GetFilePath("dst"), dat));

        var kept = result.Items.Single(it => it.Status == FileStatus.Valid);
        kept.SourcePath.Should().Be(complete);
        kept.RelatedItems.Should().ContainSingle().Which.SourcePath.Should().Be(Path.Combine(b, "area51", "area51.chd"));
        result.Items.Single(it => it.Status == FileStatus.Duplicate).StatusReason!.Key.Should().Be("reason.mame_set_copy");
    }

    [Fact]
    public async Task APatchFolderThatIsASource_ShouldOnlyKeepItsOwnPatchesOutOfTheSort()
    {
        // The patches of the source that is the patch folder are not files of the collection; a patch elsewhere is
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        var ips = "PATCHEOF"u8.ToArray();
        var straying = _temp.WriteBytes(Path.Combine("a", "Straying.ips"), ips);
        _temp.WriteBytes(Path.Combine("b", "Alpha (T-Fr).ips"), ips);
        var rom = _temp.WriteBytes(Path.Combine("b", "Alpha (USA).sfc"), Content(0));
        var config = Config([a, b], _temp.GetFilePath("dst"), _temp.WriteText("nointro.dat", NoIntroDat()));
        config.PatchDir = b;

        var result = await _services.Processor.ExecuteAsync(config);

        result.Items.Where(it => it.Patch is null).Select(it => it.SourcePath).Should().BeEquivalentTo([straying, rom]);
    }
}
