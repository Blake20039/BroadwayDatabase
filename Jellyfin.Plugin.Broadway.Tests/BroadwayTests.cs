using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Broadway.Configuration;
using Jellyfin.Plugin.Broadway.Data;
using Xunit;

namespace Jellyfin.Plugin.Broadway.Tests;

public class BroadwayTests
{
    private static readonly ShowSummary[] _shows =
    [
        Show("company-1970", "Company", 1970, 705),
        Show("company-1995", "Company", 1995, 60, true),
        Show("company-2006", "Company", 2006, 246, true),
        Show("company-2021", "Company", 2021, 300, true),
        Show("hamilton-2015", "Hamilton", 2015, 0),
        Show("sweeney-todd-1979", "Sweeney Todd", 1979, 557),
        Show("sweeney-todd-2005", "Sweeney Todd", 2005, 349, true),
        Show("newsies-2012", "Newsies The Musical", 2012, 1004),
        Show("beautiful-2014", "Beautiful: The Carole King Musical", 2014, 2416),
        Show("a-broadway-musical-1978", "A Broadway Musical", 1978, 1),
        Show("1776-1969", "1776", 1969, 1217),
        Show("1776-1997", "1776", 1997, 333, true),
        Show("bullets-over-broadway-2014", "Bullets Over Broadway", 2014, 156),
        Show("a-chorus-line-1975", "A Chorus Line", 1975, 6137),
        Show("les-miserables-1987", "Les Misérables", 1987, 6680)
    ];

    [Theory]
    [InlineData("Hamilton", 2020, "hamilton-2015")]
    [InlineData("Company", 2007, "company-2006")]
    [InlineData("Company", null, "company-1970")]
    [InlineData("Company (2006 Broadway Revival Cast)", null, "company-2006")]
    [InlineData("Company (Original Broadway Cast Recording)", 1998, "company-1970")]
    [InlineData("Sweeney Todd: The Demon Barber of Fleet Street", 1982, "sweeney-todd-1979")]
    [InlineData("Newsies: The Broadway Musical!", 2017, "newsies-2012")]
    [InlineData("Newsies", 2017, "newsies-2012")]
    [InlineData("Newsies the Musical", null, "newsies-2012")]
    [InlineData("Beautiful", null, "beautiful-2014")]
    [InlineData("A Broadway Musical", null, "a-broadway-musical-1978")]
    [InlineData("1776", null, "1776-1969")]
    [InlineData("1776", 1997, "1776-1997")]
    [InlineData("Bullets Over Broadway", null, "bullets-over-broadway-2014")]
    [InlineData("Bullets Over Broadway (Original Broadway Cast Recording)", 2014, "bullets-over-broadway-2014")]
    [InlineData("Chorus Line", null, "a-chorus-line-1975")]
    [InlineData("Les Miserables", null, "les-miserables-1987")]
    [InlineData("Hamilton", 1931, null)]
    [InlineData("Not A Show", 2015, null)]
    public void PicksTheRightProduction(string name, int? year, string? expected) =>
        Assert.Equal(expected, TitleMatcher.Best(_shows, TitleMatcher.Parse(name), year)?.Slug);

    [Theory]
    [InlineData("Hamilton (Original Broadway Cast Recording)", true, false)]
    [InlineData("Rent (Original Motion Picture Soundtrack)", false, true)]
    [InlineData("Hamilton (Original London Cast)", true, true)]
    [InlineData("Rent (Original Off-Broadway Cast)", false, true)]
    [InlineData("Abbey Road", false, false)]
    public void RecognisesBroadwayAlbums(string name, bool broadway, bool elsewhere)
    {
        var parsed = TitleMatcher.Parse(name);
        Assert.Equal((broadway, elsewhere), (parsed.Broadway, parsed.NotBroadway));
    }

    [Theory]
    [InlineData("https://www.ibdb.com/broadway-production/hamilton-499521", "hamilton-499521")]
    [InlineData("https://peva3.github.io/open-broadway-dataset/shows/hamilton-2015.html", "hamilton-2015")]
    [InlineData("hamilton-2015", "hamilton-2015")]
    [InlineData("..", null)]
    [InlineData("", null)]
    public void ReadsPastedIds(string input, string? expected) => Assert.Equal(expected, ShowIds.Clean(input));

    [Theory]
    [InlineData("", "JellyfinBroadwayPlugin/1.0")]
    [InlineData(" me@example.org ", "JellyfinBroadwayPlugin/1.0 (me@example.org)")]
    [InlineData("https://example.org/(x)\r\nEvil: 1", "JellyfinBroadwayPlugin/1.0 (https://example.org/xEvil:1)")]
    public void SendsContactToWikimedia(string contact, string expected) =>
        Assert.Equal(expected, ArtworkClient.CreateRequest("https://example.org", ArtworkClient.CleanContact(contact)).Headers.UserAgent.ToString());

    [Fact]
    public void MapsCastAndDescription()
    {
        var show = BroadwayClient.ParseRecord(Record);
        var people = ShowMapper.People(show, new PluginConfiguration());

        Assert.Equal(["Zoe Nominee", "Pat Lead", "Sam Chorus", "Kim-Lee Mystery"], people.Where(p => p.Type == PersonKind.Actor).Select(p => p.Name));
        Assert.Equal("Hero / Villain", people[1].Role);
        Assert.Equal("Kim-Lee Mystery", Assert.Single(people, p => p.Type == PersonKind.Director).Name);
        Assert.Equal("test-show-123", show.IbdbId);

        Assert.Equal("Cast: Zoe Nominee (Zany), Pat Lead (Hero / Villain), Sam Chorus (Ensemble), Kim-Lee Mystery.", ShowMapper.CastText(show, new PluginConfiguration()));

        var overview = ShowMapper.Overview(show, new PluginConfiguration());
        Assert.StartsWith("First sentence.\n\n", overview, StringComparison.Ordinal);
        Assert.Contains("revival opened May 1, 2001 at the Test Theatre", overview, StringComparison.Ordinal);
        Assert.Contains("won 1 Tony Award.", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplacementsAreOptionalAndLabelled()
    {
        var people = ShowMapper.People(BroadwayClient.ParseRecord(Record), new PluginConfiguration { IncludeReplacements = true });
        Assert.Equal("Hero (replacement)", people.Single(p => p.Name == "New Lead").Role);
    }

    private static ShowSummary Show(string slug, string title, int year, int performances, bool revival = false) =>
        new() { Slug = slug, Title = title, Year = year, Performances = performances, IsRevival = revival };

    private const string Record = """
        ---
        title: "Test Show"
        slug: "test-show-2001"
        show_type: "musical"
        is_revival: true
        unknown_field: [1, 2]
        dates:
          opening: "2001-05-01"
          closing: null
        venues:
          broadway:
            - name: "Test Theatre"
        people:
          cast:
            - character: "Unnamed role"
              performer: "Kim Lee Mystery"
            - character: "Ensemble"
              performer: "Sam Chorus"
            - character: "Hero"
              performer: "Pat Lead"
            - character: "Villain; Hero"
              performer: "Pat Lead"
            - character: "Zany"
              performer: "Zoe Nominee"
          replacements:
            - role: "Replacement Performer"
              name: "New Lead"
              character: "Hero"
          creative:
            - role: "Director"
              name: "Kim-Lee Mystery"
            - role: "directed by"
              name: "Kim-Lee Mystery"
            - role: "Assistant Director"
              name: "Someone Else"
        wikipedia:
          pageid: 1
          summary: "First sentence. A tour of the U.S. and then …"
        awards:
          - award: "tony"
            year: 2001
            category: "Revival"
            result: "won"
          - award: "tony"
            year: 2001
            category: "Revival"
            result: "won"
          - award: "tony"
            year: 2001
            category: "Actress"
            result: "nominated"
            recipient: "Zoe Nominee"
            recipient_type: "person"
          - award: "drama-desk"
            year: 2001
            category: "Ensemble"
            result: "won"
            recipient: "Sam Chorus"
            recipient_type: "person"
        ---

        # Test Show

        - `ibdb-wayback` — [IBDB production page, archived](https://www.ibdb.com/broadway-production/test-show-123): credits.
        """;
}
