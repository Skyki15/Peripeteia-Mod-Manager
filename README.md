# Peripeteia Mod Manager

A program for Windows and Linux that installs and updates mods for Peripeteia. The mods stay on ModDB: their pages open inside the manager, you click the download button there, and the manager puts the files where they belong.

- Shows which of your mods are outdated, and which ones haven't been tested with the newest game update yet.
- Recognizes Peripeteia mods by their files and installs any of them, whoever made it. It asks when a mod seems to be for another game.
- Installs .zip, .7z and .rar files, from ModDB or by drag and drop. Your settings and your own files stay. If something goes wrong half way, everything is put back.
- Keeps your newer mods when a file with several mods brings older ones, and installs the rest.
- Switches mods on and off, and removes them into the Recycle Bin.
- Shows the mods' icons and summaries from ModDB and opens their pages. It finds all of that by itself.
- Installs skins for Marie's Wardrobe and lists them in their own section.
- Installs BepInEx if it's missing, and starts the game.
- Speaks English, German, French, Spanish, Italian, Brazilian Portuguese, Polish, Russian, Ukrainian, Japanese, Korean and Simplified Chinese. The flag at the top right changes the language.
- Nobody depends on it: mods installed by hand work the same and show up in the manager too.

## Install

Unpack the zip into a folder of its own and start `PeripeteiaModManager.exe`. It needs Windows 10 or 11, nothing else. On Linux it runs in Wine, for example with Lutris. There ModDB opens in your own browser, and the manager waits for the file in your downloads folder. See [README.txt](README.txt) for the guide.

## The mod list

A mod doesn't have to be in any list. The manager installs every Peripeteia mod, and finds its icon, its summary and its page on ModDB by itself.

[modlist.json](modlist.json) only adds a mod's newest version, so that the manager can tell when yours is outdated, a shorter sentence that can be translated, and a line under "More mods on ModDB" for players who don't have the mod yet. The manager reads the list from this repository at every start, so a change here reaches everyone at once.

**To add your mod**, change the list and open a pull request, or open an issue with this information:

| Field | Meaning |
|---|---|
| `name`, `author` | As on ModDB |
| `guid` | The first text in the mod's `[BepInPlugin(guid, name, version)]` line. The manager recognizes the mod by it |
| `version` | The newest version on ModDB, the same as in the `[BepInPlugin]` line of that download |
| `worksWith` | The newest game update you tested the mod with |
| `about` | Optional: one short sentence for the list. Without it the manager shows the summary from ModDB |
| `page` | The mod's page on moddb.com |
| `picture` | Optional, the manager finds the icons on ModDB by itself (see below). This address is only for an older addon that it hasn't seen there yet: right-click the icon in ModDB's list of addons and copy the image's address |
| `md5` | Optional: the "MD5 Hash" on the ModDB page. The manager then asks before it installs a different file with the same version |

**Skins for Marie's Wardrobe** don't need to be in the list. The manager recognizes them by the `skin.txt` in their folder, however the zip is packed.

**When a mod gets a new version**, upload it to ModDB first, then change `version` here and set `updated` at the top to today.

**When the game gets a new update**, put its name into `gameUpdate`. Every mod with another `worksWith` then shows "Not tested with the ... update of the game yet", until its `worksWith` is changed too.

`managerVersion` and `managerPage` tell players about a new version of the manager itself.

## How it recognizes a mod

A mod is a DLL with a `[BepInPlugin]` line. It's one for Peripeteia when

- BepInEx can load it there: its class is made from `BepInEx.Unity.IL2CPP.BasePlugin`, and if it has `[BepInProcess]` lines, one of them names Peripeteia,
- and the game has most of the classes from `Assembly-CSharp` that it uses. The manager looks that up in the list of classes that BepInEx makes when the game starts with it for the first time.

The manager installs such a mod, whoever made it. The zip can have a `BepInEx` folder, a `plugins` folder or just the mod's own files. Of any other mod it says that it doesn't seem to be made for Peripeteia, and asks.

## Translations

The texts are in [Languages](Languages), one file for each language with lines like `English = translation`. No native speakers have checked them yet, so corrections are welcome: change the file and open a pull request, or open an issue.

For a new language, add its text file and flag there and a line in [Core/Texts.cs](Core/Texts.cs). The tests say which texts are missing. The `about` sentences of the mod list can be translated too. New ones stay English until the next version of the manager.

## Why you click the download button yourself

ModDB has no API and doesn't allow bots on its download pages. So the manager never opens a page or downloads a mod by itself: it shows ModDB in a normal browser window and takes the file you downloaded.

It only loads the icons itself. It learns their addresses, the summaries and the mods' pages from ModDB's [RSS feed](https://rss.moddb.com/games/peripeteia/addons/feed/rss.xml), which is made for programs but only has the ten newest addons, and from the pages you open in the ModDB tab. An addon's own page also says who made it. A mod you download there gets all this from its page. Any other mod gets it from the addon with the same name, where words like "Peripeteia" or "Addon" don't matter.

ModDB [lives on its ads](https://www.moddb.com/news/the-challenge-of-adblock), so the manager doesn't block them. It only mutes the tab, closes ModDB's download window once the download has started, and shows where a link leads before it leaves ModDB, because some ads look like download buttons. Ads can start downloads too, so it only takes files from ModDB's own servers.

## Building

```
dotnet build -c Release
```

The finished program is then in the `Ready` folder. `dotnet run` in the `Tests` folder tests everything that changes files, on made-up game folders.

To try the program without touching your game: `PeripeteiaModManager.exe --game "C:\another\game folder" --data "C:\another\settings folder"`

## License

MIT. The licenses of the two libraries it uses, Microsoft Edge WebView2 and Mono.Cecil, are in [licenses](licenses).
