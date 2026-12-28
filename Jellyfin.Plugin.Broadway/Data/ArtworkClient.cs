using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text.Json;
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>Finds posters, photos and logos on Wikipedia, Wikidata and Wikimedia Commons.</summary>
public sealed class ArtworkClient(IHttpClientFactory httpClientFactory, ILogger<ArtworkClient> logger)
{
    private const string Wikipedia = "https://en.wikipedia.org/w/api.php";
    private const string Wikidata = "https://www.wikidata.org/w/api.php";
    private const string Commons = "https://commons.wikimedia.org/w/api.php";
    private const string ImageInfo = "&prop=imageinfo&iiprop=url|size|mime&iiurlwidth=1920";
    private const int MinBackdropWidth = 1280;

    private const int MaxAttempts = 4;
    private const int MaxCached = 300;

    private static readonly TimeSpan _keep = TimeSpan.FromHours(6);
    // Wikimedia's limits are 200 requests a minute with contact details and 10 without.
    private static readonly TimeSpan _spacing = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan _anonymousSpacing = TimeSpan.FromSeconds(6.5);
    private static readonly TimeSpan _maxWait = TimeSpan.FromSeconds(60);

    private static readonly string _projectPage = typeof(ArtworkClient).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "ProjectPage")?.Value ?? string.Empty;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _nextRequest = DateTime.MinValue;
    private readonly ConcurrentDictionary<string, (DateTime Time, JsonElement Json)> _cache = new();

    /// <summary>Gets the lead image of several articles at once, for search result thumbnails.</summary>
    public async Task<IReadOnlyDictionary<long, string>> GetCoversAsync(IEnumerable<long> pageIds, CancellationToken cancellationToken)
    {
        var ids = string.Join('|', pageIds.Distinct().Take(50));
        var covers = new Dictionary<long, string>();
        if (ids.Length > 0)
        {
            foreach (var page in await PagesAsync(Wikipedia, $"&pageids={ids}&prop=pageimages&piprop=original&pilicense=any&pilimit=50", cancellationToken).ConfigureAwait(false))
            {
                if (page.TryGetProperty("original", out var original))
                {
                    covers[page.GetProperty("pageid").GetInt64()] = CleanUrl(original.GetProperty("source").GetString()!);
                }
            }
        }

        return covers;
    }

    /// <summary>Fills in the Wikipedia article for shows the dataset has not linked to one.</summary>
    public async Task AddMissingArticleAsync(ShowRecord show, CancellationToken cancellationToken)
    {
        if (show.Wikipedia?.PageId is not null || show.ShowType is not ("musical" or "play"))
        {
            return;
        }

        // Only an exact "Title (musical)" or "Title (play)" that talks about Broadway is safe to use.
        var title = $"{TitleMatcher.Short(show.Title)} ({show.ShowType})";
        var pages = await PagesAsync(Wikipedia, $"&redirects=1&prop=extracts&exintro=1&explaintext=1&titles={Uri.EscapeDataString(title)}", cancellationToken).ConfigureAwait(false);
        foreach (var page in pages)
        {
            if (page.TryGetProperty("pageid", out var id)
                && page.TryGetProperty("extract", out var extract)
                && extract.GetString() is { } summary
                && summary.Contains("Broadway", StringComparison.Ordinal))
            {
                show.Wikipedia = new WikipediaInfo { PageId = id.GetInt64(), Title = page.GetProperty("title").GetString(), Summary = summary };
            }
        }
    }

    public async Task<IReadOnlyList<RemoteImageInfo>> GetImagesAsync(ShowRecord show, bool album, CancellationToken cancellationToken)
    {
        await AddMissingArticleAsync(show, cancellationToken).ConfigureAwait(false);
        if (show.Wikipedia?.PageId is not { } pageId)
        {
            return [];
        }

        var images = new List<RemoteImageInfo>();
        var pages = await PagesAsync(Wikipedia, $"&pageids={pageId}&prop=pageimages|pageprops&piprop=original|name&pilicense=any&ppprop=wikibase_item", cancellationToken).ConfigureAwait(false);
        var article = pages.FirstOrDefault();
        var lead = article.ValueKind == JsonValueKind.Object && article.TryGetProperty("pageimage", out var name)
            ? name.GetString()!.Replace('_', ' ')
            : null;

        var files = (await PagesAsync(Wikipedia, $"&pageids={pageId}&generator=images&gimlimit=200{ImageInfo}", cancellationToken).ConfigureAwait(false))
            .Select(ArtFile.From).OfType<ArtFile>().ToList();
        images.AddRange(Covers(files, lead, show, album));

        if (article.ValueKind == JsonValueKind.Object
            && article.TryGetProperty("pageprops", out var props)
            && props.TryGetProperty("wikibase_item", out var item))
        {
            var (logo, photo, category) = await GetClaimsAsync(item.GetString()!, cancellationToken).ConfigureAwait(false);
            var commons = new List<ArtFile>();
            var named = new[] { logo, photo }.OfType<string>().Distinct().Select(f => "File:" + f).ToList();
            if (named.Count > 0)
            {
                commons.AddRange((await PagesAsync(Commons, "&titles=" + Uri.EscapeDataString(string.Join('|', named)) + ImageInfo, cancellationToken).ConfigureAwait(false))
                    .Select(ArtFile.From).OfType<ArtFile>());
            }

            if (category is not null)
            {
                files.AddRange((await PagesAsync(Commons, "&generator=categorymembers&gcmtype=file&gcmlimit=100&gcmtitle=" + Uri.EscapeDataString("Category:" + category) + ImageInfo, cancellationToken).ConfigureAwait(false))
                    .Select(ArtFile.From).OfType<ArtFile>());
            }

            // The photo Wikidata chose for the show goes first; other files must name the show.
            images.AddRange(commons.Where(f => f.Name == photo)
                .Concat(files.Where(f => f.Names(show.Title)))
                .Where(f => f.IsBackdrop && !f.IsLogo)
                .DistinctBy(f => f.Name)
                .Take(10)
                .Select(f => f.ToImage(ImageType.Backdrop)));
            files.AddRange(commons.Where(f => f.Name == logo).Select(f => f with { IsLogo = true }));
        }

        // Logos sit on top of backgrounds, so they need formats that can be transparent.
        images.AddRange(files
            .Where(f => f.IsLogo && f.StartsWith(show.Title) && (f.Mime is "image/png" or "image/svg+xml"))
            .DistinctBy(f => f.Name)
            .Select(f => f.ToImage(ImageType.Logo)));

        return images;
    }

    /// <summary>Orders covers so the one for this production, then the article's main image, comes first.</summary>
    public static IEnumerable<RemoteImageInfo> Covers(IEnumerable<ArtFile> files, string? lead, ShowRecord show, bool album)
    {
        var year = ShowMapper.ParseDate(show.Dates?.Opening)?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int Rank(ArtFile f)
        {
            var recording = f.Has("cast recording") || f.Has("cast album") || f.Has("soundtrack");
            return (f.Name == lead ? 4 : 0)
                + (year is not null && f.Has(year) && f.Has("broadway") ? 5 : 0)
                + (show.IsRevival == true && f.Has("revival") && f.Has("broadway") ? 3 : 0)
                + (recording ? (album ? 6 : -6) : 0)
                + (f.Has("london") || f.Has("west end") || f.Has("off-broadway") ? -6 : 0);
        }

        return files
            .Where(f => f.Mime is "image/jpeg" or "image/png" && f.Width >= 100)
            .Where(f => f.Name == lead || (f.Names(show.Title) && (f.Has("poster") || f.Has("broadway") || f.Has("cast recording") || f.Has("cast album")) && f.Width < MinBackdropWidth))
            .OrderByDescending(Rank)
            .Select(f => f.ToImage(ImageType.Primary));
    }

    private async Task<(string? Logo, string? Photo, string? Category)> GetClaimsAsync(string entity, CancellationToken cancellationToken)
    {
        var json = await GetAsync($"{Wikidata}?action=wbgetentities&format=json&props=claims&ids={Uri.EscapeDataString(entity)}", cancellationToken).ConfigureAwait(false);
        if (!json.TryGetProperty("entities", out var entities)
            || !entities.TryGetProperty(entity, out var item)
            || !item.TryGetProperty("claims", out var claims)
            || claims.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        string? Claim(string property) =>
            claims.TryGetProperty(property, out var list)
            && list[0].GetProperty("mainsnak").TryGetProperty("datavalue", out var data)
                ? data.GetProperty("value").GetString()
                : null;

        return (Claim("P154"), Claim("P18"), Claim("P373"));
    }

    private async Task<List<JsonElement>> PagesAsync(string api, string query, CancellationToken cancellationToken)
    {
        var json = await GetAsync($"{api}?action=query&format=json&formatversion=2{query.Replace("|", "%7C", StringComparison.Ordinal)}", cancellationToken).ConfigureAwait(false);
        return json.TryGetProperty("query", out var result) && result.TryGetProperty("pages", out var pages)
            ? pages.EnumerateArray().ToList()
            : [];
    }

    /// <summary>Makes one request at a time, spaced out, and waits when Wikimedia says to slow down.</summary>
    private async Task<JsonElement> GetAsync(string url, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Revivals and albums of the same show share an article, so the same lookups repeat.
            if (_cache.TryGetValue(url, out var cached) && DateTime.UtcNow - cached.Time < _keep)
            {
                return cached.Json;
            }

            for (var attempt = 1; ; attempt++)
            {
                var wait = _nextRequest - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                var contact = CleanContact(Plugin.Config.WikimediaContact);
                contact = contact.Length > 0 ? contact : _projectPage;
                using var request = CreateRequest(url, contact);
                using var response = await httpClientFactory.CreateClient(NamedClient.Default).SendAsync(request, cancellationToken).ConfigureAwait(false);
                _nextRequest = DateTime.UtcNow + (contact.Length > 0 ? _spacing : _anonymousSpacing);
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && attempt < MaxAttempts)
                {
                    var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5 * attempt);
                    _nextRequest = DateTime.UtcNow + (retry < _maxWait ? retry : _maxWait);
                    logger.LogInformation("Wikimedia asked for a pause; waiting {Seconds:N0} seconds", (_nextRequest - DateTime.UtcNow).TotalSeconds);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                    var json = document.RootElement.Clone();
                    if (_cache.Count >= MaxCached)
                    {
                        _cache.Clear();
                    }

                    _cache[url] = (DateTime.UtcNow, json);
                    return json;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Builds a request that names the plugin and, if the user gave one, a contact.</summary>
    public static HttpRequestMessage CreateRequest(string url, string contact)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("JellyfinBroadwayPlugin/1.0" + (contact.Length > 0 ? $" ({contact})" : string.Empty));
        return request;
    }

    /// <summary>Keeps only characters that are valid in the header.</summary>
    public static string CleanContact(string? contact) =>
        new((contact ?? string.Empty).Where(c => c is > ' ' and <= '~' and not ('(' or ')' or '\\')).ToArray());

    internal static string CleanUrl(string url) => url.Split('?')[0];
}

/// <summary>An image file on Wikipedia or Commons.</summary>
public sealed record ArtFile(string Name, string Url, string ScaledUrl, int Width, int Height, string Mime)
{
    public bool IsLogo { get; init; } = Name.Contains("logo", StringComparison.OrdinalIgnoreCase);

    public bool IsBackdrop => Mime == "image/jpeg" && Width >= 1280 && Width >= Height * 1.2 && Width <= Height * 2.4;

    public static ArtFile? From(JsonElement page)
    {
        if (!page.TryGetProperty("imageinfo", out var list) || list.GetArrayLength() == 0)
        {
            return null;
        }

        var info = list[0];
        var url = ArtworkClient.CleanUrl(info.GetProperty("url").GetString()!);
        var scaled = info.TryGetProperty("thumburl", out var thumb) ? ArtworkClient.CleanUrl(thumb.GetString()!) : url;
        var title = page.GetProperty("title").GetString()!;
        return new ArtFile(
            title[(title.IndexOf(':', StringComparison.Ordinal) + 1)..],
            url,
            scaled,
            info.GetProperty("width").GetInt32(),
            info.GetProperty("height").GetInt32(),
            info.GetProperty("mime").GetString()!);
    }

    public bool Has(string text) => Name.Contains(text, StringComparison.OrdinalIgnoreCase);

    public bool Names(string title) => (" " + TitleMatcher.Key(Name) + " ").Contains(" " + TitleMatcher.Key(title) + " ", StringComparison.Ordinal);

    public bool StartsWith(string title) => (TitleMatcher.Key(Name) + " ").StartsWith(TitleMatcher.Key(title) + " ", StringComparison.Ordinal);

    public RemoteImageInfo ToImage(ImageType type)
    {
        // Use the scaled copy for big photos, and for SVGs because it is a PNG.
        var scale = Width > 1920 || Mime == "image/svg+xml";
        return new RemoteImageInfo
        {
            ProviderName = Plugin.ProviderName,
            Type = type,
            Url = scale ? ScaledUrl : Url,
            Width = scale ? 1920 : Width,
            Height = scale ? (int)(1920L * Height / Math.Max(1, Width)) : Height
        };
    }
}
