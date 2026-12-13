using Jellyfin.Plugin.Hardcover.Hardcover;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Hardcover remote metadata provider for Jellyfin <see cref="AudioBook"/> items.
/// </summary>
public sealed class HardcoverAudioBookProvider : IRemoteMetadataProvider<AudioBook, SongInfo>
{
    private readonly IHardcoverClient _client;
    private readonly IHardcoverAuthProvider _authProvider;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HardcoverAudioBookProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HardcoverAudioBookProvider"/> class.
    /// </summary>
    /// <param name="client">Hardcover GraphQL client.</param>
    /// <param name="authProvider">Hardcover auth provider.</param>
    /// <param name="httpClientFactory">HTTP client factory for image responses.</param>
    /// <param name="logger">Logger instance.</param>
    public HardcoverAudioBookProvider(
        IHardcoverClient client,
        IHardcoverAuthProvider authProvider,
        IHttpClientFactory httpClientFactory,
        ILogger<HardcoverAudioBookProvider> logger)
    {
        _client = client;
        _authProvider = authProvider;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => HardcoverExternalId.ProviderKey;

    /// <inheritdoc />
    public async Task<MetadataResult<AudioBook>> GetMetadata(SongInfo info, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            _logger.LogDebug("Skipping Hardcover metadata lookup for audiobook '{Title}': no API token configured", info.Name);
            return new MetadataResult<AudioBook>();
        }

        var title = string.IsNullOrWhiteSpace(info.Album) ? info.Name : info.Album;
        var author = info.AlbumArtists?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a))
            ?? info.Artists?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a))
            ?? BookTitleMatcher.InferAuthorFromPath(info.Path);

        var hardcoverBook = await HardcoverMetadataMapper.ResolveBookAsync(
            _client,
            credentials,
            info.ProviderIds,
            title,
            author,
            info.Year,
            cancellationToken).ConfigureAwait(false);

        if (hardcoverBook is null)
        {
            _logger.LogDebug("No Hardcover match found for audiobook '{Title}'", title);
            return new MetadataResult<AudioBook>();
        }

        return HardcoverMetadataMapper.ToAudioBookMetadataResult(hardcoverBook);
    }

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(SongInfo searchInfo, CancellationToken cancellationToken)
    {
        var credentials = await _authProvider.GetMetadataCredentialsAsync(cancellationToken).ConfigureAwait(false);
        if (credentials is null)
        {
            return [];
        }

        var title = string.IsNullOrWhiteSpace(searchInfo.Album) ? searchInfo.Name : searchInfo.Album;
        var author = searchInfo.AlbumArtists?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a))
            ?? searchInfo.Artists?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));

        var query = string.IsNullOrWhiteSpace(author) ? title : $"{title} {author}";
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
