using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Mono.Cecil;

namespace PeripeteiaModManager
{
    /// <summary>State of BepInEx, the program inside the game that loads the mods.</summary>
    enum Loader
    {
        Missing,
        /// <summary>BepInEx 5 or a Mono version. Peripeteia needs BepInEx 6 for IL2CPP.</summary>
        Wrong,
        /// <summary>Installed, but the game hasn't been started with it yet.</summary>
        NeverStarted,
        Ready
    }

    /// <summary>The game folder and what is in it.</summary>
    sealed class Game
    {
        const string SteamId = "1437760";

        public string Folder { get; }
        public string BepInEx => Path.Combine(Folder, "BepInEx");
        public string Plugins => Path.Combine(BepInEx, "plugins");
        /// <summary>Mods that are switched off wait here. BepInEx only loads what is in "plugins".</summary>
        public string Off => Path.Combine(BepInEx, "plugins-off");

        public Game(string folder) => Folder = Path.GetFullPath(folder);

        public static bool IsGame(string folder) =>
            !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "Peripeteia.exe"));

        /// <returns>null when the game isn't found.</returns>
        public static Game Find(string saved)
        {
            var folder = Candidates(saved).FirstOrDefault(IsGame);
            return folder == null ? null : new Game(folder);
        }

        static IEnumerable<string> Candidates(string saved)
        {
            yield return saved;
            // the manager may have been unpacked into the game folder
            for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent) yield return d.FullName;
            foreach (var library in SteamLibraries())
            {
                var apps = Path.Combine(library, "steamapps");
                yield return Path.Combine(apps, "common", SteamFolder(apps) ?? "Peripeteia");
            }
        }

        /// <summary>The name of the folder Steam installed the game into, null when it isn't in this library.</summary>
        static string SteamFolder(string apps)
        {
            var folder = Regex.Match(ReadText(Path.Combine(apps, $"appmanifest_{SteamId}.acf")), "\"installdir\"\\s+\"([^\"]+)\"");
            return folder.Success ? folder.Groups[1].Value : null;
        }

        static IEnumerable<string> SteamLibraries()
        {
            var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                     ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            foreach (var folder in Linux.SteamFolders().Concat(steam == null ? new string[0] : new[] { steam.Replace('/', '\\') }))
            {
                yield return folder;
                foreach (Match m in Regex.Matches(ReadText(Path.Combine(folder, "steamapps", "libraryfolders.vdf")), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var library = Linux.InWine(m.Groups[1].Value.Replace(@"\\", @"\"));
                    if (library.IndexOfAny(Path.GetInvalidPathChars()) < 0) yield return library;
                }
            }
        }

        static string ReadText(string file)
        {
            try { return File.Exists(file) ? File.ReadAllText(file) : ""; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
        }

        public Loader CheckLoader()
        {
            var core = Path.Combine(BepInEx, "core");
            if (!File.Exists(Path.Combine(core, "BepInEx.Unity.IL2CPP.dll")))
                return Directory.Exists(core) && Directory.EnumerateFiles(core, "BepInEx*.dll").Any() ? Loader.Wrong : Loader.Missing;
            if (!File.Exists(Path.Combine(Folder, "winhttp.dll"))) return Loader.Missing;   // starts BepInEx with the game
            var interop = Path.Combine(BepInEx, "interop");
            return Directory.Exists(interop) && Directory.EnumerateFiles(interop, "*.dll").Any() ? Loader.Ready : Loader.NeverStarted;
        }

        /// <summary>The names of the game's own classes. BepInEx writes them down at the first start, before that this is null.</summary>
        public HashSet<string> Classes()
        {
            var file = Path.Combine(BepInEx, "interop", "Assembly-CSharp.dll");
            if (!File.Exists(file)) return null;
            try
            {
                using (var module = ModuleDefinition.ReadModule(file)) return new HashSet<string>(module.Types.Select(t => t.FullName));
            }
            catch (Exception e)
            {
                Store.Log($"Reading {file}: {e.GetType().Name}, {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// What starts this copy of the game. Steam's own gets started by Steam, with the player's launch options, the overlay and
        /// the play time. Any other copy is started directly.
        /// </summary>
        public string Starter
        {
            get
            {
                var common = Path.GetDirectoryName(Folder.TrimEnd('\\'));
                var apps = common == null ? null : Path.GetDirectoryName(common);
                return apps != null && Path.GetFileName(Folder.TrimEnd('\\')).Equals(SteamFolder(apps), StringComparison.OrdinalIgnoreCase)
                    ? "steam://rungameid/" + SteamId : Path.Combine(Folder, "Peripeteia.exe");
            }
        }

        /// <summary>The Linux Steam runs its games in a Wine of their own (Proton), where the manager can't change anything.</summary>
        public bool IsInLinuxSteam => Linux.Here && Starter.StartsWith("steam:") && !Folder.StartsWith(Linux.OwnDrive, StringComparison.OrdinalIgnoreCase);

        public void Start()
        {
            if (IsRunning()) throw new UserError("Peripeteia is running already.");
            if (IsInLinuxSteam)
            {
                if (Linux.TellSteam(Starter)) return;
                Linux.Open(Starter);
                throw new UserError("The manager found no open Steam. If Steam doesn't open by itself now, open it and click \"Start game\" again.\n\nYou can also start the game in Steam itself. Your mods work there just the same.");
            }
            if (Linux.Here) Linux.LetBepInExStart();
            Process.Start(new ProcessStartInfo(Starter) { UseShellExecute = true, WorkingDirectory = Folder })?.Dispose();
        }

        /// <summary>Windows locks the files of loaded mods, so nothing can be changed while the game runs.</summary>
        public void MustBeClosed()
        {
            if (IsRunning()) throw new UserError("Peripeteia is running. Close the game first, then try again.");
        }

        bool IsRunning()
        {
            foreach (var process in Process.GetProcessesByName("Peripeteia"))
                using (process)
                {
                    string file = null;
                    try { file = process.MainModule?.FileName; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { }
                    if (file == null || string.Equals(Path.GetDirectoryName(file), Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
                }
            return false;
        }
    }
}
