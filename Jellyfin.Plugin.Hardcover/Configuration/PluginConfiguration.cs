using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Jellyfin.Plugin.Hardcover.Hardcover;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Hardcover.Configuration;

/// <summary>
/// Per-user Hardcover tracking settings stored inside <see cref="PluginConfiguration"/>.
/// </summary>
public sealed class HardcoverUserConfig
{
    /// <summary>
    /// Gets or sets the Jellyfin user ID this entry applies to.
    /// </summary>
    public Guid JellyfinUserId { get; set; }

    /// <summary>
    /// Gets or sets the authentication scheme for this user.
    /// </summary>
    public HardcoverAuthScheme AuthScheme { get; set; } = HardcoverAuthScheme.PersonalApiToken;

    /// <summary>
    /// Gets or sets the user's Hardcover personal API token (from https://hardcover.app/account/api).
    /// </summary>
    public string ApiToken { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether Hardcover tracking is enabled for this user.
    /// </summary>
    public bool EnableTracking { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether starting/reading an item marks it "Currently Reading" on Hardcover.
    /// </summary>
    public bool SyncCurrentlyReading { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether completing or marking an item Played marks it "Read" on Hardcover.
    /// </summary>
    public bool SyncCompletions { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to record a finish date on the Hardcover read session upon completion.
    /// </summary>
    public bool RecordFinishedDate { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the scheduled sync task should mark books Read on Hardcover as Played in Jellyfin.
    /// </summary>
    public bool PullReadFromHardcover { get; set; }
}

/// <summary>
/// Root plugin configuration for Jellyfin.Plugin.Hardcover.
/// </summary>
public sealed class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets an optional server-wide Hardcover personal API token used for metadata lookups.
    /// If blank, metadata lookups fall back to the first configured user token.
    /// </summary>
    public string MetadataApiToken { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the playback percentage (0-100) at or above which an audiobook is considered finished even before Jellyfin flips Played.
    /// Defaults to 95%.
    /// </summary>
    public int CompletionThresholdPercent { get; set; } = 95;

    /// <summary>
    /// Gets or sets the minimum interval in minutes between progress sync calls for the same user/item while actively listening.
    /// </summary>
    public int ProgressSyncIntervalMinutes { get; set; } = 15;

    /// <summary>
    /// Gets or sets the per-user Hardcover tracking configurations.
    /// </summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Setter required for Jellyfin XML and JSON plugin configuration serialization.")]
    public Collection<HardcoverUserConfig> Users { get; set; } = [];

    /// <summary>
    /// Finds the configuration entry for a given Jellyfin user ID, if present.
    /// </summary>
    /// <param name="jellyfinUserId">Jellyfin user ID.</param>
    /// <returns>Matching user config or <see langword="null"/>.</returns>
    public HardcoverUserConfig? GetUserConfig(Guid jellyfinUserId) =>
        Users.FirstOrDefault(u => u.JellyfinUserId == jellyfinUserId);
}
