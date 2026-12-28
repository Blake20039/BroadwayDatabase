using Jellyfin.Plugin.Broadway.Data;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Broadway.Providers;

public class OpenBroadwayExternalId : IExternalId
{
    public string ProviderName => "Open Broadway";

    public string Key => Plugin.ShowIdKey;

    public ExternalIdMediaType? Type => null;

    public bool Supports(IHasProviderIds item) => item is Movie or Series or MusicAlbum;
}

public class IbdbExternalId : IExternalId
{
    public string ProviderName => "IBDB";

    public string Key => Plugin.IbdbIdKey;

    public ExternalIdMediaType? Type => null;

    public bool Supports(IHasProviderIds item) => item is Movie or Series or MusicAlbum;
}

public class OpenBroadwayUrlProvider : IExternalUrlProvider
{
    public string Name => "Open Broadway";

    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (ShowIds.Clean(item.GetProviderId(Plugin.ShowIdKey)) is { } slug)
        {
            yield return $"{BroadwayClient.SiteUrl}/shows/{slug}.html";
        }
    }
}

public class IbdbUrlProvider : IExternalUrlProvider
{
    public string Name => "IBDB";

    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (ShowIds.Clean(item.GetProviderId(Plugin.IbdbIdKey)) is { } id)
        {
            yield return $"https://www.ibdb.com/broadway-production/{id}";
        }
    }
}

public class WikipediaUrlProvider : IExternalUrlProvider
{
    public string Name => "Wikipedia";

    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item.GetProviderId(Plugin.WikipediaIdKey) is { Length: > 0 } title)
        {
            yield return "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_'));
        }
    }
}
