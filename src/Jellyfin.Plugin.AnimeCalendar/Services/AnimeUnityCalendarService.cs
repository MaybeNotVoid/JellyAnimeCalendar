using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.AnimeCalendar.Model;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AnimeCalendar.Services;

/// <summary>
/// Scrapes and caches the AnimeUnity weekly airing calendar and individual anime detail metadata.
/// Supports configurable base URLs, redirect following, and automatic fallback TLD detection.
/// </summary>
public class AnimeUnityCalendarService
{
    /// <summary>
    /// Known AnimeUnity base URLs probed automatically when AutoDetectDomain is enabled.
    /// </summary>
    public static readonly string[] KnownFallbackBaseUrls =
    {
        "https://animeunity.cv",
        "https://animeunity.so",
        "https://animeunity.to",
        "https://animeunity.cc",
        "https://animeunity.bz"
    };

    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static readonly Regex DataPageRegex = new(
        @"data-page=""([^""]+)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AnilistPosterRegex = new(
        @"/bx(\d+)-",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AnimeUnityCalendarService> _logger;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private readonly ConcurrentDictionary<int, (AnimeDetailMetadata Data, DateTimeOffset ExpiresAt)> _detailCache = new();

    private CalendarResponseDto? _cachedCalendar;
    private DateTimeOffset _cacheExpiresAt = DateTimeOffset.MinValue;
    private string? _lastWorkingBaseUrl;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnimeUnityCalendarService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Service logger.</param>
    public AnimeUnityCalendarService(
        IHttpClientFactory httpClientFactory,
        ILogger<AnimeUnityCalendarService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        AnimeCalendarPlugin.OnConfigurationUpdated += (_, _) => ClearCache();
    }

    /// <summary>
    /// Gets the currently active AnimeUnity base URL (last verified working URL or configured URL).
    /// </summary>
    public string ActiveBaseUrl =>
        NormalizeBaseUrl(_lastWorkingBaseUrl)
        ?? NormalizeBaseUrl(AnimeCalendarPlugin.Instance?.Configuration?.AnimeUnityBaseUrl)
        ?? KnownFallbackBaseUrls[0];

    /// <summary>
    /// Clears cached calendar and detail entries.
    /// </summary>
    public void ClearCache()
    {
        _cachedCalendar = null;
        _cacheExpiresAt = DateTimeOffset.MinValue;
        _lastWorkingBaseUrl = null;
        _detailCache.Clear();
    }

    /// <summary>
    /// Returns the AnimeUnity calendar, serving from cache unless expired or forced to refresh.
    /// </summary>
    public async Task<CalendarResponseDto> GetCalendarAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (!forceRefresh && _cachedCalendar != null && DateTimeOffset.UtcNow < _cacheExpiresAt)
        {
            return _cachedCalendar;
        }

        await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _cachedCalendar != null && DateTimeOffset.UtcNow < _cacheExpiresAt)
            {
                return _cachedCalendar;
            }

            var cfg = AnimeCalendarPlugin.Instance?.Configuration;
            string configuredUrl = NormalizeBaseUrl(cfg?.AnimeUnityBaseUrl) ?? KnownFallbackBaseUrls[0];
            bool autoDetect = cfg?.AutoDetectDomain ?? true;
            int ttlMinutes = Math.Clamp(cfg?.CacheDurationMinutes ?? 30, 5, 360);

            var candidates = BuildCandidateBaseUrls(configuredUrl, _lastWorkingBaseUrl, autoDetect);
            Exception? lastError = null;

            foreach (string candidate in candidates)
            {
                try
                {
                    var (html, finalBaseUrl) = await FetchHtmlWithOriginAsync(
                        $"{candidate}/calendar",
                        cancellationToken).ConfigureAwait(false);

                    var parsed = ParseCalendarHtml(html, finalBaseUrl);
                    if (parsed.TotalCount == 0 && parsed.Days.Count == 0)
                    {
                        lastError = new InvalidOperationException($"Nessun dato calendario trovato su {finalBaseUrl}");
                        continue;
                    }

                    bool usedFallback = !string.Equals(
                        NormalizeHost(finalBaseUrl),
                        NormalizeHost(configuredUrl),
                        StringComparison.OrdinalIgnoreCase);

                    parsed.UsedFallbackDomain = usedFallback;
                    parsed.Warning = usedFallback
                        ? $"Il dominio configurato ({configuredUrl}) non rispondeva: usato automaticamente {finalBaseUrl}."
                        : null;

                    _lastWorkingBaseUrl = finalBaseUrl;
                    _cachedCalendar = parsed;
                    _cacheExpiresAt = DateTimeOffset.UtcNow.AddMinutes(ttlMinutes);

                    _logger.LogInformation(
                        "AnimeCalendar • Caricato calendario da {SourceUrl} ({Count} anime, {Days} giorni, fallback={Fallback})",
                        parsed.SourceUrl,
                        parsed.TotalCount,
                        parsed.Days.Count,
                        usedFallback);

                    return parsed;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    _logger.LogWarning(ex, "AnimeCalendar • Impossibile recuperare il calendario da {Candidate}", candidate);
                }
            }

            if (_cachedCalendar != null)
            {
                return new CalendarResponseDto
                {
                    SourceBaseUrl = _cachedCalendar.SourceBaseUrl,
                    SourceUrl = _cachedCalendar.SourceUrl,
                    UsedFallbackDomain = _cachedCalendar.UsedFallbackDomain,
                    FetchedAtUtc = _cachedCalendar.FetchedAtUtc,
                    IsStale = true,
                    Warning = $"Errore nell'aggiornamento da AnimeUnity ({lastError?.Message ?? "dominio irraggiungibile"}). Mostro l'ultima versione salvata in cache.",
                    TotalCount = _cachedCalendar.TotalCount,
                    Days = _cachedCalendar.Days
                };
            }

            throw lastError ?? new InvalidOperationException("Impossibile raggiungere AnimeUnity.");
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    /// <summary>
    /// Tests a specific AnimeUnity base URL and optionally probes known fallback domains.
    /// </summary>
    public async Task<DomainTestResultDto> TestOrDetectDomainAsync(
        string? candidateUrl,
        bool autoDetect,
        CancellationToken cancellationToken)
    {
        string configuredUrl = NormalizeBaseUrl(candidateUrl)
            ?? NormalizeBaseUrl(AnimeCalendarPlugin.Instance?.Configuration?.AnimeUnityBaseUrl)
            ?? KnownFallbackBaseUrls[0];

        var candidates = BuildCandidateBaseUrls(configuredUrl, null, autoDetect);
        string? lastMessage = null;

        foreach (string candidate in candidates)
        {
            try
            {
                var (html, finalBaseUrl) = await FetchHtmlWithOriginAsync(
                    $"{candidate}/calendar",
                    cancellationToken).ConfigureAwait(false);

                var parsed = ParseCalendarHtml(html, finalBaseUrl);
                if (parsed.TotalCount > 0 || parsed.Days.Count > 0)
                {
                    bool changed = !string.Equals(
                        NormalizeHost(finalBaseUrl),
                        NormalizeHost(configuredUrl),
                        StringComparison.OrdinalIgnoreCase);

                    _lastWorkingBaseUrl = finalBaseUrl;

                    return new DomainTestResultDto
                    {
                        Success = true,
                        TestedUrl = configuredUrl,
                        WorkingBaseUrl = finalBaseUrl,
                        ChangedDomain = changed,
                        EntryCount = parsed.TotalCount,
                        Message = changed
                            ? $"Trovato dominio funzionante: {finalBaseUrl} ({parsed.TotalCount} anime). Ricordati di salvare."
                            : $"Connessione riuscita su {finalBaseUrl} ({parsed.TotalCount} anime trovati)."
                    };
                }

                lastMessage = $"La pagina {finalBaseUrl}/calendar non contiene i dati del calendario.";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastMessage = $"Errore su {candidate}: {ex.Message}";
            }
        }

        return new DomainTestResultDto
        {
            Success = false,
            TestedUrl = configuredUrl,
            Message = lastMessage ?? "Nessun dominio AnimeUnity raggiungibile."
        };
    }

    /// <summary>
    /// Fetches and caches metadata (AniList ID, MAL ID, type, plot) from an AnimeUnity anime detail page.
    /// </summary>
    public async Task<AnimeDetailMetadata?> GetAnimeDetailMetadataAsync(
        int animeId,
        string? slug,
        CancellationToken cancellationToken)
    {
        if (animeId <= 0)
        {
            return null;
        }

        if (_detailCache.TryGetValue(animeId, out var cached) && DateTimeOffset.UtcNow < cached.ExpiresAt)
        {
            return cached.Data;
        }

        string safeSlug = string.IsNullOrWhiteSpace(slug) ? "anime" : slug.Trim('/');
        string url = $"{ActiveBaseUrl}/anime/{animeId}-{safeSlug}";

        try
        {
            var (html, finalBaseUrl) = await FetchHtmlWithOriginAsync(url, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(finalBaseUrl))
            {
                _lastWorkingBaseUrl = finalBaseUrl;
            }

            var detail = ParseAnimeDetailHtml(html);
            if (detail != null)
            {
                if (_detailCache.Count > 1000)
                {
                    _detailCache.Clear();
                }

                _detailCache[animeId] = (detail, DateTimeOffset.UtcNow.AddHours(12));
            }

            return detail;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AnimeCalendar • Impossibile leggere i dettagli per animeId={AnimeId} ({Url})", animeId, url);
            return null;
        }
    }

    /// <summary>
    /// Returns true if the supplied image URI host belongs to AnimeUnity or the active configured domain.
    /// </summary>
    public bool IsAllowedImageHost(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        foreach (string known in KnownFallbackBaseUrls)
        {
            string? knownHost = NormalizeHost(known);
            if (!string.IsNullOrEmpty(knownHost) &&
                (host == knownHost || host.EndsWith("." + knownHost, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        string? configuredHost = NormalizeHost(AnimeCalendarPlugin.Instance?.Configuration?.AnimeUnityBaseUrl);
        if (!string.IsNullOrEmpty(configuredHost) &&
            (host == configuredHost || host.EndsWith("." + configuredHost, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        string? activeHost = NormalizeHost(_lastWorkingBaseUrl);
        if (!string.IsNullOrEmpty(activeHost) &&
            (host == activeHost || host.EndsWith("." + activeHost, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses the Inertia.js data-page JSON payload from AnimeUnity's /calendar HTML.
    /// </summary>
    internal static CalendarResponseDto ParseCalendarHtml(string html, string activeBaseUrl)
    {
        string normalizedBase = NormalizeBaseUrl(activeBaseUrl) ?? KnownFallbackBaseUrls[0];
        var pageObj = ExtractInertiaPageJson(html);
        var entriesObj = pageObj?["props"]?["entries"] as JObject;

        var result = new CalendarResponseDto
        {
            SourceBaseUrl = normalizedBase,
            SourceUrl = $"{normalizedBase}/calendar",
            FetchedAtUtc = DateTimeOffset.UtcNow
        };

        if (entriesObj == null)
        {
            return result;
        }

        int index = 0;
        foreach (var prop in entriesObj.Properties())
        {
            string label = prop.Name.Trim();
            bool isToday = label.Contains("oggi", StringComparison.OrdinalIgnoreCase);
            bool isUndetermined = label.Contains("indeterminato", StringComparison.OrdinalIgnoreCase);

            var day = new CalendarDayDto
            {
                Key = BuildDayKey(label, isToday, isUndetermined, index++),
                Label = label,
                IsToday = isToday,
                IsUndetermined = isUndetermined
            };

            if (prop.Value is JArray arr)
            {
                foreach (var itemToken in arr)
                {
                    if (itemToken is not JObject itemObj)
                    {
                        continue;
                    }

                    var entry = ParseCalendarEntry(itemObj, normalizedBase);
                    if (entry != null)
                    {
                        day.Entries.Add(entry);
                    }
                }
            }

            result.Days.Add(day);
            result.TotalCount += day.Entries.Count;
        }

        return result;
    }

    /// <summary>
    /// Parses the Inertia.js data-page JSON payload from an AnimeUnity /anime/{id}-{slug} page.
    /// </summary>
    internal static AnimeDetailMetadata? ParseAnimeDetailHtml(string html)
    {
        var pageObj = ExtractInertiaPageJson(html);
        if (pageObj?["props"]?["anime"] is not JObject animeObj)
        {
            return null;
        }

        return new AnimeDetailMetadata
        {
            Id = animeObj.Value<int?>("id") ?? 0,
            AnilistId = ParseNullableInt(animeObj["anilist_id"]),
            MalId = ParseNullableInt(animeObj["mal_id"]),
            Type = animeObj.Value<string>("type")?.Trim(),
            Title = animeObj.Value<string>("title")?.Trim(),
            TitleEng = animeObj.Value<string>("title_eng")?.Trim(),
            TitleIt = animeObj.Value<string>("title_it")?.Trim(),
            Plot = animeObj.Value<string>("plot")?.Trim(),
            Date = animeObj.Value<string>("date")?.Trim(),
            Season = animeObj.Value<string>("season")?.Trim()
        };
    }

    /// <summary>
    /// Extracts an AniList ID hint from an AnimeUnity poster URL matching "/bx{id}-".
    /// </summary>
    internal static int? ExtractAnilistIdHint(string? posterUrl)
    {
        if (string.IsNullOrWhiteSpace(posterUrl))
        {
            return null;
        }

        var match = AnilistPosterRegex.Match(posterUrl);
        if (match.Success && int.TryParse(match.Groups[1].Value, out int id) && id > 0)
        {
            return id;
        }

        return null;
    }

    /// <summary>
    /// Normalizes a user-provided base URL into scheme + host (+ optional port) without trailing slash.
    /// </summary>
    public static string? NormalizeBaseUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim().TrimEnd('/');
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        return uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.Host}".ToLowerInvariant()
            : $"{uri.Scheme}://{uri.Host}:{uri.Port}".ToLowerInvariant();
    }

    private static string? NormalizeHost(string? rawUrl)
    {
        string? normalized = NormalizeBaseUrl(rawUrl);
        return normalized != null && Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            ? uri.Host.ToLowerInvariant()
            : null;
    }

    private static List<string> BuildCandidateBaseUrls(string configuredUrl, string? lastWorking, bool autoDetect)
    {
        var list = new List<string>();
        void Add(string? url)
        {
            string? norm = NormalizeBaseUrl(url);
            if (!string.IsNullOrEmpty(norm) && !list.Contains(norm, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(norm);
            }
        }

        Add(configuredUrl);
        if (autoDetect)
        {
            Add(lastWorking);
            foreach (string fallback in KnownFallbackBaseUrls)
            {
                Add(fallback);
            }
        }

        return list;
    }

    private static JObject? ExtractInertiaPageJson(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var match = DataPageRegex.Match(html);
        if (!match.Success)
        {
            return null;
        }

        string decoded = WebUtility.HtmlDecode(match.Groups[1].Value);
        return JObject.Parse(decoded);
    }

    private static CalendarEntryDto? ParseCalendarEntry(JObject itemObj, string activeBaseUrl)
    {
        if (itemObj["anime"] is not JObject animeObj)
        {
            return null;
        }

        int animeId = animeObj.Value<int?>("id") ?? 0;
        string slug = animeObj.Value<string>("slug")?.Trim() ?? string.Empty;
        string title = animeObj.Value<string>("title")?.Trim() ?? string.Empty;
        if (animeId <= 0 || string.IsNullOrEmpty(title))
        {
            return null;
        }

        bool isDub = itemObj.Value<bool?>("isDub") ?? false;
        var imagesObj = animeObj["images"] as JObject;
        var variantsImgObj = animeObj["image_variants"] as JObject;

        string? rawPoster = imagesObj?.Value<string>("poster");
        string? variantPoster = variantsImgObj?["poster"]?.Value<string>("384")
            ?? variantsImgObj?["poster"]?.Value<string>("460")
            ?? variantsImgObj?["poster"]?.Value<string>("240");

        string? posterUrl = !string.IsNullOrWhiteSpace(variantPoster) ? variantPoster : rawPoster;
        string? posterFallback = !string.IsNullOrWhiteSpace(rawPoster) && rawPoster != posterUrl ? rawPoster : null;

        string? bannerUrl = variantsImgObj?["banner"]?.Value<string>("640")
            ?? imagesObj?.Value<string>("banner");

        int? episodesCount = null;
        if (animeObj["variants"] is JArray variantsArr)
        {
            string wantedLang = isDub ? "ita" : "jpn";
            var matchingVariant = variantsArr
                .OfType<JObject>()
                .FirstOrDefault(v => string.Equals(v.Value<string>("language"), wantedLang, StringComparison.OrdinalIgnoreCase))
                ?? variantsArr.OfType<JObject>().FirstOrDefault();

            episodesCount = ParseNullableInt(matchingVariant?["episodes_count"]);
        }

        int? anilistHint = ExtractAnilistIdHint(rawPoster) ?? ExtractAnilistIdHint(posterUrl);

        return new CalendarEntryDto
        {
            AnimeId = animeId,
            Slug = slug,
            Title = title,
            PosterUrl = posterUrl,
            PosterFallbackUrl = posterFallback,
            BannerUrl = bannerUrl,
            PosterColor = animeObj.Value<string>("poster_color"),
            AnimeUnityUrl = $"{activeBaseUrl}/anime/{animeId}-{slug}",
            AnilistIdHint = anilistHint,
            IsDub = isDub,
            IsAired = itemObj.Value<bool?>("isAired") ?? false,
            IsLate = itemObj.Value<bool?>("isLate") ?? false,
            IsNextAiring = itemObj.Value<bool?>("isNextAiring") ?? false,
            IsDailyRelease = itemObj.Value<bool?>("isDailyRelease") ?? false,
            AiringDay = itemObj.Value<string>("airingDay"),
            ReleaseTime = itemObj.Value<string>("releaseTime"),
            NextEpisodeNumber = itemObj["nextEpisodeNumber"]?.ToString(),
            PausedUntil = itemObj.Value<string>("pausedUntil"),
            EpisodesCount = episodesCount,
            Views = animeObj.Value<long?>("views") ?? 0,
            Members = animeObj.Value<long?>("members") ?? 0
        };
    }

    private static string BuildDayKey(string label, bool isToday, bool isUndetermined, int index)
    {
        if (isToday)
        {
            return "today";
        }

        if (isUndetermined)
        {
            return "undetermined";
        }

        string cleaned = Regex.Replace(label.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return string.IsNullOrEmpty(cleaned) ? $"day-{index}" : cleaned;
    }

    private static int? ParseNullableInt(JToken? token)
    {
        if (token == null || token.Type == JTokenType.Null)
        {
            return null;
        }

        if (token.Type == JTokenType.Integer)
        {
            return token.Value<int>();
        }

        return int.TryParse(token.ToString(), out int parsed) ? parsed : null;
    }

    private async Task<(string Html, string FinalBaseUrl)> FetchHtmlWithOriginAsync(
        string url,
        CancellationToken cancellationToken)
    {
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(15);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(BrowserUserAgent);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        request.Headers.AcceptLanguage.ParseAdd("it-IT,it;q=0.9,en;q=0.8");

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        string html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        string finalBase = response.RequestMessage?.RequestUri != null
            ? NormalizeBaseUrl(response.RequestMessage.RequestUri.GetLeftPart(UriPartial.Authority)) ?? KnownFallbackBaseUrls[0]
            : NormalizeBaseUrl(url) ?? KnownFallbackBaseUrls[0];

        return (html, finalBase);
    }
}
