using System.IO.Hashing;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Cli.Tests;

/// <summary>
/// The <c>retroachievements</c> command: <c>status</c> without the network, <c>update</c> with the key of the environment
/// or of the file, the systems of the No-Intro DATs of the configuration or all of them, the rules of the service (24
/// hours, wait the server asked for) and the exit codes; and the summary of <c>run</c> with the RetroAchievements data.
/// A fake handler answers the requests: no test reaches the network, and the cache lives next to the temporary
/// configuration.
/// </summary>
public sealed class CliRetroAchievementsTests : IDisposable
{
    private const string Key = "cli-test-key-0123456789";
    private const string OtherKey = "cli-file-key-9876543210";
    private const int GameBoy = 4;
    private const int GameBoyAdvance = 5;
    private const string RomName = "Tetris (World).gb";

    private static readonly byte[] RomData = Encoding.ASCII.GetBytes("TETRIS GB DATA");

    private readonly TempDirectoryFixture _temp = new();
    private readonly string _configPath;
    private readonly string _source;
    private readonly FakeApi _api = new();
    private readonly Dictionary<string, string?> _environment = [];

    public CliRetroAchievementsTests()
    {
        _configPath = Path.Combine(_temp.CreateSubdirectory("config"), "config.json");
        _source = _temp.CreateSubdirectory("source");
        File.WriteAllBytes(Path.Combine(_source, RomName), RomData);
    }

    public void Dispose() => _temp.Dispose();

    private sealed record CliResult(int ExitCode, string Output, string Error);

    /// <summary>Answers each system with what the test gave it, and records the requests.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private readonly Dictionary<int, Func<HttpResponseMessage>> _answers = [];

        public List<Uri> Requests { get; } = [];

        public Action? OnRequest { get; set; }

        public void Answer(int system, Func<HttpResponseMessage> answer) => _answers[system] = answer;

        public IEnumerable<int> AskedSystems => Requests.Select(uri => int.Parse(
            System.Web.HttpUtility.ParseQueryString(uri.Query)["i"]!, System.Globalization.CultureInfo.InvariantCulture));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            OnRequest?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            var system = AskedSystems.Last();
            return Task.FromResult(_answers.TryGetValue(system, out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static HttpResponseMessage Games(params (int Id, string Title, string Hash)[] games) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(games.Select(g => new Dictionary<string, object>
                {
                    ["Title"] = g.Title,
                    ["ID"] = g.Id,
                    ["ConsoleID"] = GameBoy,
                    ["NumAchievements"] = 30,
                    ["Points"] = 250,
                    ["DateModified"] = "2026-01-01 00:00:00",
                    ["Hashes"] = new[] { g.Hash }
                })),
                Encoding.UTF8,
                "application/json")
        };

    private static HttpResponseMessage Status(HttpStatusCode status) =>
        new(status) { Content = new StringContent("""{"message":"Unauthenticated."}""", Encoding.UTF8, "application/json") };

    private static string Md5(byte[] data) => Convert.ToHexStringLower(MD5.HashData(data));

    private async Task<CliResult> RunAsync(params string[] args) => await RunAsync(CancellationToken.None, args);

    private async Task<CliResult> RunAsync(CancellationToken cancellationToken, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var cli = new CliApplication(output, error, _configPath)
        {
            RetroAchievementsHandler = _api,
            ReadEnvironmentVariable = name => _environment.GetValueOrDefault(name)
        };
        var exitCode = await cli.RunAsync(args, cancellationToken);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    private void WriteConfig(Action<SortSettings>? configure = null)
    {
        var settings = new SortSettings { SourceDir = _source, DestinationDir = Path.Combine(_temp.Path, "destination") };
        configure?.Invoke(settings);
        var data = new Dictionary<string, object?>(StringComparer.Ordinal) { ["ui_locale"] = "en" };
        SortSettingsSerializer.Write(settings, data);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(data));
    }

    private string WriteDat(string fileName, string name, string homepage = "No-Intro", string? folder = null)
    {
        var crc = Crc32.HashToUInt32(RomData).ToString("x8");
        return _temp.WriteText(folder is null ? fileName : Path.Combine(folder, fileName), $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>{name}</name><description>{name}</description><homepage>{homepage}</homepage></header>
              <game name="Tetris (World)"><description>Tetris (World)</description><rom name="{RomName}" size="{RomData.Length}" crc="{crc}"/></game>
            </datafile>
            """);
    }

    private void WithGameBoyDat() => WriteConfig(s => s.DatFile = WriteDat("gb.dat", "Nintendo - Game Boy"));

    private void SaveKeyInFile(string key) =>
        new RetroAchievementsService(
                Path.Combine(_temp.Path, "unused_cache.json"),
                RetroAchievementsService.KeyPathNextTo(_configPath),
                new HttpClient(_api, disposeHandler: false),
                new FrontendPlatformService(),
                TimeProvider.System)
            .SaveApiKey(key);

    // =========================================================================
    // update
    // =========================================================================

    [Fact]
    public async Task Update_WithoutKey_ShouldExitWith3_AndAskNothing()
    {
        WithGameBoyDat();

        var result = await RunAsync("retroachievements", "update");

        result.ExitCode.Should().Be(3, result.Error);
        result.Error.Should().Contain("ROMSIEVE_RA_API_KEY").And.Contain(RetroAchievementsService.KeyFileName);
        _api.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Update_ShouldDownloadTheSystemOfTheNoIntroDat_ThenFindItUpToDate()
    {
        WithGameBoyDat();
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        _api.Answer(GameBoy, () => Games((1, "Tetris", Md5(RomData))));

        var result = await RunAsync("retroachievements", "update");

        result.ExitCode.Should().Be(0, result.Error);
        _api.AskedSystems.Should().Equal(GameBoy);
        _api.Requests[0].Query.Should().Contain("y=" + Key);
        result.Output.Should().Contain("Systems asked for: Nintendo - Game Boy")
            .And.Contain("Downloading Nintendo - Game Boy (1 of 1)...")
            .And.Contain("Nintendo - Game Boy: 1 game, downloaded")
            .And.Contain("Update finished: 1 system downloaded, 0 already up to date.");
        (result.Output + result.Error).Should().NotContain(Key);

        // Again within 24 hours: nothing asked, and no error for a script that runs it before each sort
        var again = await RunAsync("retroachievements", "update");

        again.ExitCode.Should().Be(0, again.Error);
        _api.Requests.Should().HaveCount(1);
        again.Output.Should().Contain("Nintendo - Game Boy: already up to date (data from ")
            .And.Contain("Update finished: 0 systems downloaded, 1 already up to date.");
    }

    [Fact]
    public async Task Update_ShouldTakeTheKeyOfTheFile_UnlessTheEnvironmentGivesOne()
    {
        WithGameBoyDat();
        SaveKeyInFile(OtherKey);
        _api.Answer(GameBoy, () => Games((1, "Tetris", Md5(RomData))));

        var status = await RunAsync("retroachievements", "status");
        status.Output.Should().Contain("API key: " + RetroAchievementsService.KeyPathNextTo(_configPath)).And.NotContain(OtherKey);

        (await RunAsync("retroachievements", "update")).ExitCode.Should().Be(0);
        _api.Requests.Should().ContainSingle().Which.Query.Should().Contain("y=" + OtherKey);

        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        status = await RunAsync("retroachievements", "status");
        status.Output.Should().Contain("API key: environment variable ROMSIEVE_RA_API_KEY");
    }

    [Fact]
    public async Task Update_WithoutNoIntroDat_ShouldExitWith3()
    {
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        WriteConfig(s => s.DatFile = WriteDat("gb_tosec.dat", "Nintendo Game Boy - Games", homepage: "TOSEC"));

        var result = await RunAsync("retroachievements", "update");

        result.ExitCode.Should().Be(3, result.Error);
        result.Error.Should().Contain("--all-systems");
        _api.Requests.Should().BeEmpty();

        WriteConfig();
        (await RunAsync("retroachievements", "update")).ExitCode.Should().Be(3, "there is no DAT at all");
    }

    [Fact]
    public async Task Update_OfALot_ShouldAskTheSystemsOfTheDatsKept()
    {
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        var lot = _temp.CreateSubdirectory("dats");
        WriteDat("gb.dat", "Nintendo - Game Boy", folder: "dats");
        WriteDat("gba.dat", "Nintendo - Game Boy Advance", folder: "dats");
        WriteConfig(s => s.DatFile = lot);
        _api.Answer(GameBoy, () => Games((1, "Tetris", Md5(RomData))));

        var result = await RunAsync("retroachievements", "update", "--dat-only", "Nintendo - Game Boy");

        result.ExitCode.Should().Be(0, result.Error);
        _api.AskedSystems.Should().Equal(GameBoy);
    }

    [Fact]
    public async Task Update_AllSystems_Cancelled_ShouldAskEverySystemAndExitWith5()
    {
        WithGameBoyDat();
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        using var cancellation = new CancellationTokenSource();
        _api.OnRequest = cancellation.Cancel;

        var result = await RunAsync(cancellation.Token, "retroachievements", "update", "--all-systems");

        result.ExitCode.Should().Be(5, result.Output + result.Error);
        _api.Requests.Should().HaveCount(1, "the first request is the last one");
        var supported = new RetroAchievementsService(
            Path.Combine(_temp.Path, "unused_cache.json"), Path.Combine(_temp.Path, "unused_key.json"),
            new HttpClient(_api, disposeHandler: false), new FrontendPlatformService(), TimeProvider.System).SupportedSystems;
        supported.Count.Should().BeGreaterThan(2);
        result.Output.Should().Contain($"(1 of {supported.Count})");
        result.Error.Should().Contain("Update stopped: the systems already downloaded are kept.");
    }

    [Fact]
    public async Task Update_WithARefusedKey_ShouldExitWith4()
    {
        WithGameBoyDat();
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        _api.Answer(GameBoy, () => Status(HttpStatusCode.Unauthorized));

        var result = await RunAsync("--quiet", "retroachievements", "update");

        result.ExitCode.Should().Be(4);
        result.Error.Should().Contain("RetroAchievements refused the key");
        result.Output.Should().Contain("Nintendo - Game Boy: failed (HTTP 401)", "a system that failed is said even quiet");
        (result.Output + result.Error).Should().NotContain(Key);
    }

    [Fact]
    public async Task Update_AfterTheServerAskedToWait_ShouldBeRefusedUntilItsDate()
    {
        WithGameBoyDat();
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        _api.Answer(GameBoy, () =>
        {
            var answer = Status(HttpStatusCode.TooManyRequests);
            answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(30));
            return answer;
        });

        var first = await RunAsync("retroachievements", "update");
        first.ExitCode.Should().Be(4);
        first.Error.Should().Contain("RetroAchievements asks to wait: try again after ");

        var second = await RunAsync("retroachievements", "update");
        second.ExitCode.Should().Be(4);
        _api.Requests.Should().HaveCount(1, "nothing is asked before the date the server gave");

        var status = await RunAsync("retroachievements", "status");
        status.ExitCode.Should().Be(0);
        status.Output.Should().Contain("RetroAchievements asked to wait: no update before ");
    }

    // =========================================================================
    // status
    // =========================================================================

    [Fact]
    public async Task Status_WithoutData_ShouldSaySoWithoutReachingTheNetwork()
    {
        var result = await RunAsync("retroachievements", "status");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Contain("API key: none").And.Contain("No RetroAchievements data downloaded");
        _api.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Status_AfterAnUpdate_ShouldListEachSystem()
    {
        WithGameBoyDat();
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        _api.Answer(GameBoy, () => Games((1, "Tetris", Md5(RomData)), (2, "Dr. Mario", "00112233445566778899aabbccddeeff")));
        (await RunAsync("retroachievements", "update")).ExitCode.Should().Be(0);

        var result = await RunAsync("retroachievements", "status");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Contain("RetroAchievements data (")
            .And.Contain("): 1 system")
            .And.Contain($"Nintendo - Game Boy (no. {GameBoy}): 2 games, data from {RetroAchievementsReport.FormatDate(DateTimeOffset.UtcNow)}");
        _api.Requests.Should().HaveCount(1);
    }

    // =========================================================================
    // run
    // =========================================================================

    [Fact]
    public async Task Run_WithTheRetroAchievementsData_ShouldSayItInTheSummaryEvenQuiet()
    {
        WriteConfig(s =>
        {
            s.DatFile = WriteDat("gb.dat", "Nintendo - Game Boy");
            s.NamingConvention = NamingConvention.NoIntro;
            s.UseRetroAchievements = true;
            s.RetroAchievementsOnly = true;
        });
        _environment[CliApplication.RetroAchievementsKeyVariable] = Key;
        _api.Answer(GameBoy, () => Games((1, "Tetris", Md5(RomData))));
        (await RunAsync("retroachievements", "update")).ExitCode.Should().Be(0);

        var result = await RunAsync("--quiet", "run");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Contain("RetroAchievements: data used by the 1G1R criterion, only the recognized versions kept")
            .And.Contain("RetroAchievements, DAT “Nintendo - Game Boy”: 1 file recognized")
            .And.Contain("RetroAchievements data of ");
        _api.Requests.Should().HaveCount(1, "a sort never reaches the network");
    }

    [Fact]
    public async Task Run_WithoutTheOption_ShouldSayNothingOfRetroAchievements()
    {
        WriteConfig(s => s.DatFile = WriteDat("gb.dat", "Nintendo - Game Boy"));

        var result = await RunAsync("--quiet", "run");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().NotContain("RetroAchievements");
    }

    [Fact]
    public async Task Run_WithTheOptionButNoData_ShouldWarnInTheSummary()
    {
        WriteConfig(s =>
        {
            s.DatFile = WriteDat("gb.dat", "Nintendo - Game Boy");
            s.UseRetroAchievements = true;
        });

        var result = await RunAsync("--quiet", "run");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Contain("RetroAchievements: data used by the 1G1R criterion" + Environment.NewLine + "  [WARN] ");
    }
}
