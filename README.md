# Peripeteia Mod Manager

A program for Windows and Linux that installs and updates mods for Peripeteia. The mods stay on ModDB: their pages open inside the manager, you click the download button there, and the manager puts the files where they belong.

- Shows which of your mods are outdated, and which ones haven't been tested with the newest game update yet.
- Installs .zip, .7z and .rar files, from ModDB or by drag and drop. Your settings and your own files stay. If something goes wrong half way, everything is put back.
- Switches mods on and off, and removes them into the Recycle Bin.
- Shows the mods' icons from ModDB, animated ones too.
- Installs skins for Marie's Wardrobe and lists them in their own section.
- Installs BepInEx if it's missing, and starts the game.
- Speaks English, German, French, Spanish, Italian, Brazilian Portuguese, Polish, Russian, Ukrainian, Japanese, Korean and Simplified Chinese. The flag at the top right changes the language.
- Nobody depends on it: mods installed by hand work the same and show up in the manager too.

## Install

Unpack the zip into a folder of its own and start `PeripeteiaModManager.exe`. It needs Windows 10 or 11, nothing else. On Linux it runs in Wine, for example with Lutris. There ModDB opens in your own browser, and the manager waits for the file in your downloads folder. See [README.txt](README.txt) for the guide.

## The mod list

[modlist.json](modlist.json) tells the manager the newest version of each mod. The manager reads it from this repository at every start, so a change here reaches everyone at once. Mods that aren't in the list work too, but the manager can't tell if they're outdated.

**To add your mod**, change the list and open a pull request, or open an issue with this information:

| Field | Meaning |
|---|---|
| `name`, `author` | As on ModDB |
| `guid` | The first text in the mod's `[BepInPlugin(guid, name, version)]` line. The manager recognizes the mod by it |
| `version` | The newest version on ModDB, the same as in the `[BepInPlugin]` line of that download |
| `worksWith` | The newest game update you tested the mod with |
| `about` | One sentence for the list |
| `page` | The mod's page on moddb.com |
| `picture` | The address of the mod's icon: right-click it in ModDB's list of addons and copy the image's address. The manager takes the icons of the ten newest addons from ModDB's RSS feed, so there a new icon shows up by itself. For all older ones this address counts |
| `md5` | Optional: the "MD5 Hash" on the ModDB page. The manager then asks before it installs a different file with the same version |

**Skins for Marie's Wardrobe** don't need to be in the list. The manager recognizes them by the `skin.txt` in their folder, however the zip is packed.

**When a mod gets a new version**, upload it to ModDB first, then change `version` here and set `updated` at the top to today.

**When the game gets a new update**, put its name into `gameUpdate`. Every mod with another `worksWith` then shows "Not tested with the ... update of the game yet", until its `worksWith` is changed too.

`managerVersion` and `managerPage` tell players about a new version of the manager itself.

## Translations

The texts are in [Languages](Languages), one file for each language with lines like `English = translation`. No native speakers have checked them yet, so corrections are welcome: change the file and open a pull request, or open an issue.

For a new language, add its text file and flag there and a line in [Core/Texts.cs](Core/Texts.cs). The tests say which texts are missing. The `about` sentences of the mod list can be translated too. New ones stay English until the next version of the manager.

## Why you click the download button yourself

ModDB has no API and doesn't allow bots on its download pages. So the manager never downloads mods from ModDB by itself and doesn't read its pages: it shows them in a normal browser window and takes the file you downloaded. It only loads the icons itself. Their addresses come from ModDB's [RSS feed](https://rss.moddb.com/games/peripeteia/addons/feed/rss.xml), which is made for programs, and from the mod list.

ModDB [lives on its ads](https://www.moddb.com/news/the-challenge-of-adblock), so the manager doesn't block them. It only mutes the tab, closes ModDB's download window once the download has started, and shows where a link leads before it leaves ModDB, because some ads look like download buttons.

## Building

```
dotnet build -c Release
```

The finished program is then in the `Ready` folder. `dotnet run` in the `Tests` folder tests everything that changes files, on made-up game folders.

To try the program without touching your game: `PeripeteiaModManager.exe --game "C:\another\game folder" --data "C:\another\settings folder"`

## License

MIT. The licenses of the two libraries it uses, Microsoft Edge WebView2 and Mono.Cecil, are in [licenses](licenses).
