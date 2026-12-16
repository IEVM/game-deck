using System.Net;
using System.Text;
using GameDeck.Infrastructure.Updates;

namespace GameDeck.Infrastructure.Tests.Updates;

/// <summary>Against GitHub's answers as they look, not GitHub itself.</summary>
public sealed class GitHubReleaseFeedTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_the_newest_release()
    {
        var github = new Answer(HttpStatusCode.OK, Latest("2026.12.17.1", "https://github.com/IEVM/game-deck/releases/tag/2026.12.17.1"));

        var release = await FeedFor(github).GetLatestAsync(Cancellation);

        release.Version.ToString().ShouldBe("2026.12.17.1");
        release.Page.ShouldBe(new Uri("https://github.com/IEVM/game-deck/releases/tag/2026.12.17.1"));
        release.PublishedAt.ShouldBe(new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));

        var request = github.Received.ShouldHaveSingleItem();
        request.RequestUri.ShouldBe(GitHubReleaseFeed.Latest);
        request.Headers.Authorization.ShouldBeNull();
        request.Headers.UserAgent.ToString().ShouldStartWith("GameDeck/");
        request.Headers.Accept.ToString().ShouldBe("application/vnd.github+json");
    }

    [Fact]
    public async Task Fails_when_GitHub_does_not_answer_with_a_release() =>
        await Should.ThrowAsync<HttpRequestException>(() =>
            FeedFor(new Answer(HttpStatusCode.NotFound, """{"message": "Not Found"}""")).GetLatestAsync(Cancellation));

    [Theory]
    [InlineData("v2026.12.17.1", "https://github.com/IEVM/game-deck/releases/tag/v2026.12.17.1")]
    [InlineData("2026.12.17.1", "https://example.com/releases/2026.12.17.1")]
    [InlineData("2026.12.17.1", "http://github.com/IEVM/game-deck/releases/tag/2026.12.17.1")]
    public async Task Refuses_a_release_that_is_not_one_of_GameDecks(string tag, string page) =>
        await Should.ThrowAsync<InvalidDataException>(() =>
            FeedFor(new Answer(HttpStatusCode.OK, Latest(tag, page))).GetLatestAsync(Cancellation));

    private static GitHubReleaseFeed FeedFor(Answer github) => new(new HttpClient(github));

    // The fields the feed reads, among some of the many others GitHub sends.
    private static string Latest(string tag, string page) => $$"""
        {
          "id": 1,
          "tag_name": "{{tag}}",
          "name": "{{tag}}",
          "html_url": "{{page}}",
          "draft": false,
          "prerelease": false,
          "published_at": "2026-12-17T09:30:00Z",
          "assets": []
        }
        """;

    private sealed class Answer(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Received { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Received.Add(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
