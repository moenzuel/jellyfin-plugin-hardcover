using Jellyfin.Plugin.Hardcover.Hardcover;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Hardcover remote metadata provider for Jellyfin <see cref="Book"/> items (ebooks and comics).
/// </summary>
public sealed class HardcoverBookProvider : IRemoteMetadataProvider<Book, BookInfo>
{
    private readonly IHardcoverClient _client;
    private readonly IHardcoverAuthProvider _authProvider;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HardcoverBookProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverBookProvider"/> class.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    /// <param name="authProvider">Hardcover auth provider.</param>
    /// <param name="httpClientFactory">HTTP client factory for image responses.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverBookProvider(
        IHardcoverClient client,
        IHardcoverAuthProvider authProvider,
        IHttpClientFactory httpClientFactory,
        ILogger<HardcoverBookProvider> logger)
    {
        _client = client;
        _authProvider = authProvider;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => HardcoverExternalId.ProviderKey;

    /// <inheritdoc />
    public async Task<MetadataResult<Book>> GetMetadata(BookInfo info, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            _logger.LogDebug("Skipping Hardcover metadata lookup for '{Title}': no API token configured", info.Name);
            return new MetadataResult<Book>();
        }

        var authorHint = BookTitleMatcher.InferAuthorFromPath(info.Path);
        var hardcoverBook = await HardcoverMetadataMapper.ResolveBookAsync(
            _client,
            credentials,
            info.ProviderIds,
            info.Name,
            authorHint,
            info.Year,
            cancellationToken).ConfigureAwait(false);

        if (hardcoverBook is null)
        {
            _logger.LogDebug("No Hardcover match found for book '{Title}'", info.Name);
            return new MetadataResult<Book>();
        }

        return HardcoverMetadataMapper.ToBookMetadataResult(hardcoverBook);
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(BookInfo searchInfo, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            return [];
        }

        if (HardcoverMetadataMapper.ExtractHardcoverId(searchInfo.ProviderIds) is int existingId)
        {
            var book = await _client.GetBookByIdAsync(existingId, credentials, cancellationToken).ConfigureAwait(false);
            if (book is not null)
            {
                return
                [
                    HardcoverMetadataMapper.ToRemoteSearchResult(new HardcoverSearchHit
                    {
                        Id = book.Id,
                        Title = book.Title,
                        Slug = book.Slug,
                        ReleaseYear = book.ReleaseYear,
                        ImageUrl = book.ImageUrl,
                        Description = book.Description,
                    })
                ];
            }
        }

        var isbn = HardcoverMetadataMapper.ExtractIsbn(searchInfo.ProviderIds);
        var query = isbn ?? searchInfo.Name;
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var hits = await _client.SearchBooksAsync(query, 10, credentials, cancellationToken).ConfigureAwait(false);
        return hits.Select(HardcoverMetadataMapper.ToRemoteSearchResult);
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient();
        return client.GetAsync(url, cancellationToken);
    }
}
