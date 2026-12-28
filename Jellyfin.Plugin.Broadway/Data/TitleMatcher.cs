using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>What a file or album name says about the production it holds.</summary>
public sealed record ParsedName(IReadOnlyList<string> Titles, int? Year, bool Original, bool Revival, bool Broadway, bool NotBroadway)
{
    /// <summary>Gets where the production played if the name says it was a stage production outside Broadway.</summary>
    public string? Stage { get; init; }

    /// <summary>Gets the words that name a place or event, such as "chicago" or "encores", for productions found by those words.</summary>
    public string? Place { get; init; }

    /// <summary>Gets a value indicating whether the name says it is a concert or regional production, not just a word that may be a place.</summary>
    public bool CertainPlace { get; init; }
}

/// <summary>Finds the right production for a title and year.</summary>
public static partial class TitleMatcher
{
    /// <summary>Lower-cases and drops accents, punctuation and a leading article.</summary>
    public static string Key(string? title)
    {
        var sb = new StringBuilder();
        foreach (var c in (title ?? string.Empty).Replace("&", " and ", StringComparison.Ordinal).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '‘')
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Length > 1 && words[0] is "the" or "a" or "an" ? words.Skip(1) : words);
    }

    /// <summary>Drops a suffix such as "The Musical".</summary>
    public static string Short(string title) =>
        title.Contains("musical", StringComparison.OrdinalIgnoreCase) ? MusicalTail().Replace(title, string.Empty).Trim() : title;

    /// <summary>Splits a year in brackets off the end: "Our Town (2015)".</summary>
    public static (string Title, int? Year) SplitYear(string name) =>
        YearTail().Match(name) is { Success: true, Index: > 0 } match
            ? (name[..match.Index].Trim(), int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            : (name, null);

    /// <summary>Splits "Company (2006 Broadway Revival Cast)" into title candidates (best first) and hints.</summary>
    public static ParsedName Parse(string name)
    {
        var noBrackets = Brackets().Replace(name, " ").Trim();
        var noTail = NoiseTail().Replace(noBrackets, string.Empty).Trim();
        var noMusical = MusicalTail().Replace(noTail, string.Empty).Trim();
        var colon = noTail.IndexOf(':', StringComparison.Ordinal);
        var beforeColon = colon > 0 ? noTail[..colon].Trim() : noTail;

        var titles = new[] { name, noBrackets, noTail, noMusical, beforeColon }
            .Where(t => Key(t).Length > 0)
            .DistinctBy(Key)
            .ToList();

        // Only look for hints in what surrounds the title, so "1776" is not read as a year.
        var extra = noTail.Length > 0 ? name.Replace(noTail, " ", StringComparison.Ordinal) : name;
        var year = YearPattern().Match(extra);
        var offBroadway = OffBroadway().IsMatch(extra);
        var broadway = !offBroadway && extra.Contains("broadway", StringComparison.OrdinalIgnoreCase);
        return new ParsedName(
            titles,
            year.Success ? int.Parse(year.Value, CultureInfo.InvariantCulture) : null,
            extra.Contains("original", StringComparison.OrdinalIgnoreCase),
            RevivalPattern().IsMatch(extra),
            broadway || (!offBroadway && CastPattern().IsMatch(extra)),
            !broadway && (offBroadway || ElsewherePattern().IsMatch(extra)))
        {
            Stage = broadway || ScreenPattern().IsMatch(extra) ? null
                : offBroadway ? "Off-Broadway"
                : TourPattern().IsMatch(extra) ? "Tour"
                : OffWestEnd().IsMatch(extra) ? "Off-West End"
                : WestEndPattern().IsMatch(extra) ? "West End"
                : null
        };
    }

    /// <summary>
    /// Reads names such as "Wicked - Chicago - 2005" or "Assassins (Encores! 2017)". The words may turn out to be
    /// something else, such as a file's quality, so they only count if the show's article lists such a production.
    /// </summary>
    public static ParsedName? ParsePlace(string name)
    {
        var usual = Parse(name);
        var tryout = Tryout().IsMatch(name);
        if (usual.Stage is not null || (usual.Broadway && !tryout && Parse(CastPattern().Replace(name, " ")).Broadway) || ScreenPattern().IsMatch(name))
        {
            return null;
        }

        var plain = Brackets().Replace(name, " ").Trim();
        var dash = Dash().Match(plain);
        var title = (dash.Success ? plain[..dash.Index] : plain).Trim();
        var label = (dash.Success ? plain[(dash.Index + dash.Length)..] : string.Empty)
            + " " + string.Join(' ', Brackets().Matches(name).Select(m => m.Value));
        var concert = ConcertPattern().IsMatch(label);
        var words = Key(NewShow().Replace(label, " ")).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !w.Any(char.IsDigit) && !PlaceNoise().IsMatch(w))
            .ToList();
        var place = string.Join(' ', words);
        var certain = concert || tryout || RegionalPattern().IsMatch(label);
        if (Key(title).Length == 0 || (!certain && !words.Any(w => w.Length > 2)))
        {
            return null;
        }

        var year = YearPattern().Match(label);
        return new ParsedName(
            new[] { name, title, MusicalTail().Replace(title, string.Empty).Trim() }.Where(t => Key(t).Length > 0).DistinctBy(Key).ToList(),
            year.Success ? int.Parse(year.Value, CultureInfo.InvariantCulture) : null,
            label.Contains("original", StringComparison.OrdinalIgnoreCase),
            RevivalPattern().IsMatch(label),
            false,
            true)
        {
            Stage = concert ? "Concert" : certain ? "Regional" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(place),
            Place = place,
            CertainPlace = certain
        };
    }

    /// <summary>Picks one production automatically, or none if there is no exact title match.</summary>
    public static ShowSummary? Best(IEnumerable<ShowSummary> shows, ParsedName name, int? year)
    {
        var dated = shows.Where(s => s.Year is not null).ToList();
        foreach (var title in name.Titles)
        {
            var key = Key(title);
            var matches = dated.Where(s => Key(s.Title) == key).ToList();
            if (matches.Count == 0)
            {
                matches = dated.Where(s => Key(Short(s.Title)) == key).ToList();
            }

            if (matches.Count > 0)
            {
                return Pick(matches, name, name.Year ?? year);
            }
        }

        return null;
    }

    /// <summary>Ranks productions for the manual Identify search.</summary>
    public static IEnumerable<ShowSummary> Search(IEnumerable<ShowSummary> shows, ParsedName name, int? year)
    {
        var keys = name.Titles.Select(Key).ToList();
        var wantedYear = name.Year ?? year;
        return shows
            .Select(s => (Show: s, Score: keys.Max(k => Score(Key(s.Title), k))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => wantedYear is null ? 0 : Math.Abs((x.Show.Year ?? 0) - wantedYear.Value))
            .ThenByDescending(x => x.Show.RunLength)
            .Select(x => x.Show);
    }

    private static ShowSummary? Pick(List<ShowSummary> matches, ParsedName name, int? year)
    {
        if (year is not null && matches.Find(s => s.Year == year) is { } exact)
        {
            return exact;
        }

        // "Original Broadway Cast" albums are often reissued, so the hint beats the year.
        if (name.Revival || name.Original)
        {
            var hinted = matches.Where(s => (s.IsRevival ?? false) == name.Revival).ToList();
            matches = hinted.Count > 0 ? hinted : matches;
            if (!name.Revival)
            {
                return matches.MaxBy(s => s.RunLength);
            }
        }

        // A recording can't predate its production; allow a year for previews and mis-tagged files.
        return year is null
            ? matches.MaxBy(s => s.RunLength)
            : matches.Where(s => s.Year <= year + 1).MaxBy(s => s.Year);
    }

    private static int Score(string title, string query)
    {
        if (title == query)
        {
            return 100;
        }

        if (title.StartsWith(query + " ", StringComparison.Ordinal) || query.StartsWith(title + " ", StringComparison.Ordinal))
        {
            return 70;
        }

        if ((" " + title + " ").Contains(" " + query + " ", StringComparison.Ordinal))
        {
            return 60;
        }

        var words = query.Split(' ');
        var titleWords = title.Split(' ');
        var shared = words.Count(titleWords.Contains);
        return shared * 2 > words.Length && words.Length > 1 ? 40 * shared / Math.Max(words.Length, titleWords.Length) : 0;
    }

    [GeneratedRegex(@"[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"[\s\-–—:,|]+(?:(?:the|a|new|original|live|on|from|complete|premiere|world|deluxe|revival|\d{4})\s+)*(?:(?:off[- ])?broadway|london|(?:off[- ])?west end|(?:us|uk|u\.s\.|u\.k\.|national|north american|international|world|australian) tour|cast (?:recording|album)|pro-?shot|motion picture|soundtrack)\b.*$", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseTail();

    [GeneratedRegex(@"(?:[\s\-–—:,]+(?:the|a|an?\s+(?:new|american))\s+musical|\s*[\-–—:,]\s+(?:the|a)\s.*\bmusical)!?$", RegexOptions.IgnoreCase)]
    private static partial Regex MusicalTail();

    [GeneratedRegex(@"\b(?:motion picture|soundtrack|film|movie)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ScreenPattern();

    [GeneratedRegex(@"\s*[\(\[]((?:18|19|20)\d{2})[\)\]]\s*$")]
    private static partial Regex YearTail();

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex Dash();

    [GeneratedRegex(@"\b(?:concert|encores|philharmonic|symphony|proms|hollywood bowl|benefit|gala)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ConcertPattern();

    [GeneratedRegex(@"\b(?:regional|playhouse|repertory|summer stock|world premiere)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RegionalPattern();

    [GeneratedRegex(@"\bpre-broadway\b|\btry-?out\b", RegexOptions.IgnoreCase)]
    private static partial Regex Tryout();

    /// <summary>"New" as in "new cast", but not in place names.</summary>
    [GeneratedRegex(@"\bnew\b(?! (?:york|jersey|orleans|haven|zealand|hampshire|mexico|england|brunswick)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex NewShow();

    /// <summary>Words that say nothing about which production it is.</summary>
    [GeneratedRegex("^(?:the|a|an|and|in|at|of|on|from|live|cast|recording|album|original|revival|production|pro|shot|proshot|full|show|musical|play|theatre|theater|regional|summer|stock|pre|broadway|tryout|try|out|january|february|march|april|may|june|july|august|september|october|november|december|act|part|web|dl|webrip|bluray|dvd|hdtv|remux|deluxe|edition|remastered)$")]
    private static partial Regex PlaceNoise();

    [GeneratedRegex(@"\btour\b", RegexOptions.IgnoreCase)]
    private static partial Regex TourPattern();

    [GeneratedRegex(@"\boff[- ]west end\b", RegexOptions.IgnoreCase)]
    private static partial Regex OffWestEnd();

    [GeneratedRegex(@"\b(?:london|west end)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WestEndPattern();

    [GeneratedRegex(@"\b(?:19|20)\d{2}\b")]
    private static partial Regex YearPattern();

    [GeneratedRegex(@"\boff[- ]broadway", RegexOptions.IgnoreCase)]
    private static partial Regex OffBroadway();

    [GeneratedRegex(@"\brevival\b|\bnew broadway\b", RegexOptions.IgnoreCase)]
    private static partial Regex RevivalPattern();

    [GeneratedRegex(@"\bcast\b", RegexOptions.IgnoreCase)]
    private static partial Regex CastPattern();

    [GeneratedRegex(@"\b(?:london|west end|motion picture|soundtrack|film|movie|studio cast|tour|australian|german|french|spanish|japanese|korean|dutch|vienna)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ElsewherePattern();
}

/// <summary>Reads ids that may have been pasted as whole web addresses.</summary>
public static partial class ShowIds
{
    public static string? IbdbFromUrl(string? url)
    {
        var match = IbdbUrl().Match(url ?? string.Empty);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>Returns the last path segment of an address, or the id unchanged.</summary>
    public static string? Clean(string? id)
    {
        var value = id?.Trim().Split('?', '#')[0].TrimEnd('/').Split('/')[^1].ToLowerInvariant();
        value = value?.EndsWith(".html", StringComparison.Ordinal) == true ? value[..^5] : value;
        return value is not null && SafeId().IsMatch(value) ? value : null;
    }

    /// <summary>Splits "hamilton-499521" into its title and number.</summary>
    public static (string TitleKey, string Number)? SplitIbdb(string id)
    {
        var dash = id.LastIndexOf('-');
        return dash > 0 && id[(dash + 1)..].All(char.IsAsciiDigit)
            ? (TitleMatcher.Key(id[..dash]), id[(dash + 1)..])
            : null;
    }

    [GeneratedRegex(@"ibdb\.com/broadway-production/([a-z0-9\-]+-\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex IbdbUrl();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9\-_]*$")]
    private static partial Regex SafeId();
}
