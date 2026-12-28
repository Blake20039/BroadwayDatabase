using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>One production in a Wikipedia cast table.</summary>
public sealed record StageProduction(string Label, int? Year, IReadOnlyList<Credit> Cast)
{
    /// <summary>Gets later performers by role, such as "Seymour: Jeremy Jordan".</summary>
    public IReadOnlyList<string> Later { get; init; } = [];

    /// <summary>Gets who the article says had taken over by the year of the recording.</summary>
    public IReadOnlyList<string> TakenOver { get; init; } = [];
}

/// <summary>Reads the cast tables in Wikipedia articles, which have a row per role and a column per production.</summary>
public static partial class CastTables
{
    // A long run changes its cast, so an opening cast is only trusted for recordings made soon after.
    public const int MaxYearsAfterOpening = 2;
    private const int MaxSpan = 60;

    /// <summary>Finds the production a file name describes, or none if that is not clear.</summary>
    public static StageProduction? Find(string html, ParsedName name)
    {
        if (name.Stage is null)
        {
            return null;
        }

        var matches = Read(html).Where(p => p.Cast.Count > 0 && Fits(p.Label, name)).ToList();
        StageProduction? found;
        if (name.Year is { } year)
        {
            found = matches.Where(p => p.Year <= year && year - p.Year <= MaxYearsAfterOpening).MaxBy(p => p.Year);
        }
        else
        {
            var hinted = name.Revival ? matches.Where(p => IsRevival(p.Label)).ToList()
                : name.Original ? matches.Where(p => !IsRevival(p.Label)).Take(1).ToList()
                : matches;
            found = hinted.Count == 1 ? hinted[0] : null;
        }

        if (found is null)
        {
            return null;
        }

        found = found with { Later = LaterPerformers(html, name, found.Year) };
        return name.Year > found.Year ? UpdateCast(found, html, name.Year.Value) : found;
    }

    /// <summary>
    /// Swaps in later performers where a sentence dates them to the recording's year, such as
    /// "reopened on September 21, 2021, with Jeremy Jordan as Seymour".
    /// </summary>
    private static StageProduction UpdateCast(StageProduction production, string html, int year)
    {
        var dated = SentenceBreak().Split(Text(html)).Where(s => s.Contains(year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)).ToList();
        var cast = production.Cast.ToList();
        var changes = new List<string>();
        foreach (var line in production.Later)
        {
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            var role = line[..colon].Split(['&', '/', ','])[0].Trim();
            var at = cast.FindIndex(c => Words(c.Character!).Contains(Words(role), StringComparison.Ordinal));
            var person = People(line[(colon + 2)..]).FirstOrDefault(p => dated.Any(s => s.Contains($"{p} as {role}", StringComparison.Ordinal)));
            if (at >= 0 && person is not null)
            {
                var character = cast[at].Character;
                cast.RemoveAll(c => c.Character == character);
                cast.Insert(at, new Credit { Performer = person, Character = character });
                changes.Add($"{person} ({role})");
            }
        }

        return production with { Cast = cast, TakenOver = changes };
    }

    /// <summary>Whether text such as "First UK tour" is the kind of production the name asks for.</summary>
    public static bool Fits(string label, ParsedName name)
    {
        var text = Words(label);
        if (name.Place is { } place)
        {
            return place is "concert" or "in concert"
                ? Concert().IsMatch(label)
                : place.Length > 0 && place.Split(' ').All(w => text.Contains($" {w} ", StringComparison.Ordinal));
        }

        var offWestEnd = text.Contains(" off west end ", StringComparison.Ordinal);
        return name.Stage switch
        {
            "Off-Broadway" => text.Contains(" off broadway ", StringComparison.Ordinal),
            "Off-West End" => offWestEnd,
            "West End" => !offWestEnd && !text.Contains(" tour ", StringComparison.Ordinal)
                && (text.Contains(" west end ", StringComparison.Ordinal) || text.Contains(" london ", StringComparison.Ordinal)),
            "Tour" => text.Contains(" tour ", StringComparison.Ordinal) && SameRegion(text, Words(name.Titles[0])),
            _ => false
        };
    }

    public static IEnumerable<StageProduction> Read(string html)
    {
        foreach (Match table in Table().Matches(html))
        {
            var (rows, headers) = Grid(table.Value);
            if (rows.Count <= headers || headers == 0 || !RoleHeader().IsMatch(rows[0].GetValueOrDefault(0, string.Empty)))
            {
                continue;
            }

            for (var column = 1; column <= rows[0].Keys.Max(); column++)
            {
                var label = string.Join(' ', rows.Take(headers).Select(r => r.GetValueOrDefault(column, string.Empty)).Distinct()).Trim();
                var year = Year().Match(label);
                var cast = new List<Credit>();
                foreach (var row in rows.Skip(headers))
                {
                    var role = Footnote().Replace(row.GetValueOrDefault(0, string.Empty), string.Empty).Replace('\n', ' ').Trim();
                    var cell = row.GetValueOrDefault(column, string.Empty);
                    if (role.Length > 0 && cell != row.GetValueOrDefault(0))
                    {
                        cast.AddRange(People(cell).Select(p => new Credit { Performer = p, Character = role }));
                    }
                }

                yield return new StageProduction(Spaces().Replace(label, " "), year.Success ? int.Parse(year.Value, CultureInfo.InvariantCulture) : null, cast);
            }
        }
    }

    /// <summary>Splits a cell such as "Louis Hearsey/Thomas Oxley" and drops notes and empty marks.</summary>
    public static IEnumerable<string> People(string cell) => Separator()
        .Split(Footnote().Replace(cell, string.Empty))
        .Select(n => Spaces().Replace(n, " ").Trim(' ', '*', '†', '‡', '^'))
        .Where(n => n.Length is > 2 and < 45 && char.IsUpper(n[0]) && !NoOne().IsMatch(n));

    private static List<string> LaterPerformers(string html, ParsedName name, int? year)
    {
        var section = LaterSection().Match(html);
        var found = new List<string>();
        var inside = false;
        foreach (var line in section.Success ? Text(section.Groups[1].Value).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [])
        {
            // Productions are introduced by lines such as "Off-Broadway (2019– )".
            if (line.Length < 80 && Year().Match(line) is { Success: true } heading)
            {
                inside = heading.Value == year?.ToString(CultureInfo.InvariantCulture) && Fits(line, name);
            }
            else if (inside && line.Contains(": ", StringComparison.Ordinal))
            {
                found.Add(line);
            }
            else if (inside && !line.Contains("edit", StringComparison.Ordinal))
            {
                inside = false;
            }
        }

        return found;
    }

    /// <summary>Lays the table out with merged cells repeated, and counts its header rows.</summary>
    private static (List<Dictionary<int, string>> Rows, int Headers) Grid(string table)
    {
        var rows = new List<Dictionary<int, string>>();
        var held = new Dictionary<int, (int Left, string Text)>();
        var headers = 0;
        foreach (Match row in Row().Matches(table))
        {
            var cells = new Dictionary<int, string>();
            foreach (var (at, (left, text)) in held.ToList())
            {
                cells[at] = text;
                held[at] = (left - 1, text);
                if (left <= 1)
                {
                    held.Remove(at);
                }
            }

            var column = 0;
            foreach (Match cell in Cell().Matches(row.Groups[1].Value))
            {
                while (cells.ContainsKey(column))
                {
                    column++;
                }

                var text = Text(cell.Groups[3].Value).Trim();
                var down = Span(cell.Groups[2].Value, "rowspan");
                if (rows.Count == 0 && column == 0)
                {
                    headers = down;
                }

                for (var i = Span(cell.Groups[2].Value, "colspan"); i > 0; i--, column++)
                {
                    cells[column] = text;
                    if (down > 1)
                    {
                        held[column] = (down - 1, text);
                    }
                }
            }

            if (cells.Count > 0)
            {
                rows.Add(cells);
            }
        }

        return (rows, headers);
    }

    private static int Span(string attributes, string name)
    {
        var match = Regex.Match(attributes, name + "=\"?(\\d+)", RegexOptions.IgnoreCase);
        return match.Success && int.TryParse(match.Groups[1].Value, out var span) ? Math.Clamp(span, 1, MaxSpan) : 1;
    }

    private static string Text(string html)
    {
        var text = Hidden().Replace(html.Replace("\n", " ", StringComparison.Ordinal), string.Empty);
        return WebUtility.HtmlDecode(Tag().Replace(LineEnd().Replace(text, "\n"), string.Empty)).Replace('\u00a0', ' ');
    }

    private static bool IsRevival(string label) => label.Contains("revival", StringComparison.OrdinalIgnoreCase);

    private static bool SameRegion(string label, string name)
    {
        foreach (var region in (string[][])[[" us ", " u s ", " national ", " north american "], [" uk ", " u k "], [" australian ", " australia "], [" international ", " world "]])
        {
            if (region.Any(r => name.Contains(r, StringComparison.Ordinal)))
            {
                return region.Any(r => label.Contains(r, StringComparison.Ordinal));
            }
        }

        return true;
    }

    private static string Words(string text) => " " + TitleMatcher.Key(text) + " ";

    [GeneratedRegex("<table[^>]*wikitable.*?</table>", RegexOptions.Singleline)]
    private static partial Regex Table();

    [GeneratedRegex("<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex Row();

    [GeneratedRegex("<(t[hd])([^>]*)>(.*?)</\\1>", RegexOptions.Singleline)]
    private static partial Regex Cell();

    [GeneratedRegex("<(style|sup|script)\\b.*?</\\1>", RegexOptions.Singleline)]
    private static partial Regex Hidden();

    [GeneratedRegex("<br[^>]*>|</(?:li|dt|dd|p|div|h\\d)>")]
    private static partial Regex LineEnd();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"^\W*(?:characters?|roles?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoleHeader();

    [GeneratedRegex(@"\b(?:concert|encores|philharmonic|proms|hollywood bowl)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Concert();

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Footnote();

    [GeneratedRegex(@"\s*(?:\n|/|;|,(?!\s*(?:Jr|Sr|I))|\s&\s)\s*")]
    private static partial Regex Separator();

    [GeneratedRegex(@"(?<=[a-z\d)\]])[.!?]\s+(?=[A-Z])|\n")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^(?:N/?A|TBA|TBC|TBD|None|Not|No|Unknown|Various|Cut|Role|Character|Ensemble|Alternat\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NoOne();

    [GeneratedRegex(@"\b(?:19|20)\d{2}\b")]
    private static partial Regex Year();

    [GeneratedRegex("<h[2-4][^>]*>(?:(?!</h[2-4]>).)*replacements(?:(?!</h[2-4]>).)*</h[2-4]>(.*?)(?=<h2|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex LaterSection();
}
