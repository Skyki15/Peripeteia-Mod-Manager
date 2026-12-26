using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static PeripeteiaModManager.Texts;

namespace PeripeteiaModManager
{
    /// <summary>A downloaded file: unpacked, looked through and sorted into the folders the game expects.</summary>
    sealed class Package : IDisposable
    {
        const string PluginsFolder = "BepInEx/plugins/", ConfigFolder = "BepInEx/config/";
        const int MostFiles = 20000;
        static readonly string[] BepInExFolders = { "plugins", "config", "core", "patchers" };
        static readonly string[] Texts = { ".txt", ".md", ".pdf", ".rtf", ".htm", ".html", "" };
        static readonly string[] Risky = { ".dll", ".exe", ".bat", ".cmd", ".ps1", ".ini", ".cfg", ".asi" };
        static readonly string[] SkinFiles = { ".txt", ".png", ".jpg", ".jpeg", ".glb", ".gltf", ".bin" };

        readonly string work = Store.NewWorkFolder();
        string Raw => Path.Combine(work, "raw");            // as it came
        string ModTree => Path.Combine(work, "mods");       // BepInEx\plugins and BepInEx\config
        string LoaderTree => Path.Combine(work, "loader");  // BepInEx itself
        string SkinTree => Path.Combine(work, "skins");     // a folder for each skin
        readonly List<string> texts = new List<string>();   // readmes next to the mod
        string folderName;                                  // of a folder that was unpacked by hand

        /// <summary>The mods in the file. Empty for BepInEx itself and for packs that only add files to another mod.</summary>
        public List<Mod> Mods { get; private set; }
        /// <summary>The skins for Marie's Wardrobe in the file.</summary>
        public List<Skin> Skins { get; } = new List<Skin>();
        /// <summary>Where the skins are in the game, after they were installed.</summary>
        public List<string> SkinFolders { get; } = new List<string>();
        /// <summary>The file has the right BepInEx in it.</summary>
        public bool HasLoader { get; private set; }
        /// <summary>Folders in "plugins" that get files although no mod for them is in this file.</summary>
        public List<string> AddsTo { get; private set; }

        /// <summary>What is in the file, for the player.</summary>
        public string Contents => string.Join(", ", (HasLoader ? new[] { "BepInEx" } : new string[0])
            .Concat(Mods.SelectMany(m => m.Plugins).Select(p => $"{p.Name} {p.Version}"))
            .Concat(Skins.Count > 3 ? new[] { T("{0} skins", Skins.Count) } : Skins.Select(s => T("the skin {0}", s.Name)))
            .Concat(AddsTo.Select(a => T("files for {0}", a))));

        public static bool IsArchive(string file) => new[] { ".zip", ".7z", ".rar" }.Any(e => Ends(file, e));

        public static bool CanOpen(string file) => Directory.Exists(file) || IsArchive(file);

        /// <summary>
        /// A quick look into a .zip without unpacking it: could there be a mod, a skin or BepInEx in it?
        /// Most files in the player's downloads folder have nothing to do with the game.
        /// </summary>
        public static bool MayHaveMod(string zip)
        {
            bool IsPlugin(ZipArchiveEntry dll)
            {
                using (var text = new StreamReader(dll.Open(), Encoding.GetEncoding("iso-8859-1"))) return text.ReadToEnd().Contains("BepInPlugin");
            }
            try
            {
                using (var file = ZipFile.OpenRead(zip))
                    return file.Entries.Any(e => ("/" + e.FullName.Replace('\\', '/')).IndexOf("/BepInEx/", StringComparison.OrdinalIgnoreCase) >= 0
                                                 || Ends(e.FullName, "skin.txt") || Ends(e.FullName, ".dll") && e.Length < 50_000_000 && IsPlugin(e));
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                Store.Log($"Looking into {zip}: {e.Message}");
                return false;
            }
        }

        /// <summary>When the file came to this PC (UTC). What is in it can't be newer.</summary>
        public DateTime Since { get; private set; }

        Package() { }

        /// <param name="path">A .zip, .7z or .rar, or a folder that was unpacked by hand.</param>
        public static Package Open(string path)
        {
            var package = new Package();
            try
            {
                package.Since = Mod.Arrival(path, Directory.Exists(path));
                Directory.CreateDirectory(package.Raw);
                package.Unpack(path);
                package.Sort();
                return package;
            }
            catch
            {
                package.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { FileSwap.DeleteFolder(work); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Store.Log("Tidying up: " + e.Message); }
        }

        // ---------------------------------------------------------------- unpacking

        void Unpack(string path)
        {
            if (Directory.Exists(path))
            {
                folderName = Path.GetFileName(path.TrimEnd('\\'));
                var files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Take(MostFiles + 1).ToList();
                if (files.Count > MostFiles) throw new UserError("That folder has far too many files in it to be a mod.");
                foreach (var file in files) Copy(file, Path.Combine(Raw, file.Substring(path.TrimEnd('\\').Length + 1)));
            }
            else if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                UnpackZip(path);
            else
                UnpackWithWindows(path);
        }

        void UnpackZip(string file)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(file))
                    foreach (var entry in zip.Entries)
                    {
                        var name = entry.FullName.Replace('/', '\\');
                        if (name.EndsWith("\\")) continue;
                        var target = Path.GetFullPath(Path.Combine(Raw, name));
                        if (!target.StartsWith(Raw + "\\", StringComparison.OrdinalIgnoreCase))
                            throw new UserError("This file tries to write outside of its own folder. That is what malware does, so it wasn't installed.");
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        entry.ExtractToFile(target, true);
                    }
            }
            catch (InvalidDataException e)
            {
                throw new UserError(e, "This .zip is damaged or has a password. Try downloading it again.");
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
            {
                throw new UserError(e, "This .zip has file names in it that Windows can't use.");
            }
        }

        /// <summary>Windows 11 opens .7z and .rar with its own tar.exe.</summary>
        void UnpackWithWindows(string file)
        {
            if (Linux.Here)
                throw new UserError("The manager can't open {0} files on Linux. Unpack it first, then drag the unpacked folder into this window.", Path.GetExtension(file));
            var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
            if (File.Exists(tar))
                using (var process = Process.Start(new ProcessStartInfo(tar, $"-xf \"{file}\" -C \"{Raw}\"")
                       { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }))
                {
                    var errors = process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    if (process.ExitCode == 0) return;
                    Store.Log($"tar.exe on {file}: {errors.Trim()}");
                }
            throw new UserError("Windows can't open this {0} file. Unpack it with 7-Zip or WinRAR, then drag the unpacked folder into this window.", Path.GetExtension(file));
        }

        // ---------------------------------------------------------------- sorting

        void Sort()
        {
            var files = Directory.GetFiles(Raw, "*", SearchOption.AllDirectories).Select(f => f.Substring(Raw.Length + 1).Replace('\\', '/')).ToList();
            if (files.Count == 0) throw new UserError("This file is empty.");
            if (files.Any(f => Path.GetFileName(f).Equals("PeripeteiaModManager.exe", StringComparison.OrdinalIgnoreCase)))
                throw new UserError("This is the manager itself, not a mod. To update it, close the manager, unpack this file and start the new one.");
            TakeSkins(files);

            // The usual way: a BepInEx folder that goes into the game folder, perhaps inside another folder.
            var roots = Roots(files, "BepInEx", BepInExFolders);
            if (roots.Count == 0)
            {
                if (files.Any(f => Ends(f, ".csproj") || Ends(f, ".sln")))
                    throw new UserError("This is the source code of a mod, not the finished mod. Look for another download on the mod's page.");
                roots = Roots(files, "plugins");
            }
            if (roots.Count > 1)
                throw new UserError("There are several versions of the mod in this file: {0}. Unpack it and drag the folder you want into this window.",
                                    string.Join(", ", roots.Select(r => r == "" ? T("(top)") : r.TrimEnd('/'))));

            if (roots.Count == 1) SortByFolder(files, roots[0]);
            else SortByDll(files);

            var plugins = Path.Combine(ModTree, "BepInEx", "plugins");
            Mods = Mod.In(plugins, true);
            if (Mods.Count != 1) texts.Clear();     // whose would they be?
            AddsTo = !Directory.Exists(plugins) ? new List<string>() :
                Directory.GetDirectories(plugins).Where(d => !Mods.Any(m => (m.Path + "\\").StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))).Select(Path.GetFileName).ToList();
            if (Mods.Count == 0 && AddsTo.Count == 0 && Skins.Count == 0 && !HasLoader)
                throw new UserError("There is no mod in this file that BepInEx can load, and no skin for Marie's Wardrobe. Its page may say how to install it by hand.");
        }

        /// <summary>
        /// Takes the skins out of the list. Wherever they are in the file, a skin is a folder with a skin.txt in it.
        /// Only pictures, models and texts are taken over. A DLL stays in the list, because it's a mod and not a part of the skin.
        /// </summary>
        void TakeSkins(List<string> files)
        {
            string FolderOf(string file) => file.Substring(0, file.LastIndexOf('/') + 1);

            // longest first: a skin inside another skin's folder is a skin of its own. Templates are what new skins are painted on.
            var folders = files.Where(f => Path.GetFileName(f).Equals("skin.txt", StringComparison.OrdinalIgnoreCase) && !f.Split('/').Contains("Templates", StringComparer.OrdinalIgnoreCase))
                .Select(FolderOf).OrderByDescending(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var folder in folders)
            {
                var skin = Skin.Read(Path.Combine(Raw, folder.Replace('/', '\\')));
                if (skin == null) continue;
                var name = folder != "" ? folder.TrimEnd('/').Split('/').Last() : folderName ?? Store.FileName(skin.Name).Trim('.', ' ');
                if (name == "") name = "Skin";
                var place = name;
                for (int i = 2; Directory.Exists(Path.Combine(SkinTree, place)); i++) place = $"{name} {i}";
                foreach (var file in files.Where(f => f.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && !Ends(f, ".dll")).ToList())
                {
                    files.Remove(file);
                    if (SkinFiles.Contains(Path.GetExtension(file).ToLowerInvariant())) Move(file, SkinTree, place + "/" + file.Substring(folder.Length));
                }
                Skins.Add(Skin.Read(Path.Combine(SkinTree, place)));
            }
            // a readme or a preview in the "Skins" folder itself is of no use to the game
            files.RemoveAll(f => !Ends(f, ".dll") && FolderOf(f).EndsWith("Skins/", StringComparison.OrdinalIgnoreCase) && folders.Any(s => s.StartsWith(FolderOf(f), StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>The folders that hold a folder of this name (with one of these in it), each ending in "/" ("" = the top).</summary>
        static List<string> Roots(List<string> files, string folder, params string[] children)
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var parts in files.Select(f => f.Split('/')))
                for (int i = 0; i + (children.Length > 0 ? 2 : 1) < parts.Length; i++)
                    if (parts[i].Equals(folder, StringComparison.OrdinalIgnoreCase)
                        && (children.Length == 0 || children.Contains(parts[i + 1], StringComparer.OrdinalIgnoreCase)))
                    {
                        roots.Add(string.Concat(parts.Take(i).Select(p => p + "/")));
                        break;
                    }
            return roots.ToList();
        }

        void SortByFolder(List<string> files, string root)
        {
            bool Under(string file, string folder) => file.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
            // a "plugins" folder without BepInEx around it means BepInEx\plugins
            string InGame(string file) => file.Contains("/") && BepInExFolders.Contains(file.Split('/')[0], StringComparer.OrdinalIgnoreCase) ? "BepInEx/" + file : file;
            var target = files.Where(f => Under(f, root)).ToDictionary(f => f, f => InGame(f.Substring(root.Length)));
            HasLoader = target.Values.Any(t => t.Equals("BepInEx/core/BepInEx.Unity.IL2CPP.dll", StringComparison.OrdinalIgnoreCase));
            bool anyLoader = target.Values.Any(t => Under(t, "BepInEx/core/"));

            foreach (var pair in target)
            {
                string to = pair.Value, extension = Path.GetExtension(to).ToLowerInvariant();
                if (Under(to, PluginsFolder) || Under(to, ConfigFolder))
                    Move(pair.Key, ModTree, to);
                else if (Under(to, "BepInEx/") || Under(to, "dotnet/") || anyLoader && !to.Contains("/"))
                {
                    if (!anyLoader)
                        throw new UserError("This mod also has files for {0}, which the manager couldn't switch off or remove again. Install it by hand, as its page says.", Path.GetDirectoryName(to));
                    if (HasLoader) Move(pair.Key, LoaderTree, to);
                }
                else if (Under(to, "Peripeteia_Data/") || !to.Contains("/") && Risky.Contains(extension))
                    throw new UserError("This file wants to change the game itself ({0}). The manager only installs BepInEx mods. Install it by hand, as its page says.", to);
                else if (!to.Contains("/") && Texts.Contains(extension))
                    texts.Add(Path.Combine(Raw, pair.Key));
            }
            if (anyLoader && !HasLoader && !Directory.Exists(ModTree))
                throw new UserError("This BepInEx is for other games. Peripeteia needs BepInEx 6, \"Unity.IL2CPP-win-x64\".");
            foreach (var file in files.Where(f => !target.ContainsKey(f) && Under(root, Path.GetDirectoryName(f).Replace('\\', '/')) && Texts.Contains(Path.GetExtension(f).ToLowerInvariant())))
                texts.Add(Path.Combine(Raw, file));
        }

        /// <summary>No BepInEx folder: the mod is the folder its DLL is in.</summary>
        void SortByDll(List<string> files)
        {
            var mods = Mod.In(Raw, true);
            var loose = mods.Where(m => !m.IsFolder).ToList();
            if (loose.Count > 0)
            {
                // the DLL is at the top, so everything in the file belongs to it
                var name = Path.GetFileNameWithoutExtension(loose[0].Path);
                foreach (var file in files) Move(file, ModTree, PluginsFolder + name + "/" + file);
                return;
            }
            if (mods.SelectMany(m => m.Plugins).GroupBy(p => p.Guid, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                throw new UserError("There are several versions of the mod in this file. Unpack it and drag the folder you want into this window.");
            foreach (var mod in mods)
            {
                var name = Path.GetFileNameWithoutExtension(mod.Main.File);
                var folder = mod.Relative.Replace('\\', '/') + "/";
                foreach (var file in files.Where(f => f.StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
                    Move(file, ModTree, PluginsFolder + name + "/" + file.Substring(folder.Length));
            }
            texts.AddRange(files.Where(f => !f.Contains("/") && Texts.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(f => Path.Combine(Raw, f)));
        }

        void Move(string rawFile, string tree, string to)
        {
            var target = Path.Combine(tree, to.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Move(Path.Combine(Raw, rawFile.Replace('/', '\\')), target);
        }

        // ---------------------------------------------------------------- installing

        /// <summary>
        /// In a file with several mods the player's newer ones win: the older ones are taken out, and only the rest gets installed.
        /// A file with nothing but older mods stays as it is. Who opens one wants the old version back, and is asked first.
        /// </summary>
        /// <param name="present">The mods in the game folder.</param>
        /// <returns>A sentence for each mod that was taken out, for the player.</returns>
        public List<string> KeepNewer(List<Mod> present)
        {
            var stays = new List<string>();
            var dlls = Mods.SelectMany(m => m.Plugins).GroupBy(p => p.File).ToList();       // several mods can share a folder
            var older = dlls.Where(d => d.All(p => p.NewerIn(present) != null)).ToList();
            if (older.Count == dlls.Count && Skins.Count == 0) return stays;

            foreach (var dll in older)
            {
                Plugin plugin = dll.First(), mine = plugin.NewerIn(present);
                FileSwap.Delete(dll.Key);
                stays.Add(T("{0} {1} stays, because this file only has the older {2}.", mine.Name, mine.Version, plugin.Version));
                Store.Log($"Left out {plugin.Name} {plugin.Version}, because {mine.Version} is there");
            }
            string NameOf(string dll) => Path.GetFileNameWithoutExtension(dll);
            foreach (var mod in Mods.Where(m => m.IsFolder))
            {
                var rest = mod.Plugins.FirstOrDefault(p => File.Exists(p.File));
                if (rest == null) FileSwap.DeleteFolder(mod.Path);
                // a folder that is named after a mod that was taken out would get mixed up with the player's own one
                else if (older.Any(d => NameOf(d.Key).Equals(Path.GetFileName(mod.Path), StringComparison.OrdinalIgnoreCase)))
                    Directory.Move(mod.Path, Path.Combine(Path.GetDirectoryName(mod.Path), NameOf(rest.File)));
            }
            Mods = Mod.In(Path.Combine(ModTree, "BepInEx", "plugins"), true);
            return stays;
        }

        /// <summary>What the player should know before this goes into the game. Normally nothing: any mod for Peripeteia will do, whoever made it.</summary>
        /// <param name="present">The mods in the game folder.</param>
        /// <param name="classes">The game's own ones, see <see cref="Game.Classes"/>.</param>
        public List<string> Doubts(List<Mod> present, HashSet<string> classes)
        {
            var doubts = new List<string>();
            foreach (var plugin in Mods.SelectMany(m => m.Plugins))     // several mods can share a folder
            {
                var mine = plugin.NewerIn(present);
                if (mine != null) doubts.Add(T("{0} {1} is older than the {2} you have.", plugin.Name, plugin.Version, mine.Version));
                if (!plugin.Fits(classes)) doubts.Add(T("{0} doesn't seem to be made for Peripeteia, so it probably won't work.", plugin.Name));
            }
            var missing = AddsTo.Where(a => !present.Any(m => m.Relative.Split('\\')[0].Equals(a, StringComparison.OrdinalIgnoreCase))).ToList();
            if (Mods.Count == 0 && missing.Count > 0) doubts.Add(T("There is no mod in this file, only files for {0}.", string.Join(", ", missing)));
            return doubts;
        }

        /// <summary>The MD5 of a file, the way ModDB writes it. It tells whether two files are the same.</summary>
        public static string Md5(string file)
        {
            using (var md5 = MD5.Create())
            using (var stream = File.OpenRead(file))
                return string.Concat(md5.ComputeHash(stream).Select(b => b.ToString("x2")));
        }

        /// <summary>
        /// Copies everything into the game folder. A mod that is already there is updated where it is, on or off;
        /// files the player added to its folder and all settings stay. If anything fails, everything is put back.
        /// </summary>
        /// <returns>What was done, for the player.</returns>
        public string Install(Game game)
        {
            // Marie's Wardrobe reads new skins while the game runs, everything else has to wait
            if (HasLoader || Directory.Exists(ModTree)) game.MustBeClosed();
            var state = game.CheckLoader();
            var present = Mod.In(game);
            List<string> done = new List<string>(), log = new List<string>();       // for the player, and in English

            using (var swap = new FileSwap(Path.Combine(game.BepInEx, "mod-manager-undo"), Since))
            {
                bool only = Mods.Count == 0 && Skins.Count == 0 && AddsTo.Count == 0;       // then the player wants to install it again
                if (HasLoader && (only || state == Loader.Missing || state == Loader.Wrong))
                {
                    if (state == Loader.Wrong) swap.TakeAway(Path.Combine(game.BepInEx, "core"));
                    foreach (var file in FilesIn(LoaderTree)) swap.Put(file, Path.Combine(game.Folder, file.Substring(LoaderTree.Length + 1)));
                    Directory.CreateDirectory(game.Plugins);
                    done.Add(T("BepInEx is installed."));
                    done.Add(game.IsInLinuxSteam ? T("On Linux it needs one more step, see the top of this window.")
                        : T("Start the game once: the first start takes a few minutes and needs the internet."));
                    log.Add("BepInEx");
                }

                var plugins = Path.Combine(ModTree, "BepInEx", "plugins");
                var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var mod in Mods)
                {
                    var old = present.Where(p => p.IsCopyOf(mod)).OrderByDescending(p => p.On)
                        .ThenByDescending(p => p.Relative.Equals(mod.Relative, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
                    string home = old == null ? Path.Combine(game.Plugins, mod.Relative)
                        : old.IsFolder == mod.IsFolder ? old.Path
                        : old.IsFolder ? Path.Combine(old.Path, Path.GetFileName(mod.Path))
                        : Path.Combine(old.On ? game.Plugins : game.Off, mod.Relative);

                    var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in mod.IsFolder ? FilesIn(mod.Path) : new[] { mod.Path })
                    {
                        var target = home + file.Substring(mod.Path.Length);
                        swap.Put(file, target);
                        written.Add(target);
                        placed.Add(file);
                    }
                    if (mod.IsFolder)
                        foreach (var text in texts) swap.Put(text, Path.Combine(home, Path.GetFileName(text)));
                    // the old DLL, when the new one has another name or place
                    if (old != null)
                        foreach (var dll in old.Plugins.Where(p => mod.Has(p.Guid)).Select(p => p.File).Distinct().Where(f => !written.Contains(f)))
                            swap.TakeAway(dll);

                    string name = mod.Main.Name, version = mod.Main.Version, before = old?.Plugins.FirstOrDefault(p => p.Guid.Equals(mod.Main.Guid, StringComparison.OrdinalIgnoreCase))?.Version;
                    bool other = before != null && before != version, off = old != null && !old.On;
                    done.Add(other ? off ? T("{0} {1} is installed (it was {2}), still switched off.", name, version, before) : T("{0} {1} is installed (it was {2}).", name, version, before)
                        : off ? T("{0} {1} is installed, still switched off.", name, version) : T("{0} {1} is installed.", name, version));
                    log.Add($"{name} {version}" + (other ? $" (it was {before})" : ""));
                }

                // files for other mods, for example skins
                foreach (var file in FilesIn(plugins).Where(f => !placed.Contains(f)))
                {
                    var relative = file.Substring(plugins.Length + 1);
                    var folder = relative.Split('\\')[0];
                    bool off = !Directory.Exists(Path.Combine(game.Plugins, folder)) && Directory.Exists(Path.Combine(game.Off, folder));
                    swap.Put(file, Path.Combine(off ? game.Off : game.Plugins, relative));
                }
                if (AddsTo.Count > 0) done.Add(T("New files for {0} are installed.", string.Join(", ", AddsTo)));
                log.AddRange(AddsTo.Select(a => "files for " + a).Concat(Skins.Select(s => "the skin " + s.Name)));

                // the player's own settings always win
                foreach (var file in FilesIn(Path.Combine(ModTree, "BepInEx", "config")))
                {
                    var target = Path.Combine(game.Folder, file.Substring(ModTree.Length + 1));
                    if (!File.Exists(target)) swap.Put(file, target);
                }
                if (Skins.Count > 0) done.AddRange(InstallSkins(game, swap));
                swap.Keep();
            }
            Store.Log("Installed: " + string.Join(", ", log));
            return string.Join(" ", done);
        }

        /// <summary>Works without Marie's Wardrobe too: the skins wait for it in the folder it will use.</summary>
        IEnumerable<string> InstallSkins(Game game, FileSwap swap)
        {
            var mods = Mod.In(game);        // Marie's Wardrobe may have come in the same file
            var home = Skin.Home(game, mods);
            int had = 0;
            foreach (var skin in Skins)
            {
                var folder = PlaceFor(skin, home);
                SkinFolders.Add(folder);
                var files = FilesIn(skin.Folder).ToDictionary(f => f, f => folder + f.Substring(skin.Folder.Length));
                if (files.All(f => File.Exists(f.Value) && File.ReadAllBytes(f.Key).SequenceEqual(File.ReadAllBytes(f.Value))))
                {
                    had++;
                    continue;
                }
                foreach (var file in files) swap.Put(file.Key, file.Value);
                // the old model, when the new one has another name: Marie's Wardrobe shows the first one it finds
                foreach (var model in Directory.GetFiles(folder).Where(f => (Ends(f, ".glb") || Ends(f, ".gltf")) && !files.Values.Contains(f, StringComparer.OrdinalIgnoreCase)))
                    swap.TakeAway(model);
            }
            int added = Skins.Count - had;
            var wardrobe = Skin.WardrobeIn(mods);
            return new[]
            {
                added == 0 ? had == 1 ? T("You already have the skin {0}.", Skins[0].Name) : T("You already have these {0} skins.", had)
                    : had == 0 && added == 1 ? T("The skin {0} is installed.", Skins[0].Name)
                    : added == 1 ? T("1 skin is installed.") : T("{0} skins are installed.", added),
                added > 0 && had > 0 ? T("You already had the other {0}.", had) : null,
                wardrobe == null ? T("But Marie's Wardrobe is missing.") : !wardrobe.On ? T("But Marie's Wardrobe is switched off.") : T("Press L in the game for the skin menu.")
            }.Where(s => s != null);
        }

        /// <summary>The skin's folder in the game: its own, or the next free one when another skin has a folder of that name.</summary>
        static string PlaceFor(Skin skin, string home)
        {
            var first = Path.Combine(home, Path.GetFileName(skin.Folder));
            for (int i = 1; ; i++)
            {
                var folder = i == 1 ? first : $"{first} {i}";
                if ((Skin.Read(folder)?.Name ?? skin.Name) == skin.Name) return folder;
            }
        }

        static IEnumerable<string> FilesIn(string folder) =>
            Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : new string[0];

        static bool Ends(string file, string extension) => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to);
        }
    }

    /// <summary>Changes files so that everything can be put back if something goes wrong half way.</summary>
    sealed class FileSwap : IDisposable
    {
        readonly string backup;
        readonly DateTime since;
        readonly Stack<Action> undo = new Stack<Action>();
        int count;
        bool keep;

        /// <param name="backup">Where old files wait. Must be on the same drive as the files.</param>
        /// <param name="since">How old the new files are at least (UTC).</param>
        public FileSwap(string backup, DateTime since)
        {
            this.backup = backup;
            this.since = since;
            if (Directory.Exists(backup)) DeleteFolder(backup);
            MakeFolder(backup);
        }

        /// <summary>Copies a file, replacing the one that is there.</summary>
        public void Put(string source, string target)
        {
            if (File.Exists(target)) TakeAway(target);
            MakeFolder(Path.GetDirectoryName(target));
            undo.Push(() => { if (File.Exists(target)) Delete(target); });
            File.Copy(source, target);
            // Windows would give it the time of the file that had this name just before. This one shows whether ModDB has changed the mod since then
            try { File.SetCreationTimeUtc(target, since); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }     // for example a write-protected file
        }

        /// <summary>Removes a file or folder.</summary>
        public void TakeAway(string path)
        {
            var place = Path.Combine(backup, (count++).ToString());
            Directory.Move(path, place);            // moves single files too
            undo.Push(() => Directory.Move(place, path));
        }

        void MakeFolder(string folder)
        {
            if (Directory.Exists(folder)) return;
            MakeFolder(Path.GetDirectoryName(folder));
            Directory.CreateDirectory(folder);
            undo.Push(() => { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); });
        }

        /// <summary>Everything worked: don't put anything back.</summary>
        public void Keep() => keep = true;

        public void Dispose()
        {
            if (!keep)
                while (undo.Count > 0)
                    try { undo.Pop()(); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Store.Log("Putting back: " + e); }
            try { DeleteFolder(backup); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Store.Log("Tidying up: " + e.Message); }
        }

        public static void Delete(string file)
        {
            File.SetAttributes(file, FileAttributes.Normal);    // a write-protected file can't be deleted
            File.Delete(file);
        }

        public static void DeleteFolder(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, true);
        }
    }
}
