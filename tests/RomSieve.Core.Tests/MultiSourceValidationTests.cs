using System.Diagnostics;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// Checks of a sort of several sources (<see cref="SortConfig.SourceDirs"/>): each source against the destination, the
/// sources against each other (the same folder twice, one inside another with a recursive scan, also through a link or a
/// junction), a missing source, the purge; a refused sort never begins (no journal, nothing written).
/// </summary>
public sealed class MultiSourceValidationTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("en");
    private readonly OperationJournalService _journal;
    private readonly SortProcessorService _processor;

    public MultiSourceValidationTests()
    {
        var crcCache = new CrcCacheService(_temp.GetFilePath(Path.Combine("cache", "crc_cache.json")));
        _journal = new OperationJournalService(_temp.GetFilePath("journals"), _services.ChecksumService, crcCache);
        _processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches, crcCache, _services.PatchLinks, _services.Frontends, _journal);
    }

    public void Dispose() => _temp.Dispose();

    private static string Root(params string[] parts) =>
        Path.Combine([Path.GetTempPath(), "romsieve_sources", .. parts]);

    private static SortConfig Config(IReadOnlyList<string> sources, string destination, bool recursive = true) => new()
    {
        SourceDir = sources[0],
        ExtraSourceDirs = sources.Skip(1).ToList(),
        DestinationDir = destination,
        Recursive = recursive,
        Pattern = "{publisher}/"
    };

    private static void ShouldBe(LocalizedMessage? error, string key, params (string Name, object? Value)[] args)
    {
        error.Should().NotBeNull();
        error.Should().Be(LocalizedMessage.Create(key, args));
    }

    private bool JournalWasOpened => Directory.Exists(_temp.GetFilePath("journals"))
                                     && Directory.EnumerateFileSystemEntries(_temp.GetFilePath("journals")).Any();

    // =========================================================================
    // Each source against the destination
    // =========================================================================

    public static TheoryData<int, string, string> SourceAgainstDestination => new()
    {
        { 1, "same", "dialog.error_same_source_dest_path" },
        { 2, "same", "dialog.error_same_source_dest_path" },
        { 1, "parent", "dialog.error_dest_contains_source_path" },
        { 2, "parent", "dialog.error_dest_contains_source_path" },
        { 1, "inside", "dialog.error_dest_inside_source_path" },
        { 2, "inside", "dialog.error_dest_inside_source_path" }
    };

    [Theory]
    [MemberData(nameof(SourceAgainstDestination))]
    public void EachSource_ShouldBeCheckedAgainstTheDestination_AndNamed(int index, string overlap, string key)
    {
        List<string> sources = [Root("a"), Root("b"), Root("c")];
        var destination = overlap switch
        {
            "same" => sources[index],
            "parent" => Path.GetDirectoryName(sources[index])!,
            _ => Path.Combine(sources[index], "sorted")
        };
        if (overlap == "parent")
        {
            // The parent of the source must not hold the others, which would be found first
            sources[index] = Root("deep", "b");
            destination = Root("deep");
        }

        ShouldBe(SortConfigValidator.GetError(Config(sources, destination), isMameRun: false), key, ("path", sources[index]));
    }

    [Fact]
    public void ADestinationInsideALaterSource_ShouldBeAccepted_WithoutARecursiveScan()
    {
        var sources = new[] { Root("a"), Root("b") };

        SortConfigValidator.GetError(Config(sources, Path.Combine(sources[1], "sorted"), recursive: false), isMameRun: false)
            .Should().BeNull("a top-level scan never enters it");
    }

    [Fact]
    public void OneSource_ShouldKeepTheMessagesOfBefore()
    {
        var source = Root("a");

        ShouldBe(SortConfigValidator.GetError(Config([source], source), isMameRun: false), "dialog.error_same_source_dest");
        SortConfigValidator.GetErrorKey(Config([source], Path.Combine(source, "out")), isMameRun: false).Should().Be("dialog.error_dest_inside_source");
    }

    [Fact]
    public void TheDestination_ShouldBeCheckedBeforeTheSourcesAgainstEachOther()
    {
        var a = Root("a");

        ShouldBe(SortConfigValidator.GetError(Config([a, a, Root("c")], Root("c")), isMameRun: false),
            "dialog.error_same_source_dest_path", ("path", Root("c")));
    }

    // =========================================================================
    // The sources against each other
    // =========================================================================

    [Fact]
    public void TheSameSourceTwice_ShouldBeRefused_WhateverItsSpelling()
    {
        var a = Root("a");
        var spelled = a + Path.DirectorySeparatorChar;

        ShouldBe(SortConfigValidator.GetError(Config([a, Root("b"), spelled], Root("out")), isMameRun: false),
            "dialog.error_same_sources", ("path", spelled));
        ShouldBe(SortConfigValidator.GetSourcesError([a, Root("b"), a], recursive: false), "dialog.error_same_sources", ("path", a));
    }

    [Fact]
    public void ASourceInsideAnother_ShouldBeRefused_WithARecursiveScan_WhicheverComesFirst()
    {
        var outer = Root("roms");
        var inner = Root("roms", "nes");

        ShouldBe(SortConfigValidator.GetSourcesError([Root("x"), outer, inner], recursive: true),
            "dialog.error_source_inside_source", ("path", inner), ("container", outer));
        ShouldBe(SortConfigValidator.GetSourcesError([inner, Root("x"), outer], recursive: true),
            "dialog.error_source_inside_source", ("path", inner), ("container", outer));
        ShouldBe(SortConfigValidator.GetError(Config([outer, inner], Root("out")), isMameRun: false),
            "dialog.error_source_inside_source", ("path", inner), ("container", outer));
    }

    [Fact]
    public void ASourceInsideAnother_ShouldBeAccepted_WithoutARecursiveScan()
    {
        // Each source is only read at its top level: no file is listed twice
        SortConfigValidator.GetSourcesError([Root("roms"), Root("roms", "nes")], recursive: false).Should().BeNull();
        SortConfigValidator.GetError(Config([Root("roms"), Root("roms", "nes")], Root("out"), recursive: false), isMameRun: false).Should().BeNull();
    }

    [Fact]
    public void SourcesWithACommonPrefix_ShouldBeAccepted()
    {
        SortConfigValidator.GetSourcesError([Root("roms"), Root("roms2"), Root("roms-old")], recursive: true).Should().BeNull();
    }

    /// <summary>A link to a folder, or a junction under Windows without the privilege of links; null when neither can be made.</summary>
    private static string? TryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return link;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows())
            {
                return null;
            }
        }

        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        });
        mklink?.WaitForExit();
        return Directory.Exists(link) ? link : null;
    }

    [Fact]
    public void ALinkToAnotherSource_ShouldBeTheSameSource()
    {
        var a = _temp.CreateSubdirectory("a");
        if (TryLink(Path.Combine(_temp.Path, "alias"), a) is not { } alias)
        {
            return;
        }

        ShouldBe(SortConfigValidator.GetSourcesError([a, _temp.CreateSubdirectory("b"), alias], recursive: false),
            "dialog.error_same_sources", ("path", alias));
    }

    [Fact]
    public void ALinkLeadingIntoAnotherSource_ShouldBeASourceInsideIt()
    {
        var roms = _temp.CreateSubdirectory("roms");
        var nes = _temp.CreateSubdirectory(Path.Combine("roms", "nes"));
        if (TryLink(Path.Combine(_temp.Path, "nes-alias"), nes) is not { } alias)
        {
            return;
        }

        ShouldBe(SortConfigValidator.GetSourcesError([roms, alias], recursive: true),
            "dialog.error_source_inside_source", ("path", alias), ("container", roms));
    }

    [Fact]
    public void ADestinationReachingALaterSourceThroughALink_ShouldBeRefused()
    {
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        if (TryLink(Path.Combine(_temp.Path, "out"), b) is not { } destination)
        {
            return;
        }

        ShouldBe(SortConfigValidator.GetError(Config([a, b], destination), isMameRun: false),
            "dialog.error_same_source_dest_path", ("path", b));
    }

    // =========================================================================
    // The same sources, and the source of a file
    // =========================================================================

    [Fact]
    public void AreSameSources_ShouldIgnoreTheOrderAndTheSpelling_NotTheFolders()
    {
        var a = Root("a");
        var b = Root("b");

        SortConfigValidator.AreSameSources([a, b], [b + Path.DirectorySeparatorChar, a]).Should().BeTrue();
        SortConfigValidator.AreSameSources([a, b, " "], [a, b]).Should().BeTrue("an empty field is no source");
        SortConfigValidator.AreSameSources([a, b], [a]).Should().BeFalse();
        SortConfigValidator.AreSameSources([a, b], [a, Root("c")]).Should().BeFalse();
        SortConfigValidator.AreSameSources([a, a], [a, b]).Should().BeFalse();
    }

    [Fact]
    public void SourceOf_ShouldBeTheDeepestSourceHoldingThePath()
    {
        var roms = Root("roms");
        var nes = Root("roms", "nes");
        var other = Root("other");

        SortConfigValidator.SourceOf([roms, other, nes], Path.Combine(nes, "smb.zip")).Should().Be(nes);
        SortConfigValidator.SourceOf([roms, other, nes], Path.Combine(roms, "snes", "smw.zip")).Should().Be(roms);
        SortConfigValidator.SourceOf([roms, other], Path.Combine(other, "x.bin")).Should().Be(other);
        SortConfigValidator.SourceOf([roms, other], Root("elsewhere", "x.bin")).Should().Be(roms, "the first source for a path out of all of them");
    }

    // =========================================================================
    // A missing source
    // =========================================================================

    [Fact]
    public void FindMissingSource_ShouldGiveTheFirstSourceThatDoesNotExist()
    {
        var a = _temp.CreateSubdirectory("a");
        var b = _temp.CreateSubdirectory("b");
        var unplugged = _temp.GetFilePath("unplugged");

        SortConfigValidator.FindMissingSource(Config([a, b], Root("out"))).Should().BeNull();
        SortConfigValidator.FindMissingSource(Config([a, unplugged, b], Root("out"))).Should().Be(unplugged);
        SortConfigValidator.FindMissingSource(Config([a, b, unplugged], Root("out"))).Should().Be(unplugged);
    }

    [Fact]
    public async Task ASortWithAMissingSource_ShouldNotBegin()
    {
        var a = _temp.CreateSubdirectory("a");
        _temp.WriteText(Path.Combine("a", "Game (1990)(Ocean).adf"), "game");
        var b = _temp.CreateSubdirectory("b");
        var unplugged = _temp.GetFilePath("unplugged");
        var destination = _temp.GetFilePath("dst");

        var act = () => _processor.ExecuteAsync(Config([a, b, unplugged], destination), isDryRun: false);

        (await act.Should().ThrowAsync<DirectoryNotFoundException>()).WithMessage($"*{unplugged}*");
        JournalWasOpened.Should().BeFalse();
        Directory.Exists(destination).Should().BeFalse();
    }

    // =========================================================================
    // A refused sort, and the purge
    // =========================================================================

    [Fact]
    public async Task ASortWhoseDestinationIsInsideALaterSource_ShouldNotBegin()
    {
        var a = _temp.CreateSubdirectory("a");
        _temp.WriteText(Path.Combine("a", "Game (1990)(Ocean).adf"), "game");
        var b = _temp.CreateSubdirectory("b");
        var destination = Path.Combine(b, "sorted");

        var act = () => _processor.ExecuteAsync(Config([a, b], destination), isDryRun: false);

        var message = _services.I18n.Format(LocalizedMessage.Create("dialog.error_dest_inside_source_path", ("path", b)));
        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage(message);
        JournalWasOpened.Should().BeFalse();
        Directory.Exists(destination).Should().BeFalse();
    }

    [Fact]
    public async Task APurge_ShouldBeRefused_WhenTheDestinationHoldsALaterSource()
    {
        var a = _temp.CreateSubdirectory("a");
        var destination = _temp.CreateSubdirectory("dst");
        var b = _temp.CreateSubdirectory(Path.Combine("dst", "b"));
        var game = _temp.WriteText(Path.Combine("dst", "b", "Game (1990)(Ocean).adf"), "game");
        var config = Config([a, b], destination, recursive: false);
        config.PurgeDestination = true;
        var executor = new FileTransferExecutor(
            config, isDryRun: false, _services.Organizer, _services.FilterService, _services.I18n,
            _services.OpticalCompanionService, _services.ChecksumService, _services.Patches);

        var (success, error) = await executor.PrepareDestinationAsync();

        success.Should().BeFalse();
        error.Should().Be(_services.I18n.Format(LocalizedMessage.Create("dialog.error_dest_contains_source_path", ("path", b))));
        File.Exists(game).Should().BeTrue();
        Directory.Exists(Path.Combine(destination, DestinationGuard.QuarantineDirectoryName)).Should().BeFalse();
    }
}
