using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// What a recursive scan of one source does with files spread over several of its folders: two copies of a file, one
/// dump under two names, two sets of a MAME machine, sources on two volumes, folders of software lists. A source is
/// already a tree of folders, so these behaviors are the ones a sort of several sources builds on.
/// </summary>
public sealed class SourceLayoutTests : IDisposable
{
    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();
    private readonly string _source;
    private readonly string _destination;

    private static readonly byte[] Game = Encoding.ASCII.GetBytes("SUPER GAME USA");
    private static readonly byte[] Area51 = Encoding.ASCII.GetBytes("AREA 51 BOOT");
    private static readonly string Area51DiskSha1 = ChdTestFile.Sha1Of("area51");

    public SourceLayoutTests()
    {
        _source = _tmp.CreateSubdirectory("src");
        _destination = _tmp.GetFilePath("dst");
    }

    public void Dispose() => _tmp.Dispose();

    private static string Crc(byte[] data) => Crc32.HashToUInt32(data).ToString("x8");

    private string WriteNoIntroDat() => _tmp.WriteText("nointro.dat", $"""
        <?xml version="1.0"?>
        <datafile>
        	<header>
        		<name>Nintendo - Super Nintendo Entertainment System</name>
        		<homepage>No-Intro</homepage>
        	</header>
        	<game name="Super Game (USA)">
        		<rom name="Super Game (USA).sfc" size="{Game.Length}" crc="{Crc(Game)}"/>
        	</game>
        </datafile>
        """);

    private string WriteMameDat() => _tmp.WriteText("mame.xml", $"""
        <?xml version="1.0"?>
        <mame build="0.289 (test)">
        	<machine name="area51"><description>Area 51 (R3000)</description><year>1996</year><manufacturer>Atari Games</manufacturer><rom name="area51.rom" size="{Area51.Length}" crc="{Crc(Area51)}"/><disk name="area51" sha1="{Area51DiskSha1}"/><driver status="good"/></machine>
        </mame>
        """);

    private string Write(string relativePath, byte[] data) => _tmp.WriteBytes(Path.Combine("src", relativePath), data);

    private string Zip(string relativePath, params (string Member, byte[] Data)[] members)
    {
        var path = Path.Combine(_source, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (member, data) in members)
        {
            using var stream = zip.CreateEntry(member).Open();
            stream.Write(data);
        }
        return path;
    }

    private SortConfig Config(string datFile, bool oneGameOneRom) => new()
    {
        SourceDir = _source,
        DestinationDir = _destination,
        DatFile = datFile,
        Pattern = string.Empty,
        Recursive = true,
        Filters = new FilterConfig { OneGameOneRom = oneGameOneRom, PriorityLanguages = ["en"] }
    };

    private ProcessItem Item(SortExecutionResult result, string relativePath) =>
        result.Items.Single(it => string.Equals(it.SourcePath, Path.Combine(_source, relativePath), StringComparison.OrdinalIgnoreCase));

    // =========================================================================
    // Two copies of a file in two folders
    // =========================================================================

    [Fact]
    public async Task TwoCopiesOfAFile_With1G1R_ShouldKeepTheOneScannedFirst_WhateverTheOrderOfTheirCreation()
    {
        // Written in the reverse order of their folders: the scan sorts the entries of each folder by name
        Write(Path.Combine("B", "Super Game (USA).sfc"), Game);
        Write(Path.Combine("A", "Super Game (USA).sfc"), Game);

        var result = await _services.Processor.ExecuteAsync(Config(WriteNoIntroDat(), oneGameOneRom: true));

        var first = Item(result, Path.Combine("A", "Super Game (USA).sfc"));
        var second = Item(result, Path.Combine("B", "Super Game (USA).sfc"));
        first.Status.Should().Be(FileStatus.Valid);
        first.StatusReason!.Key.Should().Be("reason.1g1r_winner");
        first.FinalTargetPath.Should().Be(Path.Combine(_destination, "Super Game (USA).sfc"));
        second.Status.Should().Be(FileStatus.Duplicate);
        second.StatusReason!.Key.Should().Be("reason.duplicate_1g1r");
    }

    [Fact]
    public async Task TwoCopiesOfAFile_Without1G1R_ShouldWriteBoth_TheSecondRenamed()
    {
        // Two copies of a file are two files for the collisions: with "Rename", the default, the second is written too
        Write(Path.Combine("B", "Super Game (USA).sfc"), Game);
        Write(Path.Combine("A", "Super Game (USA).sfc"), Game);

        var result = await _services.Processor.ExecuteAsync(Config(WriteNoIntroDat(), oneGameOneRom: false));

        Item(result, Path.Combine("A", "Super Game (USA).sfc")).FinalTargetPath.Should().Be(Path.Combine(_destination, "Super Game (USA).sfc"));
        var second = Item(result, Path.Combine("B", "Super Game (USA).sfc"));
        second.Status.Should().Be(FileStatus.Valid);
        second.FinalTargetPath.Should().Be(Path.Combine(_destination, "Super Game (USA)_01.sfc"));
    }

    [Fact]
    public async Task TwoCopiesOfAFile_Without1G1R_ShouldSkipTheSecond_InSkipMode()
    {
        Write(Path.Combine("A", "Super Game (USA).sfc"), Game);
        Write(Path.Combine("B", "Super Game (USA).sfc"), Game);
        var config = Config(WriteNoIntroDat(), oneGameOneRom: false);
        config.CollisionMode = CollisionMode.Skip;

        var result = await _services.Processor.ExecuteAsync(config);

        Item(result, Path.Combine("A", "Super Game (USA).sfc")).Status.Should().Be(FileStatus.Valid);
        var second = Item(result, Path.Combine("B", "Super Game (USA).sfc"));
        second.Status.Should().Be(FileStatus.Duplicate);
        second.StatusReason!.Key.Should().Be("reason.target_already_exists_skip");
    }

    [Fact]
    public async Task TwoCopiesOfAFile_ShouldKeepTheShallowerOne_SinceTheScanGoesFolderLevelByFolderLevel()
    {
        // The scan lists the files of a folder, then those of its subfolders, level after level: the file of B comes
        // before that of a subfolder of A, although A/deep sorts before B
        Write(Path.Combine("A", "deep", "Super Game (USA).sfc"), Game);
        Write(Path.Combine("B", "Super Game (USA).sfc"), Game);

        var result = await _services.Processor.ExecuteAsync(Config(WriteNoIntroDat(), oneGameOneRom: true));

        Item(result, Path.Combine("B", "Super Game (USA).sfc")).Status.Should().Be(FileStatus.Valid);
        Item(result, Path.Combine("A", "deep", "Super Game (USA).sfc")).Status.Should().Be(FileStatus.Duplicate);
        result.Items.Select(it => it.SourcePath).Should().Equal(
            Path.Combine(_source, "B", "Super Game (USA).sfc"),
            Path.Combine(_source, "A", "deep", "Super Game (USA).sfc"));
    }

    // =========================================================================
    // One dump under two names
    // =========================================================================

    [Fact]
    public async Task OneDumpUnderTwoNames_With1G1R_ShouldKeepTheShorterSourceName_BeforeTheOrderOfTheScan()
    {
        // Both files are the same entry of the DAT, written under its name. Within a release, the copies are ordered by
        // their name in the source, the shortest first, before the order of the scan
        Write(Path.Combine("A", "Super Game (USA).sfc"), Game);
        Write(Path.Combine("B", "sgame.sfc"), Game);

        var result = await _services.Processor.ExecuteAsync(Config(WriteNoIntroDat(), oneGameOneRom: true));

        result.Items.Should().OnlyContain(it => it.DatGameName == "Super Game (USA)");
        var kept = Item(result, Path.Combine("B", "sgame.sfc"));
        kept.Status.Should().Be(FileStatus.Valid);
        kept.FinalTargetPath.Should().Be(Path.Combine(_destination, "Super Game (USA).sfc"));
        Item(result, Path.Combine("A", "Super Game (USA).sfc")).StatusReason!.Key.Should().Be("reason.duplicate_1g1r");
    }

    [Fact]
    public async Task OneDumpUnderTwoNames_Without1G1R_ShouldWriteBoth_TheSecondScannedRenamed()
    {
        Write(Path.Combine("A", "Super Game (USA).sfc"), Game);
        Write(Path.Combine("B", "sgame.sfc"), Game);

        var result = await _services.Processor.ExecuteAsync(Config(WriteNoIntroDat(), oneGameOneRom: false));

        Item(result, Path.Combine("A", "Super Game (USA).sfc")).FinalTargetPath.Should().Be(Path.Combine(_destination, "Super Game (USA).sfc"));
        Item(result, Path.Combine("B", "sgame.sfc")).FinalTargetPath.Should().Be(Path.Combine(_destination, "Super Game (USA)_01.sfc"));
    }

    // =========================================================================
    // Two sets of a MAME machine
    // =========================================================================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoSetsOfAMachine_ShouldKeepTheCompleteOne_WithTheDiskOfItsFolder(bool oneGameOneRom)
    {
        // The set of A, scanned first, lacks its ROM; that of B holds it, and its disk is in its folder
        Zip(Path.Combine("A", "area51.zip"), ("junk.bin", Encoding.ASCII.GetBytes("JUNK")));
        Zip(Path.Combine("B", "area51.zip"), ("area51.rom", Area51));
        Write(Path.Combine("B", "area51", "area51.chd"), ChdTestFile.Create("area51"));

        var result = await _services.Processor.ExecuteAsync(Config(WriteMameDat(), oneGameOneRom));

        var incomplete = Item(result, Path.Combine("A", "area51.zip"));
        var complete = Item(result, Path.Combine("B", "area51.zip"));
        complete.RelatedItems.Should().ContainSingle().Which.SourcePath.Should().Be(Path.Combine(_source, "B", "area51", "area51.chd"));
        complete.MameSet!.IsComplete.Should().BeTrue();
        incomplete.RelatedItems.Should().BeEmpty();
        incomplete.MameSet.Should().BeEquivalentTo(new { IsComplete = false, MissingRoms = 1, MissingDisks = 1 });

        complete.Status.Should().Be(FileStatus.Valid);
        complete.FinalTargetPath.Should().Be(Path.Combine(_destination, "area51.zip"));
        incomplete.Status.Should().Be(FileStatus.Duplicate);
        incomplete.StatusReason!.Key.Should().Be("reason.mame_set_copy");
        _services.I18n.Format(incomplete.StatusReason).Should().Contain(Path.Combine(_source, "B", "area51.zip"));
        result.Stats.DuplicateCount.Should().Be(1);
    }

    [Fact]
    public async Task TwoCompleteSetsOfAMachine_ShouldKeepTheOneScannedFirst_EachWithTheDiskOfItsFolder()
    {
        Zip(Path.Combine("A", "area51.zip"), ("area51.rom", Area51));
        Write(Path.Combine("A", "area51", "area51.chd"), ChdTestFile.Create("area51"));
        Zip(Path.Combine("B", "area51.zip"), ("area51.rom", Area51));
        Write(Path.Combine("B", "area51", "area51.chd"), ChdTestFile.Create("area51"));

        var result = await _services.Processor.ExecuteAsync(Config(WriteMameDat(), oneGameOneRom: true));

        var first = Item(result, Path.Combine("A", "area51.zip"));
        var second = Item(result, Path.Combine("B", "area51.zip"));
        first.RelatedItems.Should().ContainSingle().Which.SourcePath.Should().Be(Path.Combine(_source, "A", "area51", "area51.chd"));
        second.RelatedItems.Should().ContainSingle().Which.SourcePath.Should().Be(Path.Combine(_source, "B", "area51", "area51.chd"));
        first.Status.Should().Be(FileStatus.Valid);
        second.Status.Should().Be(FileStatus.Duplicate);
        second.StatusReason!.Key.Should().Be("reason.mame_set_copy");
    }

    [Fact]
    public async Task TwoSetsOfAMachine_ShouldGiveADiskOfTheFolderOfTheChdsToTheSetHoldingItsRoms()
    {
        // Without a set next to its folder, the disk goes to the set that holds the most ROMs of its machine
        Zip(Path.Combine("A", "area51.zip"), ("junk.bin", Encoding.ASCII.GetBytes("JUNK")));
        Zip(Path.Combine("B", "area51.zip"), ("area51.rom", Area51));
        _tmp.WriteBytes(Path.Combine("chd", "area51", "area51.chd"), ChdTestFile.Create("area51"));
        var config = Config(WriteMameDat(), oneGameOneRom: true);
        config.ChdDir = _tmp.GetFilePath("chd");

        var result = await _services.Processor.ExecuteAsync(config);

        var complete = Item(result, Path.Combine("B", "area51.zip"));
        complete.RelatedItems.Should().ContainSingle();
        complete.MameSet!.IsComplete.Should().BeTrue();
        complete.Status.Should().Be(FileStatus.Valid);
        Item(result, Path.Combine("A", "area51.zip")).Status.Should().Be(FileStatus.Duplicate);
    }

    [Fact]
    public async Task TwoSetsOfAMachine_WithCompleteSetsOnly_ShouldMakeTheIncompleteOneACopy_AlsoAfterARecalculation()
    {
        Zip(Path.Combine("A", "area51.zip"), ("junk.bin", Encoding.ASCII.GetBytes("JUNK")));
        Zip(Path.Combine("B", "area51.zip"), ("area51.rom", Area51));
        Write(Path.Combine("B", "area51", "area51.chd"), ChdTestFile.Create("area51"));
        var config = Config(WriteMameDat(), oneGameOneRom: true);
        config.Filters.NoIntroCompleteMultimediaSetsOnly = true;

        var result = await _services.Processor.ExecuteAsync(config);

        var incomplete = Item(result, Path.Combine("A", "area51.zip"));
        var complete = Item(result, Path.Combine("B", "area51.zip"));
        complete.Status.Should().Be(FileStatus.Valid);
        incomplete.StatusReason!.Key.Should().Be("reason.mame_set_copy");

        _services.Processor.RecalculateGameItems([incomplete, complete], config, result.DatCatalog, result.Items);
        complete.Status.Should().Be(FileStatus.Valid);
        incomplete.Status.Should().Be(FileStatus.Duplicate);
        incomplete.StatusReason!.Key.Should().Be("reason.mame_set_copy");
    }

    [Fact]
    public async Task TwoSetsOfAMachine_RealSort_ShouldWriteTheCompleteOneWithItsDisk()
    {
        Zip(Path.Combine("A", "area51.zip"), ("junk.bin", Encoding.ASCII.GetBytes("JUNK")));
        var complete = Zip(Path.Combine("B", "area51.zip"), ("area51.rom", Area51));
        Write(Path.Combine("B", "area51", "area51.chd"), ChdTestFile.Create("area51"));

        await _services.Processor.ExecuteAsync(Config(WriteMameDat(), oneGameOneRom: false), isDryRun: false);

        File.ReadAllBytes(Path.Combine(_destination, "area51.zip")).Should().Equal(File.ReadAllBytes(complete));
        File.Exists(Path.Combine(_destination, "area51", "area51.chd")).Should().BeTrue();
        Directory.EnumerateFiles(_destination, "*", SearchOption.AllDirectories)
            .Where(path => !DestinationGuard.IsGuardPath(path))
            .Should().HaveCount(2);
    }

    // =========================================================================
    // Sources on two volumes
    // =========================================================================

    [Fact]
    public void RequiredBytes_ShouldTellTheVolumeOfEachFile()
    {
        // A move renames the file of the volume of the destination, and copies that of another volume
        var destinationVolume = Path.Combine(Path.GetTempPath(), "layout-volume-1");
        var otherVolume = Path.Combine(Path.GetTempPath(), "layout-volume-2");
        ProcessItem File(string folder, long size) => new()
        {
            SourcePath = Path.Combine(folder, "roms", $"Game {size} (USA).sfc"),
            FileSize = size,
            Parsed = _services.NoIntroParser.ParseFilename($"Game {size} (USA).sfc"),
            Status = FileStatus.Valid
        };
        var config = new SortConfig
        {
            SourceDir = Path.Combine(destinationVolume, "roms"),
            DestinationDir = Path.Combine(destinationVolume, "sorted"),
            TransferMode = TransferMode.Move
        };

        DestinationSpace.GetRequiredBytes([File(destinationVolume, 100), File(otherVolume, 2_000)], config, [destinationVolume, otherVolume])
            .Should().Be(2_000);
    }

    // =========================================================================
    // Folders of software lists
    // =========================================================================

    [Fact]
    public void FolderOfAList_ShouldBeTheFirstFolderUnderTheSource()
    {
        var root = Path.Combine(Path.GetTempPath(), "roms");

        SoftwareListIdentifier.ListFolderOf(root, Path.Combine(root, "nes", "smb.zip")).Should().Be("nes");
        SoftwareListIdentifier.ListFolderOf(root, Path.Combine(root, "nes", "hacks", "smb.zip")).Should().Be("nes");

        // A source that is the folder of a list
        var list = Path.Combine(Path.GetTempPath(), "nes");
        SoftwareListIdentifier.ListFolderOf(list, Path.Combine(list, "smb.zip")).Should().Be("nes");

        // Two collections in the subfolders of one source are no lists: their folders are those of the collections
        SoftwareListIdentifier.ListFolderOf(root, Path.Combine(root, "disk1", "nes", "smb.zip")).Should().Be("disk1");
    }
}
