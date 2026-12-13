using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Registers Hardcover as an external provider ID on Jellyfin <see cref="Book"/> and <see cref="AudioBook"/> items.
/// </summary>
public sealed class HardcoverExternalId : IExternalId
{
    /// <summary>
    /// Provider ID key stored in Jellyfin's <c>ProviderIds</c> dictionary (numeric Hardcover book ID).
    /// </summary>
    public const string ProviderKey = "Hardcover";

    /// <summary>
    /// Optional slug key stored alongside the numeric ID for clean Hardcover URLs.
    /// </summary>
    public const string SlugProviderKey = "HardcoverSlug";

    /// <inheritdoc />
    public string ProviderName => "Hardcover";

    /// <inheritdoc />
    public string Key => ProviderKey;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => null;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is Book or AudioBook;
}
