using Jellyfin.Plugin.Broadway.Data;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Broadway.Providers;

/// <summary>Looks up filmed shows (movies or TV shows) and cast recordings (albums).</summary>
public abstract class BroadwayProvider<TItem, TInfo>(BroadwayClient client, ArtworkClient artwork, IHttpClientFactory httpClientFactory, ILogger logger)
    : IRemoteMetadataProvider<TItem, TInfo>, IHasItemChangeMonitor
    where TItem : BaseItem, IHasLookupInfo<TInfo>, new()
    where TInfo : ItemLookupInfo, new()
{
    private const int DetailedResults = 6;

    public string Name => Plugin.ProviderName;

    protected abstract bool IsAlbum { get; }

    /// <summary>Lets a normal scan notice a cast file that was added or edited since the last refresh.</summary>
    public bool HasChanged(BaseItem item, IDirectoryService directoryService)
    {
        try
        {
            return CastFile.Find(item.Path) is { } file && File.GetLastWriteTimeUtc(file) > item.DateLastRefreshed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<MetadataResult<TItem>> GetMetadata(TInfo info, CancellationToken cancellationToken)
    {
        CastFile? file = null;
        try
        {
            file = CastFile.Read(info.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read the cast file for {Name}", info.Name);
        }

        var result = await FindMetadata(info, file, cancellationToken).ConfigureAwait(false);
        if (file is null)
        {
            return result;
        }

        if (!result.HasMetadata)
        {
            // Not in any source: the file is all there is.
            var (title, year) = TitleMatcher.SplitYear(info.Name);
            result = StageResult(info, result, null, new ShowRecord { Title = title, Stage = string.Empty }, file);
            result.Item.ProductionYear ??= year;
        }

        result.Item.ProductionYear = file.Year ?? result.Item.ProductionYear;
        logger.LogInformation("Used the cast file for {Name}: {Count} cast", info.Name, file.Cast.Count);
        return result;
    }

    private async Task<MetadataResult<TItem>> FindMetadata(TInfo info, CastFile? file, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<TItem>();
        if (string.IsNullOrEmpty(info.GetProviderId(Plugin.ShowIdKey))
            && string.IsNullOrEmpty(info.GetProviderId(Plugin.IbdbIdKey))
            && BroadwayClient.PlaceName(info.Name, info.Path, info.Year) is { } place
            && await FindPlaceAsync(place, info, cancellationToken).ConfigureAwait(false) is { } placed)
        {
            return StageResult(info, result, place, placed, file);
        }

        var match = await client.FindAsync(info, IsAlbum, cancellationToken).ConfigureAwait(false);
        var show = match is null ? null : await client.GetShowAsync(match.Slug, cancellationToken).ConfigureAwait(false);
        if (show is null)
        {
            return await GetStageMetadata(info, result, file, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await artwork.AddMissingArticleAsync(show, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not look up a Wikipedia article for {Slug}", show.Slug);
        }

        logger.LogInformation("Matched {Name} ({Year}) to Broadway production {Slug}", info.Name, info.Year, show.Slug);
        file?.ApplyTo(show);
        result.Item = new TItem();
        ShowMapper.Apply(result.Item, show, Plugin.Config);
        if (IsAlbum)
        {
            // Keep the album's own title, such as "Hamilton (Original Broadway Cast Recording)".
            result.Item.Name = info.Name;
            result.Item.Overview = string.Join("\n\n", new[] { result.Item.Overview, ShowMapper.CastText(show, Plugin.Config) }.Where(t => t is not null));
        }
        else
        {
            ShowMapper.AddPeople(result, show, Plugin.Config);
        }

        result.HasMetadata = true;
        result.ResultLanguage = "en";
        result.Provider = Name;
        return result;
    }

    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(TInfo searchInfo, CancellationToken cancellationToken)
    {
        var shows = await client.SearchAsync(searchInfo, cancellationToken).ConfigureAwait(false);
        var results = shows.Select(ToResult).ToList();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var records = await Task.WhenAll(shows.Take(DetailedResults).Select(s => client.GetShowAsync(s.Slug, cancellationToken))).ConfigureAwait(false);
            var covers = await artwork.GetCoversAsync(records.Select(r => r?.Wikipedia?.PageId).OfType<long>(), limit.Token).ConfigureAwait(false);
            for (var i = 0; i < records.Length; i++)
            {
                if (records[i] is { } record)
                {
                    // Leave out the Wikipedia id: Jellyfin merges results that share an id, which would hide revivals.
                    results[i].ImageUrl = record.Wikipedia?.PageId is { } id ? covers.GetValueOrDefault(id) : null;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug("Skipped covers for the Broadway search results because Wikimedia was slow");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not load covers for the Broadway search results");
        }

        return results;
    }

    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken) =>
        httpClientFactory.CreateClient(NamedClient.Default).GetAsync(url, cancellationToken);

    /// <summary>Fills in a production outside Broadway from Wikipedia, with cast if the article lists that production.</summary>
    private async Task<MetadataResult<TItem>> GetStageMetadata(TInfo info, MetadataResult<TItem> result, CastFile? file, CancellationToken cancellationToken)
    {
        var name = BroadwayClient.StageName(info);
        var saved = info.GetProviderId(Plugin.WikipediaIdKey);
        if (name is null && string.IsNullOrEmpty(saved))
        {
            return result;
        }

        var show = await artwork.FindStageShowAsync(name, saved, name?.Stage ?? "Stage", cancellationToken).ConfigureAwait(false);
        if (show is null)
        {
            return result;
        }

        return StageResult(info, result, name, show, file);
    }

    /// <summary>Looks for a concert, regional or city production. Without one in the article, normal matching goes ahead.</summary>
    private async Task<ShowRecord?> FindPlaceAsync(ParsedName place, TInfo info, CancellationToken cancellationToken)
    {
        try
        {
            var show = await artwork.FindStageShowAsync(place, info.GetProviderId(Plugin.WikipediaIdKey), place.Stage!, cancellationToken).ConfigureAwait(false);
            return show?.Production is not null || place.CertainPlace ? show : null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not check Wikipedia for {Name}", info.Name);
            return null;
        }
    }

    private MetadataResult<TItem> StageResult(TInfo info, MetadataResult<TItem> result, ParsedName? name, ShowRecord show, CastFile? file)
    {
        if (show.Wikipedia is not null)
        {
            logger.LogInformation("Matched {Name} to the Wikipedia article {Article} ({Stage})", info.Name, show.Wikipedia.Title, show.Stage);
        }

        file?.ApplyTo(show);
        result.Item = new TItem();
        ShowMapper.Apply(result.Item, show, Plugin.Config);
        result.Item.ProductionYear = name?.Year ?? info.Year;
        if (IsAlbum)
        {
            result.Item.Name = info.Name;
            result.Item.Overview = string.Join("\n\n", new[] { result.Item.Overview, ShowMapper.CastText(show, Plugin.Config) }.Where(t => t is not null));
        }
        else
        {
            ShowMapper.AddPeople(result, show, Plugin.Config);
        }

        result.HasMetadata = true;
        result.ResultLanguage = "en";
        result.Provider = Name;
        return result;
    }

    private RemoteSearchResult ToResult(ShowSummary show)
    {
        var result = new RemoteSearchResult
        {
            Name = show.Title,
            ProductionYear = show.Year,
            PremiereDate = ShowMapper.ParseDate(show.Opening),
            SearchProviderName = Name,
            Overview = string.Join(" · ", new[]
            {
                show.IsRevival == true ? "Revival" : null,
                ShowMapper.TypeName(show.Type),
                show.Venue,
                string.IsNullOrEmpty(show.Opening) ? null : $"{show.Opening} to {(string.IsNullOrEmpty(show.Closing) ? "?" : show.Closing)}"
            }.Where(s => !string.IsNullOrEmpty(s)))
        };
        result.SetProviderId(Plugin.ShowIdKey, show.Slug);
        return result;
    }
}

public class BroadwayMovieProvider(BroadwayClient client, ArtworkClient artwork, IHttpClientFactory httpClientFactory, ILogger<BroadwayMovieProvider> logger)
    : BroadwayProvider<Movie, MovieInfo>(client, artwork, httpClientFactory, logger)
{
    protected override bool IsAlbum => false;
}

public class BroadwaySeriesProvider(BroadwayClient client, ArtworkClient artwork, IHttpClientFactory httpClientFactory, ILogger<BroadwaySeriesProvider> logger)
    : BroadwayProvider<Series, SeriesInfo>(client, artwork, httpClientFactory, logger)
{
    protected override bool IsAlbum => false;
}

public class BroadwayAlbumProvider(BroadwayClient client, ArtworkClient artwork, IHttpClientFactory httpClientFactory, ILogger<BroadwayAlbumProvider> logger)
    : BroadwayProvider<MusicAlbum, AlbumInfo>(client, artwork, httpClientFactory, logger)
{
    protected override bool IsAlbum => true;
}

public class BroadwayImageProvider(BroadwayClient client, ArtworkClient artwork, NyplClient library, IHttpClientFactory httpClientFactory) : IRemoteImageProvider
{
    public string Name => Plugin.ProviderName;

    public bool Supports(BaseItem item) => item is Movie or Series or MusicAlbum;

    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary, ImageType.Backdrop, ImageType.Logo];

    /// <summary>Adds the library's posters: this production's own first (last for an album, which has its own art); any other only when there is no cover.</summary>
    public static IReadOnlyList<RemoteImageInfo> AddPosters(IReadOnlyList<RemoteImageInfo> images, IReadOnlyList<LibraryPoster> posters, ShowRecord show, bool album)
    {
        static RemoteImageInfo Image(LibraryPoster poster) => new() { ProviderName = Plugin.ProviderName, Type = ImageType.Primary, Url = poster.Url };

        if (!images.Any(i => i.Type == ImageType.Primary))
        {
            return [.. posters.OrderBy(p => NyplClient.IsOwn(p, show) ? 0 : 1).Select(Image), .. images];
        }

        var own = posters.Where(p => NyplClient.IsOwn(p, show)).Select(Image);
        return album ? [.. images, .. own] : [.. own, .. images];
    }

    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        var slug = ShowIds.Clean(item.GetProviderId(Plugin.ShowIdKey));
        var show = slug is null ? null : await client.GetShowAsync(slug, cancellationToken).ConfigureAwait(false);
        if (show is null && item.GetProviderId(Plugin.WikipediaIdKey) is { Length: > 0 } article)
        {
            var name = BroadwayClient.StageName(item.Name, item.Path, item.ProductionYear) ?? BroadwayClient.PlaceName(item.Name, item.Path, item.ProductionYear);
            var stage = name?.Stage ?? item.Tags.FirstOrDefault(t => t is "Off-Broadway" or "Off-West End" or "West End" or "Tour") ?? "Stage";
            show = await artwork.FindStageShowAsync(name, article, stage, cancellationToken).ConfigureAwait(false);
        }

        if (show is null)
        {
            return [];
        }

        var images = await artwork.GetImagesAsync(show, item is MusicAlbum, cancellationToken).ConfigureAwait(false);
        return AddPosters(images, await library.FindAsync(show, cancellationToken).ConfigureAwait(false), show, item is MusicAlbum);
    }

    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken) =>
        httpClientFactory.CreateClient(NamedClient.Default).GetAsync(url, cancellationToken);
}
