using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.AnimeCalendar.Configuration;

/// <summary>
/// Configuration options for AnimeCalendar.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the base URL of AnimeUnity (configurable in case the domain changes).
    /// </summary>
    public string AnimeUnityBaseUrl { get; set; } = "https://animeunity.cv";

    /// <summary>
    /// Gets or sets a value indicating whether to automatically follow redirects and probe known fallback TLDs if the configured domain fails.
    /// </summary>
    public bool AutoDetectDomain { get; set; } = true;

    /// <summary>
    /// Gets or sets the label displayed in the Jellyfin top navigation bar.
    /// </summary>
    public string TabTitle { get; set; } = "Anime Calendar";

    /// <summary>
    /// Gets or sets where the tab appears in the top bar (afterSeerrFin, afterFavorites, beforeMore).
    /// </summary>
    public string TabPosition { get; set; } = "afterSeerrFin";

    /// <summary>
    /// Gets or sets the calendar cache duration in minutes (5 - 360).
    /// </summary>
    public int CacheDurationMinutes { get; set; } = 30;

    /// <summary>
    /// Gets or sets a value indicating whether the "Indeterminato" section is shown in the calendar view.
    /// </summary>
    public bool ShowUndeterminedSection { get; set; } = true;

    /// <summary>
    /// Gets or sets the default language filter (all, sub, dub).
    /// </summary>
    public string DefaultLanguageFilter { get; set; } = "all";

    /// <summary>
    /// Gets or sets a value indicating whether Seerr status badges (Available/Requested) are displayed when known.
    /// </summary>
    public bool EnableSeerrStatusBadges { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional Seerr / Jellyseerr URL override. Leave empty to inherit from SeerrFin.
    /// </summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional Seerr / Jellyseerr API key override. Leave empty to inherit from SeerrFin.
    /// </summary>
    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional TMDB API key (v3) or Bearer token (v4) override. Leave empty to inherit from SeerrFin.
    /// </summary>
    public string TmdbApiKey { get; set; } = string.Empty;
}
