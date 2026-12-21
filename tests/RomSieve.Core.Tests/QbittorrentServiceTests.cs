using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Models.TorrentFileStatus;
using static RomSieve.Core.Tests.Fixtures.FakeQbittorrent;

namespace RomSieve.Core.Tests;

/// <summary>
/// The choice of the files of a torrent given to qBittorrent: what is sent and nothing more, the files recognized by their
/// path and size, the versions of its Web API, and what is left when it does not finish. No test reaches the network: the
/// answers are those of <see cref="FakeQbittorrent"/>, but for a few connections to a port of this computer.
/// </summary>
public sealed class QbittorrentServiceTests : IDisposable
{
    private const string Key = "qbt_TestKey0123456789abcdefghijk";

    private readonly TempDirectoryFixture _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private string TorrentPath => _tmp.GetFilePath("set.torrent");

    private QbittorrentService CreateService(HttpMessageHandler handler) => new(
        Path.Combine(_tmp.Path, "config", QbittorrentService.SettingsFileName),
        new HttpClient(handler, disposeHandler: false),
        new TorrentReader())
    {
        Pause = (_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    };

    private static QbittorrentConnection Local(string? key = null) => QbittorrentConnection.Create(QbittorrentConnection.DefaultAddress, key);

    // Writes the torrent "Set" of these files, and gives their choice; a name that starts with "." is a padding file
    private TorrentSelectionResult Select(params (string Path, TorrentFileStatus Status)[] files)
    {
        var entries = files.Select((f, i) => TorrentTestEncoder.File(f.Path, SizeOf(i), f.Path.StartsWith('.') ? "p" : null));
        File.WriteAllBytes(TorrentPath, TorrentTestEncoder.Encode(TorrentTestEncoder.Torrent("Set", [.. entries])));
        var list = new TorrentReader().Read(TorrentPath);
        return new TorrentSelectionResult(list, [.. list.Files.Where(f => !f.IsPadding).Select(f => new TorrentFileChoice(f, files[f.Number - 1].Status))], [], []);
    }

    // The size of a file, by its position in the torrent
    private static long SizeOf(int index) => 1000 + index;

    // The same torrent as qBittorrent has it, every file checked but for the priorities given
    private static TorrentState Present(TorrentSelectionResult selection, params int[] priorities) => new(
        selection.Torrent.InfoHashV1,
        "Set",
        [.. selection.Torrent.Files.Where(f => !f.IsPadding).Select((f, i) => new FileState("Set/" + f.FullPath, f.Size, i < priorities.Length ? priorities[i] : 1))]);

    private static async Task<QbittorrentException> FailureOf(Func<Task> action) =>
        (await action.Should().ThrowAsync<QbittorrentException>()).Which;

    // =========================================================================
    // Address and connection kept
    // =========================================================================

    [Theory]
    [InlineData("http://127.0.0.1:8080", "http://127.0.0.1:8080/")]
    [InlineData(" 192.168.1.5:8080 ", "http://192.168.1.5:8080/")]
    [InlineData("localhost:8090", "http://localhost:8090/")]
    [InlineData("https://nas/qbt", "https://nas/qbt/")]
    [InlineData("http://nas:8080/#/", "http://nas:8080/")]
    [InlineData("http://[::1]:8080", "http://[::1]:8080/")]
    public void Address_ShouldBeReadAsItIsTyped(string typed, string expected) =>
        QbittorrentConnection.Create(typed).Address.AbsoluteUri.Should().Be(expected);

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("ftp://nas")]
    [InlineData("file:///C:/qbt")]
    [InlineData("http://")]
    [InlineData("http://nas:port")]
    [InlineData("C:\\qBittorrent")]
    public void OtherAddress_ShouldBeRefused(string? typed) =>
        FluentActions.Invoking(() => QbittorrentConnection.Create(typed)).Should().Throw<QbittorrentException>()
            .Which.Problem.Should().Be(QbittorrentProblem.InvalidAddress);

    [Fact]
    public void AddressWithAPassword_ShouldBeRefusedWithoutBeingRepeated()
    {
        var refusal = FluentActions.Invoking(() => QbittorrentConnection.Create("http://admin:secret@nas:8080")).Should().Throw<QbittorrentException>().Which;

        refusal.Reason.Key.Should().Be("qbittorrent.address_with_credentials");
        refusal.Reason.Args.Should().BeEmpty();
    }

    [Fact]
    public void ApiKey_ShouldBeRefusedWhenItCannotBeSent_AndNeverBeShown()
    {
        FluentActions.Invoking(() => Local("two words")).Should().Throw<QbittorrentException>()
            .Which.Should().Match<QbittorrentException>(e => e.Problem == QbittorrentProblem.InvalidApiKey && e.Reason.Args.Count == 0);
        Local("  ").ApiKey.Should().BeNull();
        Local(Key).ToString().Should().Be("http://127.0.0.1:8080/");
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080", true, false)]
    [InlineData("http://localhost:8080", true, false)]
    [InlineData("http://192.168.1.5:8080", false, true)]
    [InlineData("https://192.168.1.5:8080", false, false)]
    public void ApiKey_ShouldBeSaidToTravelInClearOnlyOnTheNetwork(string address, bool isThisComputer, bool isInClear)
    {
        var connection = QbittorrentConnection.Create(address, Key);

        connection.IsThisComputer.Should().Be(isThisComputer);
        connection.SendsApiKeyInClear.Should().Be(isInClear);
        QbittorrentConnection.Create(address).SendsApiKeyInClear.Should().BeFalse();
    }

    [Fact]
    public void Connection_ShouldBeKeptAndReadAgain()
    {
        var service = CreateService(new FakeQbittorrent());
        service.LoadConnection().Should().BeNull();

        service.SaveConnection(QbittorrentConnection.Create("nas:8080", Key));

        var kept = service.LoadConnection()!;
        (kept.Address.AbsoluteUri, kept.ApiKey).Should().Be(("http://nas:8080/", Key));
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(service.SettingsPath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        service.SaveConnection(Local());
        service.LoadConnection()!.ApiKey.Should().BeNull();
        File.ReadAllText(service.SettingsPath).Should().NotContain("api_key");
    }

    [Fact]
    public void Connection_ShouldBeKeptNextToTheConfiguration()
    {
        using var services = new ServiceCollection().AddRomSieveCore().BuildServiceProvider();

        Path.GetDirectoryName(services.GetRequiredService<IQbittorrentService>().SettingsPath)
            .Should().Be(Path.GetDirectoryName(services.GetRequiredService<IConfigurationService>().GetDefaultConfigPath()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":1,"address":12}""")]
    [InlineData("""{"version":1,"address":"http://a:b@nas"}""")]
    public void UnreadableConnection_ShouldBeNone(string content)
    {
        var service = CreateService(new FakeQbittorrent());
        Directory.CreateDirectory(Path.GetDirectoryName(service.SettingsPath)!);
        File.WriteAllText(service.SettingsPath, content);

        service.LoadConnection().Should().BeNull();
    }

    // =========================================================================
    // Who answers
    // =========================================================================

    [Theory]
    [InlineData("v5.0.0", "2.11.2")]
    [InlineData("v5.1.4", "2.11.4")]
    [InlineData("v5.2.0", "2.15.1")]
    [InlineData("v5.3.1", "2.16.2")]
    [InlineData("v5.4.0beta1", "2.17")]
    public async Task Test_ShouldSayWhichVersionAnswers_WithoutChangingAnything(string version, string api)
    {
        var server = new FakeQbittorrent { Version = version, ApiVersion = api };

        (await CreateService(server).TestAsync(Local())).Should().Be(new QbittorrentServer(version, api, "/downloads"));

        server.Changes.Should().BeEmpty();
        server.Requests.Should().OnlyContain(r => r.Referer == "http://127.0.0.1:8080/" && r.Authorization == null);
        server.Requests.Select(r => r.Cookie).Should().Equal([null, "SID=session==", "SID=session=="], "one session is opened, not one by request");
    }

    [Fact]
    public async Task WebUiUnderAPath_ShouldBeCalledThere()
    {
        Uri? called = null;
        var server = new StubHandler((request, _) =>
        {
            called ??= request.RequestUri;
            return Task.FromResult(Text("v5.1.0"));
        });

        await FailureOf(() => CreateService(server).TestAsync(QbittorrentConnection.Create("https://nas/qbt")));

        called.Should().Be("https://nas/qbt/api/v2/app/version");
    }

    [Fact]
    public async Task ApiKey_ShouldBeSentFromTheFirstRequest()
    {
        var server = new FakeQbittorrent { Version = "v5.3.1", ApiVersion = "2.16.2", ApiKey = Key, LetsIn = false };

        await CreateService(server).TestAsync(Local(Key));

        server.Requests.Should().OnlyContain(r => r.Authorization == $"Bearer {Key}");
    }

    [Fact]
    public async Task ApiKeyRefused_ShouldBeSaidSo_EvenWhereNoneIsNeeded()
    {
        var server = new FakeQbittorrent { Version = "v5.3.1", ApiVersion = "2.16.2", ApiKey = "another" };

        (await FailureOf(() => CreateService(server).TestAsync(Local(Key)))).Problem.Should().Be(QbittorrentProblem.ApiKeyRefused);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080", "qbittorrent.access_refused_local")]
    [InlineData("http://nas:8080", "qbittorrent.access_refused_remote")]
    public async Task AccessRefused_ShouldSayWhatToTick(string address, string reason)
    {
        var service = CreateService(new FakeQbittorrent { LetsIn = false });

        var failure = await FailureOf(() => service.TestAsync(QbittorrentConnection.Create(address)));

        (failure.Problem, failure.Reason.Key).Should().Be((QbittorrentProblem.AccessRefused, reason));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, QbittorrentProblem.AddressRefused)]
    [InlineData(HttpStatusCode.Found, QbittorrentProblem.Redirected)]
    [InlineData(HttpStatusCode.BadGateway, QbittorrentProblem.ServerError)]
    [InlineData(HttpStatusCode.NotFound, QbittorrentProblem.OtherProgram)]
    public async Task FirstAnswer_ShouldTellWhatIsWrong(HttpStatusCode status, QbittorrentProblem problem)
    {
        var server = new StubHandler((_, _) => Task.FromResult(Text("text\r\nof the server", status)));

        (await FailureOf(() => CreateService(server).TestAsync(Local()))).Problem.Should().Be(problem);
    }

    [Theory]
    [InlineData("<!DOCTYPE html><html></html>")]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("version 5")]
    public async Task OtherProgram_ShouldBeRecognized(string answer)
    {
        var server = new StubHandler((_, _) => Task.FromResult(Text(answer)));

        (await FailureOf(() => CreateService(server).TestAsync(Local()))).Problem.Should().Be(QbittorrentProblem.OtherProgram);
    }

    [Fact]
    public async Task OldVersion_ShouldBeNamed()
    {
        var failure = await FailureOf(() => CreateService(new FakeQbittorrent { Version = "v4.6.7", ApiVersion = "2.9.3" }).TestAsync(Local()));

        failure.Problem.Should().Be(QbittorrentProblem.TooOld);
        failure.Reason.Args["version"].Should().Be("v4.6.7");
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, QbittorrentProblem.NothingListens)]
    [InlineData(HttpRequestError.NameResolutionError, QbittorrentProblem.UnknownHost)]
    [InlineData(HttpRequestError.SecureConnectionError, QbittorrentProblem.NotSecure)]
    [InlineData(HttpRequestError.InvalidResponse, QbittorrentProblem.OtherProgram)]
    public async Task NetworkError_ShouldBeSaidByItsKind(HttpRequestError error, QbittorrentProblem problem)
    {
        var server = new StubHandler((_, _) => throw new HttpRequestException(error, "http://secret"));

        var failure = await FailureOf(() => CreateService(server).TestAsync(Local()));

        failure.Problem.Should().Be(problem);
        failure.InnerException.Should().BeNull("the messages of the network may hold the request");
    }

    [Fact]
    public async Task TextOfTheServer_ShouldBeCutShortOnOneLine()
    {
        var server = new StubHandler((_, _) => Task.FromResult(Text("line\r\n\u001b[31m" + new string('x', 5000), HttpStatusCode.InternalServerError)));

        var text = (string)(await FailureOf(() => CreateService(server).TestAsync(Local()))).Reason.Args["text"]!;

        text.Should().StartWith("line[31mxxx").And.HaveLength(201);
        text.Any(char.IsControl).Should().BeFalse();
    }

    [Fact]
    public async Task EndlessAnswer_ShouldBeRefused()
    {
        var server = new StubHandler((_, _) => Task.FromResult(Text(new string('v', 70_000))));

        (await FailureOf(() => CreateService(server).TestAsync(Local()))).Problem.Should().Be(QbittorrentProblem.OtherProgram);
    }

    [Fact]
    public async Task RealConnections_ShouldTellSilentFromInsecureFromClosed()
    {
        using var client = QbittorrentService.CreateHttpClient();
        var service = new QbittorrentService(_tmp.GetFilePath("qbittorrent.json"), client, new TorrentReader()) { FirstAnswerTimeout = TimeSpan.FromSeconds(1) };
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        // The connection is accepted by the system, and no one ever answers
        (await FailureOf(() => service.TestAsync(QbittorrentConnection.Create($"127.0.0.1:{port}")))).Problem.Should().Be(QbittorrentProblem.NoAnswer);

        service.FirstAnswerTimeout = TimeSpan.FromSeconds(20);
        var answered = AnswerWithoutHttpsAsync(listener);
        (await FailureOf(() => service.TestAsync(QbittorrentConnection.Create($"https://127.0.0.1:{port}")))).Problem.Should().Be(QbittorrentProblem.NotSecure);
        await answered;

        listener.Stop();
        (await FailureOf(() => service.TestAsync(QbittorrentConnection.Create($"127.0.0.1:{port}")))).Problem.Should().Be(QbittorrentProblem.NothingListens);

        // The first connection waiting is the silent one above
        static async Task AnswerWithoutHttpsAsync(TcpListener listener)
        {
            (await listener.AcceptSocketAsync()).Dispose();
            using var socket = await listener.AcceptSocketAsync();
            await socket.ReceiveAsync(new byte[4096]);
            await socket.SendAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray());
        }
    }

    [Fact]
    public async Task Cancellation_ShouldBeOneWhileNothingIsChanged()
    {
        using var cancellation = new CancellationTokenSource();
        var server = new FakeQbittorrent
        {
            Intercept = async (_, ct) =>
            {
                await cancellation.CancelAsync();
                ct.ThrowIfCancellationRequested();
                return null;
            }
        };

        await FluentActions.Awaiting(() => CreateService(server).TestAsync(Local(), cancellation.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    // =========================================================================
    // Torrent to add
    // =========================================================================

    [Theory]
    [InlineData("v5.0.0", "2.11.2")]
    [InlineData("v5.3.1", "2.16.2")]
    public async Task NewTorrent_ShouldBeAddedStopped_WithOnlyTheFilesChosen(string version, string api)
    {
        var selection = Select(("a.zip", Chosen), (".pad/0", Excluded), ("b.zip", Excluded), ("sub/c.zip", Unknown), ("sub/d.zip", Chosen));
        byte[] sent = [];
        var server = new FakeQbittorrent
        {
            Version = version,
            ApiVersion = api,
            ListsBeforeAdded = 5,
            ListsBeforePriorities = 2,
            Add = content =>
            {
                sent = content;
                return Present(selection);
            }
        };
        var service = CreateService(server);

        var preview = await service.PrepareAsync(Local(), selection);

        server.Changes.Should().BeEmpty();
        (preview.IsNew, preview.ToCheck, preview.NeedsChoice, preview.HasChanges(true)).Should().Be((true, new QbittorrentFiles(2, 2004), false, true));

        var result = await service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath));

        sent.Should().Equal(File.ReadAllBytes(TorrentPath));
        server.Requests.Single(r => r.Path == "torrents/add").Form.Should().BeEquivalentTo(
            new Dictionary<string, string> { ["stopped"] = "true", ["contentLayout"] = "Original" }, "the folder of qBittorrent stays its own");
        server.Torrents.Single().Checked.Should().Equal("Set/a.zip", "Set/sub/d.zip");
        server.Torrents.Single().State.Should().Be("stoppedDL");
        (result.IsNew, result.HasChanged, result.WasStopped, result.ToDownload).Should().Be((true, true, false, new QbittorrentFiles(2, 2004)));
        (result.Torrent.SavePath, result.Torrent.IsRunning).Should().Be(("/downloads", false));
        result.NotFound.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownFileChosen_ShouldBeSentLikeTheOthers()
    {
        var found = Select(("a.zip", Excluded), ("b.zip", Unknown));
        var selection = found.WithUnknownFiles([new TorrentUnknownRelease("b", [found.Files[1].File], false)]);
        selection.Files[1].Game.Should().BeNull();
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);

        await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath));

        server.Torrents.Single().Checked.Should().Equal("Set/b.zip");
    }

    [Fact]
    public async Task SavePath_ShouldBeGivenToANewTorrent()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);

        await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath, SavePath: _tmp.Path));

        var form = server.Requests.Single(r => r.Path == "torrents/add").Form;
        (form["savepath"], form["autoTMM"]).Should().Be((_tmp.Path, "false"));
    }

    [Fact]
    public async Task SavePath_ShouldStayOutOfTheDestination_OnThisComputer()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);
        var local = await service.PrepareAsync(Local(), selection);
        var destination = Path.Combine(_tmp.Path, "sorted");
        LocalizedMessage? Check(string? path) => service.CheckSavePath(local, path, destination);

        Check(Path.Combine(_tmp.Path, "downloads")).Should().BeNull();
        Check(destination)!.Key.Should().Be("qbittorrent.save_path_overlaps_destination");
        Check(Path.Combine(destination, "downloads"))!.Key.Should().Be("qbittorrent.save_path_overlaps_destination");
        Check(_tmp.Path)!.Key.Should().Be("qbittorrent.save_path_overlaps_destination");
        Check("downloads")!.Key.Should().Be("qbittorrent.invalid_save_path");
        Check("")!.Key.Should().Be("qbittorrent.invalid_save_path");
        service.CheckSavePath(local with { Server = local.Server with { DefaultSavePath = destination } }, null, destination)!
            .Key.Should().Be("qbittorrent.save_path_overlaps_destination", "the folder of qBittorrent is checked as well");

        var failure = await FailureOf(() => service.ApplyAsync(local, new QbittorrentSendOptions(TorrentPath, SavePath: destination, DestinationDir: destination)));
        (failure.Problem, failure.Outcome).Should().Be((QbittorrentProblem.InvalidSavePath, QbittorrentOutcome.Unchanged));
        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task SavePath_ShouldOnlyHaveToBeWhole_OnAnotherComputer()
    {
        var selection = Select(("a.zip", Chosen));
        var service = CreateService(new FakeQbittorrent());
        var remote = await service.PrepareAsync(QbittorrentConnection.Create("nas:8080"), selection);

        foreach (var path in new[] { "/downloads", @"D:\Downloads", "D:/Downloads", @"\\nas\share", _tmp.Path })
        {
            service.CheckSavePath(remote, path, _tmp.Path).Should().BeNull(path);
        }

        foreach (var path in new[] { "downloads", "D:", "D:downloads", "/down\nloads", " " })
        {
            service.CheckSavePath(remote, path, null)!.Key.Should().Be("qbittorrent.invalid_save_path", path);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("/data/torrents/incomplete", "/data/torrents/incomplete")]
    [InlineData("/downloads/", null)] // The folder of the torrent itself
    public async Task Preview_ShouldTellWhereTheFilesWaitUntilTheTorrentIsComplete(string? incompletePath, string? expected)
    {
        var selection = Select(("a.zip", Chosen));
        var service = CreateService(new FakeQbittorrent { IncompletePath = incompletePath });

        var preview = await service.PrepareAsync(Local(), selection);

        preview.Folder.Should().Be(new QbittorrentFolder("/downloads", true, expected));
    }

    [Fact]
    public async Task PresentTorrent_ShouldTellItsFolder_WhereItsFilesWait_AndWhetherQbittorrentSeesIt()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { IncompletePath = "/data/temp" };
        var torrent = Present(selection);
        (torrent.SavePath, torrent.DownloadPath) = ("/volumeUSB2/usbshare/Redump", "/data/torrents/incomplete");
        server.Torrents.Add(torrent);

        var preview = await CreateService(server).PrepareAsync(Local(), selection);

        preview.Folder.Should().Be(new QbittorrentFolder("/volumeUSB2/usbshare/Redump", false, "/data/torrents/incomplete"));
        preview.Folder!.IsMissing.Should().BeTrue();
        server.Requests.Where(r => r.Path == "app/getDirectoryContent").Select(r => Parse(r.Query)["dirPath"])
            .Should().Equal("/volumeUSB2/usbshare/Redump", "/");
    }

    [Theory]
    [InlineData("/downloads/roms", false)]
    [InlineData("/data/torrents", true)] // A parent of a folder it sees
    [InlineData("/data/torrents/incomplete", true)]
    [InlineData(@"C:\Downloads", true)]
    [InlineData(@"C:\Games", false)]
    [InlineData(@"\\nas\share\roms", null)] // Its root cannot be listed: nothing is said
    public async Task FolderChosen_ShouldBeSaidSeenOrNot_WithoutChangingAnything(string path, bool? isSeen)
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { IncompletePath = "/data/torrents/incomplete" };
        var service = CreateService(server);
        var preview = await service.PrepareAsync(QbittorrentConnection.Create("nas:8080"), selection);

        var folder = await service.FindFolderAsync(preview, path);

        (folder.Path, folder.IsSeen).Should().Be((path, isSeen));
        folder.IncompletePath.Should().Be(path == "/data/torrents/incomplete" ? null : "/data/torrents/incomplete");
        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task VersionThatCannotListItsFolders_ShouldSayNothingOfThem()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { Folders = null, IncompletePath = "/incomplete" };
        var service = CreateService(server);

        var preview = await service.PrepareAsync(Local(), selection);

        preview.Folder.Should().Be(new QbittorrentFolder("/downloads", null, "/incomplete"));
        (await service.FindFolderAsync(preview, "/roms")).IsSeen.Should().BeNull();
        preview.CanListFolders.Should().BeFalse();
        (await service.ListFoldersAsync(preview, "/roms")).Should().BeNull();
    }

    [Theory]
    [InlineData("/data", "/data", "/", "Films", "torrents")]
    [InlineData("/data/", "/data/", "/", "Films", "torrents")]
    [InlineData("/data/torrents", "/data/torrents", "/data", "incomplete", "Roms", "roms 2")] // Sorted whatever their case
    [InlineData("/data/torrents/incomplete", "/data/torrents/incomplete", "/data/torrents")]
    [InlineData("/", "/", null, "data", "downloads")]
    [InlineData("/data/torrents/other/roms", "/data/torrents", "/data", "incomplete", "Roms", "roms 2")] // The nearest one above
    [InlineData("/volumeUSB2/Redump", "/", null, "data", "downloads")]
    [InlineData(@"C:\Downloads", @"C:\Downloads", @"C:\", "Roms")]
    [InlineData(@"C:\Games\Old", @"C:\", null, "Downloads")]
    [InlineData(@"\\nas\share\roms", "/downloads", "/")] // Nothing of its path: the folder of qBittorrent
    [InlineData("roms", "/downloads", "/")]
    [InlineData(null, "/downloads", "/")]
    public async Task Folders_ShouldBeThoseQbittorrentSees_FromTheNearestOne_WithoutChangingAnything(string? path, string opened, string? parent, params string[] names)
    {
        var server = new FakeQbittorrent
        {
            Folders = ["/downloads", "/data/torrents/roms 2", "/data/torrents/incomplete", "/data/torrents/Roms", "/data/Films", @"C:\Downloads\Roms"]
        };
        var service = CreateService(server);
        var preview = await service.PrepareAsync(QbittorrentConnection.Create("nas:8080"), Select(("a.zip", Chosen)));
        (preview.HasOwnFolders, preview.CanListFolders).Should().Be((true, true));

        var folders = await service.ListFoldersAsync(preview, path);

        (folders!.Path, folders.Parent).Should().Be((opened, parent));
        folders.Names.Should().Equal(names);
        server.Changes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("/", "/roms")]
    [InlineData("/data", "/data/roms")]
    [InlineData("/data/", "/data/roms")]
    [InlineData(@"/data\old", @"/data\old/roms")] // A name of Linux may contain a backslash
    [InlineData(@"C:\", @"C:\roms")]
    [InlineData(@"C:\Downloads", @"C:\Downloads\roms")]
    [InlineData("C:/Downloads", "C:/Downloads/roms")]
    [InlineData(@"\\nas\share", @"\\nas\share\roms")]
    public void FolderInAnother_ShouldHaveThePathOfItsSystem_AndLeadBackToIt(string path, string expected)
    {
        new QbittorrentSubfolders(path, null, []).PathOf("roms").Should().Be(expected);
        QbittorrentPath.ParentOf(expected).Should().Be(path == "/data/" ? "/data" : path);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData(@"C:\")]
    [InlineData(@"\\nas\share")]
    [InlineData(@"\\nas")]
    [InlineData("roms")]
    public void FolderWithoutAnotherAbove_ShouldHaveNoParent(string path) => QbittorrentPath.ParentOf(path).Should().BeNull();

    [Fact]
    public async Task FoldersWithUnusableNames_ShouldBeLeftOut_AndAnotherAnswerRefused()
    {
        var server = new FakeQbittorrent();
        var service = CreateService(server);
        var preview = await service.PrepareAsync(QbittorrentConnection.Create("nas:8080"), Select(("a.zip", Chosen)));
        object answer = new[] { "/downloads/..", "/downloads/.", "/downloads/", "/downloads/ro\nms", "roms", "/elsewhere/other" };
        server.Intercept = (request, _) => Task.FromResult(request.Path == "app/getDirectoryContent" ? Json(answer) : null);

        // The names alone, in the folder asked: an answer cannot lead elsewhere
        (await service.ListFoldersAsync(preview, "/downloads"))!.Names.Should().Equal("other", "roms");

        foreach (var bad in new object[] { new { a = 1 }, new object[] { 1 }, new object?[] { null } })
        {
            answer = bad;
            (await FailureOf(() => service.ListFoldersAsync(preview, "/downloads"))).Problem.Should().Be(QbittorrentProblem.BadAnswer);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Key)]
    public async Task FolderQbittorrentMayNotRead_ShouldNotPassForARefusedConnection(string? key)
    {
        var server = new FakeQbittorrent { ApiVersion = "2.16.2", ApiKey = key };
        server.Intercept = (request, _) => Task.FromResult(
            request.Path == "app/getDirectoryContent" && Parse(request.Query)["dirPath"] == "/downloads" ? Text("Directory is not readable", HttpStatusCode.Forbidden) : null);
        var service = CreateService(server);

        var preview = await service.PrepareAsync(QbittorrentConnection.Create("https://nas:8080", key), Select(("a.zip", Chosen)));

        preview.Folder!.IsSeen.Should().BeTrue();
        (await service.ListFoldersAsync(preview, "/downloads"))!.Path.Should().Be("/", "the folder above opens");
    }

    [Fact]
    public async Task FoldersOfThisComputer_ShouldBeThoseOfQbittorrent_ExceptInAContainer()
    {
        var selection = Select(("a.zip", Chosen));
        async Task<QbittorrentPreview> PrepareAsync(string folder, params string[]? seen) =>
            await CreateService(new FakeQbittorrent { DefaultSavePath = folder, Folders = seen is null ? null : [.. seen] }).PrepareAsync(Local(), selection);

        (await PrepareAsync(_tmp.Path, _tmp.Path)).HasOwnFolders.Should().BeFalse();
        (await PrepareAsync("/romsieve-container", "/romsieve-container")).HasOwnFolders.Should().BeTrue("qBittorrent alone sees it");
        (await PrepareAsync("/romsieve-container", "/other")).HasOwnFolders.Should().BeFalse("neither sees it: it is only missing");
        (await PrepareAsync("/romsieve-container", null)).HasOwnFolders.Should().BeFalse("it cannot say");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("{\"temp_path_enabled\": \"yes\"}")]
    public async Task UnexpectedPreferences_ShouldOnlyLeaveTheFolderOfTheIncompleteFilesUnknown(string answer)
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { IncompletePath = "/incomplete" };
        server.Intercept = (request, _) => Task.FromResult(request.Path == "app/preferences" ? Json(System.Text.Json.JsonDocument.Parse(answer).RootElement) : null);

        var preview = await CreateService(server).PrepareAsync(Local(), selection);

        preview.Folder.Should().Be(new QbittorrentFolder("/downloads", true, null));
    }

    [Theory]
    [InlineData("v5.1.0", "2.11.4")]
    [InlineData("v5.3.1", "2.16.2")]
    public async Task TorrentRefused_ShouldLeaveNothing(string version, string api)
    {
        var selection = Select(("a.zip", Chosen));
        var service = CreateService(new FakeQbittorrent { Version = version, ApiVersion = api });

        var failure = await FailureOf(async () => await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath)));

        (failure.Problem, failure.Outcome).Should().Be((QbittorrentProblem.NotAdded, QbittorrentOutcome.Unchanged));
    }

    [Fact]
    public async Task TorrentThatNeverAppears_ShouldBeSaidToBeMaybeAdded()
    {
        var selection = Select(("a.zip", Chosen));
        var service = CreateService(new FakeQbittorrent { Add = _ => Present(selection), ListsBeforeAdded = int.MaxValue });

        var failure = await FailureOf(async () => await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath)));

        (failure.Problem, failure.Outcome).Should().Be((QbittorrentProblem.NotAdded, QbittorrentOutcome.MaybeAdded));
    }

    [Fact]
    public async Task TorrentChangedSinceItsFilesWereChosen_ShouldNotBeSent()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);
        var preview = await service.PrepareAsync(Local(), selection);
        Select(("another.zip", Chosen));

        (await FailureOf(() => service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath)))).Problem.Should().Be(QbittorrentProblem.TorrentChanged);
        (await FailureOf(() => service.ApplyAsync(preview, new QbittorrentSendOptions(_tmp.GetFilePath("missing.torrent"))))).Problem.Should().Be(QbittorrentProblem.TorrentChanged);

        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task TorrentLargerThanARequest_ShouldNotBeSent()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);
        var preview = await service.PrepareAsync(Local(), selection);
        using (var stream = File.OpenWrite(TorrentPath))
        {
            stream.SetLength(QbittorrentService.MaxTorrentBytes + 1L);
        }

        (await FailureOf(() => service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath)))).Problem.Should().Be(QbittorrentProblem.TorrentTooLarge);
        server.Changes.Should().BeEmpty();
    }

    // =========================================================================
    // Torrent qBittorrent already has
    // =========================================================================

    [Fact]
    public async Task Preview_ShouldCountWhatIsCheckedAndWhatTheDatDoesNotKnow()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Chosen), ("c.zip", Excluded), ("d.zip", Unknown), ("e.zip", Unknown), ("f.zip", SizeDiffers), ("g.zip", Owned), ("h.zip", Owned));
        var server = new FakeQbittorrent();
        server.Torrents.Add(Present(selection, 1, 0, 6, 1, 0, 0, 1, 0));

        var preview = await CreateService(server).PrepareAsync(Local(), selection);

        server.Changes.Should().BeEmpty();
        preview.Torrent.Should().Be(new QbittorrentTorrent(selection.Torrent.InfoHashV1, "Set", "/downloads", true));
        preview.AlreadyChecked.Should().Be(new QbittorrentFiles(1, SizeOf(0)));
        preview.ToCheck.Should().Be(new QbittorrentFiles(1, SizeOf(1)));
        preview.OthersChecked.Should().Be(new QbittorrentFiles(3, SizeOf(2) + SizeOf(3) + SizeOf(6)));
        preview.UnknownChecked.Should().Be(new QbittorrentFiles(1, SizeOf(3)));
        preview.OwnedChecked.Should().Be(new QbittorrentFiles(1, SizeOf(6)));
        (preview.NeedsChoice, preview.SuggestsKeeping).Should().Be((true, true));
        (preview.Total(keepChecked: true).Count, preview.Total(keepChecked: false).Count).Should().Be((5, 2));
    }

    [Theory]
    [InlineData(true, new[] { 1, 1, 7, 1, 0 })]
    [InlineData(false, new[] { 1, 1, 0, 0, 0 })]
    public async Task PresentTorrent_ShouldBeStopped_ThenKeepTheOtherFilesOrNot(bool keepChecked, int[] expected)
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Chosen), ("c.zip", Excluded), ("d.zip", Unknown), ("e.zip", Excluded));
        var server = new FakeQbittorrent { ListsBeforePriorities = 1 };
        server.Torrents.Add(Present(selection, 1, 0, 7, 1, 0));
        var service = CreateService(server);

        var result = await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath, keepChecked, SavePath: "/elsewhere"));

        server.Torrents.Single().Files.Select(f => f.Priority).Should().Equal(expected);
        server.Torrents.Single().State.Should().Be("stoppedDL");
        server.Torrents.Single().SavePath.Should().Be("/downloads", "the folder of a torrent it has never changes");
        server.Changes.Should().Equal(keepChecked ? ["torrents/stop", "torrents/filePrio"] : new[] { "torrents/stop", "torrents/filePrio", "torrents/filePrio" });
        (result.IsNew, result.WasStopped, result.Checked.Count, result.Unchecked.Count, result.ToDownload.Count)
            .Should().Be((false, true, 1, keepChecked ? 0 : 2, keepChecked ? 4 : 2));
    }

    [Fact]
    public async Task HighPriority_ShouldBeKeptByAFileChosen()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Chosen), ("c.zip", Excluded));
        var server = new FakeQbittorrent();
        server.Torrents.Add(Present(selection, 7, 0, 1));
        var service = CreateService(server);

        await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath));

        server.Torrents.Single().Files.Select(f => f.Priority).Should().Equal(7, 1, 0);
    }

    [Theory]
    [InlineData(new[] { 1, 0, 0 }, false)]
    [InlineData(new[] { 1, 0, 1 }, true)]
    public async Task SelectionAlreadyRight_ShouldNotStopTheTorrent(int[] priorities, bool keepChecked)
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded), ("c.zip", Excluded));
        var server = new FakeQbittorrent();
        server.Torrents.Add(Present(selection, priorities));
        var service = CreateService(server);
        var preview = await service.PrepareAsync(Local(), selection);

        preview.HasChanges(keepChecked).Should().BeFalse();
        var result = await service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath, keepChecked));

        (result.HasChanged, result.WasStopped, result.Torrent.IsRunning).Should().Be((false, false, true));
        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task TorrentWithEveryFileChecked_ShouldSuggestOnlyTheChoice()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var server = new FakeQbittorrent();
        server.Torrents.Add(Present(selection));

        var preview = await CreateService(server).PrepareAsync(Local(), selection);

        (preview.IsAllChecked, preview.SuggestsKeeping, preview.NeedsChoice).Should().Be((true, false, true));
    }

    [Theory]
    [InlineData("stoppedDL", false)]
    [InlineData("stoppedUP", false)]
    [InlineData("missingFiles", false)]
    [InlineData("stalledUP", true)]
    [InlineData("queuedDL", true)]
    public async Task RunningTorrent_ShouldBeSaidSo(string state, bool isRunning)
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var server = new FakeQbittorrent();
        var torrent = Present(selection);
        torrent.State = state;
        server.Torrents.Add(torrent);
        var service = CreateService(server);
        var preview = await service.PrepareAsync(Local(), selection);

        preview.Torrent!.IsRunning.Should().Be(isRunning);
        (await service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath))).WasStopped.Should().Be(isRunning);
        server.Changes.First().Should().Be("torrents/stop", "it may have started since the preview");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(1000, true)]
    public async Task TorrentStillLoading_ShouldBeReadAgainUntilItsStateIsKnown(int listsWhileLoading, bool isRunning)
    {
        // Seen on qBittorrent 5.1.0: a torrent just added, stopped, is first in this state
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var torrent = Present(selection, 1, 0);
        torrent.State = "checkingResumeData";
        var server = new FakeQbittorrent();
        server.Torrents.Add(torrent);
        server.Intercept = (request, _) =>
        {
            if (request.Path == "torrents/info" && listsWhileLoading-- == 0)
            {
                torrent.State = "stoppedDL";
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };

        var preview = await CreateService(server).PrepareAsync(Local(), selection);

        preview.Torrent!.IsRunning.Should().Be(isRunning);
        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task HybridTorrent_ShouldBeFoundByItsVersion1Identifier_AndCalledByTheOther()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var other = new string('b', 40);
        var known = Present(selection);
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(new string('c', 40), "Other", new FileState("Other/a.zip", 1000)));
        server.Torrents.Add(new TorrentState(known.InfoHashV1, "Set", known.Files) { Hash = other });
        var service = CreateService(server);

        await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath));

        server.Torrents[1].Checked.Should().Equal("Set/a.zip");
        server.Torrents[0].State.Should().Be("downloading");
        server.Requests.Where(r => r.Path == "torrents/filePrio").Should().OnlyContain(r => r.Form["hash"] == other);
    }

    // =========================================================================
    // Files
    // =========================================================================

    [Theory]
    [InlineData("Set/")]
    [InlineData("")]
    [InlineData("Renamed by the user/")]
    public async Task Files_ShouldBeFoundWhateverTheFolderOfTheTorrent(string folder)
    {
        var selection = Select(("sub/a.zip", Chosen), ("sub/b.zip", Excluded), ("c.zip", Chosen));
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(
            selection.Torrent.InfoHashV1,
            "Set",
            [.. selection.Torrent.Files.Select(f => new FileState(folder + f.FullPath, f.Size))]));
        var service = CreateService(server);
        var preview = await service.PrepareAsync(Local(), selection);

        preview.NotFound.Should().BeEmpty();
        await service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath));

        server.Torrents.Single().Checked.Should().Equal(folder + "sub/a.zip", folder + "c.zip");
    }

    [Fact]
    public async Task SingleFileTorrent_ShouldBeFoundWithOrWithoutAFolder()
    {
        File.WriteAllBytes(TorrentPath, TorrentTestEncoder.Encode(TorrentTestEncoder.WithInfo(
            TorrentTestEncoder.Dict(("length", 5L), ("name", "Alpha (USA).iso"), ("pieces", new byte[20])))));
        var list = new TorrentReader().Read(TorrentPath);
        var selection = new TorrentSelectionResult(list, [new TorrentFileChoice(list.Files[0], Chosen)], [], []);

        foreach (var name in new[] { "Alpha (USA).iso", "Alpha (USA)/Alpha (USA).iso" })
        {
            var server = new FakeQbittorrent();
            server.Torrents.Add(new TorrentState(list.InfoHashV1, list.Name, new FileState(name, 5, 0)));

            (await CreateService(server).PrepareAsync(Local(), selection)).ToCheck.Count.Should().Be(1, name);
        }
    }

    [Fact]
    public async Task RenamedFile_ShouldBeNamed_AndTheRestApplied()
    {
        var selection = Select(("What?.zip", Chosen), ("a.zip", Chosen), ("b.zip", Excluded));
        FileState[] files = [new("Set/What_.zip", SizeOf(0)), new("Set/a.zip", SizeOf(1)), new("Set/b.zip", SizeOf(2))];
        var server = new FakeQbittorrent { Add = _ => new TorrentState(selection.Torrent.InfoHashV1, "Set", files) };
        var service = CreateService(server);

        var result = await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath));

        result.NotFound.Should().Equal("What?.zip");
        server.Torrents.Single().Checked.Should().Equal("Set/a.zip");
        (await service.PrepareAsync(Local(), selection)).NotFound.Should().Equal("What?.zip");
    }

    [Fact]
    public async Task FileOfAnotherSizeOrCase_ShouldNotBeTakenForTheOneChosen()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Chosen), ("c.zip", Chosen));
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(
            selection.Torrent.InfoHashV1,
            "Set",
            new FileState("Set/a.zip", SizeOf(0)),
            new FileState("Set/b.zip", 1),
            new FileState("Set/C.zip", SizeOf(2))));

        (await CreateService(server).PrepareAsync(Local(), selection)).NotFound.Should().Equal("b.zip", "c.zip");
    }

    [Fact]
    public async Task NoFileFound_ShouldChangeNothing()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(selection.Torrent.InfoHashV1, "Set", new FileState("Set/x.zip", SizeOf(0))));

        (await FailureOf(() => CreateService(server).PrepareAsync(Local(), selection))).Problem.Should().Be(QbittorrentProblem.NoFileFound);
        server.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task TorrentWithoutItsList_ShouldBeSaidSo()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(selection.Torrent.InfoHashV1, "Set"));

        (await FailureOf(() => CreateService(server).PrepareAsync(Local(), selection))).Problem.Should().Be(QbittorrentProblem.NoFileList);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"index":1,"name":"Set/a.zip","size":1000,"priority":1}]""")]
    [InlineData("""[{"name":"Set/a.zip","size":1000,"priority":1}]""")]
    [InlineData("""[{"index":0,"size":1000,"priority":1}]""")]
    [InlineData("""[{"index":0,"name":"Set/a.zip","size":-1,"priority":1}]""")]
    [InlineData("""[{"index":0,"name":"Set/a.zip","size":1000}]""")]
    public async Task UnexpectedListOfFiles_ShouldBeRefused(string list)
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent { Intercept = (r, _) => Task.FromResult(r.Path == "torrents/files" ? Text(list) : null) };
        server.Torrents.Add(Present(selection));

        (await FailureOf(() => CreateService(server).PrepareAsync(Local(), selection))).Problem.Should().Be(QbittorrentProblem.BadAnswer);
    }

    [Fact]
    public async Task IdentifierThatIsNotOne_ShouldNotBePutInARequest()
    {
        var selection = Select(("a.zip", Chosen));
        var server = new FakeQbittorrent();
        server.Torrents.Add(new TorrentState(selection.Torrent.InfoHashV1, "Set") { Hash = "all&deleteFiles=true" });

        (await FailureOf(() => CreateService(server).PrepareAsync(Local(), selection))).Problem.Should().Be(QbittorrentProblem.BadAnswer);
    }

    // =========================================================================
    // Changed or stopped on the way
    // =========================================================================

    [Fact]
    public async Task SelectionChangedSinceThePreview_ShouldNotBeTouched()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);
        var options = new QbittorrentSendOptions(TorrentPath);

        var absent = await service.PrepareAsync(Local(), selection);
        server.Torrents.Add(Present(selection));
        (await FailureOf(() => service.ApplyAsync(absent, options))).Problem.Should().Be(QbittorrentProblem.ChangedSincePreview);

        var present = await service.PrepareAsync(Local(), selection);
        server.Torrents.Single().Files[1].Priority = 0;
        (await FailureOf(() => service.ApplyAsync(present, options))).Problem.Should().Be(QbittorrentProblem.ChangedSincePreview);

        server.Torrents.Clear();
        var failure = await FailureOf(() => service.ApplyAsync(present, options));
        (failure.Problem, failure.Outcome).Should().Be((QbittorrentProblem.ChangedSincePreview, QbittorrentOutcome.Unchanged));
        server.Changes.Should().BeEmpty();
    }

    // The time is the one of the request of this path, once the preview is made
    [Theory]
    [InlineData("app/version", 1, QbittorrentOutcome.Unchanged, true)]
    [InlineData("torrents/info", 1, QbittorrentOutcome.Unchanged, true)]
    [InlineData("torrents/add", 1, QbittorrentOutcome.MaybeAdded, true)]
    [InlineData("torrents/info", 3, QbittorrentOutcome.MaybeAdded, true)]
    [InlineData("torrents/files", 1, QbittorrentOutcome.Added, true)]
    [InlineData("torrents/filePrio", 1, QbittorrentOutcome.PartlyApplied, true)]
    [InlineData("torrents/files", 2, QbittorrentOutcome.PartlyApplied, true)]
    [InlineData("torrents/files", 1, QbittorrentOutcome.Unchanged, false)]
    [InlineData("torrents/stop", 1, QbittorrentOutcome.PartlyApplied, false)]
    [InlineData("torrents/filePrio", 2, QbittorrentOutcome.PartlyApplied, false)]
    public async Task FailureOrCancellation_ShouldSayWhatIsLeft(string path, int time, QbittorrentOutcome expected, bool isNew)
    {
        foreach (var isCancelled in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            var selection = Select(("a.zip", Chosen), ("b.zip", Excluded), ("c.zip", Chosen));
            var server = new FakeQbittorrent { Add = _ => Present(selection) };
            if (!isNew)
            {
                server.Torrents.Add(Present(selection, 1, 1, 0));
            }

            var service = CreateService(server);
            var preview = await service.PrepareAsync(Local(), selection);
            var count = 0;
            server.Intercept = async (request, ct) =>
            {
                if (request.Path != path || ++count != time)
                {
                    return null;
                }

                if (isCancelled)
                {
                    await cancellation.CancelAsync();
                    ct.ThrowIfCancellationRequested();
                }

                throw new HttpRequestException(HttpRequestError.ConnectionError);
            };

            var failure = (await FluentActions.Awaiting(() => service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath), cancellation.Token))
                .Should().ThrowAsync<Exception>()).Which;

            if (isCancelled && expected == QbittorrentOutcome.Unchanged)
            {
                failure.Should().BeAssignableTo<OperationCanceledException>();
                continue;
            }

            var refusal = failure.Should().BeOfType<QbittorrentException>().Which;
            refusal.Outcome.Should().Be(expected);
            if (isCancelled)
            {
                refusal.Problem.Should().Be(QbittorrentProblem.Cancelled);
            }

            if (expected != QbittorrentOutcome.Unchanged && path != "torrents/stop")
            {
                server.Torrents.Should().NotContain(t => t.State != "stoppedDL");
            }
        }
    }

    [Fact]
    public async Task ChoiceSentAgainAfterAFailure_ShouldFinishIt()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var server = new FakeQbittorrent { Add = _ => Present(selection) };
        var service = CreateService(server);
        var preview = await service.PrepareAsync(Local(), selection);
        server.Intercept = (r, _) => r.Path == "torrents/filePrio" ? throw new HttpRequestException(HttpRequestError.ResponseEnded) : Task.FromResult<HttpResponseMessage?>(null);
        await FailureOf(() => service.ApplyAsync(preview, new QbittorrentSendOptions(TorrentPath)));
        server.Intercept = null;

        await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath));

        server.Torrents.Single().Checked.Should().Equal("Set/a.zip");
    }

    [Fact]
    public async Task SelectionNeverTaken_ShouldBeSaidSo()
    {
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        var server = new FakeQbittorrent { ListsBeforePriorities = int.MaxValue };
        server.Torrents.Add(Present(selection));
        var service = CreateService(server);

        var failure = await FailureOf(async () => await service.ApplyAsync(await service.PrepareAsync(Local(), selection), new QbittorrentSendOptions(TorrentPath)));

        (failure.Problem, failure.Outcome).Should().Be((QbittorrentProblem.NotApplied, QbittorrentOutcome.PartlyApplied));
        failure.Reason.Args["count"].Should().Be(1);
    }

    // =========================================================================
    // Safety
    // =========================================================================

    [Fact]
    public async Task NoRequest_ShouldStartRemoveOrConfigureAnything_AndNoMessageHoldTheKey()
    {
        const int moreThanTheRequests = 18;
        var i18n = new LocalizationService("en");
        var selection = Select(("a.zip", Chosen), ("b.zip", Excluded));
        foreach (var status in new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.Conflict, HttpStatusCode.InternalServerError, HttpStatusCode.Found })
        {
            for (var failing = 0; failing < moreThanTheRequests; failing++)
            {
                var server = new FakeQbittorrent { Version = "v5.3.1", ApiVersion = "2.16.2", ApiKey = Key, Add = _ => Present(selection) };
                var count = 0;
                server.Intercept = (_, _) => Task.FromResult(count++ == failing && status != HttpStatusCode.OK ? Text("refused", status) : null);
                var service = CreateService(server);
                try
                {
                    await service.ApplyAsync(await service.PrepareAsync(Local(Key), selection), new QbittorrentSendOptions(TorrentPath));
                }
                catch (QbittorrentException ex)
                {
                    (i18n.Format(ex.Reason) + i18n.Format(ex.Consequence) + ex).Should().NotContain(Key);
                }

                server.Requests.Select(r => r.Path).Should().BeSubsetOf(
                [
                    "app/version", "app/webapiVersion", "app/defaultSavePath", "app/preferences", "app/getDirectoryContent",
                    "torrents/info", "torrents/files", "torrents/add", "torrents/stop", "torrents/filePrio"
                ]);
                server.Requests.Should().OnlyContain(r => !r.Query.Contains(Key) && !r.Form.Values.Contains(Key));
            }
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request, cancellationToken);
    }
}
