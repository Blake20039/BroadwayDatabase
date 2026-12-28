using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>A show poster in the library, with the theatre named on it, if any.</summary>
public sealed record LibraryPoster(string Url, string? Theatre);

/// <summary>
/// Finds public domain show posters in the New York Public Library's Digital Collections.
/// Needs the user's own free API key, and makes no requests without one.
/// </summary>
public sealed partial class NyplClient(IHttpClientFactory httpClientFactory, ILogger<NyplClient> logger)
{
    // Posters could be published without copyright until 1989, so the library has no free ones for later shows.
    public const int LastYear = 1989;
    private const string Api = "https://api.repo.nypl.org/api/v2/items/";
    private const int MaxPosters = 3;
    private const int MaxCached = 500;

    private static readonly TimeSpan _spacing = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, IReadOnlyList<LibraryPoster>> _cache = new();
    private DateTime _nextRequest = DateTime.MinValue;

    public async Task<IReadOnlyList<LibraryPoster>> FindAsync(ShowRecord show, CancellationToken cancellationToken)
    {
        var key = CleanKey(Plugin.Config.NyplKey);
        var year = ShowMapper.ParseDate(show.Dates?.Opening)?.Year ?? show.Production?.Year ?? show.StageName?.Year;
        if (key.Length == 0 || year is null or > LastYear)
        {
            return [];
        }

        var title = TitleMatcher.Short(show.Title);
        if (_cache.TryGetValue(title, out var cached))
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var posters = new List<LibraryPoster>();
            var search = await GetAsync("search?publicDomainOnly=true&per_page=100&q=" + Uri.EscapeDataString("Poster for the stage production " + title), key, cancellationToken).ConfigureAwait(false);
            foreach (var (id, theatre) in Read(search, title).Take(MaxPosters))
            {
                if (Front(await GetAsync("item_details/" + Uri.EscapeDataString(id), key, cancellationToken).ConfigureAwait(false)) is { } url)
                {
                    posters.Add(new LibraryPoster(url, theatre));
                }
            }

            if (_cache.Count >= MaxCached)
            {
                _cache.Clear();
            }

            _cache[title] = posters;
            return posters;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            logger.LogWarning("The New York Public Library did not accept the API key. Check it in the Broadway Database settings");
            return [];
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogInformation("No New York Public Library poster for {Title}: {Reason}", title, ex.Message);
            return [];
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Picks the posters for this very show, one per theatre: "Poster for the stage production Evita at the Broadway Theatre".</summary>
    public static IEnumerable<(string Id, string? Theatre)> Read(JsonElement json, string title)
    {
        var wanted = TitleMatcher.Key(title);
        if (wanted.Length == 0)
        {
            yield break;
        }

        var seen = new HashSet<string>();
        foreach (var result in Items(Property(Property(Property(json, "nyplAPI"), "response"), "result")))
        {
            if (Text(Property(result, "title")) is not { } name || Text(Property(result, "uuid")) is not { } id
                || PosterFor().Match(name) is not { Success: true } match)
            {
                continue;
            }

            var rest = TitleMatcher.Key(Brackets().Replace(name[match.Length..], " "));
            string? theatre = null;
            if (rest.StartsWith(wanted + " at ", StringComparison.Ordinal))
            {
                theatre = TheatreKey(rest[(wanted.Length + 4)..]);
            }
            else if (rest != wanted)
            {
                continue;
            }

            if (seen.Add(theatre ?? string.Empty))
            {
                yield return (id, theatre);
            }
        }
    }

    /// <summary>Gets the link to the front of a poster. The library's second picture is the blank back.</summary>
    public static string? Front(JsonElement json)
    {
        var captures = Items(Property(Property(Property(Property(json, "nyplAPI"), "response"), "sibling_captures"), "capture")).ToList();
        var front = captures.Find(c => Text(Property(c, "orderInSequence")) == "1");
        if (front.ValueKind != JsonValueKind.Object)
        {
            front = captures.FirstOrDefault();
        }

        var urls = Items(Property(Property(front, "imageLinks"), "imageLink")).Select(Text).OfType<string>()
            .Select(u => u.Replace("http://", "https://", StringComparison.Ordinal))
            .Where(u => u.StartsWith("https://images.nypl.org/", StringComparison.Ordinal)).ToList();

        // 1600 pixels, or 760.
        return urls.Find(u => u.Contains("&t=q", StringComparison.Ordinal)) ?? urls.Find(u => u.Contains("&t=w", StringComparison.Ordinal));
    }

    /// <summary>Whether the poster names the theatre this production played.</summary>
    public static bool IsOwn(LibraryPoster poster, ShowRecord show) =>
        poster.Theatre is { Length: > 0 } theatre && (show.Venues?.Broadway ?? []).Any(v => TheatreKey(TitleMatcher.Key(v.Name)) == theatre);

    /// <summary>Accepts the bare key, or the whole "Token token=..." header from the library's guide.</summary>
    public static string CleanKey(string? key) => KeyPattern().Match(key ?? string.Empty) is { Success: true } match ? match.Groups[1].Value : string.Empty;

    private static string TheatreKey(string key) => TheatreWords().Replace(key, string.Empty).Trim();

    // The library's JSON is made from XML: a list with one entry is just that entry, and text can be wrapped as {"$": "text"}.
    private static IEnumerable<JsonElement> Items(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => value.EnumerateArray(),
        JsonValueKind.Object or JsonValueKind.String => [value],
        _ => []
    };

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Object => Text(Property(value, "$")),
        _ => null
    };

    private async Task<JsonElement> GetAsync(string path, string key, CancellationToken cancellationToken)
    {
        var wait = _nextRequest - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            using var request = ArtworkClient.CreateRequest(Api + path, ArtworkClient.ProjectPage);
            request.Headers.TryAddWithoutValidation("Authorization", $"Token token=\"{key}\"");
            using var response = await httpClientFactory.CreateClient(NamedClient.Default).SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return document.RootElement.Clone();
        }
        finally
        {
            _nextRequest = DateTime.UtcNow + _spacing;
        }
    }

    [GeneratedRegex(@"^Poster for (?:the )?(?:Broadway )?(?:(?:stage )?(?:production|revue|musical|play) )?", RegexOptions.IgnoreCase)]
    private static partial Regex PosterFor();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^the\b|\btheat(?:re|er)\b")]
    private static partial Regex TheatreWords();

    [GeneratedRegex(@"^\s*(?:(?:Authorization:\s*)?Token\s+token=)?[""']?([A-Za-z0-9_\-]{8,128})[""']?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex KeyPattern();
}
