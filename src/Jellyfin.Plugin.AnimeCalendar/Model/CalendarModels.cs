namespace Jellyfin.Plugin.AnimeCalendar.Model;

/// <summary>
/// Full calendar payload returned to the Jellyfin web client.
/// </summary>
public class CalendarResponseDto
{
    /// <summary>Gets or sets the active AnimeUnity base URL used for scraping.</summary>
    public string SourceBaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the exact calendar page URL fetched.</summary>
    public string SourceUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether an automatic fallback/redirect domain was used.</summary>
    public bool UsedFallbackDomain { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the data was fetched.</summary>
    public DateTimeOffset FetchedAtUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether stale cached data was returned due to a fetch error.</summary>
    public bool IsStale { get; set; }

    /// <summary>Gets or sets an optional warning message for the UI.</summary>
    public string? Warning { get; set; }

    /// <summary>Gets or sets the total number of calendar entries across all days.</summary>
    public int TotalCount { get; set; }

    /// <summary>Gets or sets the grouped day sections.</summary>
    public List<CalendarDayDto> Days { get; set; } = new();
}

/// <summary>
/// Represents one day group in the AnimeUnity calendar.
/// </summary>
public class CalendarDayDto
{
    /// <summary>Gets or sets the stable identifier key for this day group.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the human-readable Italian day label (e.g. "Martedì - Oggi").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this section is today.</summary>
    public bool IsToday { get; set; }

    /// <summary>Gets or sets a value indicating whether this section contains undetermined release times.</summary>
    public bool IsUndetermined { get; set; }

    /// <summary>Gets or sets the anime entries for this day.</summary>
    public List<CalendarEntryDto> Entries { get; set; } = new();
}

/// <summary>
/// Represents a single anime release entry from AnimeUnity.
/// </summary>
public class CalendarEntryDto
{
    /// <summary>Gets or sets the AnimeUnity internal anime ID.</summary>
    public int AnimeId { get; set; }

    /// <summary>Gets or sets the AnimeUnity slug.</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Gets or sets the anime title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the preferred poster image URL.</summary>
    public string? PosterUrl { get; set; }

    /// <summary>Gets or sets the fallback poster image URL.</summary>
    public string? PosterFallbackUrl { get; set; }

    /// <summary>Gets or sets the optional banner image URL.</summary>
    public string? BannerUrl { get; set; }

    /// <summary>Gets or sets the dominant poster hex color.</summary>
    public string? PosterColor { get; set; }

    /// <summary>Gets or sets the URL to the AnimeUnity page.</summary>
    public string AnimeUnityUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the AniList ID hint extracted from the poster filename, if present.</summary>
    public int? AnilistIdHint { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry is Italian dubbed.</summary>
    public bool IsDub { get; set; }

    /// <summary>Gets or sets a value indicating whether the episode has already aired.</summary>
    public bool IsAired { get; set; }

    /// <summary>Gets or sets a value indicating whether the release is late.</summary>
    public bool IsLate { get; set; }

    /// <summary>Gets or sets a value indicating whether this is the next airing release.</summary>
    public bool IsNextAiring { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry releases daily.</summary>
    public bool IsDailyRelease { get; set; }

    /// <summary>Gets or sets the English weekday name reported by AnimeUnity.</summary>
    public string? AiringDay { get; set; }

    /// <summary>Gets or sets the ISO 8601 release timestamp, if known.</summary>
    public string? ReleaseTime { get; set; }

    /// <summary>Gets or sets the next episode number string.</summary>
    public string? NextEpisodeNumber { get; set; }

    /// <summary>Gets or sets the pause end date if the series is paused.</summary>
    public string? PausedUntil { get; set; }

    /// <summary>Gets or sets the aired episode count for the matching language variant.</summary>
    public int? EpisodesCount { get; set; }

    /// <summary>Gets or sets the view count on AnimeUnity.</summary>
    public long Views { get; set; }

    /// <summary>Gets or sets the member count on AnimeUnity.</summary>
    public long Members { get; set; }

    /// <summary>Gets or sets the TMDB ID if already resolved via fast mapping or cache.</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets the media type ("tv" or "movie") if already known.</summary>
    public string? MediaType { get; set; }

    /// <summary>Gets or sets the Seerr media status code (2=pending, 3=processing, 4=partial, 5=available).</summary>
    public int? SeerrStatus { get; set; }
}

/// <summary>
/// Metadata scraped from an individual AnimeUnity detail page.
/// </summary>
public class AnimeDetailMetadata
{
    /// <summary>Gets or sets the AnimeUnity ID.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the AniList ID.</summary>
    public int? AnilistId { get; set; }

    /// <summary>Gets or sets the MyAnimeList ID.</summary>
    public int? MalId { get; set; }

    /// <summary>Gets or sets the anime type (e.g. tv, movie, ova, ona, special).</summary>
    public string? Type { get; set; }

    /// <summary>Gets or sets the primary title.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the English title.</summary>
    public string? TitleEng { get; set; }

    /// <summary>Gets or sets the Italian title.</summary>
    public string? TitleIt { get; set; }

    /// <summary>Gets or sets the synopsis/plot in Italian.</summary>
    public string? Plot { get; set; }

    /// <summary>Gets or sets the release date/year string.</summary>
    public string? Date { get; set; }

    /// <summary>Gets or sets the airing season string.</summary>
    public string? Season { get; set; }
}

/// <summary>
/// Candidate TMDB/Seerr match shown during disambiguation or manual search.
/// </summary>
public class ResolveCandidateDto
{
    /// <summary>Gets or sets the TMDB ID.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets the media type ("tv" or "movie").</summary>
    public string MediaType { get; set; } = "tv";

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the original title.</summary>
    public string? OriginalTitle { get; set; }

    /// <summary>Gets or sets the release year, if known.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the overview/synopsis.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the poster URL.</summary>
    public string? PosterUrl { get; set; }

    /// <summary>Gets or sets the Seerr status code if available.</summary>
    public int? SeerrStatus { get; set; }

    /// <summary>Gets or sets the match source ("fribb", "seerr", "tmdb").</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the computed ranking score.</summary>
    public double Score { get; set; }
}

/// <summary>
/// Response returned by GET /AnimeCalendar/resolve.
/// </summary>
public class ResolveAnimeResponseDto
{
    /// <summary>Gets or sets a value indicating whether at least one TMDB match was found.</summary>
    public bool Matched { get; set; }

    /// <summary>Gets or sets the confidence level ("high", "medium", "low", "none").</summary>
    public string Confidence { get; set; } = "none";

    /// <summary>Gets or sets the winning TMDB ID.</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets the winning media type ("tv" or "movie").</summary>
    public string? MediaType { get; set; }

    /// <summary>Gets or sets the display title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the release year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the Italian synopsis from AnimeUnity or TMDB.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the poster URL.</summary>
    public string? PosterUrl { get; set; }

    /// <summary>Gets or sets the resolved AniList ID.</summary>
    public int? AnilistId { get; set; }

    /// <summary>Gets or sets the resolved MyAnimeList ID.</summary>
    public int? MalId { get; set; }

    /// <summary>Gets or sets the Seerr media status code, if known.</summary>
    public int? SeerrStatus { get; set; }

    /// <summary>Gets or sets the match source ("fribb", "seerr", "tmdb", "none").</summary>
    public string Source { get; set; } = "none";

    /// <summary>Gets or sets candidate matches for manual disambiguation.</summary>
    public List<ResolveCandidateDto> Candidates { get; set; } = new();
}

/// <summary>
/// Payload for fallback direct Seerr requests when SeerrFin modal is not available.
/// </summary>
public class FallbackRequestPayload
{
    /// <summary>Gets or sets the TMDB ID.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets the media type ("tv" or "movie").</summary>
    public string MediaType { get; set; } = "tv";

    /// <summary>Gets or sets optional specific season numbers for TV requests.</summary>
    public int[]? Seasons { get; set; }
}

/// <summary>
/// Result returned by GET /AnimeCalendar/test-domain.
/// </summary>
public class DomainTestResultDto
{
    /// <summary>Gets or sets a value indicating whether a valid AnimeUnity calendar page was reached.</summary>
    public bool Success { get; set; }

    /// <summary>Gets or sets the working base URL discovered.</summary>
    public string? WorkingBaseUrl { get; set; }

    /// <summary>Gets or sets the configured URL that was tested first.</summary>
    public string? TestedUrl { get; set; }

    /// <summary>Gets or sets a value indicating whether a fallback/redirect URL was selected.</summary>
    public bool ChangedDomain { get; set; }

    /// <summary>Gets or sets the number of entries parsed from the calendar page.</summary>
    public int EntryCount { get; set; }

    /// <summary>Gets or sets a human-readable status message.</summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Mapping entry parsed from Fribb/anime-lists.
/// </summary>
public sealed record AnimeListMapping(int TmdbId, string MediaType);

/// <summary>
/// Full weekly TMDB Series Calendar payload returned to the Jellyfin web client.
/// </summary>
public class SeriesCalendarResponseDto
{
    /// <summary>Gets or sets the UTC timestamp when the calendar was fetched.</summary>
    public DateTimeOffset FetchedAtUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether stale cached data was returned due to a fetch error.</summary>
    public bool IsStale { get; set; }

    /// <summary>Gets or sets an optional warning message for the UI.</summary>
    public string? Warning { get; set; }

    /// <summary>Gets or sets the total number of series entries across all 7 days.</summary>
    public int TotalCount { get; set; }

    /// <summary>Gets or sets the sorted list of distinct streaming networks/channels present in this week's calendar.</summary>
    public List<string> AvailableNetworks { get; set; } = new();

    /// <summary>Gets or sets the grouped 7-day sections.</summary>
    public List<SeriesCalendarDayDto> Days { get; set; } = new();
}

/// <summary>
/// Represents one day in the TMDB weekly Series Calendar.
/// </summary>
public class SeriesCalendarDayDto
{
    /// <summary>Gets or sets the stable identifier key for this day (e.g. "today", "2026-12-23").</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the ISO date string ("yyyy-MM-dd").</summary>
    public string Date { get; set; } = string.Empty;

    /// <summary>Gets or sets the human-readable Italian day label (e.g. "Martedì - Oggi").</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this section is today.</summary>
    public bool IsToday { get; set; }

    /// <summary>Gets or sets the TV series airing on this day.</summary>
    public List<SeriesCalendarEntryDto> Entries { get; set; } = new();
}

/// <summary>
/// Represents a single TV series airing entry from TMDB.
/// </summary>
public class SeriesCalendarEntryDto
{
    /// <summary>Gets or sets the TMDB TV show ID.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets the localized series title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the original series title.</summary>
    public string? OriginalTitle { get; set; }

    /// <summary>Gets or sets the localized series overview.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the TMDB poster image URL.</summary>
    public string? PosterUrl { get; set; }

    /// <summary>Gets or sets the TMDB backdrop image URL.</summary>
    public string? BackdropUrl { get; set; }

    /// <summary>Gets or sets the primary streaming service or network name (e.g. Netflix, Prime Video, Disney+).</summary>
    public string? Network { get; set; }

    /// <summary>Gets or sets all networks associated with the series.</summary>
    public List<string> Networks { get; set; } = new();

    /// <summary>Gets or sets the genre names for this series.</summary>
    public List<string> Genres { get; set; } = new();

    /// <summary>Gets or sets the TMDB vote average (0 - 10).</summary>
    public double VoteAverage { get; set; }

    /// <summary>Gets or sets the air date ("yyyy-MM-dd") for this calendar entry.</summary>
    public string AirDate { get; set; } = string.Empty;

    /// <summary>Gets or sets the airing season number, if matched.</summary>
    public int? SeasonNumber { get; set; }

    /// <summary>Gets or sets the airing episode number, if matched.</summary>
    public int? EpisodeNumber { get; set; }

    /// <summary>Gets or sets the airing episode title, if matched.</summary>
    public string? EpisodeName { get; set; }

    /// <summary>Gets or sets a value indicating whether the episode has already aired.</summary>
    public bool IsAired { get; set; }

    /// <summary>Gets or sets the Seerr media status code (2=pending, 3=processing, 4=partial, 5=available).</summary>
    public int? SeerrStatus { get; set; }
}
