using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.AnimeCalendar.Model;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AnimeCalendar.Services;

/// <summary>
/// Resolves AnimeUnity entries to TMDB IDs and media types ("tv" / "movie") using:
/// 1) Fribb/anime-lists AniList/MAL -> TMDB mapping (cached 24h)
/// 2) Seerr /api/v1/search with anime-aware scoring
/// 3) TMDB /3/search/{type} fallback
/// </summary>
public class AnimeTmdbResolverService
{
    private const string FribbAnimeListsUrl =
        "https://raw.githubusercontent.com/Fribb/anime-lists/master/anime-list-mini.json";

    private static readonly Regex BracketsTagRegex = new(
        @"\s*[\(\[]\s*(?:sub\s*)?(?:ita|dub|eng|jpn|uncensored|censored|tv|web)\s*[\)\]]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SeasonSuffixRegex = new(
        @"\s*(?:[:\-–]\s*)?(?:(?:\d+(?:st|nd|rd|th)|second|third|fourth|fifth)\s+season|season\s+\d+|stagione\s+\d+|part\s+\d+|parte\s+\d+|cour\s+\d+|s\d{1,2})\b.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex NonAlnumRegex = new(@"[^a-z0-9\s]", RegexOptions.Compiled);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AnimeUnityCalendarService _calendarService;
    private readonly SeerrBridgeService _seerrBridge;
    private readonly ILogger<AnimeTmdbResolverService> _logger;

    private readonly SemaphoreSlim _mappingLock = new(1, 1);
    private readonly ConcurrentDictionary<int, (ResolveAnimeResponseDto Result, DateTimeOffset ExpiresAt)> _resolveCache = new();

    private Dictionary<int, AnimeListMapping> _byAnilist = new();
    private Dictionary<int, AnimeListMapping> _byMal = new();
    private DateTimeOffset _mappingExpiresAt = DateTimeOffset.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnimeTmdbResolverService"/> class.
    /// </summary>
    public AnimeTmdbResolverService(
        IHttpClientFactory httpClientFactory,
        AnimeUnityCalendarService calendarService,
        SeerrBridgeService seerrBridge,
        ILogger<AnimeTmdbResolverService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _calendarService = calendarService;
        _seerrBridge = seerrBridge;
        _logger = logger;
    }

    /// <summary>
    /// Attempts a fast, zero-external-HTTP lookup for a calendar entry using cached Fribb mappings and resolve cache.
    /// </summary>
    public (int TmdbId, string MediaType, int? SeerrStatus)? TryGetFastMapping(int animeId, int? anilistIdHint)
    {
        if (animeId > 0 && _resolveCache.TryGetValue(animeId, out var cached) &&
            cached.Result.Matched && cached.Result.TmdbId.HasValue && !string.IsNullOrEmpty(cached.Result.MediaType) &&
            DateTimeOffset.UtcNow < cached.ExpiresAt)
        {
            return (cached.Result.TmdbId.Value, cached.Result.MediaType, cached.Result.SeerrStatus);
        }

        if (anilistIdHint.HasValue && _byAnilist.TryGetValue(anilistIdHint.Value, out var mapping))
        {
            return (mapping.TmdbId, mapping.MediaType, null);
        }

        return null;
    }

    /// <summary>
    /// Ensures Fribb/anime-lists is loaded into memory (without throwing if GitHub is temporarily unreachable).
    /// </summary>
    public async Task EnsureMappingLoadedAsync(CancellationToken cancellationToken)
    {
        if (_byAnilist.Count > 0 && DateTimeOffset.UtcNow < _mappingExpiresAt)
        {
            return;
        }

        await _mappingLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_byAnilist.Count > 0 && DateTimeOffset.UtcNow < _mappingExpiresAt)
            {
                return;
            }

            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(20);

            string json = await client.GetStringAsync(FribbAnimeListsUrl, cancellationToken).ConfigureAwait(false);
            var (byAnilist, byMal) = ParseFribbMappingJson(json);

            _byAnilist = byAnilist;
            _byMal = byMal;
            _mappingExpiresAt = DateTimeOffset.UtcNow.AddHours(24);

            _logger.LogInformation(
                "AnimeCalendar • Caricata mappa Fribb/anime-lists ({Anilist} AniList, {Mal} MAL).",
                byAnilist.Count,
                byMal.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AnimeCalendar • Impossibile scaricare Fribb/anime-lists; userò ricerca Seerr/TMDB.");
            _mappingExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30);
        }
        finally
        {
            _mappingLock.Release();
        }
    }

    /// <summary>
    /// Resolves an AnimeUnity anime to a TMDB ID + media type + disambiguation candidates.
    /// </summary>
    public async Task<ResolveAnimeResponseDto> ResolveAsync(
        int animeId,
        string? slug,
        string title,
        int? anilistIdHint,
        CancellationToken cancellationToken)
    {
        if (animeId > 0 && _resolveCache.TryGetValue(animeId, out var cached) && DateTimeOffset.UtcNow < cached.ExpiresAt)
        {
            return cached.Result;
        }

        await EnsureMappingLoadedAsync(cancellationToken).ConfigureAwait(false);

        int? anilistId = anilistIdHint;
        int? malId = null;
        string? preferredType = null;
        string? plot = null;
        string? titleEng = null;
        string? titleIt = null;

        // Tier 1a: fast lookup via AniList ID extracted from poster URL.
        if (anilistId.HasValue && _byAnilist.TryGetValue(anilistId.Value, out var fastMap))
        {
            int? status = await _seerrBridge.GetMediaStatusAsync(fastMap.MediaType, fastMap.TmdbId, cancellationToken).ConfigureAwait(false);
            var fastResult = new ResolveAnimeResponseDto
            {
                Matched = true,
                Confidence = "high",
                TmdbId = fastMap.TmdbId,
                MediaType = fastMap.MediaType,
                Title = title,
                AnilistId = anilistId,
                SeerrStatus = status,
                Source = "fribb"
            };
            CacheResolve(animeId, fastResult, TimeSpan.FromHours(12));
            return fastResult;
        }

        // Tier 1b: scrape AnimeUnity detail page for exact anilist_id / mal_id / type / english title / plot.
        if (animeId > 0)
        {
            var detail = await _calendarService.GetAnimeDetailMetadataAsync(animeId, slug, cancellationToken).ConfigureAwait(false);
            if (detail != null)
            {
                anilistId ??= detail.AnilistId;
                malId = detail.MalId;
                plot = detail.Plot;
                titleEng = detail.TitleEng;
                titleIt = detail.TitleIt;
                preferredType = string.Equals(detail.Type, "movie", StringComparison.OrdinalIgnoreCase) ? "movie" : "tv";
                if (string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(detail.Title))
                {
                    title = detail.Title;
                }
            }
        }

        AnimeListMapping? exactMap = null;
        if (anilistId.HasValue && _byAnilist.TryGetValue(anilistId.Value, out var anilistMap))
        {
            exactMap = anilistMap;
        }
        else if (malId.HasValue && _byMal.TryGetValue(malId.Value, out var malMap))
        {
            exactMap = malMap;
        }

        if (exactMap != null)
        {
            int? status = await _seerrBridge.GetMediaStatusAsync(exactMap.MediaType, exactMap.TmdbId, cancellationToken).ConfigureAwait(false);
            var exactResult = new ResolveAnimeResponseDto
            {
                Matched = true,
                Confidence = "high",
                TmdbId = exactMap.TmdbId,
                MediaType = exactMap.MediaType,
                Title = title,
                Overview = plot,
                AnilistId = anilistId,
                MalId = malId,
                SeerrStatus = status,
                Source = "fribb"
            };
            CacheResolve(animeId, exactResult, TimeSpan.FromHours(12));
            return exactResult;
        }

        // Tier 2 & 3: Search Seerr (preferred) and TMDB (fallback) with cleaned title variants.
        var queries = BuildSearchQueries(title, titleEng, titleIt);
        var candidateMap = new Dictionary<string, ResolveCandidateDto>(StringComparer.OrdinalIgnoreCase);

        foreach (string query in queries)
        {
            var seerrHits = await _seerrBridge.SearchSeerrAsync(query, cancellationToken).ConfigureAwait(false);
            MergeCandidates(candidateMap, seerrHits, title, titleEng, preferredType);

            if (candidateMap.Count >= 4)
            {
                break;
            }
        }

        if (candidateMap.Count == 0)
        {
            foreach (string query in queries)
            {
                var tmdbHits = await _seerrBridge.SearchTmdbAsync(query, preferredType, cancellationToken).ConfigureAwait(false);
                MergeCandidates(candidateMap, tmdbHits, title, titleEng, preferredType);

                if (candidateMap.Count >= 4)
                {
                    break;
                }
            }
        }

        var ordered = candidateMap.Values
            .OrderByDescending(c => c.Score)
            .Take(8)
            .ToList();

        if (ordered.Count == 0)
        {
            var noneResult = new ResolveAnimeResponseDto
            {
                Matched = false,
                Confidence = "none",
                Title = title,
                Overview = plot,
                AnilistId = anilistId,
                MalId = malId,
                Source = "none"
            };
            CacheResolve(animeId, noneResult, TimeSpan.FromMinutes(30));
            return noneResult;
        }

        var best = ordered[0];
        double secondScore = ordered.Count > 1 ? ordered[1].Score : 0;
        bool clearWinner = best.Score >= 120 && (ordered.Count == 1 || best.Score - secondScore >= 18);
        string confidence = clearWinner ? "high" : (best.Score >= 75 ? "medium" : "low");

        var finalResult = new ResolveAnimeResponseDto
        {
            Matched = true,
            Confidence = confidence,
            TmdbId = best.TmdbId,
            MediaType = best.MediaType,
            Title = string.IsNullOrWhiteSpace(title) ? best.Title : title,
            Year = best.Year,
            Overview = !string.IsNullOrWhiteSpace(plot) ? plot : best.Overview,
            PosterUrl = best.PosterUrl,
            AnilistId = anilistId,
            MalId = malId,
            SeerrStatus = best.SeerrStatus,
            Source = best.Source,
            Candidates = ordered
        };

        CacheResolve(animeId, finalResult, confidence == "high" ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(30));
        return finalResult;
    }

    /// <summary>
    /// Parses Fribb/anime-lists JSON into AniList and MAL lookup dictionaries.
    /// Supports themoviedb_id both as an object ({"tv": 26209} / {"movie": 12345}) and as a plain integer.
    /// </summary>
    internal static (Dictionary<int, AnimeListMapping> ByAnilist, Dictionary<int, AnimeListMapping> ByMal) ParseFribbMappingJson(string json)
    {
        var byAnilist = new Dictionary<int, AnimeListMapping>();
        var byMal = new Dictionary<int, AnimeListMapping>();

        if (string.IsNullOrWhiteSpace(json))
        {
            return (byAnilist, byMal);
        }

        var arr = JArray.Parse(json);
        foreach (var token in arr.OfType<JObject>())
        {
            var mapping = ExtractTmdbMapping(token["themoviedb_id"], token.Value<string>("type"));
            if (mapping == null)
            {
                continue;
            }

            if (token["anilist_id"]?.Type == JTokenType.Integer)
            {
                int anilistId = token["anilist_id"]!.Value<int>();
                if (anilistId > 0)
                {
                    byAnilist.TryAdd(anilistId, mapping);
                }
            }

            if (token["mal_id"]?.Type == JTokenType.Integer)
            {
                int malId = token["mal_id"]!.Value<int>();
                if (malId > 0)
                {
                    byMal.TryAdd(malId, mapping);
                }
            }
        }

        return (byAnilist, byMal);
    }

    /// <summary>
    /// Cleans AnimeUnity titles before searching Seerr/TMDB by removing language tags and season/part suffixes.
    /// </summary>
    internal static string CleanAnimeTitleForSearch(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        string cleaned = BracketsTagRegex.Replace(title, " ");
        cleaned = SeasonSuffixRegex.Replace(cleaned, string.Empty);
        cleaned = MultiSpaceRegex.Replace(cleaned, " ").Trim(' ', ':', '-', '–');

        return string.IsNullOrWhiteSpace(cleaned) ? title.Trim() : cleaned;
    }

    private static AnimeListMapping? ExtractTmdbMapping(JToken? tmdbToken, string? animeType)
    {
        if (tmdbToken == null || tmdbToken.Type == JTokenType.Null)
        {
            return null;
        }

        if (tmdbToken.Type == JTokenType.Integer)
        {
            int id = tmdbToken.Value<int>();
            if (id <= 0)
            {
                return null;
            }

            string mediaType = string.Equals(animeType, "MOVIE", StringComparison.OrdinalIgnoreCase) ? "movie" : "tv";
            return new AnimeListMapping(id, mediaType);
        }

        if (tmdbToken is JObject obj)
        {
            int? tvId = obj.Value<int?>("tv");
            if (tvId is > 0)
            {
                return new AnimeListMapping(tvId.Value, "tv");
            }

            int? movieId = obj.Value<int?>("movie");
            if (movieId is > 0)
            {
                return new AnimeListMapping(movieId.Value, "movie");
            }
        }

        return null;
    }

    private static List<string> BuildSearchQueries(string title, string? titleEng, string? titleIt)
    {
        var queries = new List<string>();
        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            string trimmed = candidate.Trim();
            if (!queries.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                queries.Add(trimmed);
            }
        }

        Add(CleanAnimeTitleForSearch(title));
        Add(CleanAnimeTitleForSearch(titleEng ?? string.Empty));
        Add(CleanAnimeTitleForSearch(titleIt ?? string.Empty));
        Add(title);

        return queries;
    }

    private static void MergeCandidates(
        Dictionary<string, ResolveCandidateDto> target,
        List<ResolveCandidateDto> hits,
        string mainTitle,
        string? titleEng,
        string? preferredType)
    {
        string normMain = NormalizeForComparison(CleanAnimeTitleForSearch(mainTitle));
        string normEng = NormalizeForComparison(CleanAnimeTitleForSearch(titleEng ?? string.Empty));

        foreach (var hit in hits)
        {
            string key = $"{hit.MediaType}:{hit.TmdbId}";
            double score = hit.Score;

            if (!string.IsNullOrEmpty(preferredType) &&
                string.Equals(hit.MediaType, preferredType, StringComparison.OrdinalIgnoreCase))
            {
                score += 20;
            }

            double sim = Math.Max(
                Math.Max(ComputeSimilarity(normMain, hit.Title), ComputeSimilarity(normMain, hit.OriginalTitle)),
                Math.Max(ComputeSimilarity(normEng, hit.Title), ComputeSimilarity(normEng, hit.OriginalTitle)));

            score += sim * 100.0;
            hit.Score = Math.Round(score, 1);

            if (!target.TryGetValue(key, out var existing) || hit.Score > existing.Score)
            {
                target[key] = hit;
            }
        }
    }

    private static double ComputeSimilarity(string normQuery, string? candidate)
    {
        if (string.IsNullOrEmpty(normQuery) || string.IsNullOrWhiteSpace(candidate))
        {
            return 0;
        }

        string normCand = NormalizeForComparison(candidate);
        if (string.IsNullOrEmpty(normCand))
        {
            return 0;
        }

        if (normQuery == normCand)
        {
            return 1.0;
        }

        if (normCand.Contains(normQuery, StringComparison.Ordinal) || normQuery.Contains(normCand, StringComparison.Ordinal))
        {
            return 0.78;
        }

        var qTokens = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var cTokens = normCand.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (qTokens.Count == 0 || cTokens.Count == 0)
        {
            return 0;
        }

        int overlap = qTokens.Intersect(cTokens, StringComparer.Ordinal).Count();
        return (double)overlap / Math.Max(qTokens.Count, cTokens.Count);
    }

    private static string NormalizeForComparison(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string cleaned = NonAlnumRegex.Replace(text.ToLowerInvariant(), " ");
        return MultiSpaceRegex.Replace(cleaned, " ").Trim();
    }

    private void CacheResolve(int animeId, ResolveAnimeResponseDto result, TimeSpan ttl)
    {
        if (animeId <= 0)
        {
            return;
        }

        if (_resolveCache.Count > 1000)
        {
            _resolveCache.Clear();
        }

        _resolveCache[animeId] = (result, DateTimeOffset.UtcNow.Add(ttl));
    }
}
