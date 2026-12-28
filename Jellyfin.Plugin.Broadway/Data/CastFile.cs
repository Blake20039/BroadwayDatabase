using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>
/// Details typed by the user in a text file beside a recording: "Show.cast.txt" next to "Show.mkv", or "cast.txt" in the show's own folder.
/// </summary>
public sealed partial class CastFile
{
    private const long MaxBytes = 256 * 1024;

    // Windows hides known extensions, so files often end up as "cast.txt.txt".
    private static readonly string[] _endings = [".txt", ".txt.txt"];

    public string? Title { get; private set; }

    public int? Year { get; private set; }

    public string? Kind { get; private set; }

    public string? Theatre { get; private set; }

    public string? Description { get; private set; }

    public List<Credit> Cast { get; } = [];

    public List<Credit> Creative { get; } = [];

    public List<Credit> Producers { get; } = [];

    /// <summary>Finds the file for a video, or for the folder of a series or album.</summary>
    public static string? Find(string? itemPath)
    {
        if (string.IsNullOrEmpty(itemPath))
        {
            return null;
        }

        if (Directory.Exists(itemPath))
        {
            return Existing(Path.Combine(itemPath, "cast"));
        }

        var folder = Path.GetDirectoryName(itemPath);
        if (folder is null || !Directory.Exists(folder))
        {
            return null;
        }

        if (Existing(Path.Combine(folder, Path.GetFileNameWithoutExtension(itemPath) + ".cast")) is { } own)
        {
            return own;
        }

        // A plain "cast.txt" in a folder of several videos could belong to any of them.
        return Existing(Path.Combine(folder, "cast")) is { } shared
            && Directory.EnumerateFiles(folder, "*" + Path.GetExtension(itemPath)).Take(2).Count() == 1 ? shared : null;
    }

    public static CastFile? Read(string? itemPath) =>
        Find(itemPath) is { } path && new FileInfo(path).Length <= MaxBytes ? Parse(File.ReadAllText(path)) : null;

    public static CastFile Parse(string text)
    {
        var file = new CastFile();
        var describing = false;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                describing = false;
            }
            else if (describing && !Label().IsMatch(line))
            {
                file.Description = $"{file.Description} {line}".Trim();
            }
            else if (line[0] != '#')
            {
                describing = file.AddLine(line);
            }
        }

        return file;
    }

    /// <summary>Puts these details over what was found online. Anything the file leaves out is kept.</summary>
    public void ApplyTo(ShowRecord show)
    {
        show.Title = Title ?? show.Title;
        show.Stage = Kind is null ? show.Stage : Kind.Equals("Broadway", StringComparison.OrdinalIgnoreCase) ? null : Kind;
        if (Theatre is not null)
        {
            show.Venues = new VenuesInfo { Broadway = [new VenueInfo { Name = Theatre }] };
        }

        if (Description is not null)
        {
            show.Wikipedia = new WikipediaInfo { PageId = show.Wikipedia?.PageId, Title = show.Wikipedia?.Title, Summary = Description };
            show.Synopsis = null;
        }

        var people = show.People ??= new PeopleInfo();
        if (Cast.Count > 0)
        {
            people.Cast = Cast;
            people.Replacements = people.Understudies = people.Swings = people.Standbys = null;
            show.Production = null;
            show.KeepCastOrder = true;
        }

        if (Creative.Count > 0)
        {
            // "Director: ..." replaces the directors found online, but not the composer.
            var given = Creative.Select(c => ShowMapper.CreativeKind(c.Role!)).ToHashSet();
            people.Creative = [.. Creative, .. (people.Creative ?? []).SelectMany(ShowMapper.SplitRoles).Where(c => !given.Contains(ShowMapper.CreativeKind(c.Role!)))];
        }

        if (Producers.Count > 0)
        {
            people.Producers = Producers;
        }
    }

    private static string? Existing(string start) => _endings.Select(e => start + e).FirstOrDefault(File.Exists);

    /// <summary>Reads one line. Returns true if the next lines continue it.</summary>
    private bool AddLine(string line)
    {
        var colon = line.IndexOf(':', StringComparison.Ordinal);
        var asRole = AsRole().Match(line);
        if (colon > 0 && !(asRole.Success && asRole.Index < colon))
        {
            var label = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            switch (label.ToLowerInvariant())
            {
                case "title":
                    Title = NullIfEmpty(value);
                    return false;
                case "year":
                    Year = YearPattern().Match(value) is { Success: true } year ? int.Parse(year.Value, CultureInfo.InvariantCulture) : null;
                    return false;
                case "kind" or "type":
                    Kind = NullIfEmpty(value);
                    return false;
                case "theatre" or "theater" or "venue":
                    Theatre = NullIfEmpty(value);
                    return false;
                case "description":
                    Description = NullIfEmpty(value);
                    return true;
                case "cast":
                    Add(Cast, value, null);
                    return false;
                case "producer" or "producers" or "produced by":
                    Producers.AddRange(Names(value).Select(n => new Credit { Name = n, Role = "producer" }));
                    return false;
            }

            var jobs = JobSeparator().Split(label).Select(j => j.Trim().TrimEnd('s')).ToList();
            jobs = jobs.Select(j => ShowMapper.CreativeKind(j) is null && ShowMapper.CreativeKind(j + "s") is not null ? j + "s" : j).ToList();
            if (jobs.TrueForAll(j => ShowMapper.CreativeKind(j) is not null))
            {
                Creative.AddRange(jobs.SelectMany(j => Names(value).Select(n => new Credit { Name = n, Role = j })));
            }
            else
            {
                Add(Cast, value, label);
            }
        }
        else if (asRole.Success)
        {
            Add(Cast, line[..asRole.Index], line[(asRole.Index + asRole.Length)..].Trim());
        }
        else
        {
            Add(Cast, line, null);
        }

        return false;
    }

    private static void Add(List<Credit> credits, string names, string? role) =>
        credits.AddRange(Names(names).Select(n => new Credit { Performer = n, Character = role }));

    private static IEnumerable<string> Names(string value) => NameSeparator().Split(value).Select(n => n.Trim()).Where(n => n.Length > 0);

    private static string? NullIfEmpty(string value) => value.Length > 0 ? value : null;

    /// <summary>"Name as Role", or the "Name - Role", "Name ... Role" and tabbed lists found on web pages.</summary>
    [GeneratedRegex(@"\s+as\s+|\s+[-–—]\s+|\s*(?:\.{3,}|…)\s*|\t+")]
    private static partial Regex AsRole();

    [GeneratedRegex(@"\s*(?:;|/|,(?!\s*(?:Jr|Sr|I{2,3}|IV)\b)|\s&\s)\s*")]
    private static partial Regex NameSeparator();

    /// <summary>A short label such as "Director:", which ends a description.</summary>
    [GeneratedRegex(@"^[^:.!?]{1,40}:\s")]
    private static partial Regex Label();

    [GeneratedRegex(@"\s*(?:,|/|&|\band\b)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex JobSeparator();

    [GeneratedRegex(@"\b(?:18|19|20)\d{2}\b")]
    private static partial Regex YearPattern();
}
