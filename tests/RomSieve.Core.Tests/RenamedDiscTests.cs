using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// Discs whose files do not have the names of the DAT (<c>EntryClassifier.RecognizeRenamedDescriptor</c>): the descriptor
/// names its tracks, so it is only the one of the DAT once it names them as the DAT does. The disc is identified when the
/// result is, to the byte, the descriptor of the DAT, which is also what the sort writes.
/// </summary>
public sealed class RenamedDiscTests : IDisposable
{
    private const string Old = "Alpha (Europe) (v1.1)";
    private const string New = "Alpha (Europe) (Rev 1)";

    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("en");
    private readonly OperationJournalService _journal;
    private readonly SortProcessorService _processor;

    public RenamedDiscTests()
    {
        var cache = new CrcCacheService(_temp.GetFilePath("crc_cache.json"));
        _journal = new OperationJournalService(_temp.GetFilePath("journals"), _services.ChecksumService, cache);
        _processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService, _services.Organizer,
            _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches, cache, _services.PatchLinks,
            _services.Frontends, _journal);
    }

    public void Dispose() => _temp.Dispose();

    private static string TrackName(string game, int track, int count) => count == 1 ? $"{game}.bin" : $"{game} (Track {track}).bin";

    // A disc as Redump describes it: one file per track, the first of data
    private static byte[] Cue(string game, int tracks, string header = "") => Encoding.UTF8.GetBytes(header + string.Concat(
        Enumerable.Range(1, tracks).Select(i =>
            $"FILE \"{TrackName(game, i, tracks)}\" BINARY\r\n  TRACK {i:00} {(i == 1 ? "MODE2/2352" : "AUDIO")}\r\n    INDEX 01 00:00:00\r\n")));

    private static byte[] Track(string seed) => ArchiveFormatTests.Pattern(seed, 2352);

    private static string RomXml(string name, byte[] data, string? sha1 = null) =>
        $"""<rom name="{name}" size="{data.Length}" crc="{Crc32.HashToUInt32(data):x8}" sha1="{sha1 ?? Convert.ToHexStringLower(SHA1.HashData(data))}"/>""";

    private static string GameXml(string game, byte[][] tracks, byte[]? cue = null, string? cueSha1 = null) =>
        $"<game name=\"{game}\"><description>{game}</description>{RomXml(game + ".cue", cue ?? Cue(game, tracks.Length), cueSha1)}"
        + string.Concat(tracks.Select((t, i) => RomXml(TrackName(game, i + 1, tracks.Length), t))) + "</game>";

    private string WriteDatAt(string path, string name, params string[] games) => _temp.WriteText(path, $"""
        <?xml version="1.0"?>
        <datafile>
          <header><name>{name}</name><description>{name}</description><homepage>redump.org</homepage></header>
          {string.Concat(games)}
        </datafile>
        """);

    private string WriteDat(params string[] games) => WriteDatAt("psx.dat", "Sony - PlayStation", games);

    private void WriteDisc(string game, byte[][] tracks, byte[]? cue = null)
    {
        _temp.WriteBytes(Path.Combine("src", game + ".cue"), cue ?? Cue(game, tracks.Length));
        for (var i = 0; i < tracks.Length; i++)
        {
            _temp.WriteBytes(Path.Combine("src", TrackName(game, i + 1, tracks.Length)), tracks[i]);
        }
    }

    private void WriteArchive(string game, byte[][] tracks)
    {
        Directory.CreateDirectory(_temp.GetFilePath("src"));
        using var zip = ZipFile.Open(_temp.GetFilePath(Path.Combine("src", game + ".zip")), ZipArchiveMode.Create);
        foreach (var (name, data) in tracks.Select((t, i) => (TrackName(game, i + 1, tracks.Length), t)).Prepend((game + ".cue", Cue(game, tracks.Length))))
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    private SortConfig Config(string dat, Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = _temp.GetFilePath("src"),
            DestinationDir = _temp.GetFilePath("dst"),
            DatFile = dat,
            Pattern = string.Empty,
            IsolateUnmatched = true,
            Filters = new FilterConfig { NoIntroCompleteMultimediaSetsOnly = true }
        };
        configure?.Invoke(config);
        return config;
    }

    private byte[] Written(string name) => File.ReadAllBytes(_temp.GetFilePath(Path.Combine("dst", name)));

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(1, true)]
    [InlineData(4, true)]
    public async Task RenamedDisc_ShouldBeSortedAsTheFilesOfTheDat(int hashingParallelism, bool inArchive)
    {
        byte[][] tracks = [Track("DATA"), Track("SONG")];
        var dat = WriteDat(GameXml(New, tracks));
        if (inArchive)
        {
            WriteArchive(Old, tracks);
        }
        else
        {
            WriteDisc(Old, tracks);
        }

        var result = await _processor.ExecuteAsync(Config(dat, c => c.HashingParallelism = hashingParallelism), isDryRun: false);

        var item = result.Items.Single();
        (item.Status, item.DatGameName, item.TargetFilename).Should().Be((FileStatus.Valid, New, New + ".cue"));
        Written(New + ".cue").Should().Equal(Cue(New, 2), "the descriptor written is the one of the DAT");
        Written(New + " (Track 1).bin").Should().Equal(tracks[0]);
        Written(New + " (Track 2).bin").Should().Equal(tracks[1]);
        result.MissingRoms.Should().BeEmpty();
    }

    [Fact]
    public async Task ZipMode_ShouldWriteTheArchiveOfTheFilesOfTheDat()
    {
        byte[][] tracks = [Track("DATA"), Track("SONG")];
        var dat = WriteDat(GameXml(New, tracks));
        WriteDisc(Old, tracks);
        await _processor.ExecuteAsync(Config(dat, c => c.TransferMode = TransferMode.Zip), isDryRun: false);
        var archive = Written(New + ".zip");

        Directory.Delete(_temp.GetFilePath("src"), recursive: true);
        Directory.Delete(_temp.GetFilePath("dst"), recursive: true);
        WriteDisc(New, tracks);
        await _processor.ExecuteAsync(Config(dat, c => c.TransferMode = TransferMode.Zip), isDryRun: false);

        archive.Should().Equal(Written(New + ".zip"));
    }

    [Fact]
    public async Task MoveThenUndo_ShouldGiveTheDiscItsNamesBack()
    {
        byte[][] tracks = [Track("DATA")];
        var dat = WriteDat(GameXml(New, tracks));
        WriteDisc(Old, tracks);

        await _processor.ExecuteAsync(Config(dat, c => c.TransferMode = TransferMode.Move), isDryRun: false);

        Written(New + ".cue").Should().Equal(Cue(New, 1));
        Directory.GetFiles(_temp.GetFilePath("src")).Should().BeEmpty();
        (await _journal.UndoAsync(_journal.FindLastUndoableJournal()!.Path)).Issues.Should().BeEmpty();
        File.ReadAllBytes(_temp.GetFilePath(Path.Combine("src", Old + ".cue"))).Should().Equal(Cue(Old, 1));
        File.ReadAllBytes(_temp.GetFilePath(Path.Combine("src", Old + ".bin"))).Should().Equal(tracks[0]);
    }

    [Fact]
    public async Task TracksOfTheSameContent_ShouldEachTakeTheirPlace_InTheRightGame()
    {
        // Tracks 2 and 3 are the same silence, which the first release of the game has too
        byte[][] first = [Track("DATA 0"), Track("SILENCE"), Track("SILENCE")];
        byte[][] second = [Track("DATA 1"), Track("SILENCE"), Track("SILENCE")];
        var dat = WriteDat(GameXml("Alpha (Europe)", first), GameXml(New, second));
        WriteDisc(Old, second);

        var result = await _processor.ExecuteAsync(Config(dat), isDryRun: false);

        var item = result.Items.Single();
        item.Status.Should().Be(FileStatus.Valid, "every track of the disc is there");
        item.RelatedItems.Select(r => r.TargetFilename).Should().Equal(Enumerable.Range(1, 3).Select(i => TrackName(New, i, 3)));
        Written(New + ".cue").Should().Equal(Cue(New, 3));
    }

    [Fact]
    public async Task DiscWithTheTracksOfTwoGames_ShouldBeTheOneOfItsDescriptor()
    {
        // The same tracks, but another catalog number in the descriptor
        byte[][] tracks = [Track("DATA")];
        var dat = WriteDat(GameXml("Alpha (Europe)", tracks, Cue("Alpha (Europe)", 1, "CATALOG 1\r\n")), GameXml(New, tracks, Cue(New, 1, "CATALOG 2\r\n")));
        WriteDisc(Old, tracks, Cue(Old, 1, "CATALOG 2\r\n"));

        var result = await _processor.ExecuteAsync(Config(dat), isDryRun: true);

        result.Items.Single().DatGameName.Should().Be(New);
        result.Items.Single().RelatedItems.Single().DatGameName.Should().Be(New);
    }

    [Theory]
    [InlineData("descriptor")]
    [InlineData("track")]
    [InlineData("missing")]
    public async Task DiscThatIsNotTheOneOfTheDat_ShouldStayNonConforming(string difference)
    {
        byte[][] tracks = [Track("DATA"), Track("SONG")];
        var dat = WriteDat(GameXml(New, tracks));
        WriteDisc(Old, difference == "track" ? [tracks[0], Track("NOISE")] : tracks, difference == "descriptor" ? Cue(Old, 2, "REM other\r\n") : null);
        if (difference == "missing")
        {
            File.Delete(_temp.GetFilePath(Path.Combine("src", TrackName(Old, 2, 2))));
        }

        var result = await _processor.ExecuteAsync(Config(dat), isDryRun: true);

        result.Items.Single().Status.Should().Be(FileStatus.Unmatched);
        result.MissingRoms.Should().Contain(r => r.Name == New + ".cue");
    }

    [Theory]
    [InlineData(null, FileStatus.Valid)]
    [InlineData("0000000000000000000000000000000000000000", FileStatus.Unmatched)]
    public async Task VerifiedSha1_ShouldBeTheOneOfTheRewrittenDescriptor(string? cueSha1, FileStatus expected)
    {
        byte[][] tracks = [Track("DATA")];
        var dat = WriteDat(GameXml(New, tracks, cueSha1: cueSha1));
        WriteDisc(Old, tracks);

        var result = await _processor.ExecuteAsync(Config(dat, c => c.VerifySha1 = true), isDryRun: true);

        result.Items.Single().Status.Should().Be(expected);
    }

    [Fact]
    public async Task Lot_ShouldSortTheDiscWithTheDatOfItsDescriptor()
    {
        byte[][] tracks = [Track("DATA")];
        WriteDatAt(Path.Combine("dats", "a.dat"), "Sony - PlayStation", GameXml("Other (Europe)", tracks));
        WriteDatAt(Path.Combine("dats", "b.dat"), "Sega - Saturn", GameXml(New, tracks, Cue(New, 1, "CATALOG 2\r\n")));
        WriteDisc(Old, tracks, Cue(Old, 1, "CATALOG 2\r\n"));

        var result = await _processor.ExecuteAsync(Config(_temp.GetFilePath("dats")), isDryRun: true);

        var item = result.Items.Single();
        (item.Status, item.DatGameName, item.DatName).Should().Be((FileStatus.Valid, New, "Sega - Saturn"));
    }

    [Fact]
    public async Task DatOfTheCollection_ShouldDescribeTheDescriptorWritten()
    {
        byte[][] tracks = [Track("DATA")];
        var dat = WriteDat(GameXml(New, tracks));
        WriteDisc(Old, tracks);
        var result = await _processor.ExecuteAsync(Config(dat), isDryRun: false);

        var collection = await _services.DatService.CreateDatFromProcessItemsAsync(result.Items, datCatalog: result.DatCatalog);

        var cue = collection.Games.Single().Roms.Single(r => r.Name == New + ".cue");
        (cue.Size, cue.Crc).Should().Be((Cue(New, 1).LongLength, Crc32.HashToUInt32(Cue(New, 1)).ToString("x8")));
    }

    [Fact]
    public async Task PreservedArchive_ShouldTakeTheNameOfTheGame_ItsContentUntouched()
    {
        byte[][] tracks = [Track("DATA")];
        var dat = WriteDat(GameXml(New, tracks));
        WriteArchive(Old, tracks);

        await _processor.ExecuteAsync(Config(dat, c => c.PreserveArchives = true), isDryRun: false);

        Written(New + ".zip").Should().Equal(File.ReadAllBytes(_temp.GetFilePath(Path.Combine("src", Old + ".zip"))));
    }
}
