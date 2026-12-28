using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace Jellyfin.Plugin.Broadway.Data;

/// <summary>One production in the dataset's index (shows.json).</summary>
public sealed record ShowSummary
{
    [JsonPropertyName("slug")] public string Slug { get; init; } = string.Empty;

    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    [JsonPropertyName("year")] public int? Year { get; init; }

    [JsonPropertyName("opening")] public string? Opening { get; init; }

    [JsonPropertyName("closing")] public string? Closing { get; init; }

    [JsonPropertyName("type")] public string? Type { get; init; }

    [JsonPropertyName("is_revival")] public bool? IsRevival { get; init; }

    [JsonPropertyName("venue")] public string? Venue { get; init; }

    [JsonPropertyName("performances")] public int? Performances { get; init; }

    [JsonPropertyName("weeks")] public int? Weeks { get; init; }

    /// <summary>Gets a rough length of run. Box-office weeks stand in where the count is missing.</summary>
    [JsonIgnore] public int RunLength => Math.Max(Performances ?? 0, (Weeks ?? 0) * 8);
}

/// <summary>The parts of a full production record this plugin uses.</summary>
public sealed class ShowRecord
{
    [YamlMember(Alias = "slug")] public string Slug { get; set; } = string.Empty;

    [YamlMember(Alias = "title")] public string Title { get; set; } = string.Empty;

    [YamlMember(Alias = "show_type")] public string? ShowType { get; set; }

    [YamlMember(Alias = "is_revival")] public bool? IsRevival { get; set; }

    [YamlMember(Alias = "dates")] public DatesInfo? Dates { get; set; }

    [YamlMember(Alias = "counts")] public CountsInfo? Counts { get; set; }

    [YamlMember(Alias = "venues")] public VenuesInfo? Venues { get; set; }

    [YamlMember(Alias = "people")] public PeopleInfo? People { get; set; }

    [YamlMember(Alias = "wikipedia")] public WikipediaInfo? Wikipedia { get; set; }

    [YamlMember(Alias = "synopsis")] public SynopsisInfo? Synopsis { get; set; }

    [YamlMember(Alias = "awards")] public List<AwardInfo>? Awards { get; set; }

    /// <summary>Gets or sets the IBDB production, found in the record's source links.</summary>
    [YamlIgnore] public string? IbdbId { get; set; }

    /// <summary>Gets or sets where a production outside Broadway played, e.g. "Off-Broadway".</summary>
    [YamlIgnore] public string? Stage { get; set; }

    /// <summary>Gets or sets a value indicating whether the cast is already in the order the user wants.</summary>
    [YamlIgnore] public bool KeepCastOrder { get; set; }

    /// <summary>Gets or sets what the file name said about that production.</summary>
    [YamlIgnore] public ParsedName? StageName { get; set; }

    /// <summary>Gets or sets the production from the article's cast table, if one matched.</summary>
    [YamlIgnore] public StageProduction? Production { get; set; }
}

public sealed class DatesInfo
{
    [YamlMember(Alias = "opening")] public string? Opening { get; set; }

    [YamlMember(Alias = "closing")] public string? Closing { get; set; }
}

public sealed class CountsInfo
{
    [YamlMember(Alias = "performances")] public int? Performances { get; set; }
}

public sealed class VenuesInfo
{
    [YamlMember(Alias = "broadway")] public List<VenueInfo>? Broadway { get; set; }
}

public sealed class VenueInfo
{
    [YamlMember(Alias = "name")] public string? Name { get; set; }
}

public sealed class PeopleInfo
{
    [YamlMember(Alias = "cast")] public List<Credit>? Cast { get; set; }

    [YamlMember(Alias = "understudies")] public List<Credit>? Understudies { get; set; }

    [YamlMember(Alias = "swings")] public List<Credit>? Swings { get; set; }

    [YamlMember(Alias = "standbys")] public List<Credit>? Standbys { get; set; }

    [YamlMember(Alias = "replacements")] public List<Credit>? Replacements { get; set; }

    [YamlMember(Alias = "creative")] public List<Credit>? Creative { get; set; }

    [YamlMember(Alias = "producers")] public List<Credit>? Producers { get; set; }
}

/// <summary>A credit. Cast rows use "performer"; everything else uses "name".</summary>
public sealed class Credit
{
    [YamlMember(Alias = "performer")] public string? Performer { get; set; }

    [YamlMember(Alias = "name")] public string? Name { get; set; }

    [YamlMember(Alias = "character")] public string? Character { get; set; }

    [YamlMember(Alias = "role")] public string? Role { get; set; }

    [YamlIgnore] public string? Person => Performer ?? Name;
}

public sealed class WikipediaInfo
{
    [YamlMember(Alias = "title")] public string? Title { get; set; }

    [YamlMember(Alias = "pageid")] public long? PageId { get; set; }

    [YamlMember(Alias = "summary")] public string? Summary { get; set; }

    [YamlMember(Alias = "plot")] public string? Plot { get; set; }
}

public sealed class SynopsisInfo
{
    [YamlMember(Alias = "text")] public string? Text { get; set; }
}

public sealed class AwardInfo
{
    [YamlMember(Alias = "award")] public string? Award { get; set; }

    [YamlMember(Alias = "category")] public string? Category { get; set; }

    [YamlMember(Alias = "year")] public int? Year { get; set; }

    [YamlMember(Alias = "result")] public string? Result { get; set; }

    [YamlMember(Alias = "recipient")] public string? Recipient { get; set; }

    [YamlMember(Alias = "recipient_type")] public string? RecipientType { get; set; }
}
