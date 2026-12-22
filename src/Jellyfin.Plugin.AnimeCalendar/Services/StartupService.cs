using System.Runtime.Loader;
using Jellyfin.Plugin.AnimeCalendar.Helpers;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.AnimeCalendar.Services;

/// <summary>
/// Registers File Transformation patches when Jellyfin starts.
/// </summary>
public class StartupService : IScheduledTask
{
    private static readonly Guid IndexHtmlTransformationId = Guid.Parse("f3b7c9d1-4a2e-4f8b-9c1d-7e6f5a4b3c2d");

    private readonly ILogger<AnimeCalendarPlugin> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="StartupService"/> class.
    /// </summary>
    /// <param name="logger">Plugin logger.</param>
    public StartupService(ILogger<AnimeCalendarPlugin> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "AnimeCalendar Startup";

    /// <inheritdoc />
    public string Key => "Jellyfin.Plugin.AnimeCalendar.Startup";

    /// <inheritdoc />
    public string Description => "Registers File Transformation patches for AnimeCalendar.";

    /// <inheritdoc />
    public string Category => "Startup Services";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var fileTransformationAssembly = AssemblyLoadContext.All
            .SelectMany(x => x.Assemblies)
            .FirstOrDefault(x => x.FullName?.Contains(".FileTransformation", StringComparison.Ordinal) ?? false);

        if (fileTransformationAssembly == null)
        {
            _logger.LogWarning("AnimeCalendar • File Transformation plugin not found. UI injection will not work.");
            return Task.CompletedTask;
        }

        Type? pluginInterfaceType = fileTransformationAssembly.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface");
        var registerTransformation = pluginInterfaceType?.GetMethod("RegisterTransformation");
        if (registerTransformation == null)
        {
            _logger.LogWarning("AnimeCalendar • File Transformation RegisterTransformation method not found.");
            return Task.CompletedTask;
        }

        var payload = new JObject
        {
            ["id"] = IndexHtmlTransformationId,
            ["fileNamePattern"] = "index.html",
            ["callbackAssembly"] = GetType().Assembly.FullName,
            ["callbackClass"] = typeof(TransformationPatches).FullName,
            ["callbackMethod"] = nameof(TransformationPatches.IndexHtml)
        };

        registerTransformation.Invoke(null, new object?[] { payload });
        _logger.LogInformation("AnimeCalendar • Registered index.html transformation.");

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.StartupTrigger
        };
    }
}
