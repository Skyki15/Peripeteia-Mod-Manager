Peripeteia Mod Manager 0.1.0
============================

A Windows program that installs and updates your Peripeteia mods. The mods
stay on ModDB: their pages open inside the manager, you click the download
button there, and the manager puts the files where they belong.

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
Without it the manager opens your own browser instead.


MODS
----
- Updates are at the top. "Update" opens the mod's ModDB page.
- On ModDB, scroll down and click the red "Download Now" button. The other
  "Download" buttons on the page are ads.
- The switch turns a mod on or off without deleting it. A mod that is off
  waits in BepInEx\plugins-off.
- "Remove" puts the mod into the Recycle Bin. Its settings stay.
- "Not tested with the ... update" means that nobody has checked the mod
  with the newest version of the game yet. It may still work.


MODDB
-----
The ModDB tab shows all Peripeteia addons. Whatever mod you download there
gets installed.

You can also drag a .zip, .7z, .rar or an unpacked folder into the window,
or click "Install a file...".


GOOD TO KNOW
------------
- Close the game first. Windows locks the files of running mods.
- Your settings and the files you added to a mod's folder stay when a mod
  is updated. If something goes wrong half way, everything is put back.
- The manager asks before it installs a mod it doesn't know. A mod can do
  everything a program can do on your PC, so only install mods from people
  you trust.
- Files that replace parts of the game itself, instead of going into the
  BepInEx folder, have to be installed by hand.
- Skins for Marie's Wardrobe install only if their zip has the BepInEx
  folder in it. Otherwise follow the skin's page.


WHAT IT DOES ONLINE
-------------------
At every start it reads the mod list from GitHub, and it gets BepInEx from
builds.bepinex.dev. The manager itself sends nothing about you or your mods.
The ModDB tab is a browser window made with Microsoft Edge, so ModDB and its
ads can see as much there as in any other browser.

Its settings, its log and the browser's data are in
    %LOCALAPPDATA%\PeripeteiaModManager
To get rid of the manager, delete that folder and the program's folder.
Your mods stay installed.


CHANGELOG
---------
0.1.0
- First version.
