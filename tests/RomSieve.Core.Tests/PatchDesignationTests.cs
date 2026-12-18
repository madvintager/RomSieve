using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// A patch that does not designate its ROM (<see cref="PatchHeader.DesignatesItsRom"/>), whatever its format: whether it
/// can be given a ROM, unapplied, applied or set aside (<c>CanBeGivenARom</c>); what a format may tell of the source it
/// needs, through a patch service that adds it to the header of an IPS (<see cref="PatchHeader.MinSourceSize"/>, too small
/// a ROM never its origin nor proposed; <see cref="PatchHeader.SourceName"/>, the ROM of that name proposed first); and the
/// CRC32 of the readmes of real patches (<c>Fixtures/Patches</c>), a heading followed by a line per release included.
/// </summary>
public sealed class PatchDesignationTests : IDisposable
{
    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly string _src;
    private readonly string _dst;
    private readonly string _patches;

    private static readonly byte[] Japan = Data(1, 4096);
    private static readonly byte[] Usa = Data(2, 5000);

    public PatchDesignationTests()
    {
        _src = _temp.CreateSubdirectory("src");
        _dst = _temp.CreateSubdirectory("dst");
        _patches = _temp.CreateSubdirectory("patches");
    }

    public void Dispose() => _temp.Dispose();

    private static byte[] Data(int seed, int size)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    private static byte[] Translate(byte[] data)
    {
        var translated = data.Concat(Ascii("English")).ToArray();
        translated[10] ^= 0x55;
        return translated;
    }

    private string WriteJapanAndUsa()
    {
        _temp.WriteBytes("src/Game (Japan).sfc", Japan);
        _temp.WriteBytes("src/Game (USA).sfc", Usa);
        return _temp.WriteText(
            "dat/snes.dat",
            $"""
            <?xml version="1.0"?><datafile><header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            <game name="Game (Japan)"><description>Game (Japan)</description><rom name="Game (Japan).sfc" size="{Japan.Length}" crc="{Crc(Japan):x8}"/></game>
            <game name="Game (USA)"><description>Game (USA)</description><rom name="Game (USA).sfc" size="{Usa.Length}" crc="{Crc(Usa):x8}"/></game></datafile>
            """);
    }

    private SortConfig Config(string dat) => new()
    {
        SourceDir = _src,
        DestinationDir = _dst,
        NamingConvention = NamingConvention.NoIntro,
        DatFile = dat,
        PatchDir = _patches
    };

    private Task<SortExecutionResult> SimulateAsync(string dat) => _services.Processor.ExecuteAsync(Config(dat), isDryRun: true);

    private async Task ChooseAsync(byte[] patch, PatchLink link) =>
        (await _services.PatchLinks.UpdateAsync([new(new(PatchKey.Of(patch), link.PatchName), link)], (_, _) => { })).Should().BeTrue();

    /// <summary>
    /// The patch service of RomSieve, whose header of an IPS also tells what a format may: the smallest source and the
    /// name of the file the patch was made from.
    /// </summary>
    private sealed class TellingPatchService(long? minSourceSize, string? sourceName) : IPatchService
    {
        private readonly PatchService _inner = new();

        public PatchFormat? DetectFormat(string fileName, ReadOnlySpan<byte> start) => _inner.DetectFormat(fileName, start);

        public Task<byte[]> ReadPatchAsync(Stream stream, CancellationToken cancellationToken = default) =>
            _inner.ReadPatchAsync(stream, cancellationToken);

        public PatchHeader ReadHeader(ReadOnlySpan<byte> patch) => Tell(_inner.ReadHeader(patch));

        public async Task<PatchHeader> ReadHeaderAsync(Stream patch, CancellationToken cancellationToken = default) =>
            Tell(await _inner.ReadHeaderAsync(patch, cancellationToken));

        private PatchHeader Tell(PatchHeader header) =>
            header.DesignatesItsRom ? header : header with { MinSourceSize = minSourceSize, SourceName = sourceName };

        public Task<PatchResult> ApplyAsync(
            ReadOnlyMemory<byte> patch,
            Stream source,
            long sourceOffset,
            long sourceLength,
            Stream target,
            CancellationToken cancellationToken = default) =>
            _inner.ApplyAsync(patch, source, sourceOffset, sourceLength, target, cancellationToken);

        public Task<PatchResult> ApplyAsync(
            Stream patch,
            Stream source,
            long sourceOffset,
            long sourceLength,
            Stream target,
            CancellationToken cancellationToken = default) =>
            _inner.ApplyAsync(patch, source, sourceOffset, sourceLength, target, cancellationToken);
    }

    /// <summary>A simulation with the services of the tests, but <paramref name="patches"/>.</summary>
    private Task<SortExecutionResult> SimulateWithAsync(IPatchService patches, string dat) =>
        new SortProcessorService(
            _services.ChecksumService,
            _services.DatService,
            _services.NoIntroParser,
            _services.FilterService,
            _services.Organizer,
            _services.I18n,
            _services.OpticalCompanionService,
            _services.MameParser,
            patches,
            _services.CrcCache,
            _services.PatchLinks,
            _services.Frontends).ExecuteAsync(Config(dat), isDryRun: true);

    // =========================================================================
    // Whether a ROM can be given
    // =========================================================================

    [Fact]
    public void AHeader_ShouldDesignateItsRom_OnlyWhenItRecordsTheCrcOfItsSource()
    {
        new PatchHeader(PatchFormat.Ips).DesignatesItsRom.Should().BeFalse();
        new PatchHeader(PatchFormat.Bps) { SourceCrc32 = 1, SourceSize = 10 }.DesignatesItsRom.Should().BeTrue();
        new PatchService().ReadHeader(Ups(Japan, Translate(Japan))).DesignatesItsRom.Should().BeTrue();
        new PatchService().ReadHeader(IpsDiff(Japan, Translate(Japan), ips32: true)).DesignatesItsRom.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, null, 100, true)]
    [InlineData(100L, null, 100, true)]
    [InlineData(100L, null, 101, false)]
    [InlineData(null, 100L, 100, true)]
    [InlineData(null, 100L, 5000, true)]
    [InlineData(null, 100L, 99, false)]
    public void FitsSource_ShouldFollowTheSizeOrTheMinimumOfTheHeader(long? size, long? minimum, long source, bool fits)
    {
        new PatchHeader(PatchFormat.Ips) { SourceSize = size, MinSourceSize = minimum }.FitsSource(source).Should().Be(fits);
    }

    [Fact]
    public async Task EveryPatch_ShouldSayWhetherItCanBeGivenARom()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Hack.ips", IpsDiff(Japan, Translate(Japan)));
        _temp.WriteBytes("patches/Orphan.bps", BpsLinear(Data(9, 64), Data(10, 64)));
        _temp.WriteBytes("patches/Game.aps", [.. Ascii("APS10"), 1, 2, 3]);
        _temp.WriteBytes("patches/Damaged.ips", [.. Ascii("PATCH"), 0, 0, 1]);
        _temp.WriteBytes($"patches/Named [{Crc(Usa):x8}].ips", IpsDiff(Usa, Translate(Usa)));
        _temp.WriteBytes("patches/Game (Japan) (T-En).bps", BpsLinear(Japan, Translate(Japan)));
        var ignoredIps = IpsDiff(Usa, [.. Usa, .. Ascii("Aside")]);
        var ignoredBps = BpsLinear(Usa, [.. Usa, .. Ascii("Aside")]);
        _temp.WriteBytes("patches/Aside.ips", ignoredIps);
        _temp.WriteBytes("patches/Aside.bps", ignoredBps);
        await ChooseAsync(ignoredIps, PatchLink.Ignore("Aside.ips"));
        await ChooseAsync(ignoredBps, PatchLink.Ignore("Aside.bps"));

        var result = await SimulateAsync(dat);

        UnappliedPatch Unapplied(string name) => result.UnappliedPatches.Single(u => u.File.DisplayName == name);
        Unapplied("Hack.ips").CanBeGivenARom.Should().BeTrue("an IPS does not designate its ROM");
        Unapplied("Orphan.bps").CanBeGivenARom.Should().BeFalse("a BPS designates its own");
        Unapplied("Game.aps").CanBeGivenARom.Should().BeFalse("RomSieve does not apply it");
        Unapplied("Damaged.ips").CanBeGivenARom.Should().BeFalse("it cannot be read");
        Unapplied("Damaged.ips").Key.Should().NotBeNull();

        PatchedVersion Applied(string name) => result.Items.Select(it => it.Patch).OfType<PatchedVersion>().Single(p => p.File.DisplayName == name);
        Applied($"Named [{Crc(Usa):x8}].ips").CanBeGivenARom.Should().BeTrue();
        Applied("Game (Japan) (T-En).bps").CanBeGivenARom.Should().BeFalse();

        result.IgnoredPatches.Single(i => i.File.DisplayName == "Aside.ips").CanBeGivenARom.Should().BeTrue();
        result.IgnoredPatches.Single(i => i.File.DisplayName == "Aside.bps").CanBeGivenARom.Should().BeFalse();
    }

    // =========================================================================
    // What a format tells of its source
    // =========================================================================

    [Fact]
    public async Task ARomSmallerThanTheSourceThePatchNeeds_ShouldNeverBeItsOrigin()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/Hack [{Crc(Usa):x8}].ips", IpsDiff(Usa, Translate(Usa)));

        var refused = await SimulateWithAsync(new TellingPatchService(Usa.Length + 1, null), dat);

        refused.Items.Should().NotContain(it => it.Patch != null);
        var reason = refused.UnappliedPatches.Should().ContainSingle().Which.Reason;
        reason.Key.Should().Be("reason.patch_source_too_small");
        reason.Args["size"].Should().Be((long)Usa.Length + 1);
        reason.Args["crc"].Should().Be($"{Crc(Usa):x8}");

        var applied = await SimulateWithAsync(new TellingPatchService(Usa.Length, null), dat);
        applied.Items.Should().ContainSingle(it => it.Patch != null).Which.Patch!.Origin.DisplayName.Should().Be("Game (USA).sfc");
    }

    [Fact]
    public async Task ARomTheUserChose_ShouldBeRefusedTooWhenSmallerThanTheSourceThePatchNeeds()
    {
        var dat = WriteJapanAndUsa();
        var patch = IpsDiff(Japan, Translate(Japan));
        _temp.WriteBytes("patches/Hack.ips", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("Hack.ips", Crc(Japan), "Game (Japan).sfc"));

        var result = await SimulateWithAsync(new TellingPatchService(Japan.Length + 1, null), dat);

        result.UnappliedPatches.Should().ContainSingle().Which.Reason.Key.Should().Be("reason.patch_source_too_small");
    }

    [Fact]
    public async Task TheFileThePatchWasMadeFrom_ShouldBeProposedFirst()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game (Japan) (T-En).ips", IpsDiff(Japan, Translate(Japan)));
        _temp.WriteBytes("patches/Unrelated hack.ips", IpsDiff(Usa, Translate(Usa)));

        var result = await SimulateWithAsync(new TellingPatchService(null, "game (usa).SFC"), dat);

        result.Items.Should().NotContain(it => it.Patch != null, "a suggestion is never applied");
        var named = result.UnappliedPatches.Single(u => u.File.DisplayName == "Game (Japan) (T-En).ips").Suggestions;
        named.Select(s => s.Origin.DisplayName).Should().Equal("Game (USA).sfc", "Game (Japan).sfc");
        named.Select(s => s.Reason!.Key).Should().Equal("patches.why_source_name", "patches.why_name");
        named[0].Crc32.Should().Be(Crc(Usa));
        var unrelated = result.UnappliedPatches.Single(u => u.File.DisplayName == "Unrelated hack.ips").Suggestions;
        unrelated.Should().ContainSingle().Which.Origin.DisplayName.Should().Be("Game (USA).sfc", "only the name it records designates it");
    }

    [Fact]
    public async Task ARomSmallerThanTheSourceThePatchNeeds_ShouldNeverBeProposed()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game (T-En).ips", IpsDiff(Japan, Translate(Japan)));

        var all = await SimulateWithAsync(new TellingPatchService(null, null), dat);
        all.UnappliedPatches.Should().ContainSingle().Which.Suggestions.Should().HaveCount(2, "both ROMs have the title of the patch");

        var result = await SimulateWithAsync(new TellingPatchService(Japan.Length + 1, "Game (Japan).sfc"), dat);

        result.UnappliedPatches.Should().ContainSingle().Which.Suggestions.Select(s => s.Origin.DisplayName)
            .Should().Equal(["Game (USA).sfc"], "the Japanese ROM is too small, even named as the source of the patch");
    }

    [Fact]
    public async Task APatchThatDesignatesItsRom_ShouldNeverBeToldMore()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game (Japan) (T-En).bps", BpsLinear(Japan, Translate(Japan)));

        var result = await SimulateWithAsync(new TellingPatchService(Usa.Length * 2, "Game (USA).sfc"), dat);

        result.Items.Should().ContainSingle(it => it.Patch != null).Which.Patch!.Origin.DisplayName.Should().Be("Game (Japan).sfc");
    }

    // =========================================================================
    // The CRC32 of a readme
    // =========================================================================

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Patches", name));

    public static TheoryData<string, uint[]> RealReadmes => new()
    {
        { "eternal-eyes-es.txt", [0x6FE7E707] },
        { "mmx4-touhou-metal.txt", [0x84774766] },
        { "twilight-syndrome-es.txt", [0xfcebc5c7, 0x75e3b19f, 0x6a7ff0b2, 0xbd60c9a4, 0x56ca4bc9] },
        { "mana-khemia-fr.txt", [0xB01D3440, 0x4A17DD8A, 0x7C73292D, 0xC1FE2DC9] },
        { "rmex-romhacking.txt", [0x5E268761] }
    };

    [Theory]
    [MemberData(nameof(RealReadmes))]
    public void NoteCrcs_ShouldReadEveryFormOfTheRealReadmes(string fixture, uint[] expected)
    {
        PatchMatcher.NoteCrcs(Fixture(fixture)).Distinct().Should().Equal(expected);
    }

    [Theory]
    [InlineData("CRC32 :\nUSA : 11111111\nEurope : 22222222\nEnd", new uint[] { 0x11111111, 0x22222222 })]
    [InlineData("CRC32 de l'ISO :\r\n\r\nVersion US : 11111111\r\n", new uint[] { 0x11111111 })]
    [InlineData("CRC:\n\n\nUSA : 11111111", new uint[] { 0x11111111 })] // two empty lines
    [InlineData("CRC:\n\n\n\nUSA : 11111111", new uint[0])] // three
    [InlineData("CRC:\nUSA : 11111111\n\nCredits 22222222", new uint[] { 0x11111111 })] // the block ends at the first line without one
    [InlineData("Check the CRC of your ROM\nUSA : 11111111", new uint[0])] // a sentence, not a heading
    [InlineData("CRC32: 11111111\nUSA : 22222222", new uint[] { 0x11111111 })] // a line that gives one is no heading
    public void NoteCrcs_ShouldReadTheLinesUnderAHeading(string text, uint[] expected)
    {
        PatchMatcher.NoteCrcs(text).Should().Equal(expected);
    }

    [Fact]
    public async Task AReadmeThatListsItsCrcUnderAHeading_ShouldDesignateTheRom()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game FR/Patch.ips", IpsDiff(Usa, Translate(Usa)));
        _temp.WriteText("patches/Game FR/Lisez-moi.txt", $"CRC32 de l'ISO :\n\nVersion US : {Crc(Usa):X8}\nVersion FR : 7C73292D\n");

        var result = await SimulateAsync(dat);

        var version = result.Items.Should().ContainSingle(it => it.Patch != null).Which.Patch!;
        version.Origin.DisplayName.Should().Be("Game (USA).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.Notes);
    }
}
