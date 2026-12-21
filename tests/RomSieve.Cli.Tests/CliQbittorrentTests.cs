using System.Net;
using System.Text.Json;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.FakeQbittorrent;

namespace RomSieve.Cli.Tests;

/// <summary>
/// <c>torrent --qbittorrent</c>: what it shows, what it sends with <c>--yes</c> and nothing without it, its exit codes, and
/// the API key, which never appears. qBittorrent is a fake one, as is the environment: no test reaches the network.
/// </summary>
public sealed class CliQbittorrentTests : IDisposable
{
    private const string Key = "qbt_TestKey0123456789abcdefghijk";
    private const int FileSize = 1024 * 1024;

    // Chosen by 1G1R: Alpha (USA) and Bravo (Japan). Zulu is unknown to the DAT, and would be kept from its name.
    private static readonly string[] Files = ["Alpha (USA).zip", "Alpha (Europe).zip", ".pad/0", "Bravo (Japan).zip", "Zulu (USA).zip"];

    private readonly TempDirectoryFixture _temp = new();
    private readonly Dictionary<string, string> _environment = [];
    private readonly string _configPath;
    private readonly string _torrent;
    private readonly string _infoHash;

    public CliQbittorrentTests()
    {
        _configPath = Path.Combine(_temp.CreateSubdirectory("config"), "config.json");
        string[] games = ["Alpha (USA)", "Alpha (Europe)", "Bravo (Japan)"];
        _temp.WriteText("gb.dat", $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>Nintendo - Game Boy</name><description>Nintendo - Game Boy</description><homepage>No-Intro</homepage></header>
            {string.Concat(games.Select((g, i) => $"  <game name=\"{g}\"><description>{g}</description><rom name=\"{g}.gb\" size=\"1024\" crc=\"0000000{i}\"/></game>\n"))}
            </datafile>
            """);
        _torrent = _temp.WriteBytes("set.torrent", TorrentTestEncoder.Encode(TorrentTestEncoder.Torrent(
            "Some Set", [.. Files.Select(f => TorrentTestEncoder.File(f, FileSize, f.StartsWith('.') ? "p" : null))])));
        _infoHash = new TorrentReader().Read(_torrent).InfoHashV1;
        var settings = new SortSettings
        {
            DestinationDir = Path.Combine(_temp.Path, "destination"),
            DatFile = Path.Combine(_temp.Path, "gb.dat"),
            OneGameOneRom = true,
            PriorityLanguages = ["en"],
            PriorityCountries = ["US", "EU"]
        };
        var data = new Dictionary<string, object?>(StringComparer.Ordinal) { ["ui_locale"] = "en" };
        SortSettingsSerializer.Write(settings, data);
        File.WriteAllText(_configPath, JsonSerializer.Serialize(data));
    }

    public void Dispose() => _temp.Dispose();

    private string ConnectionPath => Path.Combine(Path.GetDirectoryName(_configPath)!, QbittorrentService.SettingsFileName);

    private sealed record CliResult(int ExitCode, string Output, string Error);

    private async Task<CliResult> RunAsync(FakeQbittorrent server, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var application = new CliApplication(output, error, _configPath)
        {
            QbittorrentHandler = server,
            ReadEnvironmentVariable = name => _environment.GetValueOrDefault(name)
        };
        var exitCode = await application.RunAsync(["torrent", "-t", _torrent, "--quiet", .. args]);
        (output + error.ToString()).Should().NotContain(Key).And.NotMatchRegex(@"qbittorrent\.\w", "every message is translated");
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    // The torrent as qBittorrent has it: Alpha (USA), Alpha (Europe), Bravo and Zulu, checked unless their priority is 0
    private TorrentState Present(params int[] priorities) => new(
        _infoHash,
        "Some Set",
        [.. Files.Where(f => !f.StartsWith('.')).Select((f, i) => new FileState("Some Set/" + f, FileSize, i < priorities.Length ? priorities[i] : 1))]);

    private static string[] InFolder(params string[] files) => [.. files.Select(f => "Some Set/" + f)];

    [Fact]
    public async Task NewTorrent_ShouldOnlyBeShown_ThenAddedStoppedWithYes()
    {
        var server = new FakeQbittorrent { Add = _ => Present() };

        var shown = await RunAsync(server, "--qbittorrent");

        shown.ExitCode.Should().Be(ExitCodes.ConfirmationRequired);
        shown.Output.Should().Contain("Files to download: 2 out of 4")
            .And.Contain("qBittorrent v5.1.0, http://127.0.0.1:8080/")
            .And.Contain("Torrent to add, stopped, in /downloads")
            .And.Contain("Files to check: 2 (2.00 MB)");
        shown.Error.Should().Contain("add --yes");
        server.Changes.Should().BeEmpty();

        var sent = await RunAsync(server, "--qbittorrent", "--yes", "--save-path", "/data/roms");

        sent.ExitCode.Should().Be(ExitCodes.Success, sent.Error);
        sent.Output.Should().Contain("Choice sent to qBittorrent. Files to download: 2 (2.00 MB)").And.Contain("start it in qBittorrent");
        var torrent = server.Torrents.Should().ContainSingle().Which;
        torrent.State.Should().Be("stoppedDL");
        torrent.SavePath.Should().Be("/data/roms");
        torrent.Checked.Should().Equal(InFolder("Alpha (USA).zip", "Bravo (Japan).zip"));
        File.Exists(ConnectionPath).Should().BeFalse("the command line keeps no connection");
    }

    [Fact]
    public async Task Folder_ShouldTellWhereTheFilesWait_AndWarnWhenQbittorrentDoesNotSeeIt()
    {
        var server = new FakeQbittorrent { IncompletePath = "/data/torrents/incomplete" };

        var seen = await RunAsync(server, "--qbittorrent", "--save-path", "/data/torrents");
        var notSeen = await RunAsync(server, "--qbittorrent", "--save-path", "/volumeUSB2/Redump");

        seen.Output.Should().Contain("Files in /data/torrents/incomplete until everything is there, then in /data/torrents")
            .And.NotContain("does not find");
        notSeen.Output.Should().Contain("then in /volumeUSB2/Redump")
            .And.Contain("Warning: qBittorrent does not find /volumeUSB2/Redump and will create it.");
        notSeen.ExitCode.Should().Be(ExitCodes.ConfirmationRequired, "a warning only");
        server.Changes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("--keep-checked", "to keep: 1 (1.00 MB)", "Total to download: 3 (3.00 MB)", new[] { "Alpha (USA).zip", "Bravo (Japan).zip", "Zulu (USA).zip" })]
    [InlineData("--replace-checked", "to uncheck: 1 (1.00 MB)", "Total to download: 2 (2.00 MB)", new[] { "Alpha (USA).zip", "Bravo (Japan).zip" })]
    public async Task OtherFilesChecked_ShouldNeedAChoice_ThenFollowIt(string option, string others, string total, string[] expected)
    {
        var server = new FakeQbittorrent();
        server.Torrents.Add(Present(1, 0, 0, 1));

        // Asked even with --yes
        var asked = await RunAsync(server, "--qbittorrent", "--yes");

        asked.ExitCode.Should().Be(ExitCodes.InvalidArguments);
        asked.Error.Should().Contain("--keep-checked").And.Contain("--replace-checked");
        asked.Output.Should().Contain("running, in /downloads: it will be stopped")
            .And.Contain("Files already checked: 1 (1.00 MB)")
            .And.Contain("Of which unknown to the DAT, perhaps checked by hand: 1")
            .And.Contain("with --keep-checked: 3 (3.00 MB)").And.Contain("with --replace-checked: 2 (2.00 MB)");
        server.Changes.Should().BeEmpty();

        var shown = await RunAsync(server, "--qbittorrent", option);
        shown.ExitCode.Should().Be(ExitCodes.ConfirmationRequired);
        shown.Output.Should().Contain(others).And.Contain(total);
        server.Changes.Should().BeEmpty();

        var sent = await RunAsync(server, "--qbittorrent", option, "--yes");
        sent.ExitCode.Should().Be(ExitCodes.Success, sent.Error);
        sent.Output.Should().Contain("The torrent has been stopped: start it again");
        server.Torrents[0].Checked.Should().Equal(InFolder(expected));
        server.Torrents[0].State.Should().Be("stoppedDL");
    }

    [Fact]
    public async Task UnknownFiles_ShouldBeSentWithIncludeUnknown()
    {
        var server = new FakeQbittorrent { Add = _ => Present() };

        var result = await RunAsync(server, "--qbittorrent", "--include-unknown", "--yes");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        server.Torrents[0].Checked.Should().Equal(InFolder("Alpha (USA).zip", "Bravo (Japan).zip", "Zulu (USA).zip"));
    }

    [Fact]
    public async Task Collection_ShouldOnlySendWhatItLacks_AndNothingWhenItHasEverything()
    {
        // The games recognized by the content of their file, unlike those of gb.dat
        static string Crc(string game) => System.IO.Hashing.Crc32.HashToUInt32(System.Text.Encoding.ASCII.GetBytes(game)).ToString("x8");
        string[] games = ["Alpha (USA)", "Alpha (Europe)", "Bravo (Japan)"];
        var dat = _temp.WriteText("content.dat", $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>Nintendo - Game Boy</name><description>Nintendo - Game Boy</description><homepage>No-Intro</homepage></header>
            {string.Concat(games.Select(g => $"  <game name=\"{g}\"><description>{g}</description><rom name=\"{g}.gb\" size=\"{g.Length}\" crc=\"{Crc(g)}\"/></game>\n"))}
            </datafile>
            """);
        var owned = Path.GetDirectoryName(_temp.WriteText(Path.Combine("owned", "1.gb"), "Alpha (USA)"))!;
        var server = new FakeQbittorrent { Add = _ => Present() };

        var lacking = await RunAsync(server, "--dat", dat, "--collection", owned, "--qbittorrent", "--yes");

        lacking.ExitCode.Should().Be(ExitCodes.Success, lacking.Error);
        server.Torrents[0].Checked.Should().Equal(InFolder("Bravo (Japan).zip"));

        // Alpha received from this torrent another time, and shared since
        var sharing = new FakeQbittorrent();
        sharing.Torrents.Add(Present(1, 0, 0, 0));
        var next = await RunAsync(sharing, "--dat", dat, "--collection", owned, "--qbittorrent", "--yes");
        next.ExitCode.Should().Be(ExitCodes.InvalidArguments);
        next.Output.Should().Contain("Of which already in your collection (unchecking them stops sharing them): 1 (1.00 MB)");
        sharing.Changes.Should().BeEmpty();

        _temp.WriteText(Path.Combine("owned", "2.gb"), "Bravo (Japan)");
        var changes = server.Changes.Count();
        var whole = await RunAsync(server, "--dat", dat, "--collection", owned, "--qbittorrent", "--replace-checked", "--yes");

        whole.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        whole.Error.Should().Contain("already has everything");
        server.Changes.Should().HaveCount(changes, "nothing is sent");
        server.Torrents[0].Checked.Should().Equal(InFolder("Bravo (Japan).zip"));
    }

    [Fact]
    public async Task SelectionAlreadyRight_ShouldChangeNothing_EvenWithoutYes()
    {
        var server = new FakeQbittorrent();
        server.Torrents.Add(Present(6, 0, 1, 0));

        var result = await RunAsync(server, "--qbittorrent", "--save-path", "/elsewhere");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Nothing to change").And.Contain("--save-path has no effect").And.NotContain("it will be stopped");
        server.Changes.Should().BeEmpty();
        server.Torrents[0].State.Should().Be("downloading");
    }

    [Fact]
    public async Task FileRenamedByQbittorrent_ShouldBeNamed_AndExitWithCode4OnceTheRestIsSent()
    {
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(_infoHash, "Some Set", new FileState("Some Set/Alpha (USA).zip", FileSize, 0), new FileState("Some Set/Bravo_.zip", FileSize, 0)));

        var shown = await RunAsync(server, "--qbittorrent");
        var sent = await RunAsync(server, "--qbittorrent", "--yes");

        shown.ExitCode.Should().Be(ExitCodes.ConfirmationRequired);
        sent.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        sent.Error.Should().Contain("Check these files yourself");
        foreach (var result in new[] { shown, sent })
        {
            result.Output.Split("Bravo (Japan).zip").Should().HaveCount(2, "the file is named once");
        }

        server.Torrents[0].Checked.Should().Equal("Some Set/Alpha (USA).zip");
    }

    [Fact]
    public async Task Output_ShouldStillBeWritten_WhateverQbittorrentAnswers()
    {
        var list = Path.Combine(_temp.Path, "list.txt");
        var server = new FakeQbittorrent { LetsIn = false };

        var result = await RunAsync(server, "--qbittorrent", "-o", list);

        result.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        result.Error.Should().Contain("refuses the access").And.Contain(CliApplication.QbittorrentKeyVariable);
        File.Exists(list).Should().BeTrue();
    }

    [Fact]
    public async Task Key_ShouldComeFromTheEnvironment_OrFromTheFileForItsAddressAlone()
    {
        var server = new FakeQbittorrent { Version = "v5.3.1", ApiVersion = "2.16.2", ApiKey = Key };
        server.Torrents.Add(Present(1, 0, 1, 0));
        string?[] Authorizations()
        {
            string?[] sent = [.. server.Requests.Select(r => r.Authorization).Distinct()];
            server.Requests.Clear();
            return sent;
        }

        _environment[CliApplication.QbittorrentKeyVariable] = Key;
        var fromEnvironment = await RunAsync(server, "--qbittorrent", "--qbittorrent-url", "nas:8080");

        fromEnvironment.ExitCode.Should().Be(ExitCodes.Success, fromEnvironment.Error);
        fromEnvironment.Output.Should().Contain("API key sent in clear");
        Authorizations().Should().Equal($"Bearer {Key}");

        _environment.Clear();
        await File.WriteAllTextAsync(ConnectionPath, $$"""{ "version": 1, "address": "http://nas:8080/", "api_key": "{{Key}}" }""");
        var fromFile = await RunAsync(server, "--qbittorrent");
        fromFile.Output.Should().Contain("http://nas:8080/");
        Authorizations().Should().Equal($"Bearer {Key}");

        var elsewhere = await RunAsync(server, "--qbittorrent", "--qbittorrent-url", "http://other:8080");
        elsewhere.ExitCode.Should().Be(ExitCodes.Success, elsewhere.Error);
        Authorizations().Should().Equal((string?)null);
    }

    [Fact]
    public async Task InvalidAddressKeyOrFolder_ShouldExitWithCode3_AndChangeNothing()
    {
        var list = Path.Combine(_temp.Path, "list.txt");
        var server = new FakeQbittorrent { Add = _ => Present() };

        var address = await RunAsync(server, "--qbittorrent", "--qbittorrent-url", "http://me:secret@nas:8080", "-o", list);
        _environment[CliApplication.QbittorrentKeyVariable] = "not a key";
        var key = await RunAsync(server, "--qbittorrent");
        _environment.Clear();
        server.Requests.Should().BeEmpty();
        File.Exists(list).Should().BeFalse("the address is read first");
        var relative = await RunAsync(server, "--qbittorrent", "--yes", "--save-path", "roms");
        var inDestination = await RunAsync(server, "--qbittorrent", "--yes", "--save-path", Path.Combine(_temp.Path, "destination", "new"));

        new[] { address, key, relative, inDestination }.Should().OnlyContain(r => r.ExitCode == ExitCodes.InvalidConfiguration);
        address.Error.Should().NotContain("secret");
        inDestination.Error.Should().Contain("destination");
        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task Failure_ShouldSayWhatIsLeft()
    {
        var down = new FakeQbittorrent { Intercept = (_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError) };
        var refused = new FakeQbittorrent();
        var broken = new FakeQbittorrent { Intercept = (r, _) => Task.FromResult(r.Path == "torrents/filePrio" ? Text("broken", HttpStatusCode.InternalServerError) : null) };
        broken.Torrents.Add(Present(0, 0, 0, 0));

        var noAnswer = await RunAsync(down, "--qbittorrent");
        var notAdded = await RunAsync(refused, "--qbittorrent", "--yes");
        var partly = await RunAsync(broken, "--qbittorrent", "--yes");

        new[] { noAnswer, notAdded, partly }.Should().OnlyContain(r => r.ExitCode == ExitCodes.CompletedWithErrors);
        noAnswer.Error.Should().Contain("http://127.0.0.1:8080/").And.Contain("--qbittorrent-url");
        notAdded.Error.Should().Contain("did not add").And.Contain("Nothing was changed in qBittorrent").And.NotContain("--qbittorrent-url");
        partly.Error.Should().Contain("500").And.Contain("before you start the torrent");
    }

    [Fact]
    public async Task Cancellation_ShouldExitWithCode5_AndSayWhatIsLeft()
    {
        using var cancellation = new CancellationTokenSource();
        var server = new FakeQbittorrent
        {
            Intercept = (r, _) =>
            {
                if (r.Path == "torrents/filePrio")
                {
                    cancellation.Cancel();
                    throw new OperationCanceledException(cancellation.Token);
                }

                return Task.FromResult<HttpResponseMessage?>(null);
            }
        };
        server.Torrents.Add(Present(0, 0, 0, 0));
        using var error = new StringWriter();

        var exitCode = await new CliApplication(TextWriter.Null, error, _configPath) { QbittorrentHandler = server, ReadEnvironmentVariable = _ => null }
            .RunAsync(["torrent", "-t", _torrent, "--qbittorrent", "--yes"], cancellation.Token);

        exitCode.Should().Be(ExitCodes.Cancelled);
        error.ToString().Should().Contain("before you start the torrent");
    }

    [Fact]
    public async Task InconsistentOptions_ShouldBeRefused_WithoutReachingQbittorrent()
    {
        var server = new FakeQbittorrent();
        string[][] commands =
        [
            ["--yes"],
            ["--keep-checked"],
            ["--replace-checked"],
            ["--qbittorrent-url", "http://127.0.0.1:8080"],
            ["--save-path", "/downloads"],
            ["--qbittorrent", "--keep-checked", "--replace-checked"]
        ];
        foreach (var command in commands)
        {
            (await RunAsync(server, command)).ExitCode.Should().Be(ExitCodes.InvalidArguments, string.Join(' ', command));
        }

        await RunAsync(server);
        server.Requests.Should().BeEmpty("qBittorrent is only reached with --qbittorrent");
    }
}
