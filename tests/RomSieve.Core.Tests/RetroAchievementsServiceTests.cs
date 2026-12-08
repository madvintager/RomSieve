using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using Xunit;

namespace RomSieve.Core.Tests;

/// <summary>
/// The RetroAchievements data and the key of the user: the answers of <c>API_GetGameList</c> read and cached, and the
/// rules of a reasonable use of the API (one request at a time with a pause, never twice in 24 hours for a system, only
/// the systems whose hashes RomSieve computes, a stop at the first refusal). No test reaches the network: the answers
/// are synthetic, written by a test handler, and no RetroAchievements data is kept in the repository.
/// </summary>
public sealed class RetroAchievementsServiceTests : IDisposable
{
    private const string Key = "TestKey0123456789abcdefTestKey99";

    // Hashes of no real ROM
    private const string HashA = "0123456789abcdef0123456789abcdef";
    private const string HashB = "fedcba9876543210fedcba9876543210";
    private const string HashC = "00112233445566778899aabbccddeeff";

    private static readonly FrontendPlatformService Platforms = new();

    private readonly TempDirectoryFixture _tmp = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
    private readonly TestHandler _handler = new();
    private readonly List<TimeSpan> _pauses = [];

    public void Dispose() => _tmp.Dispose();

    private RetroAchievementsService CreateService(HttpClient? client = null)
    {
        var service = new RetroAchievementsService(
            Path.Combine(_tmp.Path, "cache", RetroAchievementsService.CacheFileName),
            Path.Combine(_tmp.Path, "config", RetroAchievementsService.KeyFileName),
            client ?? new HttpClient(_handler),
            Platforms,
            _clock);
        service.Pause = (delay, ct) =>
        {
            _pauses.Add(delay);
            return Task.CompletedTask;
        };
        return service;
    }

    private static HttpResponseMessage Games(params (int Id, string Title, string[] Hashes)[] games) =>
        Json(JsonSerializer.Serialize(games.Select(g => new Dictionary<string, object>
        {
            ["Title"] = g.Title,
            ["ID"] = g.Id,
            ["ConsoleID"] = 7,
            ["NumAchievements"] = 10 + g.Id,
            ["Points"] = 100 + g.Id,
            ["DateModified"] = "2026-01-01 00:00:00",
            ["Hashes"] = g.Hashes
        })));

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Status(HttpStatusCode status) =>
        new(status) { Content = new StringContent("""{"message":"Unauthenticated."}""", Encoding.UTF8, "application/json") };

    // =========================================================================
    // Answers and cache
    // =========================================================================

    [Fact]
    public async Task Update_ShouldDownloadEachSystem_AndKeepItInTheCache()
    {
        _handler.Answer(4, () => Games((1, "Game One", [HashA]), (2, "~Hack~ Game Two", [HashB, HashC])));
        _handler.Answer(1, () => Games((3, "Game Three", [HashC])));
        var service = CreateService();

        var result = await service.UpdateAsync(Key, [4, 1]);

        result.Succeeded.Should().BeTrue();
        result.Stop.Should().Be(RetroAchievementsUpdateStop.None);
        result.Systems.Should().Equal(
            new RetroAchievementsSystemOutcome(4, RetroAchievementsSystemStatus.Downloaded, 2),
            new RetroAchievementsSystemOutcome(1, RetroAchievementsSystemStatus.Downloaded, 1));

        var loaded = service.Load();
        loaded.Warning.Should().BeNull();
        loaded.Data.Systems.Keys.Should().BeEquivalentTo([4, 1]);
        loaded.Data.Systems[4].DownloadedAt.Should().Be(_clock.Now);
        var two = loaded.Data.Systems[4].FindByMd5(HashB)!;
        two.Should().BeEquivalentTo(new RetroAchievementsGame(2, "~Hack~ Game Two", 12, 102, [HashB, HashC]));
        loaded.Data.Find([4], HashC)!.Id.Should().Be(2, "a hash is searched in the systems given only");
        loaded.Data.Find([1], HashC)!.Id.Should().Be(3);
        loaded.Data.Find([1], HashA).Should().BeNull();
    }

    [Fact]
    public async Task Answer_WithLowerCaseKeys_ShouldBeRead_AsTheDocumentationShowsBoth()
    {
        _handler.Answer(4, () => Json($$"""[{"title":"Game","id":5,"numAchievements":"7","points":70,"hashes":["{{HashA}}"]}]"""));
        var service = CreateService();

        await service.UpdateAsync(Key, [4]);

        service.Load().Data.Systems[4].FindByMd5(HashA).Should().BeEquivalentTo(new RetroAchievementsGame(5, "Game", 7, 70, [HashA]));
    }

    [Fact]
    public async Task Hashes_InUpperCase_ShouldBeFound_AndAnythingButAnMd5LeftOut()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA.ToUpperInvariant(), "not-a-hash", HashA, "", HashB[..31]])));
        var service = CreateService();

        await service.UpdateAsync(Key, [4]);

        var game = service.Load().Data.Systems[4].FindByMd5(HashA)!;
        game.Hashes.Should().Equal(HashA);
        service.Load().Data.Find([4], HashA.ToUpperInvariant())!.Id.Should().Be(1);
    }

    [Fact]
    public void Cache_Missing_ShouldGiveNoData_AndNoWarning()
    {
        var loaded = CreateService().Load();

        loaded.Data.Systems.Should().BeEmpty();
        loaded.Warning.Should().BeNull();
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"version":1,"systems":[{"id":"seven"}]}""")]
    [InlineData("""{"version":1,"systems":[{"id":7,"downloaded_at":"yesterday","games":[]}]}""")]
    [InlineData("[]")]
    public void Cache_Unreadable_ShouldGiveAWarning_NeverAnException(string content)
    {
        var service = CreateService();
        _tmp.WriteText(Path.Combine("cache", RetroAchievementsService.CacheFileName), content);

        var loaded = service.Load();

        loaded.Data.Systems.Should().BeEmpty();
        loaded.Warning!.Key.Should().Be("log.retroachievements_cache_unreadable");
    }

    [Fact]
    public void Cache_OfANewerVersion_ShouldGiveAWarning_AndNoData()
    {
        var service = CreateService();
        _tmp.WriteText(Path.Combine("cache", RetroAchievementsService.CacheFileName), """{"version":99,"systems":[]}""");

        var loaded = service.Load();

        loaded.Data.Systems.Should().BeEmpty();
        loaded.Warning!.Key.Should().Be("log.retroachievements_cache_newer");
    }

    [Fact]
    public async Task Cache_ShouldOnlyKeepWhatRomSieveUses()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        var service = CreateService();

        await service.UpdateAsync(Key, [4]);

        var text = File.ReadAllText(service.CachePath);
        text.Should().NotContain("ConsoleID").And.NotContain("DateModified").And.NotContain("ImageIcon");
        text.Should().Contain("\"version\":1");
    }

    // =========================================================================
    // Reasonable use of the API
    // =========================================================================

    [Fact]
    public async Task Requests_ShouldBeOneAtATime_WithAPauseBetweenTwo_AndOnlyAskTheListOfTheGames()
    {
        foreach (var id in new[] { 4, 1, 3 })
        {
            _handler.Answer(id, () => Games((id, "Game", [HashA])));
        }

        var service = CreateService();

        await service.UpdateAsync(Key, [4, 1, 3]);

        _handler.MaxConcurrent.Should().Be(1);
        _pauses.Should().Equal(Enumerable.Repeat(RetroAchievementsService.PauseBetweenRequests, 2), "a pause between two requests, none before the first");
        RetroAchievementsService.PauseBetweenRequests.Should().Be(TimeSpan.FromSeconds(2));
        _handler.Requests.Select(r => r.Uri.AbsolutePath).Should().AllBe("/API/API_GetGameList.php");
        _handler.Requests.Select(r => r.SystemId).Should().Equal(4, 1, 3);
        foreach (var request in _handler.Requests)
        {
            var query = request.Uri.Query;
            query.Should().Contain("f=1").And.Contain("h=1").And.Contain($"y={Key}");
            request.UserAgent.Should().StartWith("RomSieve/").And.Contain("(");
        }
    }

    [Fact]
    public async Task System_DownloadedLessThan24HoursAgo_ShouldNotBeAskedAgain()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        var service = CreateService();
        await service.UpdateAsync(Key, [4]);

        _clock.Now += TimeSpan.FromHours(23);
        var second = await service.UpdateAsync(Key, [4]);

        second.Systems.Single().Status.Should().Be(RetroAchievementsSystemStatus.UpToDate);
        second.Succeeded.Should().BeTrue();
        _handler.Requests.Should().HaveCount(1);

        _clock.Now += TimeSpan.FromHours(1);
        var third = await service.UpdateAsync(Key, [4]);

        third.Systems.Single().Status.Should().Be(RetroAchievementsSystemStatus.Downloaded);
        _handler.Requests.Should().HaveCount(2);
        RetroAchievementsService.MinimumInterval.Should().Be(TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task System_WhoseHashesRomSieveDoesNotCompute_ShouldNeverBeAsked()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        var service = CreateService();

        // PlayStation (a disc), Amstrad CPC (one hash per disk), a number of no system
        var result = await service.UpdateAsync(Key, [12, 37, 9999, 4]);

        _handler.Requests.Select(r => r.SystemId).Should().Equal(4);
        result.Systems.Select(s => s.Status).Should().Equal(
            RetroAchievementsSystemStatus.Unsupported, RetroAchievementsSystemStatus.Unsupported,
            RetroAchievementsSystemStatus.Unsupported, RetroAchievementsSystemStatus.Downloaded);
        _pauses.Should().BeEmpty();
    }

    [Fact]
    public void SupportedSystems_ShouldBeThoseWhoseHashesRomSieveComputes()
    {
        var supported = CreateService().SupportedSystems;

        supported.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        supported.Should().Contain([1, 2, 3, 4, 7, 8, 13, 29, 51, 81]);
        supported.Should().NotContain([12, 16, 18, 37, 38, 47, 27], "discs, disks hashed one by one and the arcade are never downloaded");
    }

    [Fact]
    public async Task TooManyRequests_ShouldStopTheUpdate_AndRefuseTheNextOneUntilTheServerSaysSo()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        _handler.Answer(1, () =>
        {
            var answer = Status(HttpStatusCode.TooManyRequests);
            answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
            return answer;
        });
        _handler.Answer(3, () => Games((3, "Game", [HashC])));
        var service = CreateService();

        var result = await service.UpdateAsync(Key, [4, 1, 3]);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.TooManyRequests);
        result.HttpStatus.Should().Be(429);
        result.Systems.Select(s => s.Status).Should().Equal(
            RetroAchievementsSystemStatus.Downloaded, RetroAchievementsSystemStatus.Failed, RetroAchievementsSystemStatus.NotRequested);
        _handler.Requests.Select(r => r.SystemId).Should().Equal(4, 1);
        service.Load().Data.RetryAfter.Should().Be(_clock.Now + TimeSpan.FromMinutes(10));
        service.Load().Data.Systems.Keys.Should().Equal(4);

        _clock.Now += TimeSpan.FromMinutes(9);
        var refused = await service.UpdateAsync(Key, [1, 3]);

        refused.Stop.Should().Be(RetroAchievementsUpdateStop.RetryLater);
        refused.Systems.Should().OnlyContain(s => s.Status == RetroAchievementsSystemStatus.NotRequested);
        _handler.Requests.Should().HaveCount(2, "nothing is asked before the time the server gave");

        _clock.Now += TimeSpan.FromMinutes(1);
        _handler.Answer(1, () => Games((2, "Game", [HashB])));
        var after = await service.UpdateAsync(Key, [1, 3]);

        after.Succeeded.Should().BeTrue();
        service.Load().Data.RetryAfter.Should().BeNull();
    }

    [Fact]
    public async Task TooManyRequests_WithoutRetryAfter_ShouldWaitAnHour()
    {
        _handler.Answer(4, () => Status(HttpStatusCode.TooManyRequests));
        var service = CreateService();

        await service.UpdateAsync(Key, [4]);

        service.Load().Data.RetryAfter.Should().Be(_clock.Now + TimeSpan.FromHours(1));
        RetroAchievementsService.DefaultRetryAfter.Should().Be(TimeSpan.FromHours(1));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task KeyRefused_ShouldStopEverything_AndKeepThePreviousData(HttpStatusCode status)
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        var service = CreateService();
        await service.UpdateAsync(Key, [4]);
        _clock.Now += TimeSpan.FromDays(2);
        _handler.Answer(4, () => Status(status));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));

        var result = await service.UpdateAsync(Key, [4, 1]);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.KeyRefused);
        result.HttpStatus.Should().Be((int)status);
        result.Systems.Select(s => s.Status).Should().Equal(RetroAchievementsSystemStatus.Failed, RetroAchievementsSystemStatus.NotRequested);
        result.Systems[0].GameCount.Should().Be(1, "the system keeps its previous data");
        service.Load().Data.Systems[4].FindByMd5(HashA).Should().NotBeNull();
        _handler.Requests.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ServerError_ShouldStopTheUpdate(HttpStatusCode status)
    {
        _handler.Answer(4, () => Status(status));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));
        var service = CreateService();

        var result = await service.UpdateAsync(Key, [4, 1]);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.ServerError);
        result.Systems.Select(s => s.Status).Should().Equal(RetroAchievementsSystemStatus.Failed, RetroAchievementsSystemStatus.NotRequested);
        _handler.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task OtherHttpError_ShouldFailItsSystemOnly_AndGoOn()
    {
        _handler.Answer(4, () => Status(HttpStatusCode.NotFound));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));
        var service = CreateService();

        var result = await service.UpdateAsync(Key, [4, 1]);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.None);
        result.Succeeded.Should().BeFalse();
        result.Systems.Should().Equal(
            new RetroAchievementsSystemOutcome(4, RetroAchievementsSystemStatus.Failed, 0, 404),
            new RetroAchievementsSystemOutcome(1, RetroAchievementsSystemStatus.Downloaded, 1));
    }

    [Theory]
    [InlineData("""{"Error":"Something went wrong"}""")]
    [InlineData("[{\"ID\":1,\"Title\":\"Game\",\"Hashes\":[")]
    [InlineData("<html>maintenance</html>")]
    public async Task UnreadableAnswer_ShouldFailItsSystem_AndKeepItsPreviousData(string answer)
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        var service = CreateService();
        await service.UpdateAsync(Key, [4]);
        _clock.Now += TimeSpan.FromDays(2);
        _handler.Answer(4, () => Json(answer));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));

        var result = await service.UpdateAsync(Key, [4, 1]);

        result.Systems.Should().Equal(
            new RetroAchievementsSystemOutcome(4, RetroAchievementsSystemStatus.Failed, 1),
            new RetroAchievementsSystemOutcome(1, RetroAchievementsSystemStatus.Downloaded, 1));
        service.Load().Data.Systems[4].DownloadedAt.Should().Be(_clock.Now - TimeSpan.FromDays(2));
    }

    [Fact]
    public async Task NoAnswer_ShouldStopTheUpdate_AndNeverKeepTheMessageOfTheError()
    {
        // The message of a network error can name the request, and so the key
        _handler.Answer(4, () => throw new HttpRequestException($"No such host: {RetroAchievementsService.ApiBase}API_GetGameList.php?y={Key}"));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));
        var service = CreateService();

        var result = await service.UpdateAsync(Key, [4, 1]);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.NetworkError);
        result.Systems.Select(s => s.Status).Should().Equal(RetroAchievementsSystemStatus.Failed, RetroAchievementsSystemStatus.NotRequested);
        ResultText(result).Should().NotContain(Key);
    }

    [Fact]
    public async Task TimeOut_ShouldStopTheUpdate_AsANetworkError()
    {
        _handler.Answer(4, async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Games((1, "Game", [HashA]));
        });
        var service = CreateService(new HttpClient(_handler) { Timeout = TimeSpan.FromMilliseconds(100) });

        var result = await service.UpdateAsync(Key, [4]);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.NetworkError);
    }

    [Fact]
    public async Task Cancellation_ShouldKeepTheSystemsAlreadyReceived()
    {
        using var cts = new CancellationTokenSource();
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        _handler.Answer(1, async ct =>
        {
            cts.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return Games((2, "Game", [HashB]));
        });
        _handler.Answer(3, () => Games((3, "Game", [HashC])));
        var service = CreateService();

        var result = await service.UpdateAsync(Key, [4, 1, 3], cancellationToken: cts.Token);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.Cancelled);
        result.Systems.Select(s => s.Status).Should().Equal(
            RetroAchievementsSystemStatus.Downloaded, RetroAchievementsSystemStatus.NotRequested, RetroAchievementsSystemStatus.NotRequested);
        service.Load().Data.Systems.Keys.Should().Equal(4);
        _handler.Requests.Select(r => r.SystemId).Should().Equal(4, 1);
    }

    [Fact]
    public async Task Cancellation_DuringThePause_ShouldAskNothingMore()
    {
        using var cts = new CancellationTokenSource();
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));
        var service = CreateService();
        service.Pause = (delay, ct) =>
        {
            cts.Cancel();
            return Task.Delay(delay, ct);
        };

        var result = await service.UpdateAsync(Key, [4, 1], cancellationToken: cts.Token);

        result.Stop.Should().Be(RetroAchievementsUpdateStop.Cancelled);
        _handler.Requests.Select(r => r.SystemId).Should().Equal(4);
    }

    [Fact]
    public async Task Progress_ShouldCountTheSystemsToDownload()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        _handler.Answer(1, () => Games((2, "Game", [HashB])));
        var service = CreateService();
        var reports = new List<RetroAchievementsUpdateProgress>();

        await service.UpdateAsync(Key, [4, 12, 1], new SynchronousProgress(reports.Add));

        reports.Should().Equal(
            new RetroAchievementsUpdateProgress(0, 2, 4),
            new RetroAchievementsUpdateProgress(1, 2, 1),
            new RetroAchievementsUpdateProgress(2, 2, 0));
    }

    [Fact]
    public void HttpClient_ShouldAskForCompressedAnswers_WithATimeOutSuitedToTheLargestOnes()
    {
        using var handler = RetroAchievementsService.CreateHandler();
        handler.AutomaticDecompression.Should().Be(DecompressionMethods.All);

        using var client = RetroAchievementsService.CreateHttpClient();
        client.Timeout.Should().Be(TimeSpan.FromSeconds(60));
    }

    // =========================================================================
    // Key
    // =========================================================================

    [Fact]
    public void Key_ShouldBeKeptInItsOwnFile_AndRemovedWhenEmpty()
    {
        var service = CreateService();
        service.LoadApiKey().Should().BeNull();

        service.SaveApiKey($"  {Key} ");

        service.LoadApiKey().Should().Be(Key);
        Path.GetFileName(service.KeyPath).Should().Be("retroachievements.json");
        File.ReadAllText(service.KeyPath).Should().Contain("\"api_key\"");

        service.SaveApiKey("   ");

        File.Exists(service.KeyPath).Should().BeFalse();
        service.LoadApiKey().Should().BeNull();
    }

    [Fact]
    public void Key_ShouldBeReadableByTheUserAlone_WhereTheSystemHasSuchRights()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var service = CreateService();
        service.SaveApiKey(Key);

        File.GetUnixFileMode(service.KeyPath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":1,"api_key":42}""")]
    public void Key_InAnUnreadableFile_ShouldBeNone(string content)
    {
        var service = CreateService();
        _tmp.WriteText(Path.Combine("config", RetroAchievementsService.KeyFileName), content);

        service.LoadApiKey().Should().BeNull();
    }

    [Fact]
    public void Paths_ShouldBeNextToTheCrcCache_AndNextToTheConfiguration()
    {
        var crc = Path.Combine(_tmp.Path, "caches", "crc_cache.json");
        var config = Path.Combine(_tmp.Path, "settings", "config.json");

        RetroAchievementsService.CachePathNextTo(crc).Should().Be(Path.Combine(_tmp.Path, "caches", "retroachievements_cache.json"));
        RetroAchievementsService.KeyPathNextTo(config).Should().Be(Path.Combine(_tmp.Path, "settings", "retroachievements.json"));
    }

    [Fact]
    public async Task Key_ShouldNeverAppear_InTheCacheNorInAResult()
    {
        _handler.Answer(4, () => Games((1, "Game", [HashA])));
        _handler.Answer(1, () => Status(HttpStatusCode.Unauthorized));
        var service = CreateService();
        service.SaveApiKey(Key);

        var result = await service.UpdateAsync(Key, [4, 1]);

        File.ReadAllText(service.CachePath).Should().NotContain(Key);
        ResultText(result).Should().NotContain(Key);
    }

    [Fact]
    public async Task Update_WithoutAKey_ShouldBeRefusedBeforeAnyRequest()
    {
        var service = CreateService();

        var update = () => service.UpdateAsync("  ", [4]);

        await update.Should().ThrowAsync<ArgumentException>();
        _handler.Requests.Should().BeEmpty();
    }

    private static string ResultText(RetroAchievementsUpdateResult result) =>
        string.Join("\n", new object[] { result }.Concat(result.Systems));

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SynchronousProgress(Action<RetroAchievementsUpdateProgress> report) : IProgress<RetroAchievementsUpdateProgress>
    {
        public void Report(RetroAchievementsUpdateProgress value) => report(value);
    }

    private sealed record SentRequest(Uri Uri, int SystemId, string UserAgent);

    /// <summary>Answers each system with what the test gave it, and records the requests and how many ran at once.</summary>
    private sealed class TestHandler : HttpMessageHandler
    {
        private readonly Dictionary<int, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = [];
        private int _running;

        public List<SentRequest> Requests { get; } = [];

        public int MaxConcurrent { get; private set; }

        public void Answer(int systemId, Func<HttpResponseMessage> answer) =>
            _answers[systemId] = _ => Task.FromResult(answer());

        public void Answer(int systemId, Func<CancellationToken, Task<HttpResponseMessage>> answer) =>
            _answers[systemId] = answer;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var running = Interlocked.Increment(ref _running);
            MaxConcurrent = Math.Max(MaxConcurrent, running);
            try
            {
                var uri = request.RequestUri!;
                var system = int.Parse(System.Web.HttpUtility.ParseQueryString(uri.Query)["i"]!, System.Globalization.CultureInfo.InvariantCulture);
                lock (Requests)
                {
                    Requests.Add(new SentRequest(uri, system, request.Headers.UserAgent.ToString()));
                }

                return _answers.TryGetValue(system, out var answer)
                    ? await answer(cancellationToken)
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }
}
