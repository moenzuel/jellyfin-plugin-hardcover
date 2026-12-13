using Jellyfin.Plugin.Hardcover.Hardcover;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Fetches primary cover/portrait images from Hardcover.app for <see cref="Book"/>, <see cref="AudioBook"/>, and <see cref="Person"/> items.
/// </summary>
public sealed class HardcoverImageProvider : IRemoteImageProvider
{
    private readonly IHardcoverClient _client;
    private readonly IHardcoverAuthProvider _authProvider;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HardcoverImageProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverImageProvider"/> class.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    /// <param name="authProvider">Hardcover auth provider.</param>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverImageProvider(
        IHardcoverClient client,
        IHardcoverAuthProvider authProvider,
        IHttpClientFactory httpClientFactory,
        ILogger<HardcoverImageProvider> logger)
    {
        _client = client;
        _authProvider = authProvider;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => HardcoverExternalId.ProviderKey;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book or AudioBook or Person;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            return [];
        }

        if (item is Person person)
        {
            var hardcoverAuthor = await HardcoverMetadataMapper.ResolveAuthorAsync(
                _client,
                credentials,
                person.ProviderIds,
                person.Name,
                cancellationToken).ConfigureAwait(false);

            if (hardcoverAuthor is null || string.IsNullOrWhiteSpace(hardcoverAuthor.ImageUrl))
            {
                return [];
            }

            return
            [
                new RemoteImageInfo
                {
                    ProviderName = Name,
                    Type = ImageType.Primary,
                    Url = hardcoverAuthor.ImageUrl,
                }
            ];
        }

        string? title = item is AudioBook ab && !string.IsNullOrWhiteSpace(ab.Album) ? ab.Album : item.Name;
        string? author = item is AudioBook audioBook
            ? audioBook.AlbumArtists.Concat(audioBook.Artists).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a))
              ?? BookTitleMatcher.InferAuthorFromPath(item.Path)
            : BookTitleMatcher.InferAuthorFromPath(item.Path);

        var hardcoverBook = await HardcoverMetadataMapper.ResolveBookAsync(
            _client,
            credentials,
            item.ProviderIds,
            title,
            author,
            item.ProductionYear,
            cancellationToken).ConfigureAwait(false);

        if (hardcoverBook is null)
        {
            return [];
        }

        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(hardcoverBook.ImageUrl) && seen.Add(hardcoverBook.ImageUrl))
        {
            urls.Add(hardcoverBook.ImageUrl);
        }

        foreach (var edition in hardcoverBook.Editions)
        {
            if (!string.IsNullOrWhiteSpace(edition.ImageUrl) && seen.Add(edition.ImageUrl))
            {
                urls.Add(edition.ImageUrl);
            }
        }

        _logger.LogDebug("Found {Count} Hardcover cover image(s) for '{Title}'", urls.Count, item.Name);

        return urls.Select(url => new RemoteImageInfo
        {
            ProviderName = Name,
            Type = ImageType.Primary,
            Url = url,
        });
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient();
        return client.GetAsync(url, cancellationToken);
    }
}
