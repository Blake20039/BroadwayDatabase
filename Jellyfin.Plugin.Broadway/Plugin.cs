using Jellyfin.Plugin.Broadway.Configuration;
using Jellyfin.Plugin.Broadway.Data;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Broadway;

/// <summary>Broadway show metadata for Jellyfin.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string ProviderName = "Broadway Database";

    /// <summary>Provider id holding the Open Broadway Dataset slug, e.g. "hamilton-2015".</summary>
    public const string ShowIdKey = "OpenBroadway";

    /// <summary>Provider id holding the IBDB production, e.g. "hamilton-499521".</summary>
    public const string IbdbIdKey = "Ibdb";

    /// <summary>Provider id holding the title of the English Wikipedia article.</summary>
    public const string WikipediaIdKey = "BroadwayWikipedia";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public static PluginConfiguration Config => Instance?.Configuration ?? new PluginConfiguration();

    public override string Name => ProviderName;

    public override string Description => "Finds Broadway shows: cast by production, descriptions, dates and artwork.";

    public override Guid Id => Guid.Parse("5b0d6a5e-3c0f-4e0b-9a43-7c1e2f9d8b61");

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo { Name = Name, EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html" }
    ];
}

/// <summary>Registers the plugin's shared services.</summary>
public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<BroadwayClient>();
        serviceCollection.AddSingleton<ArtworkClient>();
        serviceCollection.AddSingleton<AlbumCoverClient>();
        serviceCollection.AddSingleton<NyplClient>();
    }
}
