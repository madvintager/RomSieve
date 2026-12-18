using System.Net;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using Xunit;

namespace RomSieve.Core.Tests;

public sealed class UpdateCheckServiceTests
{
    private sealed class MockHttpMessageHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(response);
        }
    }

    private sealed class DelayedHttpMessageHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenNewerReleaseExists_ShouldReturnAvailable()
    {
        var json = """
            {
              "tag_name": "v1.2.0",
              "name": "RomSieve 1.2.0",
              "html_url": "https://github.com/madvintager/romsieve/releases/tag/v1.2.0",
              "body": "## Release notes",
              "prerelease": false
            }
            """;
        var mockResponse = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
        var handler = new MockHttpMessageHandler(mockResponse);
        using var client = new HttpClient(handler);
        var service = new UpdateCheckService(client);

        var result = await service.CheckForUpdatesAsync("1.0.0");

        result.IsUpdateAvailable.Should().BeTrue();
        result.LatestRelease.Should().NotBeNull();
        result.LatestRelease!.TagName.Should().Be("v1.2.0");
        result.LatestRelease.Version.Should().Be("1.2.0");
        result.LatestRelease.HtmlUrl.Should().Be("https://github.com/madvintager/romsieve/releases/tag/v1.2.0");
        result.Error.Should().BeNull();

        handler.LastRequest.Should().NotBeNull();
        handler.LastRequest!.Headers.UserAgent.ToString().Should().StartWith("RomSieve/");
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenSameOrOlderRelease_ShouldReturnUpToDate()
    {
        var json = """
            {
              "tag_name": "v1.0.0",
              "html_url": "https://github.com/madvintager/romsieve/releases/tag/v1.0.0"
            }
            """;
        var mockResponse = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
        using var client = new HttpClient(new MockHttpMessageHandler(mockResponse));
        var service = new UpdateCheckService(client);

        var result = await service.CheckForUpdatesAsync("1.0.0");

        result.IsUpdateAvailable.Should().BeFalse();
        result.LatestRelease.Should().NotBeNull();
        result.Error.Should().BeNull();
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenHttpError_ShouldReturnFailed()
    {
        var mockResponse = new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            ReasonPhrase = "rate limit exceeded"
        };
        using var client = new HttpClient(new MockHttpMessageHandler(mockResponse));
        var service = new UpdateCheckService(client);

        var result = await service.CheckForUpdatesAsync("1.0.0");

        result.IsUpdateAvailable.Should().BeFalse();
        result.Error.Should().Be(LocalizedMessage.Create("update.error_http", ("status", 403)));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenNoReleaseIsFound_ShouldReturnNotFound()
    {
        var mockResponse = new HttpResponseMessage(HttpStatusCode.NotFound);
        using var client = new HttpClient(new MockHttpMessageHandler(mockResponse));
        var service = new UpdateCheckService(client);

        var result = await service.CheckForUpdatesAsync("1.0.0");

        result.IsUpdateAvailable.Should().BeFalse();
        result.Error.Should().Be(LocalizedMessage.Create("update.error_not_found"));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenResponseIsNotARelease_ShouldReturnFailed()
    {
        var mockResponse = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        };
        using var client = new HttpClient(new MockHttpMessageHandler(mockResponse));

        var result = await new UpdateCheckService(client).CheckForUpdatesAsync("1.0.0");

        result.Error.Should().Be(LocalizedMessage.Create("update.error_invalid_response"));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenTimedOut_ShouldReturnFailed()
    {
        using var client = new HttpClient(new DelayedHttpMessageHandler(TimeSpan.FromSeconds(10)));
        var service = new UpdateCheckService(client, timeout: TimeSpan.FromMilliseconds(50));

        var result = await service.CheckForUpdatesAsync("1.0.0");

        result.IsUpdateAvailable.Should().BeFalse();
        result.Error.Should().Be(LocalizedMessage.Create("update.error_timeout"));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenCancelledByCaller_ShouldThrow()
    {
        using var client = new HttpClient(new DelayedHttpMessageHandler(TimeSpan.FromSeconds(10)));
        var service = new UpdateCheckService(client);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var act = () => service.CheckForUpdatesAsync("1.0.0", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static UpdateCheckService ServiceAnswering(string json, out MockHttpMessageHandler handler)
    {
        handler = new MockHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });
        return new UpdateCheckService(new HttpClient(handler));
    }

    [Fact]
    public async Task GetReleasesSinceAsync_ShouldGiveEveryNewerReleaseNewestFirst()
    {
        var service = ServiceAnswering("""
            [
              { "tag_name": "v1.9.1", "body": "notes of 1.9.1", "published_at": "2026-11-10T14:45:25Z" },
              { "tag_name": "v1.10.0", "body": "notes of 1.10.0" },
              { "tag_name": "v2.0.0-beta1", "prerelease": true },
              { "tag_name": "v3.0.0", "draft": true },
              { "tag_name": "nightly" },
              { "tag_name": "" },
              null,
              { "tag_name": "v1.9.0", "body": "the running version" },
              { "tag_name": "v1.8.0" }
            ]
            """, out var handler);

        var result = await service.GetReleasesSinceAsync("1.9.0");

        result.Error.Should().BeNull();
        result.Releases.Select(r => (r.Version, r.Body)).Should().Equal(("1.10.0", "notes of 1.10.0"), ("1.9.1", "notes of 1.9.1"));
        result.Releases[1].PublishedAt.Should().Be(new DateTimeOffset(2026, 11, 10, 14, 45, 25, TimeSpan.Zero));
        handler.LastRequest!.RequestUri!.AbsolutePath.Should().Be("/repos/madvintager/romsieve/releases");
        handler.LastRequest.Headers.UserAgent.ToString().Should().StartWith("RomSieve/");
    }

    [Fact]
    public async Task GetReleasesSinceAsync_WhenUpToDate_ShouldGiveNothing()
    {
        var result = await ServiceAnswering("""[{ "tag_name": "v1.0.0" }]""", out _).GetReleasesSinceAsync("1.0.0");

        result.Releases.Should().BeEmpty();
        result.Error.Should().BeNull();
    }

    [Fact]
    public async Task GetReleasesSinceAsync_WhenGitHubFails_ShouldTellWhy()
    {
        using var refused = new HttpClient(new MockHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        (await new UpdateCheckService(refused).GetReleasesSinceAsync("1.0.0")).Error
            .Should().Be(LocalizedMessage.Create("update.error_http", ("status", 403)));

        using var slow = new HttpClient(new DelayedHttpMessageHandler(TimeSpan.FromSeconds(10)));
        (await new UpdateCheckService(slow, timeout: TimeSpan.FromMilliseconds(50)).GetReleasesSinceAsync("1.0.0")).Error
            .Should().Be(LocalizedMessage.Create("update.error_timeout"));

        var unexpected = await ServiceAnswering("""{ "message": "not a list" }""", out _).GetReleasesSinceAsync("1.0.0");
        unexpected.Error.Should().NotBeNull();
        unexpected.Releases.Should().BeEmpty();
    }

    [Fact]
    public async Task GetReleasesSinceAsync_WhenCancelledByCaller_ShouldThrow()
    {
        using var client = new HttpClient(new DelayedHttpMessageHandler(TimeSpan.FromSeconds(10)));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var act = () => new UpdateCheckService(client).GetReleasesSinceAsync("1.0.0", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
