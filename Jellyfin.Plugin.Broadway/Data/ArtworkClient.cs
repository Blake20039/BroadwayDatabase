using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>Finds posters, photos and logos on Wikipedia, Wikidata and Wikimedia Commons.</summary>
public sealed partial class ArtworkClient(IHttpClientFactory httpClientFactory, AlbumCoverClient albumCovers, ILogger<ArtworkClient> logger)
{
    private const string Wikipedia = "https://en.wikipedia.org/w/api.php";
    private const string Wikidata = "https://www.wikidata.org/w/api.php";
    private const string Commons = "https://commons.wikimedia.org/w/api.php";
    private const string ImageInfo = "&prop=imageinfo&iiprop=url|size|mime&iiurlwidth=1920";
    private const string ImageInfoAndCategories = "&prop=imageinfo|categories&cllimit=500&iiprop=url|size|mime&iiurlwidth=1920";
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

    private readonly ConcurrentDictionary<string, StageProduction?> _productions = new();

    /// <summary>Gets the project's address, which tells the sites who is asking.</summary>
    public static string ProjectPage => _projectPage;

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

    /// <summary>Builds a record for a production outside Broadway from the show's Wikipedia article.</summary>
    public async Task<ShowRecord?> FindStageShowAsync(ParsedName? name, string? savedArticle, string stage, CancellationToken cancellationToken)
    {
        string[] wanted;
        var title = name is null ? null : TitleMatcher.Short(name.Titles[^1]);
        if (!string.IsNullOrEmpty(savedArticle))
        {
            wanted = [savedArticle];
        }
        else if (title is not null)
        {
            wanted = name!.Titles.Skip(1).Concat([title]).Distinct().SelectMany(t => new[] { t + " (musical)", t + " (play)", t }).Take(15).ToArray();
        }
        else
        {
            return null;
        }

        var pages = await PagesAsync(Wikipedia, "&redirects=1&prop=extracts&exintro=1&explaintext=1&exlimit=20&titles=" + Uri.EscapeDataString(string.Join('|', wanted)), cancellationToken).ConfigureAwait(false);
        ShowRecord? best = null;
        var bestRank = 0;
        foreach (var page in pages)
        {
            if (!page.TryGetProperty("pageid", out var id) || !page.TryGetProperty("extract", out var extract) || extract.GetString() is not { Length: > 0 } summary)
            {
                continue;
            }

            var article = page.GetProperty("title").GetString()!;
            var type = StageType(summary);
            var rank = article.EndsWith("musical)", StringComparison.Ordinal) ? 3 : article.EndsWith("play)", StringComparison.Ordinal) ? 2 : 1;

            // Redirects can lead to an author or a film, so the article must be about a stage show with this title.
            var sameTitle = !string.IsNullOrEmpty(savedArticle) || name!.Titles.Any(t => (TitleMatcher.Key(article) + " ").StartsWith(TitleMatcher.Key(TitleMatcher.Short(t)) + " ", StringComparison.Ordinal));
            if (type is null || !sameTitle || rank <= bestRank)
            {
                continue;
            }

            bestRank = rank;
            best = new ShowRecord
            {
                Title = article.Split(" (")[0],
                ShowType = type,
                Stage = stage,
                StageName = name,
                Wikipedia = new WikipediaInfo { PageId = id.GetInt64(), Title = article, Summary = Shorten(summary) }
            };
        }

        if (best is not null && name?.Stage is not null)
        {
            best.IsRevival = name.Revival;
            best.Production = await FindProductionAsync(best.Wikipedia!.PageId!.Value, name, cancellationToken).ConfigureAwait(false);
            best.People = new PeopleInfo { Cast = best.Production?.Cast.ToList() };
        }

        return best;
    }

    /// <summary>Looks for the production's cast in the article's tables.</summary>
    private async Task<StageProduction?> FindProductionAsync(long pageId, ParsedName name, CancellationToken cancellationToken)
    {
        var key = $"{pageId}|{name.Titles[0]}|{name.Year}|{name.Place}";
        if (_productions.TryGetValue(key, out var known))
        {
            return known;
        }

        try
        {
            // Whole articles are large, so keep only what was read from them.
            var json = await GetAsync($"{Wikipedia}?action=parse&format=json&formatversion=2&prop=text&pageid={pageId}", cancellationToken, false).ConfigureAwait(false);
            var found = json.TryGetProperty("parse", out var parse) ? CastTables.Find(parse.GetProperty("text").GetString() ?? string.Empty, name) : null;
            if (_productions.Count >= MaxCached)
            {
                _productions.Clear();
            }

            _productions[key] = found;
            return found;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not read the cast for {Name}", name.Titles[0]);
            return null;
        }
    }

    /// <summary>Reads "is a ... musical" or "is a ... play" from an article's first sentences.</summary>
    public static string? StageType(string summary)
    {
        var start = summary[..Math.Min(400, summary.Length)];
        if (start.Contains("refer to", StringComparison.Ordinal))
        {
            return null;
        }

        var match = StageSentence().Match(start);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static string Shorten(string summary)
    {
        var text = string.Empty;
        foreach (var paragraph in summary.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (text.Length > 0 && text.Length + paragraph.Length > 1500)
            {
                break;
            }

            text += (text.Length > 0 ? "\n" : string.Empty) + paragraph;
        }

        return text;
    }

    // "musical film" and "musical comedy film" are not stage shows.
    [GeneratedRegex(@"\b(?:is|was) an? (?:(?!\bfilm\b)[^.])*?\b(musical|play|opera|revue)\b(?! (?:\w+[ -]){0,3}film)", RegexOptions.IgnoreCase)]
    private static partial Regex StageSentence();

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

        var files = (await PagesAsync(Wikipedia, $"&pageids={pageId}&generator=images&gimlimit=200{ImageInfoAndCategories}", cancellationToken).ConfigureAwait(false))
            .Select(ArtFile.From).OfType<ArtFile>().ToList();
        var covers = Covers(files, lead, show, album).ToList();
        if (await AlbumCoverAsync(show, cancellationToken).ConfigureAwait(false) is { } albumCover)
        {
            // A poster for this very production beats its album; the show's general cover does not.
            var own = !album && files.Any(f => f.Url == covers.FirstOrDefault()?.Url && IsOwn(f, show));
            covers.Insert(own ? 1 : 0, new RemoteImageInfo { ProviderName = Plugin.ProviderName, Type = ImageType.Primary, Url = albumCover });
        }

        images.AddRange(covers);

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

    /// <summary>Gets the cast album cover for a revival or a production outside Broadway. Originals already have the show's poster.</summary>
    private async Task<string?> AlbumCoverAsync(ShowRecord show, CancellationToken cancellationToken)
    {
        var name = show.StageName;
        var year = show.Production?.Year ?? name?.Year;
        if (show.Stage is null && show.IsRevival == true)
        {
            year = ShowMapper.ParseDate(show.Dates?.Opening)?.Year;
            name = new ParsedName([show.Title], year, false, true, true, false) { Stage = "Broadway" };
        }

        return name is null || year is null ? null : await albumCovers.FindAsync(show.Title, name, year.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether a file's name ties it to this production rather than to the show in general.</summary>
    private static bool IsOwn(ArtFile file, ShowRecord show)
    {
        var year = show.Production?.Year ?? show.StageName?.Year ?? ShowMapper.ParseDate(show.Dates?.Opening)?.Year;
        return year is not null && file.Has(year.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)) && file.Has(show.Stage ?? "broadway");
    }

    /// <summary>Orders covers so the one for this production, then the article's main image, comes first.</summary>
    public static IEnumerable<RemoteImageInfo> Covers(IEnumerable<ArtFile> files, string? lead, ShowRecord show, bool album)
    {
        var year = ShowMapper.ParseDate(show.Dates?.Opening)?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int Rank(ArtFile f)
        {
            var recording = f.Has("cast recording") || f.Has("cast album") || f.Has("soundtrack");
            var offBroadway = f.InCategory("off-broadway");
            return (f.Name == lead ? 4 : 0)
                + (year is not null && f.Has(year) && f.Has("broadway") ? 5 : 0)
                + (show.IsRevival == true && f.Has("revival") && f.Has("broadway") ? 3 : 0)
                + (recording ? (album ? 6 : -6) : 0)
                + (show.Stage is not null && (f.Has(show.Stage) || (show.Stage == "Off-Broadway" && offBroadway) || (show.Stage == "West End" && f.Has("london"))) ? 5
                    : f.Has("london") || f.Has("west end") || f.Has("off-broadway") || offBroadway ? -6 : 0);
        }

        return files
            .Where(f => f.Mime is "image/jpeg" or "image/png" or "image/webp" or "image/gif" && f.Width >= 100)
            .Where(f => f.Name == lead || f.IsStagePoster || (f.Names(show.Title) && (f.Has("poster") || f.Has("broadway") || f.Has("cast recording") || f.Has("cast album")) && f.Width < MinBackdropWidth))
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
    private async Task<JsonElement> GetAsync(string url, CancellationToken cancellationToken, bool keep = true)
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
                    if (!keep)
                    {
                        return json;
                    }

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

    /// <summary>Gets the file's Wikipedia categories, such as "Category:Posters from Off-Broadway shows".</summary>
    public IReadOnlyList<string> Categories { get; init; } = [];

    /// <summary>Gets a value indicating whether Wikipedia files it as a poster for a stage show. Film posters have categories of their own.</summary>
    public bool IsStagePoster => Categories.Any(c => c.StartsWith("Category:Posters from", StringComparison.OrdinalIgnoreCase)
        && StageWords.Any(w => c.Contains(w, StringComparison.OrdinalIgnoreCase)));

    private static readonly string[] StageWords = ["show", "musical", "play", "theatre", "theater"];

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
            info.GetProperty("mime").GetString()!)
        {
            Categories = page.TryGetProperty("categories", out var categories)
                ? categories.EnumerateArray().Select(c => c.GetProperty("title").GetString()!).ToList()
                : []
        };
    }

    public bool Has(string text) => Name.Contains(text, StringComparison.OrdinalIgnoreCase);

    public bool InCategory(string text) => Categories.Any(c => c.Contains(text, StringComparison.OrdinalIgnoreCase));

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
