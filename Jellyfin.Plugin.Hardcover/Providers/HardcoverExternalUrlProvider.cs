using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.Hardcover.Providers;

/// <summary>
/// Provides external links to Hardcover.app book and author pages in Jellyfin's detail views.
/// </summary>
public sealed class HardcoverExternalUrlProvider : IExternalUrlProvider
{
    /// <inheritdoc />
    public string Name => "Hardcover";

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        var section = item switch
        {
            Book or AudioBook => "books",
            Person => "authors",
            _ => null,
        };

        if (section is null)
        {
            yield break;
        }

        if (item.TryGetProviderId(HardcoverExternalId.SlugProviderKey, out var slug)
            && !string.IsNullOrWhiteSpace(slug))
        {
            yield return $"https://hardcover.app/{section}/{slug}";
            yield break;
        }

        if (item.TryGetProviderId(HardcoverExternalId.ProviderKey, out var id)
            && !string.IsNullOrWhiteSpace(id))
        {
            yield return $"https://hardcover.app/{section}/{id}";
        }
    }
}
