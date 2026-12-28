using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Jellyfin.Plugin.Broadway.Providers;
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
    [InlineData("Little Shop of Horrors - Off-Broadway Revival - October, 2021", "Off-Broadway", 2021, "Little Shop of Horrors")]
    [InlineData("Little Shop of Horrors (Off-Broadway, 2021)", "Off-Broadway", 2021, "Little Shop of Horrors")]
    [InlineData("Heathers - West End - 2022", "West End", 2022, "Heathers")]
    [InlineData("Wicked - UK Tour - 2019", "Tour", 2019, "Wicked")]
    [InlineData("Hamilton - Broadway - June, 2016", null, 2016, "Hamilton")]
    [InlineData("Rent (Original Motion Picture Soundtrack)", null, null, "Rent")]
    [InlineData("Hamilton", null, null, "Hamilton")]
    public void RecognisesProductionsOutsideBroadway(string name, string? stage, int? year, string title)
    {
        var parsed = TitleMatcher.Parse(name);
        Assert.Equal((stage, year), (parsed.Stage, parsed.Year));
        Assert.Contains(title, parsed.Titles);
    }

    [Theory]
    [InlineData("Little Shop of Horrors is a horror comedy rock musical with music by Alan Menken.", "musical")]
    [InlineData("Our Town is a three-act play written by Thornton Wilder.", "play")]
    [InlineData("Little Shop of Horrors is a 1986 American horror comedy musical film directed by Frank Oz.", null)]
    [InlineData("Heathers may refer to: a musical", null)]
    [InlineData("Alexander Hamilton was an American statesman.", null)]
    public void AcceptsOnlyStageArticles(string summary, string? expected) => Assert.Equal(expected, ArtworkClient.StageType(summary));

    private const string CastArticle = """
        <table class="wikitable"><tbody><tr><th rowspan="2">Character</th><th>Off-Broadway</th><th>West End</th><th>Off-West End</th><th>First US tour</th><th>UK tour</th><th>Off-Broadway revival</th></tr>
        <tr><th>1982</th><th colspan="2">1983</th><th>1984</th><th>2017</th><th>2019</th></tr>
        <tr><th>Seymour<sup>[1]</sup></th><td>Lee Wilkof</td><td colspan="2">Barry James</td><td>N/A</td><td>Ann One<br>Bo Two</td><td>Jonathan Groff</td></tr>
        <tr><th>Audrey</th><td rowspan="2">Ellen Greene</td><td>Cy Three</td><td>Di Four</td><td>Ed Five/Flo Six</td><td>Gil Seven, Jr.</td><td>Tammy Blanchard <small>(as Audrey)</small></td></tr>
        <tr><th>Audrey II</th><td>Hal Eight</td><td>Ivy Nine</td><td>—</td><td>Jo Ten</td><td>Kingsley Leggs</td></tr></tbody></table>
        <p>It closed in 2020. It reopened on September 21, 2021, with Jeremy Jordan as Seymour; others returned. Gideon Glick as Seymour left in 2020.</p><h3>Notable replacements</h3><p><b>Off-Broadway (1982–87)</b></p><ul><li>Seymour: Old Name</li></ul><p><b>Off-Broadway (2019– )</b></p><ul><li>Seymour: Gideon Glick, Jeremy Jordan</li></ul><h2>Next</h2>
        """;

    [Theory]
    [InlineData("Show - Off-Broadway Revival - October, 2021", 2019, "Jeremy Jordan|Tammy Blanchard|Kingsley Leggs")]
    [InlineData("Show - Off-Broadway - 2019", 2019, "Jonathan Groff|Tammy Blanchard|Kingsley Leggs")]
    [InlineData("Show - Off-Broadway - 1982", 1982, "Lee Wilkof|Ellen Greene|Ellen Greene")]
    [InlineData("Show - West End - 1984", 1983, "Barry James|Cy Three|Hal Eight")]
    [InlineData("Show - Off-West End - 1983", 1983, "Barry James|Di Four|Ivy Nine")]
    [InlineData("Show - UK Tour - 2018", 2017, "Ann One|Bo Two|Gil Seven, Jr.|Jo Ten")]
    [InlineData("Show - US Tour - 1984", 1984, "Ed Five|Flo Six")]
    [InlineData("Show - UK Tour - 2024", null, null)]
    [InlineData("Show - US Tour - 2018", null, null)]
    [InlineData("Show - Off-Broadway", null, null)]
    [InlineData("Show - Off-Broadway Revival", 2019, "Jonathan Groff|Tammy Blanchard|Kingsley Leggs")]
    public void ReadsTheCastOfTheRightProduction(string name, int? year, string? cast)
    {
        var found = CastTables.Find(CastArticle, TitleMatcher.Parse(name));
        Assert.Equal(year, found?.Year);
        Assert.Equal(cast, found is null ? null : string.Join('|', found.Cast.Select(c => c.Performer)));
    }

    [Theory]
    [InlineData("Wicked - Chicago - 2005", "Chicago", "chicago", 2005, "Wicked")]
    [InlineData("Wicked (Chicago, 2005)", "Chicago", "chicago", 2005, "Wicked")]
    [InlineData("Assassins - Encores! - July, 2017", "Concert", "encores", 2017, "Assassins")]
    [InlineData("Company - New York Philharmonic Concert - 2011", "Concert", "new york philharmonic concert", 2011, "Company")]
    [InlineData("Company (Concert) (2011)", "Concert", "concert", 2011, "Company")]
    [InlineData("Wicked - Pre-Broadway Tryout San Francisco - 2003", "Regional", "san francisco", 2003, "Wicked")]
    [InlineData("Show - Regional - 2015", "Regional", "", 2015, "Show")]
    public void ReadsPlacesAndEvents(string name, string stage, string place, int year, string title)
    {
        var parsed = TitleMatcher.ParsePlace(name)!;
        Assert.Equal((stage, place, (int?)year), (parsed.Stage, parsed.Place, parsed.Year));
        Assert.Contains(title, parsed.Titles);
    }

    [Theory]
    [InlineData("Chicago")]
    [InlineData("Chicago (2002)")]
    [InlineData("Company (2006) [1080p]")]
    [InlineData("Hamilton - Live - 2020")]
    [InlineData("Hamilton - New Cast - 2020")]
    [InlineData("Company - Broadway Revival - 2006")]
    [InlineData("Hamilton (Original Broadway Cast Recording)")]
    [InlineData("Heathers - West End - 2022")]
    [InlineData("Rent (Original Motion Picture Soundtrack)")]
    public void LeavesOtherNamesToNormalMatching(string name) => Assert.Null(TitleMatcher.ParsePlace(name));

    [Theory]
    [InlineData("Off-Broadway Revival Encores! 2017", "Assassins - Encores - 2017", true)]
    [InlineData("New York Philharmonic concert 2011", "Company - Concert - 2011", true)]
    [InlineData("New York Philharmonic concert 2011", "Company - Kennedy Center - 2011", false)]
    [InlineData("San Francisco 2003", "Wicked - San Francisco - 2003", true)]
    [InlineData("Broadway 2003", "Wicked - 1080p Rip - 2003", false)]
    [InlineData("Broadway 2003", "Wicked - Regional - 2003", false)]
    public void MatchesPlacesToColumns(string label, string name, bool expected) => Assert.Equal(expected, CastTables.Fits(label, TitleMatcher.ParsePlace(name)!));

    [Theory]
    [InlineData("Off-Broadway", "Hedwig original art.jpg")]
    [InlineData(null, "Lead.webp")]
    public void UsesWikipediaPosterCategories(string? stage, string first)
    {
        ArtFile[] files =
        [
            new("Lead.webp", "u/Lead.webp", "u/Lead.webp", 260, 390, "image/webp"),
            new("Hedwig original art.jpg", "u/Hedwig original art.jpg", "s", 251, 395, "image/jpeg") { Categories = ["Category:Posters from Off-Broadway shows"] },
            new("Unrelated.jpg", "u/Unrelated.jpg", "s", 300, 400, "image/jpeg"),
            new("Film.jpg", "u/Film.jpg", "s", 300, 400, "image/jpeg") { Categories = ["Category:Posters from the United States"] }
        ];
        var covers = ArtworkClient.Covers(files, "Lead.webp", new ShowRecord { Title = "Hedwig and the Angry Inch", Stage = stage }, false).Select(c => c.Url).ToList();
        Assert.Equal("u/" + first, covers[0]);
        Assert.Equal(2, covers.Count);
    }

    [Theory]
    [InlineData("Evita", "a:broadway")]
    [InlineData("My Fair Lady", "d:mark hellinger,e:st james")]
    [InlineData("Redhead", "f:")]
    [InlineData("Raisin", "g:46th street")]
    [InlineData("Lady", "")]
    [InlineData("Follies", "")]
    public void PicksLibraryPostersOfTheShow(string title, string expected)
    {
        const string Json = """
            {"nyplAPI":{"response":{"result":[
            {"uuid":"a","title":"Poster for the stage production Evita at the Broadway Theatre"},
            {"uuid":"b","title":"Poster for the stage production Evita at the Broadway Theatre"},
            {"uuid":"c","title":"Evita Peron"},
            {"uuid":"d","title":"Poster for the stage production My Fair Lady at the Mark Hellinger Theatre"},
            {"uuid":"e","title":"Poster for the stage production My Fair Lady [20th anniversary] at the St. James Theatre"},
            {"uuid":"f","title":"Poster for the Broadway stage production Redhead."},
            {"uuid":"g","title":"Poster for the musical Raisin at the 46th Street Theatre"},
            {"uuid":"h","title":"Poster for the stage revue Greenwich Village Follies 1921."}]}}}
            """;
        using var document = System.Text.Json.JsonDocument.Parse(Json);
        Assert.Equal(expected, string.Join(',', NyplClient.Read(document.RootElement, title).Select(p => $"{p.Id}:{p.Theatre}")));
        using var empty = System.Text.Json.JsonDocument.Parse("""{"nyplAPI":{"response":{"numResults":"0"}}}""");
        Assert.Empty(NyplClient.Read(empty.RootElement, title));
    }

    [Fact]
    public void UsesTheFrontOfALibraryPoster()
    {
        const string Json = """
            {"nyplAPI":{"response":{"sibling_captures":{"capture":[
            {"orderInSequence":{"$":"2"},"imageLinks":{"imageLink":[{"$":"http://images.nypl.org/index.php?id=2&t=w"}]}},
            {"orderInSequence":{"$":"1"},"imageLinks":{"imageLink":[{"$":"http://images.nypl.org/index.php?id=1&t=w"},{"$":"http://images.nypl.org/index.php?id=1&t=r"}]}}]}}}}
            """;
        using var document = System.Text.Json.JsonDocument.Parse(Json);
        Assert.Equal("https://images.nypl.org/index.php?id=1&t=w", NyplClient.Front(document.RootElement));
        using var other = System.Text.Json.JsonDocument.Parse(Json.Replace("images.nypl.org", "example.com", StringComparison.Ordinal));
        Assert.Null(NyplClient.Front(other.RootElement));
    }

    [Theory]
    [InlineData(false, true, "own,wiki")]
    [InlineData(true, true, "wiki,own")]
    [InlineData(false, false, "own,other")]
    public void PlacesLibraryPosters(bool album, bool hasCover, string expected)
    {
        var show = new ShowRecord { Venues = new VenuesInfo { Broadway = [new VenueInfo { Name = "Helen Hayes Theatre" }] } };
        RemoteImageInfo[] images = hasCover ? [new RemoteImageInfo { Type = ImageType.Primary, Url = "wiki" }] : [];
        var posters = new[] { new LibraryPoster("other", "booth"), new LibraryPoster("own", "helen hayes") };
        Assert.Equal(expected, string.Join(',', BroadwayImageProvider.AddPosters(images, posters, show, album).Select(i => i.Url)));
    }

    [Theory]
    [InlineData(" abcdefghijklmn ", "abcdefghijklmn")]
    [InlineData("Token token=\"abcdefghijklmn\"", "abcdefghijklmn")]
    [InlineData("", "")]
    [InlineData("bad key\r\nX: y", "")]
    public void CleansTheLibraryKey(string entered, string expected) => Assert.Equal(expected, NyplClient.CleanKey(entered));

    [Fact]
    public void ReadsACastFile()
    {
        var file = CastFile.Parse("""
            # My notes
            Title: Our Show
            Year: 2015
            Kind: Regional
            Theatre: Town Hall
            Description: A small show
            about a big town.

            Book and lyrics: Ann One & Bo Two
            Directed by: Cy Three
            Producers: Di Four, Ed Five

            Hero: Flo Six, Jr.
            Gil Seven as Villain
            Hal Eight - Doctor: The First
            Ivy Nine
            """);
        Assert.Equal(("Our Show", 2015, "Regional", "Town Hall", "A small show about a big town."), (file.Title, file.Year, file.Kind, file.Theatre, file.Description));
        Assert.Equal(["Flo Six, Jr.|Hero", "Gil Seven|Villain", "Hal Eight|Doctor: The First", "Ivy Nine|"], file.Cast.Select(c => $"{c.Performer}|{c.Character}"));

        var show = new ShowRecord { Title = "x", Stage = string.Empty };
        file.ApplyTo(show);
        var people = ShowMapper.People(show, new PluginConfiguration());
        Assert.Equal(["Flo Six, Jr.", "Gil Seven", "Hal Eight", "Ivy Nine"], people.Where(p => p.Type == PersonKind.Actor).Select(p => p.Name));
        Assert.Equal(["Ann One", "Bo Two"], people.Where(p => p.Type == PersonKind.Writer).Select(p => p.Name));
        Assert.Equal(["Ann One", "Bo Two"], people.Where(p => p.Type == PersonKind.Lyricist).Select(p => p.Name));
        Assert.Equal("Cy Three", people.Single(p => p.Type == PersonKind.Director).Name);
        Assert.Equal(2, people.Count(p => p.Type == PersonKind.Producer));
    }

    [Fact]
    public void ALabelEndsTheDescription()
    {
        var file = CastFile.Parse("Description: A tiny show.\nIt runs an hour.\nDirector: Cy Three\nHero: Flo Six");
        Assert.Equal("A tiny show. It runs an hour.", file.Description);
        Assert.Equal("Cy Three", file.Creative.Single().Name);
        Assert.Equal("Flo Six", file.Cast.Single().Performer);
    }

    [Theory]
    [InlineData("Our Town (2015)", "Our Town", 2015)]
    [InlineData("1776", "1776", null)]
    [InlineData("(1984)", "(1984)", null)]
    public void SplitsTheYearOffATitle(string name, string title, int? year) => Assert.Equal((title, year), TitleMatcher.SplitYear(name));

    [Fact]
    public void CastFileKeepsWhatItLeavesOut()
    {
        var show = new ShowRecord
        {
            Title = "Company",
            People = new PeopleInfo
            {
                Cast = [new Credit { Performer = "Old Star", Character = "Robert" }],
                Creative = [new Credit { Name = "Same Person", Role = "director, choreographer" }, new Credit { Name = "Music Maker", Role = "composer" }]
            }
        };
        CastFile.Parse("Director: New Director\nRobert: New Star").ApplyTo(show);
        var people = ShowMapper.People(show, new PluginConfiguration());
        Assert.Equal(
            ["New Star:Robert", "New Director:Director", "Same Person:Choreographer", "Music Maker:Composer"],
            people.Select(p => $"{p.Name}:{p.Role}"));
        Assert.Equal("Company", show.Title);
    }

    [Fact]
    public void FindsOnlyTheRightCastFile()
    {
        var folder = Directory.CreateTempSubdirectory("cast").FullName;
        try
        {
            var video = Path.Combine(folder, "Show (2015).mkv");
            File.WriteAllText(video, string.Empty);
            Assert.Null(CastFile.Find(video));
            File.WriteAllText(Path.Combine(folder, "cast.txt"), "A as B");
            Assert.EndsWith("cast.txt", CastFile.Find(video), StringComparison.Ordinal);
            Assert.EndsWith("cast.txt", CastFile.Find(folder), StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(folder, "Other.mkv"), string.Empty);
            Assert.Null(CastFile.Find(video));
            File.WriteAllText(Path.Combine(folder, "Show (2015).cast.txt.txt"), "A as B");
            Assert.EndsWith("Show (2015).cast.txt.txt", CastFile.Find(video), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("Natalie Paris", "Natalie Paris")]
    [InlineData("N/A", "")]
    [InlineData("Not present", "")]
    [InlineData("Norbert Leo Butz / Cutter Moss", "Norbert Leo Butz|Cutter Moss")]
    public void KeepsRealNames(string cell, string expected) => Assert.Equal(expected, string.Join('|', CastTables.People(cell)));

    [Fact]
    public void NamesLaterPerformersOfThatProductionOnly()
    {
        var found = CastTables.Find(CastArticle, TitleMatcher.Parse("Show - Off-Broadway - 2021"))!;
        Assert.Equal(["Seymour: Gideon Glick, Jeremy Jordan"], found.Later);
    }

    [Theory]
    [InlineData("Assassins - Off-Broadway - 2021", 2021, "b")]
    [InlineData("Assassins - Off-Broadway - 1990", 1990, "c")]
    [InlineData("Assassins - West End - 2021", 2021, "")]
    public void PicksTheCastAlbumOfTheRightProduction(string name, int year, string expected)
    {
        const string Json = """
            {"releases":[{"id":"a","title":"Assassins (2004 Broadway cast)","date":"2004-08-03"},{"id":"b","title":"Assassins (2022 off-Broadway cast)","date":"2022-03-18"},
            {"id":"c","title":"Assassins","disambiguation":"1990 original off-Broadway cast","date":"1991"},{"id":"d","title":"Other Assassins (2022 off-Broadway cast)"}]}
            """;
        using var search = System.Text.Json.JsonDocument.Parse(Json);
        Assert.Equal(expected, string.Join('|', AlbumCoverClient.Matches(search.RootElement, "Assassins", TitleMatcher.Parse(name), year)));
    }

    [Fact]
    public void KeepsStageProductionsAfterTheTitleIsCleaned()
    {
        var info = new MediaBrowser.Controller.Providers.MovieInfo { Name = "Little Shop of Horrors", Path = "/media/Little Shop of Horrors - Off-Broadway Revival - October, 2021.mkv" };
        Assert.Equal("Off-Broadway", BroadwayClient.StageName(info)?.Stage);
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
