# Broadway Database for Jellyfin

A metadata plugin that looks up Broadway shows for filmed productions (in Movies or TV Shows libraries) and cast recordings (albums).

It adds:

- **Cast and roles for that production.** The 1979 and 2005 *Sweeney Todd* get different casts. Replacements and understudies are optional.
- **Creative team:** director, composer, lyricist, book writer or playwright, choreographer and producers.
- **Description, opening date, theatre, type, revival and Tony tags.**
- **Artwork where it exists:** covers, backgrounds and logos.
- **Links** to IBDB, Open Broadway and Wikipedia.

## Install

Works with Jellyfin 12.x and 10.11.x (the 10.11 build is untested).

1. In Jellyfin, go to Dashboard > Plugins > Manage Repositories and add a repository with this address:

   ```
   https://raw.githubusercontent.com/Blake20039/BroadwayDatabase/main/manifest.json
   ```

2. Go back to Plugins, find **Broadway Database** and install it.
3. Restart Jellyfin.

Updates then show up in Jellyfin like any other plugin's.

To install by hand instead, download the zip for your Jellyfin version from [Releases](https://github.com/Blake20039/BroadwayDatabase/releases), unzip it into a new `Broadway Database` folder inside the server's `plugins` folder, and restart.

## Turn it on

Keep Broadway recordings in their own library. In a mixed library, a film such as *Chicago* (2002) can match the stage show.

1. Dashboard > Libraries > your Broadway library > Manage library.
2. Tick **Broadway Database** under metadata downloaders and image fetchers, for Movies, TV Shows or Albums. It is off until you tick it, and only affects that library.
3. Move Broadway Database to the top with the arrows. For shows that aren't on TMDB, untick TheMovieDb too: it can pick an unrelated film with a similar name.
4. Scan the library, or use Refresh metadata > Replace all metadata for existing items.

Wikimedia limits how fast artwork can be looked up, so the first scan of a large library can take a while. If artwork is very slow, enter an email or website under **Contact for Wikimedia** in the plugin's settings. It is sent only to Wikimedia sites.

## Examples

All found by the plugin from the file name alone. Scroll the rows sideways to see more, and click a picture for its source.

**Covers**

| [<img src="docs/examples/evita.jpg" alt="Evita (1979) Broadway poster" width="110">](https://digitalcollections.nypl.org/items/51d70470-5c53-013a-99eb-0242ac110002) | [<img src="docs/examples/the-odd-couple.jpg" alt="The Odd Couple (1965) Broadway poster" width="110">](https://digitalcollections.nypl.org/items/55c16c30-5782-013a-7c20-0242ac110002) | [<img src="docs/examples/porgy-and-bess.jpg" alt="Porgy and Bess (1942) Broadway poster" width="110">](https://digitalcollections.nypl.org/items/e2222e00-9f29-013d-49d5-0242ac110002) | [<img src="docs/examples/seesaw.jpg" alt="Seesaw (1973) Broadway poster" width="110">](https://digitalcollections.nypl.org/items/74be9c50-5791-013a-42db-0242ac110004) | [<img src="docs/examples/they-shall-not-die.jpg" alt="They Shall Not Die (1934) Broadway poster" width="110">](https://digitalcollections.nypl.org/items/b6d03620-2ef2-0133-a315-00505686a51c) | [<img src="docs/examples/show-boat-cover.jpg" alt="Show Boat (1932) sheet music cover" width="110">](https://commons.wikimedia.org/wiki/File:Show_Boat.jpg) | [<img src="docs/examples/anything-goes.jpg" alt="Anything Goes (1934) sheet music cover" width="110">](https://commons.wikimedia.org/wiki/File:Anything_Goes_original_1934_sheet_music.jpg) |
|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| `Evita (1979)`<br><sub>New&nbsp;York&nbsp;Public&nbsp;Library</sub> | `The Odd Couple (1965)`<br><sub>New&nbsp;York&nbsp;Public&nbsp;Library</sub> | `Porgy and Bess (1942)`<br><sub>New&nbsp;York&nbsp;Public&nbsp;Library</sub> | `Seesaw (1973)`<br><sub>New&nbsp;York&nbsp;Public&nbsp;Library</sub> | `They Shall Not Die (1934)`<br><sub>New&nbsp;York&nbsp;Public&nbsp;Library</sub> | `Show Boat (1932)`<br><sub>Wikipedia</sub> | `Anything Goes (1934)`<br><sub>Wikipedia</sub> |

New York Public Library posters need a [free key](#databases-it-searches).

**Backgrounds**, from Wikimedia Commons (resized here)

| [<img src="docs/examples/hamilton.jpg" alt="Hamilton (2015) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Lin-Manuel_Miranda_in_Hamilton.jpg) | [<img src="docs/examples/hadestown.jpg" alt="Hadestown (2019) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Stage_of_the_Walter_Kerr_Theatre_with_the_set_of_Hadestown.jpg) | [<img src="docs/examples/phantom.jpg" alt="The Phantom of the Opera (1988) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Phantom_of_the_Opera_Performance_on_Broadway.jpg) | [<img src="docs/examples/chicago.jpg" alt="Chicago (1996) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Chicago_(MdB).jpg) | [<img src="docs/examples/book-of-mormon.jpg" alt="The Book of Mormon (2011) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Book_of_Mormon_Stage_(32485200110).jpg) | [<img src="docs/examples/death-of-a-salesman.jpg" alt="Death of a Salesman (1949) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:MG_6765_(9479976846).jpg) | [<img src="docs/examples/oklahoma.jpg" alt="Oklahoma! (1943) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Oklahoma_8e07916v.jpg) | [<img src="docs/examples/our-town.jpg" alt="Our Town (1938) stage photo" width="170">](https://commons.wikimedia.org/wiki/File:Craven-Scott-Craven-Our-Town.jpg) |
|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| `Hamilton (2015)`<br><sub>Steve&nbsp;Jurvetson,&nbsp;[CC&nbsp;BY&nbsp;2.0](https://creativecommons.org/licenses/by/2.0/)</sub> | `Hadestown (2019)`<br><sub>Harp369,&nbsp;[CC&nbsp;BY&#8209;SA&nbsp;4.0](https://creativecommons.org/licenses/by-sa/4.0/)</sub> | `The Phantom of the Opera (1988)`<br><sub>Rickmouser45,&nbsp;[CC&nbsp;BY&#8209;SA&nbsp;4.0](https://creativecommons.org/licenses/by-sa/4.0/)</sub> | `Chicago (1996)`<br><sub>Jef&nbsp;Kratochvil,&nbsp;[CC&nbsp;BY&#8209;SA&nbsp;3.0&nbsp;CZ](https://creativecommons.org/licenses/by-sa/3.0/cz/deed.en)</sub> | `The Book of Mormon (2011)`<br><sub>daryl_mitchell,&nbsp;[CC&nbsp;BY&#8209;SA&nbsp;2.0](https://creativecommons.org/licenses/by-sa/2.0/)</sub> | `Death of a Salesman (1949)`<br><sub>SarahSierszyn,&nbsp;[CC&nbsp;BY&nbsp;2.0](https://creativecommons.org/licenses/by/2.0/)</sub> | `Oklahoma! (1943)`<br><sub>Public&nbsp;domain</sub> | `Our Town (1938)`<br><sub>Vandamm&nbsp;Studio,&nbsp;Public&nbsp;domain</sub> |

**Logos**, found through Wikidata

[<img src="docs/examples/wicked-logo.jpg" alt="Wicked logo" width="170">](https://commons.wikimedia.org/wiki/File:Wicked.png)

**Newer shows.** Their posters are copyrighted, so these are links instead of pictures:

| File name | Cover it finds | From |
|---|---|---|
| `Hamilton (2015)` | [Broadway poster](https://en.wikipedia.org/wiki/File:Hamilton-poster.jpg) | Wikipedia |
| `Hadestown (2019)` | [Broadway poster](https://en.wikipedia.org/wiki/File:Hadestown_musical_poster.png) | Wikipedia |
| `Into the Woods (2022)` | [That revival's own poster](https://en.wikipedia.org/wiki/File:Into_the_Woods_Broadway_2022.jpg) | Wikipedia |
| `Little Shop of Horrors - Off-Broadway Revival - October, 2021` | [That revival's own cast album](https://musicbrainz.org/release/27aefc9e-4161-4b0b-916c-ae657eb335d4) | MusicBrainz and Cover Art Archive |

**Casts**

The name also decides whose cast you get:

| File name | Cast it adds |
|---|---|
| `Sweeney Todd (1979).mkv` | Len Cariou as Sweeney Todd, Angela Lansbury as Mrs. Lovett |
| `Sweeney Todd (2005).mkv` | Michael Cerveris as Sweeney Todd, Patti LuPone as Mrs. Lovett |
| `Sweeney Todd (2023).mkv` | Josh Groban as Sweeney Todd, Annaleigh Ashford as Mrs. Lovett |
| `Little Shop of Horrors - Off-Broadway Revival - October, 2021.mkv` | Jeremy Jordan as Seymour |

See [Naming](#naming) for more.

## Naming

Put a year in the name: `Company (2006).mkv`. The plugin picks the production that opened that year, or else the latest one before it, so `Into the Woods (1991)` finds the 1987 production. With no year it picks the longest run.

In a TV Shows library, the show's folder gets the Broadway details: `Company (2006)/Season 01/Company S01E01.mkv`. Broadway has no information about individual episodes.

Albums match only if the name says they are cast recordings, such as `Hamilton (Original Broadway Cast Recording)`. Film soundtracks are skipped.

Productions outside Broadway aren't in the dataset. Say in the name what kind it is, or where it played, and the plugin uses Wikipedia for the description, artwork and cast.

| Kind | Example name |
|---|---|
| Off-Broadway | `Little Shop of Horrors - Off-Broadway Revival - October, 2021` |
| West End or London | `Heathers - West End - 2022` |
| Tour | `Wicked - UK Tour - 2013` |
| Concert | `Company - New York Philharmonic Concert - 2011` |
| City or theatre | `Wicked - Chicago - 2005`, `Company - Kennedy Center - 2002` |

A city or theatre counts only if the show's Wikipedia article lists that production. Otherwise the plugin looks for a Broadway one as usual.

- **Cast** comes from the article's cast table, for a production that opened in the year you give or up to two years before. It is the opening cast; the description names later performers, because a recording made later in the run can differ. If no production fits, the cast stays blank.
- **Covers** use that production's own poster or cast album if there is one, and the show's general cover if not.

If it picks wrong, use Identify. You can search by title or paste an address from ibdb.com or the Open Broadway site into the matching ID box.

## Cast files

For a show no source covers, or to correct a cast, put a text file beside the video:

- `cast.txt` if the show has its own folder with one video in it, or
- `<video name>.cast.txt`, such as `Our Town (2015).cast.txt` for `Our Town (2015).mkv`.

For a TV show or album, put `cast.txt` in its folder. Write one line per person, as `Role: Person` or `Person as Role`:

```
Seymour: Jeremy Jordan
Audrey: Tammy Blanchard
Christian Borle as Orin Scrivello
Director: Michael Mayer
```

These lines are optional: `Title:`, `Year:`, `Kind:` (such as Regional), `Theatre:`, `Description:`, `Director:`, `Music:`, `Lyrics:`, `Book:`, `Choreographer:` and `Producer:`. Lines starting with `#` are ignored.

A cast in the file replaces the one found online. Anything you leave out still comes from the usual sources. For a show already in the library, use Refresh metadata > Replace all metadata after adding or changing the file.

## Limits

- The dataset covers productions from December 1927 on. Older and lesser-known shows can have gaps.
- IBDB blocks automated access, so the plugin doesn't read it. IBDB links come from the Open Broadway Dataset, and not every show has one.
- Covers from Wikipedia are small, around 260 x 390. Cast album covers are square. Few shows have a logo. For shows that are on TMDB, Jellyfin's own TMDB plugin often has better artwork.
- Artwork and most descriptions are about the show in general, so revivals often share them.
- Jellyfin replaces an album's people with its track artists, so album cast is listed in the description.

## Build

Needs the .NET 10 SDK.

```powershell
dotnet test Jellyfin.Plugin.Broadway.Tests
.\build.ps1
```

To release, push a tag such as `v1.0.1`. GitHub Actions builds it, publishes the release and updates `manifest.json`.

## Databases it searches

| Source | Used for |
|---|---|
| [Open Broadway Dataset](https://peva3.github.io/open-broadway-dataset/) | Broadway shows and revivals: cast, creative team, dates, theatres and Tony wins |
| [Wikipedia](https://en.wikipedia.org/) | Descriptions, posters (including its [Off-Broadway poster collection](https://en.wikipedia.org/wiki/Category:Posters_from_Off-Broadway_shows)), and the cast of off-Broadway, West End, tour, concert and city productions |
| [Wikidata](https://www.wikidata.org/) | Finding a show's logo and main photo |
| [Wikimedia Commons](https://commons.wikimedia.org/) | Background photos and logos |
| [MusicBrainz](https://musicbrainz.org/) | Finding the cast album of a specific production |
| [Cover Art Archive](https://coverartarchive.org/) | That album's cover |
| [New York Public Library](https://digitalcollections.nypl.org/) | Public domain posters for some shows from before 1990. Off until you add your own [free key](https://api.repo.nypl.org/sign_up) in the plugin's settings |

Your own [cast files](#cast-files) are read too. IBDB is linked but not searched, because it blocks automated access.

Wikipedia text is CC BY-SA 4.0. Posters and album covers are usually copyrighted, so keep them to personal use.

## License

[GPL-3.0](LICENSE), like Jellyfin. This project is not affiliated with Jellyfin, IBDB, the Broadway League or the Open Broadway Dataset.
