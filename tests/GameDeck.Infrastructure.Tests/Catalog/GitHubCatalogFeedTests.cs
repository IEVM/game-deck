using System.Net;
using System.Text;
using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using GameDeck.Infrastructure.Catalog;

namespace GameDeck.Infrastructure.Tests.Catalog;

/// <summary>Against GitHub's answers as they look, not GitHub itself.</summary>
public sealed class GitHubCatalogFeedTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_the_newest_catalog_release_with_its_notes()
    {
        var github = new GitHub { [GitHubCatalogFeed.Latest] = Json(Latest("2026.12.19.1", "https://github.com/IEVM/game-deck-catalog/releases/tag/2026.12.19.1", "\"Minecraft and Enshrouded.\"")) };

        var release = await new GitHubCatalogFeed(new HttpClient(github)).GetLatestAsync(Cancellation);

        release.ShouldBe(new CatalogRelease(
            Version("2026.12.19.1"),
            new Uri("https://github.com/IEVM/game-deck-catalog/releases/tag/2026.12.19.1"),
            new DateTimeOffset(2026, 12, 19, 22, 47, 50, TimeSpan.Zero),
            "Minecraft and Enshrouded."));
        var request = github.Received.ShouldHaveSingleItem();
        request.Headers.Authorization.ShouldBeNull();
        request.Headers.UserAgent.ToString().ShouldStartWith("GameDeck/");
        request.Headers.Accept.ToString().ShouldBe("application/vnd.github+json");
    }

    [Fact]
    public async Task Keeps_release_notes_short_and_takes_none_as_empty()
    {
        var notes = new string('x', CatalogRelease.MaxNotesLength + 10);
        var page = "https://github.com/IEVM/game-deck-catalog/releases/tag/2026.12.19.1";

        (await FeedAnswering(Latest("2026.12.19.1", page, $"\"{notes}\"")).GetLatestAsync(Cancellation)).Notes.Length.ShouldBe(CatalogRelease.MaxNotesLength);
        (await FeedAnswering(Latest("2026.12.19.1", page, "null")).GetLatestAsync(Cancellation)).Notes.ShouldBe("");
    }

    [Theory]
    [InlineData("v2026.12.19.1", "https://github.com/IEVM/game-deck-catalog/releases/tag/v2026.12.19.1")]
    [InlineData("2026.12.19.1", "https://github.com/IEVM/game-deck/releases/tag/2026.12.19.1")]
    [InlineData("2026.12.19.1", "https://example.com/IEVM/game-deck-catalog/releases/tag/2026.12.19.1")]
    [InlineData("2026.12.19.1", "http://github.com/IEVM/game-deck-catalog/releases/tag/2026.12.19.1")]
    public async Task Refuses_a_release_that_is_not_one_of_the_catalogs(string tag, string page) =>
        await Should.ThrowAsync<InvalidDataException>(() => FeedAnswering(Latest(tag, page, "\"\"")).GetLatestAsync(Cancellation));

    [Fact]
    public async Task Fails_when_GitHub_does_not_answer_with_a_release() =>
        await Should.ThrowAsync<HttpRequestException>(() => new GitHubCatalogFeed(new HttpClient(new GitHub())).GetLatestAsync(Cancellation));

    [Fact]
    public async Task Downloads_a_versions_archive_and_checksum_from_its_release_on_GitHub()
    {
        var version = Version("2026.12.19.1");
        var github = new GitHub
        {
            [new Uri("https://github.com/IEVM/game-deck-catalog/releases/download/2026.12.19.1/catalog.tar.gz")] = Bytes([1, 2, 3]),
            [new Uri("https://github.com/IEVM/game-deck-catalog/releases/download/2026.12.19.1/catalog.tar.gz.sha256")] = Bytes(Encoding.UTF8.GetBytes("abc  catalog.tar.gz\n")),
        };

        var download = await new GitHubCatalogFeed(new HttpClient(github)).DownloadAsync(version, Cancellation);

        download.Archive.ShouldBe([1, 2, 3]);
        download.Checksum.ShouldBe("abc  catalog.tar.gz\n");
    }

    [Fact]
    public async Task Reads_no_further_than_just_past_the_largest_archive_and_checksum()
    {
        var version = Version("2026.12.19.1");
        var github = new GitHub
        {
            [GitHubCatalogFeed.Asset(version, "catalog.tar.gz")] = Bytes(new byte[3 * CatalogArchive.MaxLength]),
            [GitHubCatalogFeed.Asset(version, "catalog.tar.gz.sha256")] = Bytes(new byte[3 * CatalogArchive.MaxChecksumLength]),
        };

        var download = await new GitHubCatalogFeed(new HttpClient(github)).DownloadAsync(version, Cancellation);

        download.Archive.Length.ShouldBe(CatalogArchive.MaxLength + 1);
        download.Checksum.Length.ShouldBe(CatalogArchive.MaxChecksumLength + 1);
    }

    private static GitHubCatalogFeed FeedAnswering(string json) =>
        new(new HttpClient(new GitHub { [GitHubCatalogFeed.Latest] = Json(json) }));

    private static ReleaseVersion Version(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new ArgumentException(text, nameof(text));

    // The fields the feed reads, among some of the many others GitHub sends.
    private static string Latest(string tag, string page, string body) => $$"""
        {
          "id": 1,
          "tag_name": "{{tag}}",
          "name": "{{tag}}",
          "html_url": "{{page}}",
          "draft": false,
          "prerelease": false,
          "published_at": "2026-12-19T22:47:50Z",
          "body": {{body}},
          "assets": []
        }
        """;

    private static Func<HttpContent> Json(string json) => () => new StringContent(json, Encoding.UTF8, "application/json");

    private static Func<HttpContent> Bytes(byte[] bytes) => () => new ByteArrayContent(bytes);

    /// <summary>Answers each address it knows with its content, and any other with 404 Not Found.</summary>
    private sealed class GitHub : HttpMessageHandler
    {
        private readonly Dictionary<Uri, Func<HttpContent>> _answers = [];

        public List<HttpRequestMessage> Received { get; } = [];

        public Func<HttpContent> this[Uri address]
        {
            set => _answers[address] = value;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Received.Add(request);
            return Task.FromResult(_answers.TryGetValue(request.RequestUri!, out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = content() }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"message": "Not Found"}""") });
        }
    }
}
