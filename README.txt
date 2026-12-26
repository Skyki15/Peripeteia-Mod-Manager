Peripeteia Mod Manager 1.2.1
============================

A program for Windows and Linux that installs and updates your Peripeteia
mods. The mods stay on ModDB: you click the download button on their pages
there, and the manager puts the files where they belong.

You don't need it to play with mods. Mods you install by hand work the same
and show up in the manager too.


START
-----
1. Unpack the whole zip into a folder of its own.
2. Start PeripeteiaModManager.exe. Windows may say that it protected your
   PC, because the program has no paid certificate: click "More info", then
   "Run anyway".
3. The manager finds the game by itself. If it doesn't, click "Choose the
   game folder" and choose Peripeteia.exe.
4. If BepInEx is missing, click "Install BepInEx", then start the game once.
   That first start takes a few minutes and needs the internet.

It needs Windows 10 or 11 (64-bit). The ModDB tab uses Microsoft Edge
WebView2, which is part of Windows 11 and of almost every Windows 10.
Without it ModDB opens in your own browser, and the manager waits for the
file in your downloads folder.


LANGUAGE
--------
Click the flag at the top right to choose a language: English, German, French,
Spanish, Italian, Brazilian Portuguese, Polish, Russian, Ukrainian, Japanese,
Korean or Simplified Chinese. ModDB itself and this file are only in English.
No native speakers have checked the translations yet. If you find a mistake,
please report it.


LINUX
-----
The manager runs in Wine, for example with Lutris. It needs Wine's own .NET,
called Mono: if Wine offers to install it, say yes. Linux support is new. If
something doesn't work, please report it, with the file log.txt (the end of
WHAT IT DOES ONLINE says where it is).

- The manager finds the game in your Linux Steam. If it doesn't, click
  "Choose the game folder". Your Linux files are on drive Z:.
- Mods need a launch option on Linux. In Steam, right-click Peripeteia, open
  its properties and paste this into the launch options:
      WINEDLLOVERRIDES="winhttp=n,b" %command%
  When the manager has installed BepInEx, it shows a button that copies this.
- ModDB opens in your own browser, and the manager waits for the file in
  your downloads folder. It asks before it installs a file that it isn't
  sure about.
- "Check for updates" opens ModDB's list of addons in your browser too. Press
  Ctrl+S there and save the page in your downloads folder. The manager reads
  in it which mods were updated, and comes back to your mods. You can delete
  the saved page after that.
- If you save a page or file somewhere else, drag it into the window.
- "Start game" starts Peripeteia through your Linux Steam. Steam has to be
  open for that.
- Unpack .7z and .rar files first, then drag the unpacked folder into the
  window.
- "Remove" puts a mod into your desktop's trash.


MODS
----
- "Start game" starts Peripeteia through Steam, like Steam's own Play button.
- "Check for updates" opens ModDB's list of Peripeteia addons in the ModDB
  tab. The manager reads there which mods were updated after you installed
  them, and comes back to your mods. The updates are at the top then, and
  "Update" opens the mod's ModDB page. On Linux you save the list first, see
  above.
- ModDB's list has no versions, only the day of the last update. The manager
  knows the version once you have opened the mod's page in the ModDB tab.
  Sometimes the author only changed the description. Then it tells you that
  you already have the newest version.
- If the manager can't tell when you installed a mod, it only shows you the
  day of the mod's last update on ModDB.
- On ModDB, scroll down and click the red "Download Now" button. The other
  "Download" buttons on the page are ads.
- "Open game folder" at the bottom shows the game's files. A click on the
  folder's name next to it lets you choose another game folder.
- The switch turns a mod on or off without deleting it. A mod that is off
  waits in BepInEx\plugins-off.
- "Remove" puts the mod into the Recycle Bin. Its settings stay.
- The pictures are the mods' icons from ModDB. Where there is none, you see
  the mod's initials.


MODDB
-----
The ModDB tab shows all Peripeteia addons. Whatever mod you download there
gets installed. ModDB's download window closes by itself as soon as the
download starts. Then Windows checks the file for viruses, which can take
ten seconds.

ModDB lives on its ads, so the manager doesn't block them. But the tab has
no sound, and before a link leaves ModDB, the manager shows you where it
leads. To watch a video with sound, click "Open in my browser".

You can also drag a .zip, .7z, .rar or an unpacked folder into the window,
or click "Install a file...".


SKINS
-----
Skins for the mod Marie's Wardrobe install the same way as mods, even while
the game runs. They have their own section in the list, where you can remove
them again. To wear one, press L in the game (the key can be changed in the
mod's settings).


GOOD TO KNOW
------------
- Close the game first. Windows locks the files of running mods.
- Your settings and the files you added to a mod's folder stay when a mod
  is updated. If something goes wrong half way, everything is put back.
- Some files have several mods in them. If you already have a newer version
  of one of these, yours stays and the manager only installs the rest. To get
  the older version anyway, remove yours first.
- The manager recognizes Peripeteia mods by their files and installs any of
  them, whoever made it. It asks when a mod seems to be for another game or
  is older than the one you have.
- A mod can do everything a program can do on your PC, so only install mods
  from people you trust.
- Files that replace parts of the game itself, instead of going into the
  BepInEx folder, have to be installed by hand.


WHAT IT DOES ONLINE
-------------------
At most every three hours it loads ModDB's feed of the ten newest Peripeteia
addons, and it loads the icons of the addons in its list. It gets BepInEx
from builds.bepinex.dev. The manager itself sends nothing about you or your
mods.
Everything else it knows about addons is from the pages that you open in the
ModDB tab. It reads them, but it never opens one by itself. "Check for
updates" opens one page, the 30 addons with the latest updates. If an older
mod has no icon yet, open its page in the ModDB tab once.
On Linux it only reads the list of addons that you save with your browser.
The ModDB tab is a browser window made with Microsoft Edge, so ModDB and its
ads can see as much there as in any other browser.

Its settings, its log, the icons and the browser's data are in
    %LOCALAPPDATA%\PeripeteiaModManager
On Linux that is in the folder of the manager's Wine:
    drive_c/users/YOUR NAME/AppData/Local/PeripeteiaModManager
To get rid of the manager, delete that folder and the program's folder.
Your mods stay installed.


CHANGELOG
---------
1.2.1
- Linux: the manager no longer freezes or closes by itself. Words like
  "difficult" or "offline" in a mod's text could crash it with some fonts.

1.2.0
- Linux: "Check for updates" works there too. ModDB's list opens in your
  browser, you save the page with Ctrl+S, and the manager reads it.
- Linux: the manager knows when you installed a mod.
- This also works on a Windows without Microsoft Edge WebView2.

1.1.0
- New button "Check for updates". The manager reads on ModDB which of your
  mods were updated.
- Every mod is treated the same now, whoever made it: it gets its icon,
  summary, page and updates from ModDB. There is no mod list any more.
- The manager recognizes Peripeteia mods by their files and installs any of
  them. It asks when a mod seems to be for another game.
- When a file has several mods in it, older ones no longer replace your newer
  versions. The manager installs the rest and tells you what stays.
- The ModDB tab only takes files from ModDB's own servers, because ads can
  start downloads too.

1.0.0
- First release. The versions below were for testing.
- The manager speaks twelve languages. The flag at the top right changes the
  language.
- New button "Open game folder".
- New icon.

0.3.2
- Linux: "Start game" also works when your Steam is a Snap or Flatpak package.
  If Steam isn't open, the manager says so.

0.3.1
- Linux: a font that is easier to read.

0.3.0
- Runs on Linux, see LINUX above.
- Without Microsoft Edge WebView2, ModDB opens in your own browser, and the
  manager finds what you download there by itself.

0.2.0
- New button "Start game".
- The list shows the mods' icons from ModDB, animated ones too.
- Skins for Marie's Wardrobe install like mods and have their own section.
- The ModDB tab has no sound, ModDB's download window closes by itself, and
  the manager asks before a link leaves ModDB, because many of them are ads.

0.1.0
- First version.
