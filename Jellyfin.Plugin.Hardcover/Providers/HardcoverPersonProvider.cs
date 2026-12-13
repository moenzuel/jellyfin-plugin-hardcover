using Jellyfin.Plugin.Hardcover.Hardcover;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Hardcover remote metadata provider for Jellyfin <see cref="Person"/> (author) items.
/// </summary>
public sealed class HardcoverPersonProvider : IRemoteMetadataProvider<Person, PersonLookupInfo>
{
    private readonly IHardcoverClient _client;
    private readonly IHardcoverAuthProvider _authProvider;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HardcoverPersonProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverPersonProvider"/> class.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    /// <param name="authProvider">Hardcover auth provider.</param>
    /// <param name="httpClientFactory">HTTP client factory for image responses.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverPersonProvider(
        IHardcoverClient client,
        IHardcoverAuthProvider authProvider,
        IHttpClientFactory httpClientFactory,
        ILogger<HardcoverPersonProvider> logger)
    {
        _client = client;
        _authProvider = authProvider;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => HardcoverExternalId.ProviderKey;

    /// <inheritdoc />
    public async Task<MetadataResult<Person>> GetMetadata(PersonLookupInfo info, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            _logger.LogDebug("Skipping Hardcover author lookup for '{Name}': no API token configured", info.Name);
            return new MetadataResult<Person>();
        }

        var author = await HardcoverMetadataMapper.ResolveAuthorAsync(
            _client,
            credentials,
            info.ProviderIds,
            info.Name,
            cancellationToken).ConfigureAwait(false);

        if (author is null)
        {
            _logger.LogDebug("No Hardcover author match found for '{Name}'", info.Name);
            return new MetadataResult<Person>();
        }

        return HardcoverMetadataMapper.ToPersonMetadataResult(author);
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(PersonLookupInfo searchInfo, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            return [];
        }

        if (HardcoverMetadataMapper.ExtractHardcoverId(searchInfo.ProviderIds) is int existingId)
        {
            var author = await _client.GetAuthorByIdAsync(existingId, credentials, cancellationToken).ConfigureAwait(false);
            if (author is not null)
            {
                return
                [
                    HardcoverMetadataMapper.ToPersonRemoteSearchResult(new HardcoverAuthorSearchHit
                    {
                        Id = author.Id,
                        Name = author.Name,
                        Slug = author.Slug,
                        ImageUrl = author.ImageUrl,
                        AlternateNames = author.AlternateNames,
                    })
                ];
            }
        }

        if (string.IsNullOrWhiteSpace(searchInfo.Name))
        {
            return [];
        }

        var hits = await _client.SearchAuthorsAsync(searchInfo.Name, 10, credentials, cancellationToken).ConfigureAwait(false);
        return hits.Select(HardcoverMetadataMapper.ToPersonRemoteSearchResult);
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient();
        return client.GetAsync(url, cancellationToken);
    }
}
