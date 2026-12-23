using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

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

        readonly string work = Store.NewWorkFolder();
        string Raw => Path.Combine(work, "raw");            // as it came
        string ModTree => Path.Combine(work, "mods");       // BepInEx\plugins and BepInEx\config
        string LoaderTree => Path.Combine(work, "loader");  // BepInEx itself
        readonly List<string> texts = new List<string>();   // readmes next to the mod

        /// <summary>The mods in the file. Empty for BepInEx itself and for packs that only add files to another mod.</summary>
        public List<Mod> Mods { get; private set; }
        /// <summary>The file has the right BepInEx in it.</summary>
        public bool HasLoader { get; private set; }
        /// <summary>Folders in "plugins" that get files although no mod for them is in this file.</summary>
        public List<string> AddsTo { get; private set; }

        public static bool CanOpen(string file) =>
            Directory.Exists(file) || new[] { ".zip", ".7z", ".rar" }.Contains(Path.GetExtension(file).ToLowerInvariant());

        Package() { }

        /// <param name="path">A .zip, .7z or .rar, or a folder that was unpacked by hand.</param>
        public static Package Open(string path)
        {
            var package = new Package();
            try
            {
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
                throw new UserError("This .zip is damaged or has a password. Try downloading it again.", e);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
            {
                throw new UserError("This .zip has file names in it that Windows can't use.", e);
            }
        }

        /// <summary>Windows 11 opens .7z and .rar with its own tar.exe.</summary>
        void UnpackWithWindows(string file)
        {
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
            throw new UserError($"Windows can't open this {Path.GetExtension(file)} file. Unpack it with 7-Zip or WinRAR, then drag the unpacked folder into this window.");
        }

        // ---------------------------------------------------------------- sorting

        void Sort()
        {
            var files = Directory.GetFiles(Raw, "*", SearchOption.AllDirectories).Select(f => f.Substring(Raw.Length + 1).Replace('\\', '/')).ToList();
            if (files.Count == 0) throw new UserError("This file is empty.");

            // The usual way: a BepInEx folder that goes into the game folder, perhaps inside another folder.
            var roots = Roots(files, "BepInEx", BepInExFolders);
            if (roots.Count == 0)
            {
                if (files.Any(f => Ends(f, ".csproj") || Ends(f, ".sln")))
                    throw new UserError("This is the source code of a mod, not the finished mod. Look for another download on the mod's page.");
                roots = Roots(files, "plugins");
            }
            if (roots.Count > 1)
                throw new UserError("There are several versions of the mod in this file: " + string.Join(", ", roots.Select(r => r == "" ? "(top)" : r.TrimEnd('/')))
                                    + ". Unpack it and drag the folder you want into this window.");

            if (roots.Count == 1) SortByFolder(files, roots[0]);
            else SortByDll(files);

            var plugins = Path.Combine(ModTree, "BepInEx", "plugins");
            Mods = Mod.In(plugins, true);
            AddsTo = !Directory.Exists(plugins) ? new List<string>() :
                Directory.GetDirectories(plugins).Where(d => !Mods.Any(m => (m.Path + "\\").StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))).Select(Path.GetFileName).ToList();
            if (Mods.Count == 0 && AddsTo.Count == 0 && !HasLoader)
                throw new UserError("There is no mod in this file that BepInEx can load. Its page may say how to install it by hand.");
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
                        throw new UserError($"This mod also has files for {Path.GetDirectoryName(to)}, which the manager couldn't switch off or remove again. Install it by hand, as its page says.");
                    if (HasLoader) Move(pair.Key, LoaderTree, to);
                }
                else if (Under(to, "Peripeteia_Data/") || !to.Contains("/") && Risky.Contains(extension))
                    throw new UserError($"This file wants to change the game itself ({to}). The manager only installs BepInEx mods. Install it by hand, as its page says.");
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
        /// Copies everything into the game folder. A mod that is already there is updated where it is, on or off;
        /// files the player added to its folder and all settings stay. If anything fails, everything is put back.
        /// </summary>
        /// <returns>What was done, for the player.</returns>
        public string Install(Game game)
        {
            game.MustBeClosed();
            var state = game.CheckLoader();
            var present = Mod.In(game);
            var done = new List<string>();

            using (var swap = new FileSwap(Path.Combine(game.BepInEx, "mod-manager-undo")))
            {
                if (HasLoader && (Mods.Count == 0 || state == Loader.Missing || state == Loader.Wrong))
                {
                    if (state == Loader.Wrong) swap.TakeAway(Path.Combine(game.BepInEx, "core"));
                    foreach (var file in FilesIn(LoaderTree)) swap.Put(file, Path.Combine(game.Folder, file.Substring(LoaderTree.Length + 1)));
                    Directory.CreateDirectory(game.Plugins);
                    done.Add("BepInEx is installed. Start the game once: the first start takes a few minutes and needs the internet.");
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
                    if (mod.IsFolder && Mods.Count == 1)
                        foreach (var text in texts) swap.Put(text, Path.Combine(home, Path.GetFileName(text)));
                    // the old DLL, when the new one has another name or place
                    if (old != null)
                        foreach (var dll in old.Plugins.Where(p => mod.Has(p.Guid)).Select(p => p.File).Distinct().Where(f => !written.Contains(f)))
                            swap.TakeAway(dll);

                    string version = mod.Main.Version, before = old?.Plugins.First(p => mod.Has(p.Guid)).Version;
                    done.Add($"{mod.Main.Name} {version} is installed" + (before != null && before != version ? $" (it was {before})" : "")
                             + (old != null && !old.On ? ", still switched off." : "."));
                }

                // files for other mods, for example skins
                foreach (var file in FilesIn(plugins).Where(f => !placed.Contains(f)))
                {
                    var relative = file.Substring(plugins.Length + 1);
                    var folder = relative.Split('\\')[0];
                    bool off = !Directory.Exists(Path.Combine(game.Plugins, folder)) && Directory.Exists(Path.Combine(game.Off, folder));
                    swap.Put(file, Path.Combine(off ? game.Off : game.Plugins, relative));
                }
                if (AddsTo.Count > 0) done.Add($"New files for {string.Join(", ", AddsTo)} are installed.");

                // the player's own settings always win
                foreach (var file in FilesIn(Path.Combine(ModTree, "BepInEx", "config")))
                {
                    var target = Path.Combine(game.Folder, file.Substring(ModTree.Length + 1));
                    if (!File.Exists(target)) swap.Put(file, target);
                }
                swap.Keep();
            }
            var report = string.Join(" ", done);
            Store.Log(report);
            return report;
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
        readonly Stack<Action> undo = new Stack<Action>();
        int count;
        bool keep;

        /// <param name="backup">Where old files wait. Must be on the same drive as the files.</param>
        public FileSwap(string backup)
        {
            this.backup = backup;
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

        static void Delete(string file)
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
