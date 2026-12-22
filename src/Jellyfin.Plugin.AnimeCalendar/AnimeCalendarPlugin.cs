using Jellyfin.Plugin.AnimeCalendar.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.AnimeCalendar;

/// <summary>
/// Main plugin entry point for AnimeCalendar.
/// </summary>
public class AnimeCalendarPlugin : BasePlugin<PluginConfiguration>, IHasPluginConfiguration, IHasWebPages
{
    /// <summary>
    /// Unique identifier for AnimeCalendar.
    /// </summary>
    public static readonly Guid PluginGuid = Guid.Parse("c8e4b2a1-5f9d-4c3e-8a7b-1d2e3f4a5b6c");

    /// <summary>
    /// Raised whenever plugin configuration is saved.
    /// </summary>
    public static event EventHandler<PluginConfiguration>? OnConfigurationUpdated;

    /// <summary>
    /// Gets the unique plugin identifier.
    /// </summary>
    public override Guid Id => PluginGuid;

    /// <summary>
    /// Gets the plugin display name.
    /// </summary>
    public override string Name => "AnimeCalendar";

    /// <summary>
    /// Gets the active plugin instance.
    /// </summary>
    public static AnimeCalendarPlugin Instance { get; private set; } = null!;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnimeCalendarPlugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="xmlSerializer">XML serializer for plugin configuration.</param>
    public AnimeCalendarPlugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <inheritdoc />
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        base.UpdateConfiguration(configuration);
        if (configuration is PluginConfiguration pluginConfiguration)
        {
            OnConfigurationUpdated?.Invoke(this, pluginConfiguration);
        }
    }

    /// <summary>
    /// Returns the plugin configuration web page.
    /// </summary>
    public IEnumerable<PluginPageInfo> GetPages()
    {
        string? prefix = GetType().Namespace;
        yield return new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = $"{prefix}.Configuration.configPage.html",
            EnableInMainMenu = true,
            DisplayName = "AnimeCalendar",
            MenuIcon = "calendar_month"
        };
    }
}
