using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Runtime.Loader;
using System.Text;
using Jellyfin.Plugin.AnimeCalendar.Model;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AnimeCalendar.Services;

/// <summary>
/// Bridges AnimeCalendar with Seerr/Jellyseerr and TMDB.
/// Automatically inherits credentials from SeerrFin when plugin overrides are empty.
/// </summary>
public class SeerrBridgeService
{
    private const string TmdbPosterBase = "https://image.tmdb.org/t/p/w342";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<SeerrBridgeService> _logger;
    private readonly ConcurrentDictionary<string, (int? Status, DateTimeOffset ExpiresAt)> _statusCache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrBridgeService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Service logger.</param>
    public SeerrBridgeService(
        IHttpClientFactory httpClientFactory,
        ILogger<SeerrBridgeService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Returns true if a Seerr URL and API key are configured (directly or via SeerrFin).
    /// </summary>
    public bool HasSeerrConfigured()
    {
        var (seerrUrl, seerrApiKey, _) = GetEffectiveCredentials();
        return !string.IsNullOrEmpty(seerrUrl) && !string.IsNullOrEmpty(seerrApiKey);
    }

    /// <summary>
    /// Returns true if a TMDB API key/token is configured (directly, via SeerrFin, or via SeerrHomeCarousel).
    /// </summary>
    public bool HasTmdbKey()
    {
        var (_, _, tmdbKey) = GetEffectiveCredentials();
        return !string.IsNullOrEmpty(tmdbKey);
    }

    /// <summary>
    /// Returns effective credentials preferring AnimeCalendar configuration and falling back to SeerrFin / SeerrHomeCarousel via reflection.
    /// </summary>
    public (string? SeerrUrl, string? SeerrApiKey, string? TmdbApiKey) GetEffectiveCredentials()
    {
        var cfg = AnimeCalendarPlugin.Instance?.Configuration;
        var (sfUrl, sfKey, sfTmdb) = GetSeerrFinCredentials();
        string? carouselTmdb = GetSeerrHomeCarouselTmdbKey();

        string? seerrUrl = !string.IsNullOrWhiteSpace(cfg?.SeerrUrl) ? cfg.SeerrUrl.Trim() : sfUrl;
        string? seerrKey = !string.IsNullOrWhiteSpace(cfg?.SeerrApiKey) ? cfg.SeerrApiKey.Trim() : sfKey;
        string? tmdbKey = !string.IsNullOrWhiteSpace(cfg?.TmdbApiKey)
            ? cfg.TmdbApiKey.Trim()
            : (!string.IsNullOrWhiteSpace(sfTmdb) ? sfTmdb : carouselTmdb);

        if (!string.IsNullOrEmpty(seerrUrl))
        {
            seerrUrl = seerrUrl.TrimEnd('/');
        }

        return (seerrUrl, seerrKey, tmdbKey);
    }

    /// <summary>
    /// Searches Seerr/Jellyseerr via /api/v1/search.
    /// </summary>
    public async Task<List<ResolveCandidateDto>> SearchSeerrAsync(string query, CancellationToken cancellationToken)
    {
        var results = new List<ResolveCandidateDto>();
        if (string.IsNullOrWhiteSpace(query))
        {
            return results;
        }

        var (seerrUrl, seerrApiKey, _) = GetEffectiveCredentials();
        if (string.IsNullOrEmpty(seerrUrl) || string.IsNullOrEmpty(seerrApiKey))
        {
            return results;
        }

        string url = $"{seerrUrl}/api/v1/search?query={Uri.EscapeDataString(query.Trim())}&page=1&language=it";
        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(12);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("X-Api-Key", seerrApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return results;
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var root = JObject.Parse(json);
            if (root["results"] is not JArray arr)
            {
                return results;
            }

            foreach (var token in arr.OfType<JObject>())
            {
                string? mediaType = token.Value<string>("mediaType")?.ToLowerInvariant();
                if (mediaType != "tv" && mediaType != "movie")
                {
                    continue;
                }

                int tmdbId = token.Value<int?>("id") ?? 0;
                if (tmdbId <= 0)
                {
                    continue;
                }

                string title = (mediaType == "tv"
                    ? token.Value<string>("name") ?? token.Value<string>("originalName")
                    : token.Value<string>("title") ?? token.Value<string>("originalTitle"))
                    ?? string.Empty;

                string? origTitle = mediaType == "tv"
                    ? token.Value<string>("originalName")
                    : token.Value<string>("originalTitle");

                string? dateStr = mediaType == "tv"
                    ? token.Value<string>("firstAirDate")
                    : token.Value<string>("releaseDate");

                string? posterPath = token.Value<string>("posterPath");
                int? status = token["mediaInfo"]?.Value<int?>("status");
                double scoreBoost = ComputeAnimeBoost(token);

                results.Add(new ResolveCandidateDto
                {
                    TmdbId = tmdbId,
                    MediaType = mediaType,
                    Title = title,
                    OriginalTitle = origTitle,
                    Year = ExtractYear(dateStr),
                    Overview = token.Value<string>("overview"),
                    PosterUrl = string.IsNullOrWhiteSpace(posterPath) ? null : TmdbPosterBase + posterPath,
                    SeerrStatus = status is > 1 ? status : null,
                    Source = "seerr",
                    Score = scoreBoost
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AnimeCalendar • Ricerca Seerr fallita per '{Query}'", query);
        }

        return results;
    }

    /// <summary>
    /// Searches TMDB directly as fallback when Seerr search is unavailable or empty.
    /// </summary>
    public async Task<List<ResolveCandidateDto>> SearchTmdbAsync(
        string query,
        string? preferredMediaType,
        CancellationToken cancellationToken)
    {
        var results = new List<ResolveCandidateDto>();
        if (string.IsNullOrWhiteSpace(query))
        {
            return results;
        }

        var (_, _, tmdbKey) = GetEffectiveCredentials();
        if (string.IsNullOrEmpty(tmdbKey))
        {
            return results;
        }

        bool isBearer = tmdbKey.Contains('.', StringComparison.Ordinal);
        string[] types = string.Equals(preferredMediaType, "movie", StringComparison.OrdinalIgnoreCase)
            ? new[] { "movie", "tv" }
            : new[] { "tv", "movie" };

        foreach (string mediaType in types)
        {
            string qs = $"query={Uri.EscapeDataString(query.Trim())}&language=it-IT&include_adult=false";
            if (!isBearer)
            {
                qs += $"&api_key={Uri.EscapeDataString(tmdbKey)}";
            }

            string url = $"https://api.themoviedb.org/3/search/{mediaType}?{qs}";
            try
            {
                using var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(12);

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (isBearer)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tmdbKey);
                }

                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var root = JObject.Parse(json);
                if (root["results"] is not JArray arr)
                {
                    continue;
                }

                foreach (var token in arr.OfType<JObject>().Take(8))
                {
                    int tmdbId = token.Value<int?>("id") ?? 0;
                    if (tmdbId <= 0)
                    {
                        continue;
                    }

                    string title = (mediaType == "tv"
                        ? token.Value<string>("name") ?? token.Value<string>("original_name")
                        : token.Value<string>("title") ?? token.Value<string>("original_title"))
                        ?? string.Empty;

                    string? origTitle = mediaType == "tv"
                        ? token.Value<string>("original_name")
                        : token.Value<string>("original_title");

                    string? dateStr = mediaType == "tv"
                        ? token.Value<string>("first_air_date")
                        : token.Value<string>("release_date");

                    string? posterPath = token.Value<string>("poster_path");

                    results.Add(new ResolveCandidateDto
                    {
                        TmdbId = tmdbId,
                        MediaType = mediaType,
                        Title = title,
                        OriginalTitle = origTitle,
                        Year = ExtractYear(dateStr),
                        Overview = token.Value<string>("overview"),
                        PosterUrl = string.IsNullOrWhiteSpace(posterPath) ? null : TmdbPosterBase + posterPath,
                        Source = "tmdb",
                        Score = ComputeAnimeBoost(token)
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "AnimeCalendar • Ricerca TMDB fallita ({Type}) per '{Query}'", mediaType, query);
            }
        }

        return results;
    }

    /// <summary>
    /// Looks up the current Seerr media status (2=pending, 3=processing, 4=partial, 5=available) for a TMDB ID.
    /// </summary>
    public async Task<int?> GetMediaStatusAsync(string mediaType, int tmdbId, CancellationToken cancellationToken)
    {
        if (tmdbId <= 0)
        {
            return null;
        }

        string normType = string.Equals(mediaType, "movie", StringComparison.OrdinalIgnoreCase) ? "movie" : "tv";
        string key = $"{normType}:{tmdbId}";
        if (_statusCache.TryGetValue(key, out var cached) && DateTimeOffset.UtcNow < cached.ExpiresAt)
        {
            return cached.Status;
        }

        var (seerrUrl, seerrApiKey, _) = GetEffectiveCredentials();
        if (string.IsNullOrEmpty(seerrUrl) || string.IsNullOrEmpty(seerrApiKey))
        {
            return null;
        }

        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{seerrUrl}/api/v1/{normType}/{tmdbId}");
            request.Headers.Add("X-Api-Key", seerrApiKey);

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var root = JObject.Parse(json);
            int? status = root["mediaInfo"]?.Value<int?>("status");
            int? normalizedStatus = status is > 1 ? status : null;

            if (_statusCache.Count > 1000)
            {
                _statusCache.Clear();
            }

            _statusCache[key] = (normalizedStatus, DateTimeOffset.UtcNow.AddMinutes(10));
            return normalizedStatus;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Submits a fallback media request directly to Seerr when SeerrFin's modal is not available.
    /// </summary>
    public async Task<(bool Success, int StatusCode, string Message)> CreateRequestAsync(
        string mediaType,
        int tmdbId,
        int[]? seasons,
        CancellationToken cancellationToken)
    {
        var (seerrUrl, seerrApiKey, _) = GetEffectiveCredentials();
        if (string.IsNullOrEmpty(seerrUrl) || string.IsNullOrEmpty(seerrApiKey))
        {
            return (false, 503, "Seerr non è configurato né in AnimeCalendar né in SeerrFin.");
        }

        string normType = string.Equals(mediaType, "movie", StringComparison.OrdinalIgnoreCase) ? "movie" : "tv";
        var body = new JObject
        {
            ["mediaType"] = normType,
            ["mediaId"] = tmdbId
        };

        if (normType == "tv")
        {
            body["seasons"] = seasons != null && seasons.Length > 0
                ? new JArray(seasons)
                : "all";
        }

        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{seerrUrl}/api/v1/request")
            {
                Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Api-Key", seerrApiKey);

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string respText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                _statusCache.TryRemove($"{normType}:{tmdbId}", out _);
                return (true, (int)response.StatusCode, "Richiesta inviata a Seerr.");
            }

            string errMsg = respText;
            try
            {
                var errObj = JObject.Parse(respText);
                errMsg = errObj.Value<string>("message") ?? errObj.Value<string>("error") ?? respText;
            }
            catch
            {
                // Keep raw response message.
            }

            return (false, (int)response.StatusCode, string.IsNullOrWhiteSpace(errMsg) ? "Errore nella richiesta a Seerr." : errMsg);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AnimeCalendar • Errore invio richiesta Seerr per {Type}/{Id}", normType, tmdbId);
            return (false, 502, ex.Message);
        }
    }

    private static (string? SeerrUrl, string? SeerrApiKey, string? TmdbApiKey) GetSeerrFinCredentials()
    {
        try
        {
            var seerrFinAssembly = AssemblyLoadContext.All
                .SelectMany(x => x.Assemblies)
                .FirstOrDefault(x => x.FullName?.Contains("Jellyfin.Plugin.SeerrFin", StringComparison.OrdinalIgnoreCase) ?? false);

            Type? pluginType = seerrFinAssembly?.GetType("Jellyfin.Plugin.SeerrFin.SeerrFinPlugin");
            object? instance = pluginType?.GetProperty("Instance")?.GetValue(null);
            object? config = instance?.GetType().GetProperty("Configuration")?.GetValue(instance);
            if (config == null)
            {
                return (null, null, null);
            }

            Type cfgType = config.GetType();
            string? url = cfgType.GetProperty("JellyseerrUrl")?.GetValue(config) as string;
            string? key = cfgType.GetProperty("JellyseerrApiKey")?.GetValue(config) as string;
            string? tmdb = cfgType.GetProperty("TmdbApiKey")?.GetValue(config) as string;
            return (url?.Trim(), key?.Trim(), tmdb?.Trim());
        }
        catch
        {
            return (null, null, null);
        }
    }

    private static string? GetSeerrHomeCarouselTmdbKey()
    {
        try
        {
            var carouselAssembly = AssemblyLoadContext.All
                .SelectMany(x => x.Assemblies)
                .FirstOrDefault(x => x.FullName?.Contains("Jellyfin.Plugin.SeerrHomeCarousel", StringComparison.OrdinalIgnoreCase) ?? false);

            Type? pluginType = carouselAssembly?.GetType("Jellyfin.Plugin.SeerrHomeCarousel.SeerrHomeCarouselPlugin");
            object? instance = pluginType?.GetProperty("Instance")?.GetValue(null);
            object? config = instance?.GetType().GetProperty("Configuration")?.GetValue(instance);
            if (config == null)
            {
                return null;
            }

            string? tmdb = config.GetType().GetProperty("TmdbApiKey")?.GetValue(config) as string;
            return string.IsNullOrWhiteSpace(tmdb) ? null : tmdb.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static double ComputeAnimeBoost(JObject item)
    {
        double boost = 0;

        var genreIds = item["genreIds"] as JArray ?? item["genre_ids"] as JArray;
        if (genreIds != null && genreIds.Any(g => g.Type == JTokenType.Integer && g.Value<int>() == 16))
        {
            boost += 30;
        }

        var origins = item["originCountry"] as JArray ?? item["origin_country"] as JArray;
        if (origins != null && origins.Any(c => string.Equals(c.ToString(), "JP", StringComparison.OrdinalIgnoreCase)))
        {
            boost += 25;
        }

        string? origLang = item.Value<string>("originalLanguage") ?? item.Value<string>("original_language");
        if (string.Equals(origLang, "ja", StringComparison.OrdinalIgnoreCase))
        {
            boost += 20;
        }

        return boost;
    }

    private static int? ExtractYear(string? dateStr)
    {
        if (string.IsNullOrWhiteSpace(dateStr) || dateStr.Length < 4)
        {
            return null;
        }

        return int.TryParse(dateStr.AsSpan(0, 4), out int year) && year > 1900 ? year : null;
    }
}
