using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Cli.Tests;

/// <summary>
/// The <c>audit</c> command: the report of what the options keep of each game of the catalog alone (a DAT, or a lot of
/// DATs with <c>--dat-only</c> and <c>--dat-recursive</c>), written to a JSON or CSV file, and a summary written even with
/// <c>--quiet</c>; neither the source nor the destination is read. Every run uses a configuration of a temporary directory.
/// </summary>
public sealed class CliAuditTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string GameBoyColor = "Nintendo - Game Boy Color";

    private readonly TempDirectoryFixture _temp = new();
    private readonly string _configPath;
    private readonly string _destination;
    private readonly string _dats;

    public CliAuditTests()
    {
        _configPath = Path.Combine(_temp.CreateSubdirectory("config"), "config.json");
        _destination = Path.Combine(_temp.Path, "destination");
        _dats = _temp.CreateSubdirectory("dats");
        WriteDat("Nintendo - Game Boy (20230414).dat", GameBoy,
            ("Tetris (World) (Rev 1)", "Tetris (World) (Rev 1).gb", "tetris gb"),
            ("Tetris (Japan)", "Tetris (Japan).gb", "tetris gb japan"),
            ("[BIOS] Shared (World)", "[BIOS] Shared (World).bin", "shared bios"));
        WriteDat("Nintendo - Game Boy Color (20230501).dat", GameBoyColor,
            ("Tetris DX (World)", "Tetris DX (World).gbc", "tetris dx"),
            ("[BIOS] Shared (World)", "[BIOS] Shared (World).bin", "shared bios"));
        WriteConfig();
    }

    public void Dispose() => _temp.Dispose();

    private static string Crc(string text) => Crc32.HashToUInt32(Encoding.UTF8.GetBytes(text)).ToString("x8");

    private void WriteDat(string relativePath, string name, params (string Game, string Rom, string Data)[] games) =>
        _temp.WriteText(Path.Combine("dats", relativePath), $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>{name}</name><description>{name}</description><homepage>No-Intro</homepage></header>
            {string.Concat(games.Select(g => $"""  <game name="{g.Game}"><description>{g.Game}</description><rom name="{g.Rom}" size="{Encoding.UTF8.GetByteCount(g.Data)}" crc="{Crc(g.Data)}"/></game>"""))}
            </datafile>
            """);

    private void WriteConfig(Action<SortSettings>? configure = null)
    {
        var settings = new SortSettings
        {
            SourceDir = Path.Combine(_temp.Path, "no-source"),
            DestinationDir = _destination,
            DatFile = _dats,
            OneGameOneRom = true,
            PriorityLanguages = ["en"]
        };
        configure?.Invoke(settings);
        var data = new Dictionary<string, object?>(StringComparer.Ordinal) { ["ui_locale"] = "en" };
        SortSettingsSerializer.Write(settings, data);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(data));
    }

    private sealed record CliResult(int ExitCode, string Output, string Error);

    private async Task<CliResult> RunAsync(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await new CliApplication(output, error, _configPath).RunAsync(args);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Audit_OfALot_ShouldWriteTheReport_AndSummarizeIt()
    {
        var report = Path.Combine(_temp.Path, "audit.json");

        var result = await RunAsync("audit", "-o", report);

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Audit: 2 DATs, 5 games: 4 kept, 1 excluded, 0 duplicates.");
        result.Output.Should().Contain("  reason.1g1r_winner: 4");
        result.Output.Should().Contain("Between the DATs of the lot: 1 shared ROMs; 1 games a sort would put in another DAT, 0 games split between two DATs.");
        result.Output.Should().Contain("No 1G1R anomaly.");
        result.Output.Should().Contain($"Audit report written: {report}");
        result.Output.Should().Contain("[OK]", "the log is written without --quiet");

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report));
        json.RootElement.GetProperty("summary").GetProperty("games").GetInt32().Should().Be(5);
        var bios = json.RootElement.GetProperty("dats").EnumerateArray()
            .Single(d => d.GetProperty("name").GetString() == GameBoyColor)
            .GetProperty("games").EnumerateArray()
            .Single(g => g.GetProperty("game").GetString() == "[BIOS] Shared (World)");
        bios.GetProperty("duplicate").GetString().Should().Be("elsewhere");
        Directory.Exists(_destination).Should().BeFalse("neither the source nor the destination is read");
    }

    [Fact]
    public async Task QuietCsvAudit_ShouldStillWriteTheSummary()
    {
        var report = Path.Combine(_temp.Path, "audit.csv");

        var result = await RunAsync("audit", "--output", report, "--quiet");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Audit: 2 DATs, 5 games");
        result.Output.Should().Contain($"Audit report written: {report}");
        result.Output.Should().NotContain("[OK]");
        (await File.ReadAllLinesAsync(report)).Should().HaveCount(1 + 5);
    }

    [Fact]
    public async Task DatOnly_ShouldAuditTheDatsNamedAlone()
    {
        var report = Path.Combine(_temp.Path, "audit.json");

        var result = await RunAsync("audit", "-o", report, "--dat-only", GameBoyColor.ToUpperInvariant());

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Audit: 1 DATs, 2 games");
        result.Output.Should().Contain("Between the DATs of the lot: 0 shared ROMs", "the DATs left out are not read");
    }

    [Fact]
    public async Task DatOnly_OfADatTheLotDoesNotHave_ShouldBeRefused()
    {
        var report = Path.Combine(_temp.Path, "audit.json");

        var result = await RunAsync("audit", "-o", report, "--dat-only", "Sega - Mega Drive");

        result.ExitCode.Should().Be(ExitCodes.InvalidArguments);
        result.Error.Should().Contain(GameBoy);
        File.Exists(report).Should().BeFalse();
    }

    [Fact]
    public async Task SingleDat_ShouldNotSpeakOfOtherDats()
    {
        var report = Path.Combine(_temp.Path, "audit.json");

        var result = await RunAsync("audit", "-o", report, "--dat", Path.Combine(_dats, "Nintendo - Game Boy (20230414).dat"));

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Audit: 1 DATs, 3 games: 2 kept, 1 excluded");
        result.Output.Should().NotContain("Between the DATs of the lot");
    }

    [Theory]
    [InlineData(true, "1G1R does not act with these options (it needs a priority language or country)")]
    [InlineData(false, "1G1R is turned off")]
    public async Task Without1G1RActing_ShouldSayWhyTheWinnersAreNotChecked(bool isOn, string expected)
    {
        WriteConfig(s => (s.OneGameOneRom, s.PriorityLanguages) = (isOn, isOn ? [] : s.PriorityLanguages));
        var report = Path.Combine(_temp.Path, "audit.json");

        var result = await RunAsync("audit", "-o", report);

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain(expected);
        result.Output.Should().NotContain("No 1G1R anomaly.");
    }

    [Theory]
    [InlineData("audit.txt")]
    [InlineData("audit.xml")]
    public async Task ReportOfAnotherFormat_ShouldBeRefusedBeforeAnythingIsRead(string name)
    {
        var report = Path.Combine(_temp.Path, name);

        var result = await RunAsync("audit", "-o", report, "--dat", Path.Combine(_temp.Path, "missing.dat"));

        result.ExitCode.Should().Be(ExitCodes.InvalidArguments, "the format is checked before the DAT");
        result.Error.Should().Contain(".json or .csv");
        File.Exists(report).Should().BeFalse();
    }

    [Fact]
    public async Task WithoutDat_ShouldBeRefused()
    {
        WriteConfig(s => s.DatFile = string.Empty);

        var result = await RunAsync("audit", "-o", Path.Combine(_temp.Path, "audit.json"));

        result.ExitCode.Should().Be(ExitCodes.InvalidConfiguration);
    }

    [Fact]
    public async Task DatNotFound_ShouldBeRefused()
    {
        var result = await RunAsync("audit", "-o", Path.Combine(_temp.Path, "audit.json"), "--dat", Path.Combine(_temp.Path, "missing.dat"));

        result.ExitCode.Should().Be(ExitCodes.InvalidConfiguration);
    }

    [Fact]
    public async Task ReportThatCannotBeWritten_ShouldFailWithoutFile()
    {
        var report = Path.Combine(_temp.Path, "missing-folder", "audit.json");

        var result = await RunAsync("audit", "-o", report);

        result.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        result.Error.Should().Contain(report);
        File.Exists(report).Should().BeFalse();
    }

    [Fact]
    public async Task WithoutOutput_ShouldBeRefused()
    {
        var result = await RunAsync("audit");

        result.ExitCode.Should().Be(ExitCodes.InvalidArguments);
    }

    [Fact]
    public async Task Help_ShouldListTheAuditCommand()
    {
        var result = await RunAsync("--help");

        result.Output.Should().Contain("audit");
    }
}
