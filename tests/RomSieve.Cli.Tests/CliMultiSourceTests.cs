using System.Text.Json;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Cli.Tests;

/// <summary>
/// Several sources on the command line: <c>--source</c> repeated replaces all the sources of the configuration, in
/// their order; the sources of the configuration (<c>extra_source_dirs</c>) without it; the summary names them, even with
/// <c>--quiet</c>; a missing source, or a source inside another, is refused (code 3) for <c>run</c> and <c>patches</c>;
/// <c>undo</c> shows the sources of the sort and puts each moved file back in its source.
/// </summary>
public sealed class CliMultiSourceTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly string _configPath;
    private readonly string _a;
    private readonly string _b;
    private readonly string _c;
    private readonly string _destination;

    public CliMultiSourceTests()
    {
        _configPath = Path.Combine(_temp.CreateSubdirectory("config"), "config.json");
        _a = _temp.CreateSubdirectory("a");
        _b = _temp.CreateSubdirectory("b");
        _c = _temp.CreateSubdirectory("c");
        _temp.WriteText(Path.Combine("a", "Game A (1990)(Ocean).adf"), "AAAA");
        _temp.WriteText(Path.Combine("b", "sub", "Game B (1991)(Ocean).adf"), "BBBBBB");
        _temp.WriteText(Path.Combine("c", "Game C (1992)(Ocean).adf"), "CCCCCCCC");
        _destination = Path.Combine(_temp.Path, "dst");
        WriteConfig();
    }

    public void Dispose() => _temp.Dispose();

    private void WriteConfig(Action<SortSettings>? configure = null)
    {
        var settings = new SortSettings { SourceDir = _a, DestinationDir = _destination, Pattern = "{publisher}" };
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

    private static string SourcesLine(params string[] sources) =>
        $"Sources sorted together, in this order: {string.Join(", ", sources)}.";

    [Fact]
    public async Task RepeatedSources_ShouldBeSortedTogether_AndNamedBySummaryEvenQuiet()
    {
        var result = await RunAsync("run", "--source", _a, "--source", _b, "--quiet");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Summary: 2 files scanned, 2 kept");
        result.Output.Should().Contain(SourcesLine(_a, _b));
        Directory.Exists(_destination).Should().BeFalse("a simulation writes nothing");
    }

    [Fact]
    public async Task RepeatedSources_ShouldReplaceAllTheSourcesOfTheConfiguration()
    {
        WriteConfig(s => s.ExtraSourceDirs = [_b, _c]);

        var configured = await RunAsync("run", "--quiet");
        var given = await RunAsync("run", "--source", _c, "--quiet");

        configured.Output.Should().Contain("Summary: 3 files scanned").And.Contain(SourcesLine(_a, _b, _c));
        given.Output.Should().Contain("Summary: 1 files scanned").And.NotContain("Sources sorted together");
    }

    [Fact]
    public async Task AMissingSource_ShouldBeRefused_NamingIt()
    {
        var unplugged = Path.Combine(_temp.Path, "unplugged");

        var run = await RunAsync("run", "--source", _a, "--source", unplugged);
        var patchDir = _temp.CreateSubdirectory("patches");
        var dat = _temp.WriteText("snes.dat", """
            <?xml version="1.0"?>
            <datafile><header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            <game name="Game (USA)"><rom name="Game (USA).sfc" size="4" crc="12345678"/></game></datafile>
            """);
        var patches = await RunAsync("patches", "--source", _a, "--source", unplugged, "--patches", patchDir, "--dat", dat);

        run.ExitCode.Should().Be(ExitCodes.InvalidConfiguration);
        run.Error.Should().Contain(unplugged);
        patches.ExitCode.Should().Be(ExitCodes.InvalidConfiguration);
        patches.Error.Should().Contain(unplugged);
    }

    [Fact]
    public async Task ASourceInsideAnother_ShouldBeRefused()
    {
        var result = await RunAsync("run", "--source", _b, "--source", Path.Combine(_b, "sub"));

        result.ExitCode.Should().Be(ExitCodes.InvalidConfiguration);
        result.Error.Should().Contain($"The source {Path.Combine(_b, "sub")} is inside the source {_b}");
    }

    [Fact]
    public async Task AMoveFromTwoSources_ShouldBeUndone_ShowingTheSources()
    {
        var sorted = await RunAsync("run", "--source", _a, "--source", _b, "--mode", "move", "--execute");
        sorted.ExitCode.Should().Be(ExitCodes.Success, sorted.Error);
        File.Exists(Path.Combine(_a, "Game A (1990)(Ocean).adf")).Should().BeFalse();
        File.Exists(Path.Combine(_b, "sub", "Game B (1991)(Ocean).adf")).Should().BeFalse();

        var shown = await RunAsync("undo");
        shown.ExitCode.Should().Be(ExitCodes.ConfirmationRequired);
        shown.Output.Should().Contain($"from {_a}, {_b} to {_destination}");

        var undone = await RunAsync("undo", "--yes");
        undone.ExitCode.Should().Be(ExitCodes.Success, undone.Error);
        File.ReadAllText(Path.Combine(_a, "Game A (1990)(Ocean).adf")).Should().Be("AAAA");
        File.ReadAllText(Path.Combine(_b, "sub", "Game B (1991)(Ocean).adf")).Should().Be("BBBBBB");
    }
}
