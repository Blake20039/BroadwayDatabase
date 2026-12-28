using System.Collections.Concurrent;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>Downloads, caches and searches the Open Broadway Dataset.</summary>
public sealed class BroadwayClient(IHttpClientFactory httpClientFactory, IApplicationPaths paths, ILogger<BroadwayClient> logger)
{
    public const string SiteUrl = "https://peva3.github.io/open-broadway-dataset";
    private const string RecordUrl = "https://raw.githubusercontent.com/peva3/open-broadway-dataset/main/data/shows";

    private static readonly IDeserializer _yaml = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();

    private readonly string _cacheDir = Path.Combine(paths.CachePath, "broadway");
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private IReadOnlyList<ShowSummary>? _index;
    private DateTime _indexLoaded;

    public async Task<IReadOnlyList<ShowSummary>> GetIndexAsync(CancellationToken cancellationToken)
    {
        if (_index is { } current && DateTime.UtcNow - _indexLoaded < TimeSpan.FromHours(12))
        {
            return current;
        }

        var json = await GetCachedAsync("shows.json", SiteUrl + "/data/shows.json", cancellationToken).ConfigureAwait(false);
        var shows = JsonSerializer.Deserialize<List<ShowSummary>>(json) ?? [];
        _index = shows;
        _indexLoaded = DateTime.UtcNow;
        logger.LogInformation("Loaded {Count} Broadway productions", shows.Count);
        return shows;
    }

    public async Task<ShowRecord?> GetShowAsync(string slug, CancellationToken cancellationToken)
    {
        var index = await GetIndexAsync(cancellationToken).ConfigureAwait(false);
        var show = index.FirstOrDefault(s => s.Slug == slug);
        if (show is null)
        {
            return null;
        }

        var folder = show.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "undated";
        var markdown = await GetCachedAsync(slug + ".md", $"{RecordUrl}/{folder}/{slug}.md", cancellationToken).ConfigureAwait(false);
        return ParseRecord(markdown);
    }

    /// <summary>Finds the one production an item is, using saved ids first and its name last.</summary>
    public async Task<ShowSummary?> FindAsync(ItemLookupInfo info, bool album, CancellationToken cancellationToken)
    {
        var index = await GetIndexAsync(cancellationToken).ConfigureAwait(false);
        if (await FindByIdAsync(info, index, cancellationToken).ConfigureAwait(false) is { } byId)
        {
            return byId;
        }

        if (string.IsNullOrWhiteSpace(info.Name))
        {
            return null;
        }

        // Once matched to Wikipedia only, stay there: the cleaned-up title alone would find the Broadway production.
        if (StageName(info) is not null || !string.IsNullOrEmpty(info.GetProviderId(Plugin.WikipediaIdKey)))
        {
            return null;
        }

        var name = TitleMatcher.Parse(info.Name);

        // Most albums are not cast recordings, so only match those that say they are.
        return name.NotBroadway || (album && !name.Broadway) ? null : TitleMatcher.Best(index, name, info.Year);
    }

    /// <summary>Reads the name, or the file name if the title was already cleaned up, for a production outside Broadway.</summary>
    public static ParsedName? StageName(ItemLookupInfo info) => StageName(info.Name, info.Path, info.Year);

    public static ParsedName? StageName(string? name, string? path, int? year) => FirstName(name, path, year, TitleMatcher.Parse);

    /// <summary>Reads a possible concert, regional or city production from the name or file name.</summary>
    public static ParsedName? PlaceName(string? name, string? path, int? year) => FirstName(name, path, year, TitleMatcher.ParsePlace);

    private static ParsedName? FirstName(string? name, string? path, int? year, Func<string, ParsedName?> parse) =>
        new[] { name, Path.GetFileNameWithoutExtension(path), Path.GetFileName(Path.GetDirectoryName(path)) }
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => parse(n!))
            .Where(n => n?.Stage is not null)
            .Select(n => n! with { Year = n.Year ?? year })
            .FirstOrDefault();

    public async Task<IReadOnlyList<ShowSummary>> SearchAsync(ItemLookupInfo info, CancellationToken cancellationToken)
    {
        var index = await GetIndexAsync(cancellationToken).ConfigureAwait(false);
        if (await FindByIdAsync(info, index, cancellationToken).ConfigureAwait(false) is { } byId)
        {
            return [byId];
        }

        return string.IsNullOrWhiteSpace(info.Name)
            ? []
            : TitleMatcher.Search(index, TitleMatcher.Parse(info.Name), info.Year).Take(20).ToList();
    }

    public static ShowRecord ParseRecord(string markdown)
    {
        var text = markdown.ReplaceLineEndings("\n");
        var end = text.IndexOf("\n---\n", 3, StringComparison.Ordinal);
        if (!text.StartsWith("---\n", StringComparison.Ordinal) || end < 0)
        {
            throw new InvalidDataException("The Broadway record has no front matter.");
        }

        var show = _yaml.Deserialize<ShowRecord>(text[4..(end + 1)]);

        // The IBDB link is in the front matter of some records and only in the text of others.
        show.IbdbId = ShowIds.IbdbFromUrl(text);
        return show;
    }

    private async Task<ShowSummary?> FindByIdAsync(ItemLookupInfo info, IReadOnlyList<ShowSummary> index, CancellationToken cancellationToken)
    {
        if (ShowIds.Clean(info.GetProviderId(Plugin.ShowIdKey)) is { } slug
            && index.FirstOrDefault(s => s.Slug == slug) is { } show)
        {
            return show;
        }

        // The index has no IBDB ids, so check the records of every production with that title.
        if (ShowIds.Clean(info.GetProviderId(Plugin.IbdbIdKey)) is { } ibdb && ShowIds.SplitIbdb(ibdb) is { } parts)
        {
            foreach (var candidate in index.Where(s => TitleMatcher.Key(s.Title) == parts.TitleKey))
            {
                var record = await GetShowAsync(candidate.Slug, cancellationToken).ConfigureAwait(false);
                if (record?.IbdbId is { } found && ShowIds.SplitIbdb(found)?.Number == parts.Number)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private async Task<string> GetCachedAsync(string fileName, string url, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_cacheDir, fileName);
        var gate = _locks.GetOrAdd(fileName, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var maxAge = TimeSpan.FromDays(Math.Max(1, Plugin.Config.CacheDays));
            if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < maxAge)
            {
                return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                var text = await httpClientFactory.CreateClient(NamedClient.Default).GetStringAsync(url, cancellationToken).ConfigureAwait(false);
                Directory.CreateDirectory(_cacheDir);
                var temp = path + ".tmp";
                await File.WriteAllTextAsync(temp, text, cancellationToken).ConfigureAwait(false);
                File.Move(temp, path, true);
                return text;
            }
            catch (Exception ex) when (File.Exists(path) && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not refresh {File}; using the saved copy", fileName);
                return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
