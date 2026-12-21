using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The versions forced in a torrent, kept until its files are received (<see cref="TorrentChoiceService"/>): what is kept,
/// when it is proposed again, for which source and which DAT, and what becomes of a file that cannot be read.
/// </summary>
public sealed class TorrentChoiceServiceTests : IDisposable
{
    private const string Dat = "Nintendo - Game Boy";
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";
    private static readonly IReadOnlySet<(string, string)> NoAnswer = new HashSet<(string, string)>();

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();
    private readonly List<(LogLevel Level, LocalizedMessage Message)> _logs = [];

    public void Dispose() => _tmp.Dispose();

    private string FilePath => _tmp.GetFilePath(TorrentChoiceService.FileName);

    // Another instance each time: nothing is kept in memory
    private TorrentChoiceService Service => new(FilePath, _services.FilterService);

    private void Log(LogLevel level, LocalizedMessage message) => _logs.Add((level, message));

    private SortConfig Config(string source = "downloads", string dat = "gb.xml") => new()
    {
        SourceDir = _tmp.CreateSubdirectory(source),
        DestinationDir = _tmp.GetFilePath("sorted"),
        DatFile = _tmp.GetFilePath(dat),
        Pattern = "{title}",
        Filters = new FilterConfig { OneGameOneRom = true }
    };

    private string KeyOf(string game) => _services.FilterService.SerializeCanonicalGameKey(_services.NoIntroParser.ParseRomFilename(game + ".gb"));

    private TorrentForcedVersion Forced(string game, string dat = Dat) => new(dat, game, KeyOf(game));

    // The files chosen in a torrent: those of forced versions, and those the options keep by themselves
    private TorrentSelectionResult Sent(string[] forced, string[]? others = null, string hash = Hash, string name = "Roms") =>
        new(new TorrentFileList(name, false, [], 0, hash), [], [], [])
        {
            ForcedVersions = [.. forced.Select(game => Forced(game))],
            ChosenGameKeys = forced.Concat(others ?? []).Select(KeyOf).ToHashSet()
        };

    private ProcessItem Item(string game, FileStatus status, string? file = null, string dat = Dat) => new()
    {
        SourcePath = Path.Combine("downloads", file ?? game + ".gb"),
        FileSize = 10,
        Parsed = _services.NoIntroParser.ParseRomFilename(game + ".gb"),
        Status = status,
        DatGameName = game,
        DatName = dat
    };

    private TorrentChoiceProposal? Propose(SortConfig config, params ProcessItem[] items) => Service.Propose(config, items, NoAnswer, Log);

    // =========================================================================
    // What is proposed
    // =========================================================================

    [Fact]
    public void VersionsForced_ShouldBeProposed_WhenTheSourceHoldsOneItsSortLeavesOut()
    {
        Service.Save(Sent(["Alpha (Japan)", "Bravo (Japan)", "Charlie (USA)"]), Config(), Log).Should().BeTrue();

        var proposal = Propose(
            Config(),
            Item("Alpha (Japan)", FileStatus.Excluded, "Alpha (J).zip"),
            Item("Alpha (USA)", FileStatus.Valid),
            Item("Bravo (Japan)", FileStatus.Valid));

        proposal!.Torrent.Should().Be("Roms");
        proposal.Winners.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            [KeyOf("Alpha (Japan)")] = "Alpha (J).zip", // The file as the source names it
            [KeyOf("Bravo (Japan)")] = "Bravo (Japan).gb"
        });
        proposal.LeftOut.Should().Equal("Alpha (Japan)");
        proposal.Games.Should().Equal("Alpha (Japan)", "Bravo (Japan)");
        _logs.Should().BeEmpty();
    }

    [Fact]
    public void NothingLeftOut_ShouldBeProposedNothing()
    {
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);

        Propose(Config(), Item("Alpha (Japan)", FileStatus.Valid), Item("Alpha (Japan)", FileStatus.Excluded, "copy.gb"))
            .Should().BeNull("another copy of the version kept is left out");
        Propose(Config(), Item("Alpha (USA)", FileStatus.Excluded)).Should().BeNull("the version forced is not there");
        Propose(Config()).Should().BeNull();
    }

    [Theory]
    [InlineData(FileStatus.Unmatched, IdentificationFailure.None)]
    [InlineData(FileStatus.Error, IdentificationFailure.None)]
    [InlineData(FileStatus.Excluded, IdentificationFailure.NotInDat)]
    public void FileThatCannotWin_ShouldNotBeProposed(FileStatus status, IdentificationFailure failure)
    {
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);
        var item = Item("Alpha (Japan)", status);
        item.IdentificationFailure = failure;

        Propose(Config(), item).Should().BeNull();
    }

    [Fact]
    public void GameForcedInTheSource_ShouldBeLeftAlone()
    {
        Service.Save(Sent(["Alpha (Japan)", "Bravo (Japan)"]), Config(), Log);
        var config = Config();
        config.Filters.Manual1G1RWinners[KeyOf("Alpha (Japan)")] = "Alpha (USA).gb";

        var proposal = Propose(config, Item("Alpha (Japan)", FileStatus.Excluded), Item("Bravo (Japan)", FileStatus.Excluded));

        proposal!.Games.Should().Equal("Bravo (Japan)");
    }

    [Fact]
    public void GamesAnswered_ShouldNotBeProposedAgain_ButThoseReceivedSince()
    {
        Service.Save(Sent(["Alpha (Japan)", "Bravo (Japan)"]), Config(), Log);
        var answered = new HashSet<(string, string)> { (Hash, "Alpha (Japan)") };
        ProcessItem[] items = [Item("Alpha (Japan)", FileStatus.Excluded)];

        Service.Propose(Config(), items, answered, Log).Should().BeNull();
        Service.Propose(Config(), [.. items, Item("Bravo (Japan)", FileStatus.Excluded)], answered, Log)!.Games.Should().Equal("Bravo (Japan)");
    }

    [Fact]
    public void AnotherDat_ShouldGetNoProposal()
    {
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);
        var item = Item("Alpha (Japan)", FileStatus.Excluded);

        Propose(Config(dat: "other.xml"), item).Should().BeNull();
        var withoutDat = Config();
        withoutDat.DatFile = null;
        Propose(withoutDat, item).Should().BeNull();
        Propose(Config(), Item("Alpha (Japan)", FileStatus.Excluded, dat: "Nintendo - Game Boy Color")).Should().BeNull("another DAT of the lot");
        Propose(Config(dat: Path.Combine("downloads", "..", "gb.xml")), item).Should().NotBeNull("the same DAT, written otherwise");
    }

    [Fact]
    public void DisksOfAVersion_ShouldBeOneChoice()
    {
        var dat = new TorrentForcedVersion(Dat, "Alpha (Japan) (Disk 1)", "alpha");
        var sent = Sent([]) with { ForcedVersions = [dat, dat with { Game = "Alpha (Japan) (Disk 2)" }] };
        Service.Save(sent, Config(), Log);

        var proposal = Propose(Config(), Item("Alpha (Japan) (Disk 1)", FileStatus.Excluded), Item("Alpha (Japan) (Disk 2)", FileStatus.Excluded));

        proposal!.Winners.Values.Should().Equal("Alpha (Japan) (Disk 1).gb");
        proposal.LeftOut.Should().ContainSingle();
        proposal.Games.Should().HaveCount(2, "none is asked about again");
    }

    [Fact]
    public void SeveralTorrents_ShouldBeProposedFromTheLastOneSent()
    {
        Service.Save(Sent(["Alpha (Japan)"], hash: "a", name: "First"), Config(), Log);
        Service.Save(Sent(["Alpha (Europe)"], hash: "b", name: "Second"), Config(), Log);
        ProcessItem[] items = [Item("Alpha (Japan)", FileStatus.Excluded), Item("Alpha (Europe)", FileStatus.Excluded)];

        Propose(Config(), items)!.Torrent.Should().Be("Second");

        Service.Save(Sent(["Alpha (Japan)"], hash: "a", name: "First"), Config(), Log);
        Propose(Config(), items)!.Torrent.Should().Be("First");
    }

    // =========================================================================
    // What is declined, and what is sent again
    // =========================================================================

    [Fact]
    public void Declined_ShouldNotBeProposedAgainForThisSource_UntilAVersionIsForcedAgain()
    {
        var item = Item("Alpha (Japan)", FileStatus.Excluded);
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);

        Service.Decline(Propose(Config(), item)!, Config(), Log).Should().BeTrue();

        Propose(Config(), item).Should().BeNull();
        Propose(Config("elsewhere"), item).Should().NotBeNull("only the source answered about is left alone");
        Service.Save(Sent([], ["Bravo (USA)"]), Config(), Log);
        Propose(Config(), item).Should().BeNull("nothing was forced since");
        Service.Save(Sent(["Bravo (Japan)"]), Config(), Log);
        Propose(Config(), item).Should().NotBeNull();
    }

    [Fact]
    public void DeclinedTwice_ShouldBeKeptOnce()
    {
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);
        var proposal = Propose(Config(), Item("Alpha (Japan)", FileStatus.Excluded))!;
        Service.Decline(proposal, Config(), Log);
        var once = File.ReadAllText(FilePath);

        Service.Decline(proposal, Config(), Log).Should().BeTrue();
        Service.Decline(proposal with { InfoHash = "unknown" }, Config(), Log).Should().BeTrue();

        File.ReadAllText(FilePath).Should().Be(once);
    }

    [Fact]
    public void SentAgainInSeveralParts_ShouldKeepTheVersionsOfTheGamesNotChosenAgain()
    {
        ProcessItem[] items = [Item("Alpha (Japan)", FileStatus.Excluded), Item("Bravo (Japan)", FileStatus.Excluded)];
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);

        Service.Save(Sent(["Bravo (Japan)"], ["Charlie (USA)"]), Config(), Log);
        Propose(Config(), items)!.Games.Should().Equal("Alpha (Japan)", "Bravo (Japan)");

        Service.Save(Sent([], ["Alpha (USA)"]), Config(), Log);
        Propose(Config(), items)!.Games.Should().Equal(["Bravo (Japan)"], "another version of Alpha is chosen now");

        Service.Save(Sent([], ["Bravo (USA)"]), Config(), Log);
        Propose(Config(), items).Should().BeNull();
        File.ReadAllText(FilePath).Should().NotContain(Hash);
    }

    [Fact]
    public void NothingForced_ShouldWriteNoFile()
    {
        Service.Save(Sent([], ["Alpha (USA)"]), Config(), Log).Should().BeTrue();

        File.Exists(FilePath).Should().BeFalse();
    }

    [Fact]
    public void OldestTorrents_ShouldLeaveTheFile()
    {
        for (var index = 0; index <= TorrentChoiceService.MaxTorrents; index++)
        {
            Service.Save(Sent(["Alpha (Japan)"], hash: $"hash-{index:000}"), Config(), Log);
        }

        var json = File.ReadAllText(FilePath);
        json.Should().NotContain("hash-000").And.Contain("hash-001").And.Contain($"hash-{TorrentChoiceService.MaxTorrents:000}");
    }

    // =========================================================================
    // The file
    // =========================================================================

    [Fact]
    public void File_ShouldBeReadable_WithItsVersion()
    {
        Service.Save(Sent(["Pokémon (Japan)"]), Config(), Log);

        File.ReadAllText(FilePath).Should().Contain("\"version\": 1")
            .And.Contain($"\"info_hash\": \"{Hash}\"")
            .And.Contain("\"game\": \"Pokémon (Japan)\"");
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("{ \"torrents\": [] }")]
    [InlineData("{ \"version\": 1, \"torrents\": 3 }")]
    public void UnreadableFile_ShouldBeCopiedAside_ThenEmptied_Once(string content)
    {
        _tmp.WriteText(TorrentChoiceService.FileName, content);

        Propose(Config()).Should().BeNull();
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log).Should().BeTrue();

        var copy = Directory.GetFiles(_tmp.Path, "torrent_choices.unreadable-*.json").Should().ContainSingle().Subject;
        File.ReadAllText(copy).Should().Be(content);
        _logs.Should().ContainSingle().Which.Should().Match<(LogLevel Level, LocalizedMessage Message)>(l =>
            l.Level == LogLevel.Warn && l.Message.Key == "log.torrent_choices_unreadable_preserved");
        Propose(Config(), Item("Alpha (Japan)", FileStatus.Excluded)).Should().NotBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n")]
    public void EmptyFile_ShouldHoldNothing_WithoutBeingSetAside(string content)
    {
        _tmp.WriteText(TorrentChoiceService.FileName, content);

        Propose(Config()).Should().BeNull();

        _logs.Should().BeEmpty();
        Directory.GetFiles(_tmp.Path, "*.unreadable-*").Should().BeEmpty();
    }

    [Fact]
    public void EntriesThatLackSomething_ShouldBeLeftOut()
    {
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);
        var json = File.ReadAllText(FilePath);
        var entry = json.IndexOf("\"torrents\": [", StringComparison.Ordinal) + "\"torrents\": [".Length;
        File.WriteAllText(FilePath, json.Insert(entry, "null, { \"info_hash\": \"x\" }, { \"info_hash\": \"y\", \"name\": \"Y\", \"dat_files\": [], \"forced\": [ {} ] },"), new UTF8Encoding(true));

        Propose(Config(), Item("Alpha (Japan)", FileStatus.Excluded)).Should().NotBeNull();
        _logs.Should().BeEmpty();
    }

    [Fact]
    public void FileOfANewerFormat_ShouldBeNeitherReadNorWritten()
    {
        const string Newer = "{ \"version\": 2, \"torrents\": \"elsewhere\" }";
        _tmp.WriteText(TorrentChoiceService.FileName, Newer);

        Propose(Config()).Should().BeNull();
        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log).Should().BeFalse();

        File.ReadAllText(FilePath).Should().Be(Newer);
        _logs.Select(l => (l.Level, l.Message.Key)).Should().Equal(
            (LogLevel.Warn, "log.torrent_choices_newer"), (LogLevel.Error, "log.torrent_choices_newer"));
    }

    [Fact]
    public void UnreadableFileThatCannotBeCopied_ShouldBeLeftAsItIs_ForTheSession()
    {
        const string Content = "{ not json";
        _tmp.WriteText(TorrentChoiceService.FileName, Content);

        // Every name the copy could take in the next seconds is already taken
        var now = DateTime.Now;
        for (var second = -1; second <= 30; second++)
        {
            _tmp.WriteText($"torrent_choices.unreadable-{now.AddSeconds(second).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.json", "earlier copy");
        }

        var service = Service;
        service.Propose(Config(), [], NoAnswer, Log).Should().BeNull();
        service.Save(Sent(["Alpha (Japan)"]), Config(), Log).Should().BeFalse();

        _logs.Should().HaveCount(2).And.OnlyContain(l => l.Message.Key == "log.torrent_choices_unreadable_kept");
        File.ReadAllText(FilePath).Should().Be(Content);
    }

    [Fact]
    public void LockedFile_ShouldBeNeitherReadNorSetAside_NorWritten()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Only Windows enforces an exclusive opening
            return;
        }

        Service.Save(Sent(["Alpha (Japan)"]), Config(), Log);
        var item = Item("Alpha (Japan)", FileStatus.Excluded);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Propose(Config(), item).Should().BeNull();
            Service.Save(Sent(["Bravo (Japan)"]), Config(), Log).Should().BeFalse();
        }

        _logs.Should().HaveCount(2).And.OnlyContain(l => l.Message.Key == "log.torrent_choices_read_failed");
        Directory.GetFiles(_tmp.Path, "*.unreadable-*").Should().BeEmpty();
        Propose(Config(), item).Should().NotBeNull();
    }

    [Fact]
    public void FileThatCannotBeWritten_ShouldBeSaid()
    {
        _tmp.WriteText("file", "");
        var service = new TorrentChoiceService(Path.Combine(_tmp.GetFilePath("file"), "below", TorrentChoiceService.FileName), _services.FilterService);

        service.Save(Sent(["Alpha (Japan)"]), Config(), Log).Should().BeFalse();

        _logs.Should().ContainSingle().Which.Message.Key.Should().Be("log.torrent_choices_write_failed");
    }

    [Fact]
    public void Service_ShouldBeRegistered_NextToTheDefaultConfiguration()
    {
        using var provider = new ServiceCollection().AddRomSieveCore().BuildServiceProvider();

        provider.GetRequiredService<ITorrentChoiceService>().FilePath.Should().Be(
            TorrentChoiceService.PathNextTo(provider.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()));
    }
}
