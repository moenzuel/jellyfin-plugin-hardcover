using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Registers Hardcover as an external Person ID on Jellyfin <see cref="Person"/> (author) items,
/// exposing "Hardcover Person Id" in Jellyfin's Identify dialog.
/// </summary>
public sealed class HardcoverPersonExternalId : IExternalId
{
    /// <inheritdoc />
    public string ProviderName => "Hardcover";

    /// <inheritdoc />
    public string Key => HardcoverExternalId.ProviderKey;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => ExternalIdMediaType.Person;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is Person;
}
