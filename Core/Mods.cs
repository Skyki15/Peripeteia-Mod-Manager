using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Mono.Cecil;
using static PeripeteiaModManager.Texts;

namespace PeripeteiaModManager
{
    /// <summary>What a mod's DLL says about itself in its [BepInPlugin] line.</summary>
    sealed class Plugin
    {
        public string File, Guid, Name, Version;
        /// <summary>Of the DLL. The version alone doesn't say whether it's the one from ModDB.</summary>
        public string Md5;
        bool loads;                                     // BepInEx would load it in Peripeteia
        List<string> needs = new List<string>();        // the classes of its game that it uses

        /// <summary>
        /// Is it a mod for Peripeteia? Its file tells: BepInEx has to be able to load it, and the game has to have the classes that it uses.
        /// A few may be missing, because game updates change them. A mod for another game lacks nearly all of them.
        /// </summary>
        /// <param name="classes">Those of the game, see <see cref="Game.Classes"/>. null when nobody knows them yet.</param>
        public bool Fits(HashSet<string> classes) => loads && (classes == null || needs.Count(classes.Contains) * 2 >= needs.Count);

        /// <summary>The rules of BepInEx itself: the class has to be one for games like this, and a [BepInProcess] line names the only game it is for.</summary>
        static bool Loads(TypeDefinition type)
        {
            var kind = type.BaseType?.FullName ?? "";       // when it isn't from BepInEx, but for example from a library, nothing speaks against it
            var games = type.CustomAttributes.Where(a => a.AttributeType.FullName == "BepInEx.BepInProcess" && a.ConstructorArguments.Count == 1)
                .Select(a => (a.ConstructorArguments[0].Value as string ?? "").Replace(".exe", "")).ToList();
            return (kind == "BepInEx.Unity.IL2CPP.BasePlugin" || !kind.StartsWith("BepInEx."))
                   && (games.Count == 0 || games.Contains("Peripeteia", StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>The player's own copy of this plugin, if that one is newer. Of several copies BepInEx loads the newest that is switched on.</summary>
        public Plugin NewerIn(IEnumerable<Mod> mods)
        {
            var mine = mods.SelectMany(m => m.Plugins, (mod, plugin) => new { mod.On, plugin })
                .Where(c => c.plugin.Guid.Equals(Guid, StringComparison.OrdinalIgnoreCase)).OrderByDescending(c => c.On)
                .ThenByDescending(c => c.plugin.Version, Comparer<string>.Create(Versions.Compare)).FirstOrDefault()?.plugin;
            return mine != null && Versions.Compare(Version, mine.Version) < 0 ? mine : null;
        }

        static readonly ConcurrentDictionary<string, KeyValuePair<string, List<Plugin>>> known =
            new ConcurrentDictionary<string, KeyValuePair<string, List<Plugin>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The plugins in a DLL, read without running it. Empty when it isn't a mod.</summary>
        public static List<Plugin> Read(string file)
        {
            string md5 = null;
            var plugins = new List<Plugin>();
            try
            {
                md5 = Package.Md5(file);        // two versions can have the same size, and a .zip can give them the same time
                if (known.TryGetValue(file, out var old) && old.Key == md5) return old.Value;
                using (var module = ModuleDefinition.ReadModule(file, new ReaderParameters { InMemory = true }))
                {
                    foreach (var type in module.Types)
                        foreach (var attribute in type.CustomAttributes)
                            if (attribute.AttributeType.FullName == "BepInEx.BepInPlugin" && attribute.ConstructorArguments.Count >= 3)
                                plugins.Add(new Plugin
                                {
                                    File = file,
                                    Guid = attribute.ConstructorArguments[0].Value as string ?? "",
                                    Name = attribute.ConstructorArguments[1].Value as string ?? "",
                                    Version = attribute.ConstructorArguments[2].Value as string ?? "",
                                    Md5 = md5,
                                    loads = Loads(type)
                                });
                    if (plugins.Count > 0)
                    {
                        var needs = module.GetTypeReferences().Where(t => !t.IsNested && t.Scope.Name == "Assembly-CSharp").Select(t => t.FullName).ToList();
                        plugins.ForEach(p => p.needs = needs);
                    }
                }
            }
            catch (BadImageFormatException) { }     // not .NET, so not a mod
            catch (Exception e) { Store.Log($"Reading {file}: {e.GetType().Name}, {e.Message}"); }     // damaged or scrambled
            known[file] = new KeyValuePair<string, List<Plugin>>(md5, plugins);
            return plugins;
        }
    }

    /// <summary>One mod on the disk: a folder with a mod DLL in it, or a DLL lying loose in "plugins".</summary>
    sealed class Mod
    {
        public string Path;
        /// <summary>The same path, seen from "plugins" (or "plugins-off").</summary>
        public string Relative;
        public bool IsFolder, On;
        public List<Plugin> Plugins;
        /// <summary>It came here at this time or later (UTC).</summary>
        public DateTime Since;
        /// <summary>It was unpacked, and <see cref="Since"/> says exactly when. Otherwise its DLL was made on this PC, or written over an older one.</summary>
        public bool Unpacked;

        /// <summary>The one that stands for the mod: named like its folder, else the newest.</summary>
        public Plugin Main => Plugins
            .OrderByDescending(p => Same(System.IO.Path.GetFileNameWithoutExtension(p.File), System.IO.Path.GetFileName(Path)))
            .ThenByDescending(p => p.Version, Comparer<string>.Create(Versions.Compare)).First();

        public bool Has(string guid) => Plugins.Any(p => Same(p.Guid, guid));
        public bool IsCopyOf(Mod other) => Plugins.Any(p => other.Has(p.Guid));

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>All mods in the game folder, switched on or off.</summary>
        public static List<Mod> In(Game game) => In(game.Plugins, true).Concat(In(game.Off, false)).ToList();

        public static List<Mod> In(string root, bool on)
        {
            var found = new List<Mod>();
            if (!Directory.Exists(root)) return found;
            foreach (var file in Directory.GetFiles(root, "*.dll"))
                Add(file, false, Plugin.Read(file));
            foreach (var folder in Directory.GetDirectories(root)) Search(folder);
            return found;

            // The first folder on the way down with a mod DLL in it is the mod, everything below belongs to it.
            void Search(string folder)
            {
                if (Directory.GetFiles(folder, "*.dll").Any(f => Plugin.Read(f).Count > 0))
                    Add(folder, true, Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories).SelectMany(Plugin.Read).ToList());
                else
                    foreach (var sub in Directory.GetDirectories(folder)) Search(sub);
            }

            void Add(string path, bool isFolder, List<Plugin> plugins)
            {
                if (plugins.Count == 0) return;
                var mod = new Mod { Path = path, Relative = path.Substring(root.Length).TrimStart('\\'), IsFolder = isFolder, On = on, Plugins = plugins };
                mod.ReadTime();
                found.Add(mod);
            }
        }

        public void ReadTime()
        {
            Since = Arrival(Main.File, IsFolder);
            Unpacked = Since - File.GetLastWriteTimeUtc(Main.File) > TimeSpan.FromHours(1);
        }

        /// <summary>
        /// When a file or folder came here (UTC). One that was unpacked keeps the time when its author wrote it, but Windows also knows when it was put here.
        /// And some browsers write a new download over an old one.
        /// Linux doesn't tell when a file was put here, only when something about it changed. Moving it counts too, so that is only good for files in a folder of their own.
        /// </summary>
        /// <param name="inFolder">It's a folder, or a file in a folder that was unpacked as a whole.</param>
        public static DateTime Arrival(string path, bool inFolder)
        {
            if (Linux.Here && inFolder && Linux.Changed(path) is DateTime changed) return changed;
            DateTime here = File.GetCreationTimeUtc(path), written = File.GetLastWriteTimeUtc(path);
            return here > written ? here : written;
        }

        /// <summary>Switches the mod on or off by moving it between "plugins" and "plugins-off".</summary>
        public void Switch(Game game, bool on)
        {
            if (on == On) return;
            game.MustBeClosed();
            if (on)
            {
                var other = In(game.Plugins, true).FirstOrDefault(IsCopyOf);
                if (other != null)
                    throw new UserError("Another copy of {0} is already on ({1}, in {2}). Switch that one off first.", Main.Name, other.Main.Version, "plugins\\" + other.Relative);
            }
            var target = System.IO.Path.Combine(on ? game.Plugins : game.Off, Relative);
            if (File.Exists(target) || Directory.Exists(target))
                throw new UserError("There is already something called \"{0}\" in {1}. Rename or delete one of the two first.", Relative, on ? "plugins" : "plugins-off");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
            Directory.Move(Path, target);       // moves single files too
            Store.Log($"Switched {(on ? "on" : "off")}: {Main.Name} {Main.Version} ({Relative})");
            Path = target;
            On = on;
        }

        public void Remove(Game game)
        {
            game.MustBeClosed();
            Trash.Put(Path);
            Store.Log($"Removed: {Main.Name} {Main.Version} ({Path})");
        }
    }

    /// <summary>The Recycle Bin. On Linux Wine puts things into the desktop's trash, and the manager calls it that in English.</summary>
    static class Trash
    {
        /// <summary>Replaced in the tests, so they don't fill the real one.</summary>
        public static Action<string> Put = path =>
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UserError("{0} is a link to another place. Remove it by hand.", Linux.Outside(path));
            var job = new Job { What = Delete, From = path + "\0", Flags = AllowUndo | NoQuestion | NoProgress | WarnIfGone };
            int error = SHFileOperationW(ref job);
            if (job.Stopped) throw new UserError("It was not removed.");
            if (error != 0) throw new IOException(T("It couldn't be put into the Recycle Bin (error {0}).", error));
        };

        const uint Delete = 3;
        const ushort AllowUndo = 0x40, NoQuestion = 0x10, NoProgress = 0x4;
        /// <summary>Asks after all when it can't go into the Recycle Bin and would be deleted for good.</summary>
        const ushort WarnIfGone = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Job
        {
            public IntPtr Window;
            public uint What;
            public string From, To;         // a list: another \0 marks its end
            public ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] public bool Stopped;
            public IntPtr NewNames;
            public string Title;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref Job job);
    }
}
