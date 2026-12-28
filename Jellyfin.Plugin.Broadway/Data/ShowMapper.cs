using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Broadway.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>Turns a production record into Jellyfin metadata.</summary>
public static partial class ShowMapper
{
    private const int MaxProducers = 10;
    private const int MaxAlbumCast = 12;
    private const int MaxLaterNames = 4;

    private static readonly Dictionary<string, (PersonKind Kind, string Label)> _creativeRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["director"] = (PersonKind.Director, "Director"),
        ["directed by"] = (PersonKind.Director, "Director"),
        ["direction"] = (PersonKind.Director, "Director"),
        ["composer"] = (PersonKind.Composer, "Composer"),
        ["music by"] = (PersonKind.Composer, "Composer"),
        ["music"] = (PersonKind.Composer, "Composer"),
        ["lyricist"] = (PersonKind.Lyricist, "Lyricist"),
        ["lyrics by"] = (PersonKind.Lyricist, "Lyricist"),
        ["lyrics"] = (PersonKind.Lyricist, "Lyricist"),
        ["book writer"] = (PersonKind.Writer, "Book"),
        ["bookwriter"] = (PersonKind.Writer, "Book"),
        ["book by"] = (PersonKind.Writer, "Book"),
        ["book"] = (PersonKind.Writer, "Book"),
        ["playwright"] = (PersonKind.Writer, "Playwright"),
        ["written by"] = (PersonKind.Writer, "Writer"),
        ["writer"] = (PersonKind.Writer, "Writer"),
        ["choreographer"] = (PersonKind.Creator, "Choreographer"),
        ["choreography by"] = (PersonKind.Creator, "Choreographer"),
        ["choreography"] = (PersonKind.Creator, "Choreographer")
    };

    /// <summary>Gets the kind of person for a job such as "music by", or none if it is not a creative job.</summary>
    public static PersonKind? CreativeKind(string job) => _creativeRoles.TryGetValue(job.Trim(), out var role) ? role.Kind : null;

    /// <summary>Splits a credit such as "director, choreographer" into one credit per job.</summary>
    public static IEnumerable<Credit> SplitRoles(Credit credit) => (credit.Role ?? string.Empty)
        .Split([',', ';', '/'], StringSplitOptions.TrimEntries)
        .Select(r => new Credit { Name = credit.Person, Role = r });

    public static void Apply(BaseItem item, ShowRecord show, PluginConfiguration config)
    {
        item.Name = show.Title;
        item.Overview = Overview(show, config);
        if (ParseDate(show.Dates?.Opening) is { } opening)
        {
            item.PremiereDate = opening;
            item.ProductionYear = opening.Year;
        }

        if (TypeName(show.ShowType) is { } type)
        {
            item.AddGenre(type);
        }

        var tags = new List<string>();
        if ((show.Stage ?? "Broadway") is { Length: > 0 } stage)
        {
            tags.Add(stage);
        }

        if (show.IsRevival == true)
        {
            tags.Add("Revival");
        }

        if (TonyWins(show) > 0)
        {
            tags.Add("Tony Award winner");
        }

        item.Tags = [.. tags];
        foreach (var venue in Venues(show))
        {
            item.AddStudio(venue);
        }

        SetIds(item, show);
    }

    public static void SetIds(IHasProviderIds item, ShowRecord show)
    {
        if (show.Slug.Length > 0)
        {
            item.SetProviderId(Plugin.ShowIdKey, show.Slug);
        }

        if (show.IbdbId is { } ibdb)
        {
            item.SetProviderId(Plugin.IbdbIdKey, ibdb);
        }

        if (!string.IsNullOrEmpty(show.Wikipedia?.Title))
        {
            item.SetProviderId(Plugin.WikipediaIdKey, show.Wikipedia.Title);
        }
    }

    public static void AddPeople<T>(MetadataResult<T> result, ShowRecord show, PluginConfiguration config)
    {
        foreach (var person in People(show, config))
        {
            result.AddPerson(person);
        }
    }

    public static List<PersonInfo> People(ShowRecord show, PluginConfiguration config)
    {
        var p = show.People ?? new PeopleInfo();
        var all = new[] { p.Cast, p.Understudies, p.Swings, p.Standbys, p.Replacements, p.Creative, p.Producers }
            .SelectMany(l => l ?? []);

        // Sources spell some names differently ("Lin Manuel" / "Lin-Manuel"); use one spelling throughout.
        var recipients = (show.Awards ?? []).Where(a => a.RecipientType == "person").Select(a => a.Recipient);
        var names = all.Select(c => c.Person).Concat(recipients)
            .OfType<string>()
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .GroupBy(PersonKey)
            .ToDictionary(g => g.Key, g => g.Select(n => n.Trim()).OrderByDescending(n => n.Count(c => c is '-' or '.')).First());
        var awarded = recipients.OfType<string>().Select(PersonKey).ToHashSet();

        var people = new List<PersonInfo>();
        var seen = new HashSet<string>();

        void AddCast(IEnumerable<Credit>? credits, string? suffix)
        {
            var merged = (credits ?? [])
                .Where(c => !string.IsNullOrWhiteSpace(c.Person))
                .GroupBy(c => PersonKey(c.Person!))
                .Select(g => (g.Key, Role: CastRole(g.Select(c => c.Character))));

            // The dataset lists cast alphabetically: put named characters before the ensemble, and award nominees first in each.
            foreach (var (key, role) in show.KeepCastOrder ? merged : merged.OrderBy(m => CastRank(m.Role)).ThenBy(m => awarded.Contains(m.Key) ? 0 : 1))
            {
                if (seen.Count >= config.MaxCast)
                {
                    return;
                }

                if (seen.Add(key))
                {
                    var label = suffix is null ? role : (role is null ? suffix : $"{role} ({suffix})");
                    people.Add(new PersonInfo { Name = names[key], Role = label ?? string.Empty, Type = PersonKind.Actor });
                }
            }
        }

        AddCast(p.Cast, null);
        if (config.IncludeReplacements)
        {
            AddCast(p.Replacements, "replacement");
        }

        if (config.IncludeUnderstudies)
        {
            AddCast((p.Understudies ?? []).Concat(p.Swings ?? []).Concat(p.Standbys ?? []), "understudy");
        }

        var credited = new HashSet<(string, PersonKind)>();
        foreach (var credit in p.Creative ?? [])
        {
            foreach (var part in (credit.Role ?? string.Empty).Split([',', ';', '/'], StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(credit.Person)
                    && _creativeRoles.TryGetValue(part, out var role)
                    && credited.Add((PersonKey(credit.Person), role.Kind)))
                {
                    people.Add(new PersonInfo { Name = names[PersonKey(credit.Person)], Role = role.Label, Type = role.Kind });
                }
            }
        }

        people.AddRange((p.Producers ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c.Person) && string.Equals(c.Role, "producer", StringComparison.OrdinalIgnoreCase))
            .Select(c => names[PersonKey(c.Person!)])
            .Distinct()
            .Take(MaxProducers)
            .Select(n => new PersonInfo { Name = n, Role = "Producer", Type = PersonKind.Producer }));

        for (var i = 0; i < people.Count; i++)
        {
            people[i].SortOrder = i;
        }

        return people;
    }

    /// <summary>Lists the main cast as text, for albums: Jellyfin replaces an album's people with its track artists.</summary>
    public static string? CastText(ShowRecord show, PluginConfiguration config)
    {
        var cast = People(show, config)
            .Where(p => p.Type == PersonKind.Actor)
            .Take(MaxAlbumCast)
            .Select(p => string.IsNullOrEmpty(p.Role) ? p.Name : $"{p.Name} ({p.Role})")
            .ToList();
        return cast.Count > 0 ? $"Cast: {string.Join(", ", cast)}." : null;
    }

    public static string? Overview(ShowRecord show, PluginConfiguration config)
    {
        var summary = TrimCutOff(show.Wikipedia?.Summary);
        var plot = TrimCutOff(show.Wikipedia?.Plot);
        var synopsis = TrimCutOff(show.Synopsis?.Text);
        string?[] order = config.Description switch
        {
            DescriptionSource.Plot => [plot, summary, synopsis],
            DescriptionSource.Synopsis => [synopsis, summary, plot],
            _ => [summary, synopsis, plot]
        };

        var parts = new List<string>();
        if (order.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) is { } text)
        {
            parts.Add(text.Replace("\n", "\n\n", StringComparison.Ordinal));
        }

        if (config.AddRunDetails && show.Stage is null && RunDetails(show) is { Length: > 0 } run)
        {
            parts.Add(run);
        }

        if (show.Production is { } production)
        {
            parts.Add(CastNote(production));
        }

        return parts.Count > 0 ? string.Join("\n\n", parts) : null;
    }

    /// <summary>Says which cast is listed, because a recording made later in the run can have other performers.</summary>
    private static string CastNote(StageProduction production)
    {
        var year = production.Year?.ToString(CultureInfo.InvariantCulture);
        var label = year is null || production.Label.Contains(year, StringComparison.Ordinal) ? production.Label : $"{production.Label} {year}";
        return $"Cast listed: opening cast, {label}{(production.TakenOver.Count > 0 ? $", updated with {string.Join(", ", production.TakenOver)}" : string.Empty)}."
            + (production.Later.Count > 0 ? $" Later performers: {string.Join("; ", production.Later.Select(Trim))}." : string.Empty);

        static string Trim(string line)
        {
            var names = line.Split(", ");
            return names.Length > MaxLaterNames ? string.Join(", ", names.Take(MaxLaterNames)) + " and others" : line;
        }
    }

    public static string? TypeName(string? type) => type switch
    {
        null or "" or "unknown" or "other" => null,
        _ => char.ToUpperInvariant(type[0]) + type[1..]
    };

    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;

    private static string RunDetails(ShowRecord show)
    {
        var sentences = new List<string>();
        var kind = show.IsRevival == true ? "Broadway revival" : "Broadway production";
        if (ParseDate(show.Dates?.Opening) is { } opening)
        {
            var venue = Venues(show).FirstOrDefault();
            sentences.Add($"This {kind} opened {FormatDate(opening)}{(venue is null ? string.Empty : $" at the {venue}")}"
                + (ParseDate(show.Dates?.Closing) is { } closing ? $" and closed {FormatDate(closing)}." : "."));
        }

        if (show.Counts?.Performances is > 0 and var performances)
        {
            sentences.Add($"It ran for {performances.ToString("N0", CultureInfo.InvariantCulture)} performance{(performances == 1 ? string.Empty : "s")}.");
        }

        if (TonyWins(show) is > 0 and var wins)
        {
            sentences.Add($"It won {wins} Tony Award{(wins == 1 ? string.Empty : "s")}.");
        }

        return string.Join(' ', sentences);
    }

    // One award can be listed once per recipient, so count categories.
    private static int TonyWins(ShowRecord show) => (show.Awards ?? [])
        .Where(a => a.Award == "tony" && a.Result == "won")
        .DistinctBy(a => (a.Year, a.Category))
        .Count();

    private static IEnumerable<string> Venues(ShowRecord show) =>
        (show.Venues?.Broadway ?? []).Select(v => v.Name).OfType<string>().Where(n => n.Length > 0).Distinct();

    private static string FormatDate(DateTime date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static string PersonKey(string name) => TitleMatcher.Key(name).Replace(" ", string.Empty, StringComparison.Ordinal);

    private static string? CastRole(IEnumerable<string?> characters)
    {
        var roles = characters
            .SelectMany(c => (c ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(c => c is not ("Unnamed role" or "Performer" or "Replacement Performer"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return roles.Count > 0 ? string.Join(" / ", roles) : null;
    }

    private static int CastRank(string? role) => role switch
    {
        null => 2,
        _ when EnsembleRole().IsMatch(role) => 1,
        _ => 0
    };

    /// <summary>The dataset shortens long text with an ellipsis; end on the last whole sentence instead.</summary>
    private static string? TrimCutOff(string? text)
    {
        text = text?.Trim();
        if (text is null || !text.EndsWith('…'))
        {
            return text;
        }

        var end = SentenceEnd().Matches(text).LastOrDefault();
        return end is null ? text : text[..(end.Index + end.Length)];
    }

    [GeneratedRegex(@"^(?:ensemble|swing|member of the (?:company|ensemble)|chorus)", RegexOptions.IgnoreCase)]
    private static partial Regex EnsembleRole();

    /// <summary>A full stop before a space, but not in initials or "U.S.".</summary>
    [GeneratedRegex(@"(?<![A-Z]|\b(?:Mr|Mrs|Ms|Dr|St|Jr|Sr))[.!?][""”’)]?(?=\s)")]
    private static partial Regex SentenceEnd();
}
