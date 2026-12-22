using Jellyfin.Plugin.AnimeCalendar.Model;

namespace Jellyfin.Plugin.AnimeCalendar.Helpers;

/// <summary>
/// File Transformation callbacks for injecting AnimeCalendar assets into Jellyfin Web.
/// </summary>
public static class TransformationPatches
{
    private const string Marker = "<!-- AnimeCalendar -->";

    /// <summary>
    /// Injects AnimeCalendar stylesheet and script into index.html.
    /// </summary>
    /// <param name="payload">The transformation payload containing index.html contents.</param>
    /// <returns>The patched index.html contents.</returns>
    public static string IndexHtml(PatchRequestPayload payload)
    {
        string contents = payload.Contents ?? string.Empty;
        if (string.IsNullOrEmpty(contents) || contents.Contains(Marker, StringComparison.Ordinal))
        {
            return contents;
        }

        string version = AnimeCalendarPlugin.Instance?.GetType().Assembly.GetName().Version?.ToString()
            ?? typeof(TransformationPatches).Assembly.GetName().Version?.ToString()
            ?? "1.0.0.0";

        string injection =
            $"{Marker}"
            + $"<link rel=\"stylesheet\" href=\"../AnimeCalendar/calendar.css?v={version}\" />"
            + $"<script defer src=\"../AnimeCalendar/calendar.js?v={version}\"></script>";

        int bodyEndIndex = contents.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        if (bodyEndIndex >= 0)
        {
            return contents.Insert(bodyEndIndex, injection);
        }

        return contents + injection;
    }
}
