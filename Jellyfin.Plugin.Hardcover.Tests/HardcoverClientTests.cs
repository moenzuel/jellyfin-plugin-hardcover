using System.Net;
using System.Text;
using Jellyfin.Plugin.Hardcover.Hardcover;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Hardcover.Tests;

public sealed class HardcoverClientTests
{
    private static readonly HardcoverAuthCredentials TestCredentials =
        new("test-secret-token", HardcoverAuthScheme.PersonalApiToken);

    [Fact]
    public async Task GetMeAsync_ParsesArrayMeResponseAndSendsBearerHeader()
    {
        HttpRequestMessage? capturedRequest = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            capturedRequest = req;
            return JsonResponse("""{"data":{"me":[{"id":42,"username":"bryan"}]}}""");
        });

        var client = CreateClient(handler);
        var identity = await client.GetMeAsync(TestCredentials, CancellationToken.None);

        Assert.NotNull(identity);
        Assert.Equal(42, identity.Id);
        Assert.Equal("bryan", identity.Username);
        Assert.NotNull(capturedRequest);
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization?.Scheme);
        Assert.Equal("test-secret-token", capturedRequest.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task SearchBooksAsync_ParsesStringifiedTypesenseResults()
    {
        const string payload = """
            {
              "data": {
                "search": {
                  "results": "{\"hits\":[{\"document\":{\"id\":\"101\",\"title\":\"Dune\",\"slug\":\"dune\",\"author_names\":[\"Frank Herbert\"],\"release_year\":1965,\"audio_seconds\":75600,\"image\":{\"url\":\"https://cdn.example/dune.jpg\"},\"isbns\":[\"9780441172719\"]}}]}"
                }
              }
            }
            """;

        var client = CreateClient(new StubHttpMessageHandler(_ => JsonResponse(payload)));
        var hits = await client.SearchBooksAsync("Dune Frank Herbert", 5, TestCredentials, CancellationToken.None);

        var hit = Assert.Single(hits);
        Assert.Equal(101, hit.Id);
        Assert.Equal("Dune", hit.Title);
        Assert.Equal("dune", hit.Slug);
        Assert.Equal(["Frank Herbert"], hit.Authors);
        Assert.Equal(1965, hit.ReleaseYear);
        Assert.Equal(75600, hit.AudioSeconds);
        Assert.Equal("https://cdn.example/dune.jpg", hit.ImageUrl);
        Assert.Equal(["9780441172719"], hit.Isbns);
    }

    [Fact]
    public async Task GetBookByIdAsync_ParsesFullMetadataSeriesGenresAndEditions()
    {
        const string payload = """
            {
              "data": {
                "books": [
                  {
                    "id": 101,
                    "title": "Dune",
                    "slug": "dune",
                    "description": "Desert planet Arrakis.",
                    "release_date": "1965-08-01",
                    "release_year": 1965,
                    "rating": 4.45,
                    "pages": 412,
                    "audio_seconds": 75600,
                    "cached_image": { "url": "https://cdn.example/dune.jpg" },
                    "cached_tags": {
                      "Genre": [{ "tag": "Science Fiction" }, { "tag": "Classic" }],
                      "Mood": [{ "tag": "Epic" }]
                    },
                    "contributions": [
                      { "contribution": "Author", "author": { "name": "Frank Herbert" } }
                    ],
                    "book_series": [
                      { "position": 1, "series": { "name": "Dune Chronicles" } }
                    ],
                    "editions": [
                      {
                        "id": 500,
                        "isbn_13": "9780441172719",
                        "isbn_10": "0441172717",
                        "asin": "B00B7NPRY8",
                        "audio_seconds": 75600,
                        "pages": 412,
                        "image": { "url": "https://cdn.example/edition.jpg" }
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var client = CreateClient(new StubHttpMessageHandler(_ => JsonResponse(payload)));
        var book = await client.GetBookByIdAsync(101, TestCredentials, CancellationToken.None);

        Assert.NotNull(book);
        Assert.Equal(101, book.Id);
        Assert.Equal("Dune", book.Title);
        Assert.Equal("dune", book.Slug);
        Assert.Equal("Desert planet Arrakis.", book.Description);
        Assert.Equal(1965, book.ReleaseYear);
        Assert.Equal(4.45f, book.Rating);
        Assert.Equal("https://cdn.example/dune.jpg", book.ImageUrl);
        Assert.Equal(["Science Fiction", "Classic"], book.Genres);
        Assert.Equal(["Epic"], book.Tags);
        Assert.Single(book.Contributors, c => c.Name == "Frank Herbert");
        Assert.Single(book.Series, s => s.Name == "Dune Chronicles" && s.Position == 1f);
        Assert.Single(book.Editions, e => e.Isbn13 == "9780441172719");
    }

    [Fact]
    public async Task UpsertUserBookStatusAsync_InsertsWhenNoExistingEntry()
    {
        var requests = new List<string>();
        var callCount = 0;
        var handler = new StubHttpMessageHandler(req =>
        {
            var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            requests.Add(body);
            callCount++;
            return callCount switch
            {
                1 => JsonResponse("""{"data":{"user_books":[]}}"""),
                2 => JsonResponse("""{"data":{"insert_user_book":{"id":900,"error":null}}}"""),
                _ => JsonResponse("""{"data":{"user_books":[{"id":900,"book_id":101,"status_id":3,"user_book_reads":[]}]}}"""),
            };
        });

        var client = CreateClient(handler);
        var entry = await client.UpsertUserBookStatusAsync(42, 101, HardcoverReadingStatus.Read, TestCredentials, CancellationToken.None);

        Assert.NotNull(entry);
        Assert.Equal(900, entry.Id);
        Assert.Equal(HardcoverReadingStatus.Read, entry.Status);
        Assert.Contains(requests, r => r.Contains("insert_user_book", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SearchAuthorsAsync_ParsesAuthorHitsAndGetAuthorByIdParsesDetails()
    {
        const string searchPayload = """
            {
              "data": {
                "search": {
                  "results": "{\"hits\":[{\"document\":{\"id\":\"77\",\"name\":\"Mark Arrows\",\"slug\":\"mark-arrows\",\"image\":{\"url\":\"https://cdn.example/mark.jpg\"},\"alternate_names\":[\"M. Arrows\"]}}]}"
                }
              }
            }
            """;

        const string authorPayload = """
            {
              "data": {
                "authors": [
                  {
                    "id": 77,
                    "name": "Mark Arrows",
                    "slug": "mark-arrows",
                    "bio": "Author of 12 Miles Below.",
                    "born_date": "1990-04-12",
                    "born_year": 1990,
                    "death_date": null,
                    "location": "Canada",
                    "cached_image": { "url": "https://cdn.example/mark.jpg" },
                    "alternate_names": ["M. Arrows"]
                  }
                ]
              }
            }
            """;

        var searchClient = CreateClient(new StubHttpMessageHandler(_ => JsonResponse(searchPayload)));
        var hits = await searchClient.SearchAuthorsAsync("Mark Arrows", 5, TestCredentials, CancellationToken.None);

        var hit = Assert.Single(hits);
        Assert.Equal(77, hit.Id);
        Assert.Equal("Mark Arrows", hit.Name);
        Assert.Equal("mark-arrows", hit.Slug);
        Assert.Equal("https://cdn.example/mark.jpg", hit.ImageUrl);

        var authorClient = CreateClient(new StubHttpMessageHandler(_ => JsonResponse(authorPayload)));
        var author = await authorClient.GetAuthorByIdAsync(77, TestCredentials, CancellationToken.None);

        Assert.NotNull(author);
        Assert.Equal(77, author.Id);
        Assert.Equal("Author of 12 Miles Below.", author.Bio);
        Assert.Equal(1990, author.BornYear);
        Assert.Equal("Canada", author.Location);
        Assert.Equal("https://cdn.example/mark.jpg", author.ImageUrl);
    }

    private static HardcoverClient CreateClient(HttpMessageHandler handler)
    {
        var factory = new StubHttpClientFactory(new HttpClient(handler));
        return new HardcoverClient(factory, NullLogger<HardcoverClient>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
