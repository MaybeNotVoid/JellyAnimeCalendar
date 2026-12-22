using System.Reflection;
using System.Text;
using Jellyfin.Plugin.AnimeCalendar.Model;
using Jellyfin.Plugin.AnimeCalendar.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.AnimeCalendar.Controllers;

/// <summary>
/// Serves AnimeCalendar frontend assets, scraped AnimeUnity calendar data, TMDB/Seerr resolution, and image proxy.
/// </summary>
[ApiController]
[Route("[controller]")]
public class AnimeCalendarController : ControllerBase
{
    private static readonly Assembly PluginAssembly = typeof(AnimeCalendarPlugin).Assembly;
    private static readonly string ResourcePrefix = $"{typeof(AnimeCalendarPlugin).Namespace}.Inject.";

    private readonly AnimeUnityCalendarService _calendarService;
    private readonly TmdbSeriesCalendarService _seriesCalendarService;
    private readonly AnimeTmdbResolverService _resolverService;
    private readonly SeerrBridgeService _seerrBridge;
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnimeCalendarController"/> class.
    /// </summary>
    public AnimeCalendarController(
        AnimeUnityCalendarService calendarService,
        TmdbSeriesCalendarService seriesCalendarService,
        AnimeTmdbResolverService resolverService,
        SeerrBridgeService seerrBridge,
        IHttpClientFactory httpClientFactory)
    {
        _calendarService = calendarService;
        _seriesCalendarService = seriesCalendarService;
        _resolverService = resolverService;
        _seerrBridge = seerrBridge;
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// Serves the injected calendar JavaScript.
    /// </summary>
    [HttpGet("calendar.js")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult GetCalendarJs() => ServeEmbeddedResource("calendar.js", "application/javascript; charset=utf-8");

    /// <summary>
    /// Serves the injected calendar stylesheet.
    /// </summary>
    [HttpGet("calendar.css")]
    [AllowAnonymous]
    [Produces("text/css")]
    public ActionResult GetCalendarCss() => ServeEmbeddedResource("calendar.css", "text/css; charset=utf-8");

    /// <summary>
    /// Returns the client configuration used by the injected web script.
    /// </summary>
    [HttpGet("client-config")]
    [Authorize]
    public ActionResult GetClientConfig()
    {
        var cfg = AnimeCalendarPlugin.Instance?.Configuration;
        return Ok(new
        {
            enableAnimeCalendar = cfg?.EnableAnimeCalendar ?? true,
            tabTitle = string.IsNullOrWhiteSpace(cfg?.TabTitle) ? "Anime Calendar" : cfg.TabTitle.Trim(),
            enableSeriesCalendar = cfg?.EnableSeriesCalendar ?? true,
            seriesTabTitle = string.IsNullOrWhiteSpace(cfg?.SeriesTabTitle) ? "Series Calendar" : cfg.SeriesTabTitle.Trim(),
            tabPosition = NormalizeTabPosition(cfg?.TabPosition),
            showUndeterminedSection = cfg?.ShowUndeterminedSection ?? true,
            defaultLanguageFilter = NormalizeLanguageFilter(cfg?.DefaultLanguageFilter),
            enableSeerrStatusBadges = cfg?.EnableSeerrStatusBadges ?? true,
            animeUnityBaseUrl = _calendarService.ActiveBaseUrl,
            hasSeerrBackend = _seerrBridge.HasSeerrConfigured(),
            hasTmdbKey = _seerrBridge.HasTmdbKey()
        });
    }

    /// <summary>
    /// Returns the scraped AnimeUnity airing calendar enriched with any already-known TMDB mappings.
    /// </summary>
    [HttpGet("calendar")]
    [Authorize]
    public async Task<ActionResult<CalendarResponseDto>> GetCalendar(
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var calendar = await _calendarService.GetCalendarAsync(refresh, cancellationToken).ConfigureAwait(false);
            // Warm up Fribb mapping in background if not loaded yet; enrich immediately if available.
            _ = _resolverService.EnsureMappingLoadedAsync(CancellationToken.None);

            foreach (var day in calendar.Days)
            {
                foreach (var entry in day.Entries)
                {
                    var fast = _resolverService.TryGetFastMapping(entry.AnimeId, entry.AnilistIdHint);
                    if (fast.HasValue)
                    {
                        entry.TmdbId = fast.Value.TmdbId;
                        entry.MediaType = fast.Value.MediaType;
                        entry.SeerrStatus = fast.Value.SeerrStatus;
                    }
                }
            }

            return Ok(calendar);
        }
        catch (Exception ex)
        {
            return StatusCode(502, new { message = $"Impossibile caricare il calendario di AnimeUnity: {ex.Message}" });
        }
    }

    /// <summary>
    /// Resolves an AnimeUnity anime to TMDB ID and media type for opening the SeerrFin modal.
    /// </summary>
    [HttpGet("resolve")]
    [Authorize]
    public async Task<ActionResult<ResolveAnimeResponseDto>> ResolveAnime(
        [FromQuery] int animeId,
        [FromQuery] string? slug,
        [FromQuery] string? title,
        [FromQuery] int? anilistId,
        CancellationToken cancellationToken = default)
    {
        var result = await _resolverService
            .ResolveAsync(animeId, slug, title ?? string.Empty, anilistId, cancellationToken)
            .ConfigureAwait(false);

        return Ok(result);
    }

    /// <summary>
    /// Searches Seerr/TMDB manually for the disambiguation modal.
    /// </summary>
    [HttpGet("search")]
    [Authorize]
    public async Task<ActionResult> Search(
        [FromQuery] string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Ok(Array.Empty<ResolveCandidateDto>());
        }

        var hits = await _seerrBridge.SearchSeerrAsync(query, cancellationToken).ConfigureAwait(false);
        if (hits.Count == 0)
        {
            hits = await _seerrBridge.SearchTmdbAsync(query, null, cancellationToken).ConfigureAwait(false);
        }

        return Ok(hits.Take(12).ToList());
    }

    /// <summary>
    /// Sends a fallback media request directly to Seerr when SeerrFin's modal is unavailable.
    /// </summary>
    [HttpPost("request")]
    [Authorize]
    public async Task<ActionResult> CreateRequest(
        [FromBody] FallbackRequestPayload payload,
        CancellationToken cancellationToken = default)
    {
        if (payload == null || payload.TmdbId <= 0)
        {
            return BadRequest(new { message = "TmdbId non valido." });
        }

        var (success, statusCode, message) = await _seerrBridge
            .CreateRequestAsync(payload.MediaType, payload.TmdbId, payload.Seasons, cancellationToken)
            .ConfigureAwait(false);

        if (success)
        {
            return Ok(new { success = true, message });
        }

        return StatusCode(statusCode >= 400 ? statusCode : 502, new { success = false, message });
    }

    /// <summary>
    /// Tests a candidate AnimeUnity base URL and optionally probes known fallback domains.
    /// </summary>
    [HttpGet("test-domain")]
    [Authorize]
    public async Task<ActionResult<DomainTestResultDto>> TestDomain(
        [FromQuery] string? url,
        [FromQuery] bool autoDetect = true,
        CancellationToken cancellationToken = default)
    {
        var result = await _calendarService
            .TestOrDetectDomainAsync(url, autoDetect, cancellationToken)
            .ConfigureAwait(false);

        return Ok(result);
    }

    /// <summary>
    /// Returns the rolling 7-day TV series calendar from TMDB across all streaming services and networks.
    /// </summary>
    [HttpGet("series-calendar")]
    [Authorize]
    public async Task<ActionResult<SeriesCalendarResponseDto>> GetSeriesCalendar(
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var calendar = await _seriesCalendarService
                .GetWeeklySeriesCalendarAsync(refresh, cancellationToken)
                .ConfigureAwait(false);

            return Ok(calendar);
        }
        catch (MissingTmdbKeyException ex)
        {
            return BadRequest(new { missingTmdbKey = true, message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(502, new { message = $"Impossibile caricare il calendario serie da TMDB: {ex.Message}" });
        }
    }

    /// <summary>
    /// Tests a TMDB API key (or the inherited effective key from SeerrFin / SeerrHomeCarousel).
    /// </summary>
    [HttpGet("test-tmdb")]
    [Authorize]
    public async Task<ActionResult> TestTmdb(
        [FromQuery] string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        var (success, message) = await _seriesCalendarService
            .TestTmdbConnectionAsync(apiKey, cancellationToken)
            .ConfigureAwait(false);

        return Ok(new { success, message });
    }

    /// <summary>
    /// Clears cached calendar and detail data.
    /// </summary>
    [HttpPost("clear-cache")]
    [Authorize]
    public ActionResult ClearCache()
    {
        _calendarService.ClearCache();
        _seriesCalendarService.ClearCache();
        return Ok(new { cleared = true });
    }

    /// <summary>
    /// Proxies poster images from allowed AnimeUnity hosts as a client fallback.
    /// </summary>
    [HttpGet("image")]
    [AllowAnonymous]
    public async Task<ActionResult> ProxyImage([FromQuery] string? url, CancellationToken cancellationToken = default)
    {
        if (!_calendarService.IsAllowedImageHost(url))
        {
            return BadRequest();
        }

        try
        {
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Referrer = new Uri(_calendarService.ActiveBaseUrl + "/");

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return NotFound();
            }

            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            string contentType = response.Content.Headers.ContentType?.MediaType ?? "image/webp";
            Response.Headers.CacheControl = "public, max-age=86400";
            return File(bytes, contentType);
        }
        catch
        {
            return NotFound();
        }
    }

    private ActionResult ServeEmbeddedResource(string fileName, string contentType)
    {
        using Stream? stream = PluginAssembly.GetManifestResourceStream(ResourcePrefix + fileName);
        if (stream == null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Content(reader.ReadToEnd(), contentType);
    }

    private static string NormalizeTabPosition(string? pos) => pos switch
    {
        "afterFavorites" or "afterSeerrFin" or "beforeMore" => pos,
        _ => "afterSeerrFin"
    };

    private static string NormalizeLanguageFilter(string? filter) => filter switch
    {
        "sub" or "dub" or "all" => filter,
        _ => "all"
    };
}
