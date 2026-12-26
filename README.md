# Peripeteia Mod Manager

A program for Windows and Linux that installs and updates mods for Peripeteia. The mods stay on ModDB: their pages open inside the manager, you click the download button there, and the manager puts the files where they belong.

- Checks for updates with one click: it reads ModDB's list of addons and shows which of your mods were updated there, whoever made them.
- Recognizes Peripeteia mods by their files and installs any of them, whoever made it. It asks when a mod seems to be for another game.
- Installs .zip, .7z and .rar files, from ModDB or by drag and drop. Your settings and your own files stay. If something goes wrong half way, everything is put back.
- Keeps your newer mods when a file with several mods brings older ones, and installs the rest.
- Switches mods on and off, and removes them into the Recycle Bin.
- Shows the mods' icons and summaries from ModDB and opens their pages.
- Installs skins for Marie's Wardrobe and lists them in their own section.
- Installs BepInEx if it's missing, and starts the game.
- Speaks English, German, French, Spanish, Italian, Brazilian Portuguese, Polish, Russian, Ukrainian, Japanese, Korean and Simplified Chinese. The flag at the top right changes the language.
- Nobody depends on it: mods installed by hand work the same and show up in the manager too.

## Install

Unpack the zip into a folder of its own and start `PeripeteiaModManager.exe`. It needs Windows 10 or 11, nothing else. On Linux it runs in Wine, for example with Lutris. There ModDB opens in your own browser, and the manager waits for the file in your downloads folder. To check for updates, you save ModDB's list of addons there with Ctrl+S. See [README.txt](README.txt) for the guide.

## How it finds updates

Nobody has to add a mod anywhere, and every mod is treated the same, whoever made it. ModDB only shows its pages to browsers and doesn't answer programs. So the manager never loads a page by itself, it reads those that the player opens in the ModDB tab:

- **ModDB's list of addons.** "Check for updates" opens [the 30 addons with the latest updates](https://www.moddb.com/games/peripeteia/addons?sort=dateup-desc) there. The list has each addon's name, icon, summary and the time of its last change. If that was after the player installed the mod, the manager shows it as updated. Windows knows when a file was unpacked, so this also works for mods that were installed by hand. If a mod came in someone else's pack, the age of that pack counts instead, because there can be an older version in it.
- **An addon's own page.** It has the name and the MD5 hash of the file, so from then on the manager knows more:
  - If it installed the mod itself, the MD5 hash tells whether ModDB has another file now.
  - If the player installed it by hand, it compares the mod's version with the one in the name of the file.

For new addons there is also [ModDB's feed](https://rss.moddb.com/games/peripeteia/addons/feed/rss.xml), which is made for programs. It has the ten newest ones with their icon and summary, but nothing about updates. The manager loads it when it starts, at most every three hours.

On Linux there is no ModDB tab. There "Check for updates" opens the list in the player's own browser, the player saves the page, and the manager reads the saved file from the downloads folder. It never loads the list by itself.

**If you make mods**, two things help your players:

- Use the same name for the mod and for its addon on ModDB. That's how the manager finds the page. Words like "Peripeteia", "Mod" or "Addon" and tags like "[ABC]" don't matter.
- Write the version into the name of the file, like `MyMod-1.2.0.zip`, the same as in the mod's `[BepInPlugin(guid, name, version)]` line.

Skins for Marie's Wardrobe need nothing at all. The manager recognizes them by the `skin.txt` in their folder, however the zip is packed.

`modlist.json` in this repository is only there for version 1.0.0 of the manager, which still reads it.

## How it recognizes a mod

A mod is a DLL with a `[BepInPlugin]` line. It's one for Peripeteia when

- BepInEx can load it there: its class is made from `BepInEx.Unity.IL2CPP.BasePlugin`, and if it has `[BepInProcess]` lines, one of them names Peripeteia,
- and the game has most of the classes from `Assembly-CSharp` that it uses. The manager looks that up in the list of classes that BepInEx makes when the game starts with it for the first time.

The manager installs such a mod, whoever made it. The zip can have a `BepInEx` folder, a `plugins` folder or just the mod's own files. Of any other mod it says that it doesn't seem to be made for Peripeteia, and asks.

## Translations

The texts are in [Languages](Languages), one file for each language with lines like `English = translation`. No native speakers have checked them yet, so corrections are welcome: change the file and open a pull request, or open an issue.

For a new language, add its text file and flag there and a line in [Core/Texts.cs](Core/Texts.cs). The tests say which texts are missing. The mods' summaries come from ModDB and stay in the language of their authors.

## Why you click the download button yourself

ModDB has no API and only shows its pages to browsers. So the manager never downloads a mod by itself: it shows ModDB in a normal browser window and takes the file you downloaded.

ModDB [lives on its ads](https://www.moddb.com/news/the-challenge-of-adblock), so the manager doesn't block them. It only mutes the tab, closes ModDB's download window once the download has started, and shows where a link leads before it leaves ModDB, because some ads look like download buttons. Ads can start downloads too, so it only takes files from ModDB's own servers.

## Building

```
dotnet build -c Release
```

The finished program is then in the `Ready` folder. `dotnet run` in the `Tests` folder tests everything that changes files, on made-up game folders.

To try the program without touching your game: `PeripeteiaModManager.exe --game "C:\another\game folder" --data "C:\another\settings folder"`

## License

MIT. The licenses of the two libraries it uses, Microsoft Edge WebView2 and Mono.Cecil, are in [licenses](licenses).
