using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>Finds the cover of a production's own cast album on MusicBrainz and the Cover Art Archive.</summary>
public sealed partial class AlbumCoverClient(IHttpClientFactory httpClientFactory, ILogger<AlbumCoverClient> logger)
{
    private const int MaxChecked = 4;
    private const int MaxCached = 500;
    private const int MaxAttempts = 5;

    // MusicBrainz allows one request a second.
    private static readonly TimeSpan _spacing = TimeSpan.FromSeconds(1.1);

    private static readonly TimeSpan _busyWait = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, string?> _cache = new();
    private DateTime _nextRequest = DateTime.MinValue;

    /// <summary>Gets the album cover for one production, or none if no album is clearly from it.</summary>
    public async Task<string?> FindAsync(string title, ParsedName stage, int year, CancellationToken cancellationToken)
    {
        var key = $"{TitleMatcher.Key(title)}|{stage.Stage}|{year}|{stage.Titles[0]}";
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var name = title.Split(':')[0].Replace("\"", string.Empty, StringComparison.Ordinal).Trim();
            var query = $"release:\"{name}\" AND (cast OR broadway OR london OR \"west end\" OR tour)";
            var search = await GetAsync("https://musicbrainz.org/ws/2/release/?fmt=json&limit=50&query=" + Uri.EscapeDataString(query), cancellationToken).ConfigureAwait(false);
            string? cover = null;
            foreach (var id in search is { } json ? Matches(json, name, stage, year).Take(MaxChecked) : [])
            {
                var art = await GetAsync($"https://coverartarchive.org/release/{id}", cancellationToken).ConfigureAwait(false);
                if (art is { } images && Front(images) is { } url)
                {
                    cover = url;
                    break;
                }
            }

            if (_cache.Count >= MaxCached)
            {
                _cache.Clear();
            }

            _cache[key] = cover;
            return cover;
        }
        catch (HttpRequestException ex)
        {
            logger.LogInformation("No cast album cover for {Title}: {Reason}", title, ex.Message);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not look up a cast album cover for {Title}", title);
            return null;
        }
    }

    /// <summary>Lists the albums that name this show, this kind of production and its year.</summary>
    public static IEnumerable<string> Matches(JsonElement search, string title, ParsedName stage, int year)
    {
        if (!search.TryGetProperty("releases", out var releases))
        {
            yield break;
        }

        foreach (var release in releases.EnumerateArray())
        {
            var name = release.GetProperty("title").GetString() ?? string.Empty;
            var text = name + " " + (release.TryGetProperty("disambiguation", out var note) ? note.GetString() : null);
            var named = Year().Match(text);
            var date = release.TryGetProperty("date", out var d) ? d.GetString() : null;
            int? made = named.Success ? int.Parse(named.Value, CultureInfo.InvariantCulture)
                : date?.Length >= 4 && int.TryParse(date[..4], out var y) ? y : null;

            // Albums come out up to a year or so after the opening.
            if (made >= year && made <= year + 1
                && (TitleMatcher.Key(name) + " ").StartsWith(TitleMatcher.Key(title) + " ", StringComparison.Ordinal)
                && IsStage(text, stage))
            {
                yield return release.GetProperty("id").GetString()!;
            }
        }
    }

    private static bool IsStage(string text, ParsedName stage) => stage.Stage == "Broadway"
        ? text.Contains("broadway", StringComparison.OrdinalIgnoreCase) && !OffBroadway().IsMatch(text)
        : CastTables.Fits(text, stage);

    private static string? Front(JsonElement json)
    {
        foreach (var image in json.GetProperty("images").EnumerateArray())
        {
            if (image.GetProperty("front").GetBoolean())
            {
                var thumbs = image.GetProperty("thumbnails");
                var url = (thumbs.TryGetProperty("1200", out var large) ? large : thumbs.TryGetProperty("500", out var medium) ? medium : image.GetProperty("image")).GetString();
                return url?.Replace("http://", "https://", StringComparison.Ordinal);
            }
        }

        return null;
    }

    /// <summary>Makes one request at a time. "Not found" is a normal answer: the album has no cover.</summary>
    private async Task<JsonElement?> GetAsync(string url, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                var wait = _nextRequest - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                using var request = ArtworkClient.CreateRequest(url, ArtworkClient.ProjectPage);
                request.Headers.Accept.ParseAdd("application/json");
                using var response = await httpClientFactory.CreateClient(NamedClient.Default).SendAsync(request, cancellationToken).ConfigureAwait(false);
                _nextRequest = DateTime.UtcNow + (url.Contains("musicbrainz.org", StringComparison.Ordinal) ? _spacing : TimeSpan.Zero);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && attempt < MaxAttempts)
                {
                    // MusicBrainz is often briefly busy. Keep the waits short so scans are not held up.
                    _nextRequest = DateTime.UtcNow + _busyWait;
                    continue;
                }

                response.EnsureSuccessStatusCode();
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                return document.RootElement.Clone();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    [GeneratedRegex(@"\b(?:19|20)\d{2}\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"off[- ]broadway", RegexOptions.IgnoreCase)]
    private static partial Regex OffBroadway();
}
