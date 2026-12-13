using Jellyfin.Plugin.Hardcover.Configuration;

namespace Jellyfin.Plugin.Hardcover.Hardcover;

/// <summary>
/// Resolves Hardcover authentication credentials for metadata lookups and per-user completion tracking.
/// Abstracted so OAuth device flow (with token refresh) can be added alongside personal API tokens later.
/// </summary>
public interface IHardcoverAuthProvider
{
    /// <summary>
    /// Resolves credentials used for server-wide catalog/metadata queries.
    /// Falls back to the first configured user token if no dedicated metadata token is set.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Credentials if configured, otherwise <see langword="null"/>.</returns>
    Task<HardcoverAuthCredentials?> GetMetadataCredentialsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Resolves credentials for a specific Jellyfin user for completion/progress tracking.
    /// </summary>
    /// <param name="jellyfinUserId">The Jellyfin user ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Credentials if the user has Hardcover configured and enabled, otherwise <see langword="null"/>.</returns>
    Task<HardcoverAuthCredentials?> GetUserCredentialsAsync(Guid jellyfinUserId, CancellationToken cancellationToken);
}

/// <summary>
/// Personal API token implementation of <see cref="IHardcoverAuthProvider"/>.
/// Reads tokens from <see cref="PluginConfiguration"/>.
/// </summary>
public sealed class PersonalApiTokenAuthProvider : IHardcoverAuthProvider
{
    private readonly Func<PluginConfiguration?> _configAccessor;

    /// <summary>
    /// Initializes a new instance of the <see cref="PersonalApiTokenAuthProvider"/> class.
    /// </summary>
    public PersonalApiTokenAuthProvider()
        : this(() => Plugin.Instance?.Configuration)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PersonalApiTokenAuthProvider"/> class with a custom config accessor (for tests).
    /// </summary>
    /// <param name="configAccessor">Delegate returning the current plugin configuration.</param>
    public PersonalApiTokenAuthProvider(Func<PluginConfiguration?> configAccessor)
    {
        _configAccessor = configAccessor;
    }

    /// <inheritdoc />
    public Task<HardcoverAuthCredentials?> GetMetadataCredentialsAsync(CancellationToken cancellationToken)
    {
        var config = _configAccessor();
        if (config is null)
        {
            return Task.FromResult<HardcoverAuthCredentials?>(null);
        }

        var token = NormalizeToken(config.MetadataApiToken);
        if (string.IsNullOrEmpty(token))
        {
            token = config.Users
                .Select(u => NormalizeToken(u.ApiToken))
                .FirstOrDefault(t => !string.IsNullOrEmpty(t));
        }

        return Task.FromResult(
            string.IsNullOrEmpty(token)
                ? null
                : new HardcoverAuthCredentials(token, HardcoverAuthScheme.PersonalApiToken));
    }

    /// <inheritdoc />
    public Task<HardcoverAuthCredentials?> GetUserCredentialsAsync(Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        var config = _configAccessor();
        var userConfig = config?.GetUserConfig(jellyfinUserId);
        if (userConfig is null || !userConfig.EnableTracking)
        {
            return Task.FromResult<HardcoverAuthCredentials?>(null);
        }

        var token = NormalizeToken(userConfig.ApiToken);
        return Task.FromResult(
            string.IsNullOrEmpty(token)
                ? null
                : new HardcoverAuthCredentials(token, HardcoverAuthScheme.PersonalApiToken));
    }

    /// <summary>
    /// Strips surrounding whitespace and any leading "Bearer " prefix so users can paste tokens verbatim from Hardcover.
    /// </summary>
    /// <param name="rawToken">Raw configured token.</param>
    /// <returns>Normalized token or <see langword="null"/> if empty.</returns>
    public static string? NormalizeToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var trimmed = rawToken.Trim();
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["Bearer ".Length..].Trim();
        }

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
