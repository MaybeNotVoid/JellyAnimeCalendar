using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using Jellyfin.Plugin.AnimeCalendar.Model;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AnimeCalendar.Services;

/// <summary>
/// Builds a rolling 7-day TV series airing calendar across all streaming services and networks using the TMDB API.
/// </summary>
public class TmdbSeriesCalendarService
{
    private const string TmdbPosterBase = "https://image.tmdb.org/t/p/w342";
    private const string TmdbBackdropBase = "https://image.tmdb.org/t/p/w780";
    private const string ExcludedGenresParam = "10763,10766,10767"; // News, Soap, Talk

    private static readonly CultureInfo ItalianCulture = CultureInfo.GetCultureInfo("it-IT");

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SeerrBridgeService _seerrBridge;
    private readonly ILogger<TmdbSeriesCalendarService> _logger;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private readonly ConcurrentDictionary<string, (TvShowDetails Details, DateTimeOffset ExpiresAt)> _detailsCache = new();

    private SeriesCalendarResponseDto? _cachedCalendar;
    private DateTimeOffset _cacheExpiresAt = DateTimeOffset.MinValue;
    private string? _cachedConfigSignature;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbSeriesCalendarService"/> class.
    /// </summary>
    public TmdbSeriesCalendarService(
        IHttpClientFactory httpClientFactory,
        SeerrBridgeService seerrBridge,
        ILogger<TmdbSeriesCalendarService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _seerrBridge = seerrBridge;
        _logger = logger;

        AnimeCalendarPlugin.OnConfigurationUpdated += (_, _) => ClearCache();
    }

    /// <summary>
    /// Clears cached calendar and TV detail entries.
    /// </summary>
    public void ClearCache()
    {
        _cachedCalendar = null;
        _cacheExpiresAt = DateTimeOffset.MinValue;
        _cachedConfigSignature = null;
        _detailsCache.Clear();
    }

    /// <summary>
    /// Returns the 7-day TMDB TV series calendar, using in-memory cache when valid.
    /// </summary>
    public async Task<SeriesCalendarResponseDto> GetWeeklySeriesCalendarAsync(
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        var (_, _, tmdbKey) = _seerrBridge.GetEffectiveCredentials();
        if (string.IsNullOrWhiteSpace(tmdbKey))
        {
            throw new MissingTmdbKeyException(
                "Chiave API TMDB mancante. Inseriscila nelle impostazioni di AnimeCalendar (oppure configurala in SeerrFin / SeerrHomeCarousel).");
        }

        var cfg = AnimeCalendarPlugin.Instance?.Configuration;
        string language = string.IsNullOrWhiteSpace(cfg?.SeriesLanguage) ? "it-IT" : cfg.SeriesLanguage.Trim();
        int maxPerDay = Math.Clamp(cfg?.SeriesMaxPerDay ?? 24, 8, 40);
        bool excludeNoise = cfg?.SeriesExcludeNewsAndTalk ?? true;
        bool includeSeerrStatus = (cfg?.EnableSeerrStatusBadges ?? true) && _seerrBridge.HasSeerrConfigured();
        int ttlMinutes = Math.Clamp(cfg?.CacheDurationMinutes ?? 30, 5, 360);

        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        string sig = $"{today:yyyy-MM-dd}|{language}|{maxPerDay}|{excludeNoise}|{includeSeerrStatus}";

        if (!forceRefresh &&
            _cachedCalendar != null &&
            _cachedConfigSignature == sig &&
            DateTimeOffset.UtcNow < _cacheExpiresAt)
        {
            return _cachedCalendar;
        }

        await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh &&
                _cachedCalendar != null &&
                _cachedConfigSignature == sig &&
                DateTimeOffset.UtcNow < _cacheExpiresAt)
            {
                return _cachedCalendar;
            }

            var dates = Enumerable.Range(0, 7).Select(i => today.AddDays(i)).ToList();

            // Fetch all 7 days in parallel from /discover/tv
            var discoverTasks = dates.Select(date =>
                FetchDayShowsAsync(tmdbKey, date, language, maxPerDay, excludeNoise, cancellationToken));
            var dayResults = await Task.WhenAll(discoverTasks).ConfigureAwait(false);

            // Deduplicate TV IDs across the week so we only call /tv/{id} once per show
            var uniqueIds = dayResults
                .SelectMany(list => list)
                .Select(s => s.TmdbId)
                .Distinct()
                .ToList();

            var detailsMap = await FetchDetailsBatchAsync(uniqueIds, tmdbKey, language, cancellationToken)
                .ConfigureAwait(false);

            // Optional Seerr status enrichment
            var statusMap = new ConcurrentDictionary<int, int?>();
            if (includeSeerrStatus && uniqueIds.Count > 0)
            {
                using var statusGate = new SemaphoreSlim(8, 8);
                var statusTasks = uniqueIds.Select(async id =>
                {
                    await statusGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        statusMap[id] = await _seerrBridge.GetMediaStatusAsync("tv", id, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Non-fatal: simply omit badge if Seerr lookup fails
                    }
                    finally
                    {
                        statusGate.Release();
                    }
                });
                await Task.WhenAll(statusTasks).ConfigureAwait(false);
            }

            var networkCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var days = new List<SeriesCalendarDayDto>(7);
            int totalCount = 0;

            for (int i = 0; i < dates.Count; i++)
            {
                DateOnly date = dates[i];
                bool isToday = i == 0;
                var entries = new List<SeriesCalendarEntryDto>();

                foreach (var show in dayResults[i])
                {
                    detailsMap.TryGetValue(show.TmdbId, out var details);
                    var entry = BuildSeriesEntryForDate(show, details, date, today);
                    if (statusMap.TryGetValue(show.TmdbId, out int? status))
                    {
                        entry.SeerrStatus = status;
                    }

                    if (!string.IsNullOrWhiteSpace(entry.Network))
                    {
                        networkCounts[entry.Network] = networkCounts.TryGetValue(entry.Network, out int c) ? c + 1 : 1;
                    }

                    entries.Add(entry);
                }

                days.Add(new SeriesCalendarDayDto
                {
                    Key = isToday ? "today" : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Label = FormatItalianDayLabel(date, isToday),
                    IsToday = isToday,
                    Entries = entries
                });

                totalCount += entries.Count;
            }

            var availableNetworks = networkCounts
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => kv.Key)
                .ToList();

            var response = new SeriesCalendarResponseDto
            {
                FetchedAtUtc = DateTimeOffset.UtcNow,
                TotalCount = totalCount,
                AvailableNetworks = availableNetworks,
                Days = days
            };

            _cachedCalendar = response;
            _cachedConfigSignature = sig;
            _cacheExpiresAt = DateTimeOffset.UtcNow.AddMinutes(ttlMinutes);

            _logger.LogInformation(
                "AnimeCalendar • Caricato calendario Serie TV TMDB ({Count} serie su 7 giorni, {Networks} piattaforme).",
                totalCount,
                availableNetworks.Count);

            return response;
        }
        catch (MissingTmdbKeyException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_cachedCalendar != null)
            {
                return new SeriesCalendarResponseDto
                {
                    FetchedAtUtc = _cachedCalendar.FetchedAtUtc,
                    IsStale = true,
                    Warning = $"Errore nell'aggiornamento da TMDB ({ex.Message}). Mostro l'ultima versione salvata in cache.",
                    TotalCount = _cachedCalendar.TotalCount,
                    AvailableNetworks = _cachedCalendar.AvailableNetworks,
                    Days = _cachedCalendar.Days
                };
            }

            throw;
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    /// <summary>
    /// Tests a TMDB API key (or the currently inherited effective key).
    /// </summary>
    public async Task<(bool Success, string Message)> TestTmdbConnectionAsync(
        string? candidateKey,
        CancellationToken cancellationToken)
    {
        string? key = !string.IsNullOrWhiteSpace(candidateKey)
            ? candidateKey.Trim()
            : _seerrBridge.GetEffectiveCredentials().TmdbApiKey;

        if (string.IsNullOrWhiteSpace(key))
        {
            return (false, "Nessuna chiave API TMDB trovata (inseriscila qui oppure configurala in SeerrFin).");
        }

        string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string url = BuildTmdbUrl(
            $"/discover/tv?air_date.gte={today}&air_date.lte={today}&language=it-IT&sort_by=popularity.desc&page=1",
            key);

        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(12);
            using var request = CreateTmdbRequest(url, key);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return (false, $"TMDB ha risposto con errore HTTP {(int)response.StatusCode}. Verifica la chiave API.");
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var shows = ParseDiscoverTvPage(json);
            bool inherited = string.IsNullOrWhiteSpace(candidateKey);
            return (true, inherited
                ? $"Connessione TMDB riuscita usando la chiave ereditata ({shows.Count} serie trovate oggi)."
                : $"Connessione TMDB riuscita ({shows.Count} serie trovate oggi). Ricordati di salvare.");
        }
        catch (Exception ex)
        {
            return (false, $"Errore di connessione a TMDB: {ex.Message}");
        }
    }

    /// <summary>
    /// Formats a date as an Italian day label matching the AnimeUnity style (e.g. "Martedì - Oggi" or "Mercoledì - 23/12").
    /// </summary>
    internal static string FormatItalianDayLabel(DateOnly date, bool isToday)
    {
        string dayName = date.ToDateTime(TimeOnly.MinValue).ToString("dddd", ItalianCulture);
        dayName = char.ToUpper(dayName[0], ItalianCulture) + dayName[1..];
        return isToday
            ? $"{dayName} - Oggi"
            : $"{dayName} - {date:dd/MM}";
    }

    /// <summary>
    /// Parses a TMDB /3/discover/tv JSON page into lightweight summaries.
    /// </summary>
    internal static List<DiscoverShowSummary> ParseDiscoverTvPage(string json)
    {
        var list = new List<DiscoverShowSummary>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }

        var root = JObject.Parse(json);
        if (root["results"] is not JArray arr)
        {
            return list;
        }

        foreach (var obj in arr.OfType<JObject>())
        {
            int id = obj.Value<int?>("id") ?? 0;
            string title = (obj.Value<string>("name") ?? obj.Value<string>("original_name") ?? string.Empty).Trim();
            if (id <= 0 || string.IsNullOrEmpty(title))
            {
                continue;
            }

            string? posterPath = obj.Value<string>("poster_path");
            string? backdropPath = obj.Value<string>("backdrop_path");

            list.Add(new DiscoverShowSummary
            {
                TmdbId = id,
                Title = title,
                OriginalTitle = obj.Value<string>("original_name")?.Trim(),
                Overview = obj.Value<string>("overview")?.Trim(),
                PosterPath = string.IsNullOrWhiteSpace(posterPath) ? null : posterPath,
                BackdropPath = string.IsNullOrWhiteSpace(backdropPath) ? null : backdropPath,
                VoteAverage = obj.Value<double?>("vote_average") ?? 0,
                Popularity = obj.Value<double?>("popularity") ?? 0
            });
        }

        return list;
    }

    /// <summary>
    /// Parses TMDB /3/tv/{id} JSON details for networks, genres, and episode-to-air metadata.
    /// </summary>
    internal static TvShowDetails ParseTvDetails(string json)
    {
        var obj = JObject.Parse(json);

        var networks = (obj["networks"] as JArray ?? new JArray())
            .OfType<JObject>()
            .Select(n => n.Value<string>("name")?.Trim())
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var genres = (obj["genres"] as JArray ?? new JArray())
            .OfType<JObject>()
            .Select(g => g.Value<string>("name")?.Trim())
            .Where(g => !string.IsNullOrEmpty(g))
            .Select(g => g!)
            .ToList();

        return new TvShowDetails
        {
            TmdbId = obj.Value<int?>("id") ?? 0,
            Name = obj.Value<string>("name")?.Trim(),
            Overview = obj.Value<string>("overview")?.Trim(),
            PosterPath = obj.Value<string>("poster_path"),
            BackdropPath = obj.Value<string>("backdrop_path"),
            VoteAverage = obj.Value<double?>("vote_average") ?? 0,
            Networks = networks,
            Genres = genres,
            LastEpisode = ParseEpisode(obj["last_episode_to_air"] as JObject),
            NextEpisode = ParseEpisode(obj["next_episode_to_air"] as JObject)
        };
    }

    /// <summary>
    /// Combines a discover summary with cached TV details to build a calendar entry for a specific date.
    /// </summary>
    internal static SeriesCalendarEntryDto BuildSeriesEntryForDate(
        DiscoverShowSummary show,
        TvShowDetails? details,
        DateOnly date,
        DateOnly today)
    {
        string dateStr = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        EpisodeSummary? matchedEp = null;
        bool isAired = date < today;

        if (details?.NextEpisode != null && details.NextEpisode.AirDate == dateStr)
        {
            matchedEp = details.NextEpisode;
            isAired = false;
        }
        else if (details?.LastEpisode != null && details.LastEpisode.AirDate == dateStr)
        {
            matchedEp = details.LastEpisode;
            isAired = date <= today;
        }

        string? posterPath = !string.IsNullOrWhiteSpace(details?.PosterPath) ? details.PosterPath : show.PosterPath;
        string? backdropPath = !string.IsNullOrWhiteSpace(details?.BackdropPath) ? details.BackdropPath : show.BackdropPath;
        var networks = details?.Networks ?? new List<string>();
        string? primaryNetwork = networks.FirstOrDefault();

        return new SeriesCalendarEntryDto
        {
            TmdbId = show.TmdbId,
            Title = !string.IsNullOrWhiteSpace(details?.Name) ? details.Name : show.Title,
            OriginalTitle = show.OriginalTitle,
            Overview = !string.IsNullOrWhiteSpace(details?.Overview) ? details.Overview : show.Overview,
            PosterUrl = string.IsNullOrWhiteSpace(posterPath) ? null : TmdbPosterBase + NormalizePath(posterPath),
            BackdropUrl = string.IsNullOrWhiteSpace(backdropPath) ? null : TmdbBackdropBase + NormalizePath(backdropPath),
            Network = primaryNetwork,
            Networks = networks,
            Genres = details?.Genres ?? new List<string>(),
            VoteAverage = Math.Round(details?.VoteAverage > 0 ? details.VoteAverage : show.VoteAverage, 1),
            AirDate = dateStr,
            SeasonNumber = matchedEp?.SeasonNumber,
            EpisodeNumber = matchedEp?.EpisodeNumber,
            EpisodeName = matchedEp?.Name,
            IsAired = isAired
        };
    }

    private async Task<List<DiscoverShowSummary>> FetchDayShowsAsync(
        string tmdbKey,
        DateOnly date,
        string language,
        int maxPerDay,
        bool excludeNoise,
        CancellationToken cancellationToken)
    {
        string dateStr = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        int pagesNeeded = maxPerDay > 20 ? 2 : 1;
        var seen = new HashSet<int>();
        var results = new List<DiscoverShowSummary>();

        for (int page = 1; page <= pagesNeeded; page++)
        {
            string relPath = $"/discover/tv?air_date.gte={dateStr}&air_date.lte={dateStr}"
                + $"&language={Uri.EscapeDataString(language)}"
                + "&sort_by=popularity.desc"
                + "&include_adult=false"
                + $"&page={page}";

            if (excludeNoise)
            {
                relPath += $"&without_genres={ExcludedGenresParam}";
            }

            string url = BuildTmdbUrl(relPath, tmdbKey);
            try
            {
                using var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(12);
                using var request = CreateTmdbRequest(url, tmdbKey);
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("AnimeCalendar • TMDB discover/tv fallito per {Date} p{Page}: HTTP {Status}", dateStr, page, (int)response.StatusCode);
                    break;
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var pageItems = ParseDiscoverTvPage(json);
                foreach (var item in pageItems)
                {
                    if (seen.Add(item.TmdbId))
                    {
                        results.Add(item);
                    }
                }

                if (pageItems.Count < 20 || results.Count >= maxPerDay)
                {
                    break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AnimeCalendar • Errore TMDB discover/tv per {Date}", dateStr);
                break;
            }
        }

        return results.Take(maxPerDay).ToList();
    }

    private async Task<Dictionary<int, TvShowDetails>> FetchDetailsBatchAsync(
        List<int> ids,
        string tmdbKey,
        string language,
        CancellationToken cancellationToken)
    {
        var map = new ConcurrentDictionary<int, TvShowDetails>();
        using var gate = new SemaphoreSlim(10, 10);

        var tasks = ids.Select(async id =>
        {
            string cacheKey = $"{language}:{id}";
            if (_detailsCache.TryGetValue(cacheKey, out var cached) && DateTimeOffset.UtcNow < cached.ExpiresAt)
            {
                map[id] = cached.Details;
                return;
            }

            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string url = BuildTmdbUrl($"/tv/{id}?language={Uri.EscapeDataString(language)}", tmdbKey);
                using var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                using var request = CreateTmdbRequest(url, tmdbKey);
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return;
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var details = ParseTvDetails(json);
                if (_detailsCache.Count > 2500)
                {
                    _detailsCache.Clear();
                }

                _detailsCache[cacheKey] = (details, DateTimeOffset.UtcNow.AddHours(6));
                map[id] = details;
            }
            catch
            {
                // Skip detail enrichment on transient error; discover summary is still usable.
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new Dictionary<int, TvShowDetails>(map);
    }

    private static EpisodeSummary? ParseEpisode(JObject? ep)
    {
        if (ep == null)
        {
            return null;
        }

        return new EpisodeSummary
        {
            AirDate = ep.Value<string>("air_date"),
            SeasonNumber = ep.Value<int?>("season_number"),
            EpisodeNumber = ep.Value<int?>("episode_number"),
            Name = ep.Value<string>("name")?.Trim()
        };
    }

    private static string BuildTmdbUrl(string relativePathWithQuery, string apiKey)
    {
        string url = "https://api.themoviedb.org/3" + relativePathWithQuery;
        if (!IsBearerToken(apiKey))
        {
            url += (url.Contains('?', StringComparison.Ordinal) ? "&" : "?")
                + "api_key=" + Uri.EscapeDataString(apiKey);
        }

        return url;
    }

    private static HttpRequestMessage CreateTmdbRequest(string url, string apiKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (IsBearerToken(apiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return req;
    }

    private static bool IsBearerToken(string key) => key.Contains('.', StringComparison.Ordinal);

    private static string NormalizePath(string path) => path.StartsWith('/') ? path : "/" + path;

    internal sealed class DiscoverShowSummary
    {
        public int TmdbId { get; set; }

        public string Title { get; set; } = string.Empty;

        public string? OriginalTitle { get; set; }

        public string? Overview { get; set; }

        public string? PosterPath { get; set; }

        public string? BackdropPath { get; set; }

        public double VoteAverage { get; set; }

        public double Popularity { get; set; }
    }

    internal sealed class TvShowDetails
    {
        public int TmdbId { get; set; }

        public string? Name { get; set; }

        public string? Overview { get; set; }

        public string? PosterPath { get; set; }

        public string? BackdropPath { get; set; }

        public double VoteAverage { get; set; }

        public List<string> Networks { get; set; } = new();

        public List<string> Genres { get; set; } = new();

        public EpisodeSummary? LastEpisode { get; set; }

        public EpisodeSummary? NextEpisode { get; set; }
    }

    internal sealed class EpisodeSummary
    {
        public string? AirDate { get; set; }

        public int? SeasonNumber { get; set; }

        public int? EpisodeNumber { get; set; }

        public string? Name { get; set; }
    }
}

/// <summary>
/// Exception thrown when no TMDB API key/token is configured anywhere.
/// </summary>
public sealed class MissingTmdbKeyException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MissingTmdbKeyException"/> class.
    /// </summary>
    public MissingTmdbKeyException(string message)
        : base(message)
    {
    }
}
