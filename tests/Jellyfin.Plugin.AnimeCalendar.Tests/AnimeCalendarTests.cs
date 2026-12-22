using System.Net;
using Jellyfin.Plugin.AnimeCalendar.Helpers;
using Jellyfin.Plugin.AnimeCalendar.Model;
using Jellyfin.Plugin.AnimeCalendar.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.AnimeCalendar.Tests;

public class AnimeCalendarTests
{
    [Fact]
    public void ParseCalendarHtml_ExtractsDaysEntriesAndAnilistHint()
    {
        string pageJson = """
        {
          "component": "Calendar",
          "props": {
            "entries": {
              "Martedì - Oggi": [
                {
                  "anime": {
                    "id": 7791,
                    "slug": "nia-liston-the-merciless-maiden",
                    "title": "Nia Liston: The Merciless Maiden",
                    "poster_color": "#f15dbb",
                    "views": 114181,
                    "members": 1406,
                    "images": {
                      "banner": "https://img.animeunity.cv/anime/206949-banner.jpg",
                      "poster": "https://img.animeunity.cv/anime/bx206949-4HYI3YuP0eLI.png"
                    },
                    "image_variants": {
                      "poster": {
                        "384": "https://img.animeunity.cv/anime/variants/v1/abc_384.webp"
                      }
                    },
                    "variants": [
                      { "language": "jpn", "status": "ongoing", "episodes_count": 11 }
                    ]
                  },
                  "isDub": false,
                  "isAired": false,
                  "isLate": false,
                  "isNextAiring": true,
                  "isDailyRelease": true,
                  "airingDay": "tuesday",
                  "releaseTime": "2026-12-22T14:30:00+01:00",
                  "nextEpisodeNumber": "12",
                  "pausedUntil": null
                }
              ],
              "Indeterminato": [
                {
                  "anime": {
                    "id": 1506,
                    "slug": "sample-dub",
                    "title": "Sample Dub",
                    "images": { "poster": "https://img.animeunity.cv/anime/bx20835-test.jpg" },
                    "variants": [
                      { "language": "ita", "status": "completed", "episodes_count": 1 }
                    ]
                  },
                  "isDub": true,
                  "isAired": true,
                  "airingDay": "undefined",
                  "releaseTime": null,
                  "nextEpisodeNumber": "2"
                }
              ]
            }
          }
        }
        """;

        string encoded = WebUtility.HtmlEncode(pageJson);
        string html = $"<html><body><div id=\"app\" data-page=\"{encoded}\"></div></body></html>";

        var result = AnimeUnityCalendarService.ParseCalendarHtml(html, "https://animeunity.cv/");

        Assert.Equal("https://animeunity.cv", result.SourceBaseUrl);
        Assert.Equal(2, result.Days.Count);
        Assert.Equal(2, result.TotalCount);

        var today = result.Days[0];
        Assert.True(today.IsToday);
        Assert.Equal("today", today.Key);
        var entry = Assert.Single(today.Entries);
        Assert.Equal(7791, entry.AnimeId);
        Assert.Equal(206949, entry.AnilistIdHint);
        Assert.Equal("https://img.animeunity.cv/anime/variants/v1/abc_384.webp", entry.PosterUrl);
        Assert.Equal("https://img.animeunity.cv/anime/bx206949-4HYI3YuP0eLI.png", entry.PosterFallbackUrl);
        Assert.Equal("12", entry.NextEpisodeNumber);
        Assert.Equal(11, entry.EpisodesCount);
        Assert.False(entry.IsDub);

        var undet = result.Days[1];
        Assert.True(undet.IsUndetermined);
        Assert.Equal("undetermined", undet.Key);
        Assert.True(undet.Entries[0].IsDub);
        Assert.True(undet.Entries[0].IsAired);
    }

    [Fact]
    public void ParseAnimeDetailHtml_ExtractsAnilistAndMalIds()
    {
        string pageJson = """
        {
          "component": "Anime",
          "props": {
            "anime": {
              "id": 7791,
              "anilist_id": 206949,
              "mal_id": 63382,
              "type": "tv",
              "title": "Nia Liston",
              "title_eng": "Nia Liston EN",
              "title_it": "Nia Liston IT",
              "plot": "Trama di prova"
            }
          }
        }
        """;

        string html = $"<div id=\"app\" data-page=\"{WebUtility.HtmlEncode(pageJson)}\"></div>";
        var detail = AnimeUnityCalendarService.ParseAnimeDetailHtml(html);

        Assert.NotNull(detail);
        Assert.Equal(206949, detail!.AnilistId);
        Assert.Equal(63382, detail.MalId);
        Assert.Equal("tv", detail.Type);
        Assert.Equal("Trama di prova", detail.Plot);
    }

    [Fact]
    public void ParseFribbMappingJson_SupportsObjectAndIntegerTmdbIds()
    {
        string json = """
        [
          { "type": "TV", "anilist_id": 290, "mal_id": 290, "themoviedb_id": { "tv": 26209 } },
          { "type": "MOVIE", "anilist_id": 1001, "mal_id": 1002, "themoviedb_id": { "movie": 55555 } },
          { "type": "TV", "anilist_id": 2001, "mal_id": 2002, "themoviedb_id": 77777 }
        ]
        """;

        var (byAnilist, byMal) = AnimeTmdbResolverService.ParseFribbMappingJson(json);

        Assert.Equal(new AnimeListMapping(26209, "tv"), byAnilist[290]);
        Assert.Equal(new AnimeListMapping(26209, "tv"), byMal[290]);
        Assert.Equal(new AnimeListMapping(55555, "movie"), byAnilist[1001]);
        Assert.Equal(new AnimeListMapping(55555, "movie"), byMal[1002]);
        Assert.Equal(new AnimeListMapping(77777, "tv"), byAnilist[2001]);
        Assert.Equal(new AnimeListMapping(77777, "tv"), byMal[2002]);
    }

    [Theory]
    [InlineData("Solo Leveling Season 2: Arise from the Shadow", "Solo Leveling")]
    [InlineData("Attack on Titan (ITA)", "Attack on Titan")]
    [InlineData("Jujutsu Kaisen 2nd Season [SUB ITA]", "Jujutsu Kaisen")]
    [InlineData("Frieren - Part 2", "Frieren")]
    [InlineData("Mushoku Tensei Stagione 2 Cour 2", "Mushoku Tensei")]
    public void CleanAnimeTitleForSearch_StripsSeasonAndLanguageTags(string input, string expected)
    {
        Assert.Equal(expected, AnimeTmdbResolverService.CleanAnimeTitleForSearch(input));
    }

    [Fact]
    public void TransformationPatches_IndexHtml_InjectsOnceBeforeBodyEnd()
    {
        string html = "<html><head></head><body><div>Hello</div></body></html>";
        string patched = TransformationPatches.IndexHtml(new PatchRequestPayload { Contents = html });

        Assert.Contains("<!-- AnimeCalendar -->", patched);
        Assert.Contains("../AnimeCalendar/calendar.css?v=", patched);
        Assert.Contains("../AnimeCalendar/calendar.js?v=", patched);
        Assert.True(patched.IndexOf("<!-- AnimeCalendar -->", StringComparison.Ordinal) < patched.IndexOf("</body>", StringComparison.Ordinal));

        string patchedAgain = TransformationPatches.IndexHtml(new PatchRequestPayload { Contents = patched });
        Assert.Equal(patched, patchedAgain);
    }

    [Theory]
    [InlineData("https://img.animeunity.cv/anime/test.webp", true)]
    [InlineData("https://animeunity.to/img/test.jpg", true)]
    [InlineData("https://evil.example.com/ssrf", false)]
    [InlineData("http://127.0.0.1:8096/System/Info", false)]
    [InlineData("file:///etc/passwd", false)]
    public void IsAllowedImageHost_RestrictsToAnimeUnityDomains(string url, bool expected)
    {
        var service = new AnimeUnityCalendarService(
            new DummyHttpClientFactory(),
            NullLogger<AnimeUnityCalendarService>.Instance);

        Assert.Equal(expected, service.IsAllowedImageHost(url));
    }

    [Theory]
    [InlineData("animeunity.cv", "https://animeunity.cv")]
    [InlineData("https://AnimeUnity.SO/calendar/", "https://animeunity.so")]
    [InlineData("https://animeunity.to/", "https://animeunity.to")]
    [InlineData("", null)]
    public void NormalizeBaseUrl_CleansInput(string input, string? expected)
    {
        Assert.Equal(expected, AnimeUnityCalendarService.NormalizeBaseUrl(input));
    }

    [Fact]
    public void FormatItalianDayLabel_FormatsTodayAndFutureDates()
    {
        var date = new DateOnly(2026, 12, 22);
        Assert.Equal("Martedì - Oggi", TmdbSeriesCalendarService.FormatItalianDayLabel(date, isToday: true));
        Assert.Equal("Mercoledì - 23/12", TmdbSeriesCalendarService.FormatItalianDayLabel(date.AddDays(1), isToday: false));
    }

    [Fact]
    public void ParseDiscoverTvPage_ExtractsShowsAndSkipsInvalidEntries()
    {
        string json = """
        {
          "page": 1,
          "results": [
            {
              "id": 94997,
              "name": "House of the Dragon",
              "original_name": "House of the Dragon",
              "overview": "Draghi e intrighi.",
              "poster_path": "/dragon.jpg",
              "backdrop_path": "/dragon_bg.jpg",
              "vote_average": 8.4,
              "popularity": 500.2
            },
            {
              "id": 0,
              "name": "Invalid"
            }
          ]
        }
        """;

        var list = TmdbSeriesCalendarService.ParseDiscoverTvPage(json);
        var show = Assert.Single(list);
        Assert.Equal(94997, show.TmdbId);
        Assert.Equal("House of the Dragon", show.Title);
        Assert.Equal("/dragon.jpg", show.PosterPath);
        Assert.Equal(8.4, show.VoteAverage);
    }

    [Fact]
    public void ParseTvDetailsAndBuildEntry_MatchesNextAndLastEpisodeByDate()
    {
        string detailsJson = """
        {
          "id": 1001,
          "name": "Sample Streaming Show",
          "overview": "Una serie di prova.",
          "poster_path": "/p.jpg",
          "backdrop_path": "/b.jpg",
          "vote_average": 8.15,
          "networks": [
            { "id": 213, "name": "Netflix" },
            { "id": 999, "name": "netflix" }
          ],
          "genres": [
            { "id": 18, "name": "Dramma" },
            { "id": 10765, "name": "Sci-Fi & Fantasy" }
          ],
          "last_episode_to_air": {
            "air_date": "2026-12-22",
            "season_number": 2,
            "episode_number": 4,
            "name": "Episodio 4"
          },
          "next_episode_to_air": {
            "air_date": "2026-12-29",
            "season_number": 2,
            "episode_number": 5,
            "name": "Episodio 5"
          }
        }
        """;

        var details = TmdbSeriesCalendarService.ParseTvDetails(detailsJson);
        Assert.Single(details.Networks);
        Assert.Equal("Netflix", details.Networks[0]);
        Assert.Equal(2, details.Genres.Count);

        var summary = new TmdbSeriesCalendarService.DiscoverShowSummary
        {
            TmdbId = 1001,
            Title = "Sample Streaming Show"
        };

        var today = new DateOnly(2026, 12, 22);
        var airedEntry = TmdbSeriesCalendarService.BuildSeriesEntryForDate(summary, details, today, today);
        Assert.Equal("Netflix", airedEntry.Network);
        Assert.Equal("https://image.tmdb.org/t/p/w342/p.jpg", airedEntry.PosterUrl);
        Assert.Equal(2, airedEntry.SeasonNumber);
        Assert.Equal(4, airedEntry.EpisodeNumber);
        Assert.Equal("Episodio 4", airedEntry.EpisodeName);
        Assert.True(airedEntry.IsAired);
        Assert.Equal(8.2, airedEntry.VoteAverage);

        var upcomingEntry = TmdbSeriesCalendarService.BuildSeriesEntryForDate(summary, details, new DateOnly(2026, 12, 29), today);
        Assert.Equal(2, upcomingEntry.SeasonNumber);
        Assert.Equal(5, upcomingEntry.EpisodeNumber);
        Assert.Equal("Episodio 5", upcomingEntry.EpisodeName);
        Assert.False(upcomingEntry.IsAired);
    }

    private sealed class DummyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
