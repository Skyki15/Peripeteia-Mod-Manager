using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PeripeteiaModManager
{
    /// <summary>
    /// On Linux the manager runs in Wine, for example with Lutris. Most of it works there as on Windows. This is about the rest:
    /// Wine has no Edge for the ModDB tab, and it knows neither the Linux Steam nor the player's Linux folders.
    /// </summary>
    static class Linux
    {
        /// <summary>Wine tells every program where the player's Linux home folder is.</summary>
        static readonly string home = Environment.GetEnvironmentVariable("WINEHOMEDIR");

        // Only the tests change these five.
        public static bool Here = home != null;
        /// <summary>The player's Linux home folder, like Z:\home\marie. null when Wine doesn't show it.</summary>
        public static string Home = HomeFrom(home);
        /// <summary>Where Wine shows the Linux files.</summary>
        public static string Root = "Z:";
        /// <summary>The drive with the manager's own Wine in it. All other drives are Linux folders.</summary>
        public static string OwnDrive = "C:";
        /// <summary>Wine's program that hands an address over to Linux.</summary>
        public static string Opener = Path.Combine(Environment.SystemDirectory, "winebrowser.exe");

        /// <summary>Without this Wine takes its own winhttp.dll instead of the one that starts BepInEx.</summary>
        public const string LaunchOptions = "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%";

        /// <summary>
        /// The first of these that is there. The Windows fonts must not be in the list: Proton has a "Segoe UI" too, but that is
        /// Times New Roman under another name. Arial comes with Proton and Tahoma with every Wine.
        /// </summary>
        public const string Fonts = "Noto Sans, Liberation Sans, Arial, DejaVu Sans, Tahoma";

        /// <summary>Does the same for a copy of the game that runs in the manager's Wine. Replaced in the tests, which run on Windows.</summary>
        public static Action LetBepInExStart = () =>
            Registry.SetValue(@"HKEY_CURRENT_USER\Software\Wine\AppDefaults\Peripeteia.exe\DllOverrides", "winhttp", "native,builtin");

        /// <summary>Wine writes it like this: \??\Z:\home\marie. When no drive leads there, it is \??\unix\home\marie, which .NET can't open.</summary>
        public static string HomeFrom(string variable)
        {
            var path = Regex.Match(variable ?? "", @"^\\\?\?\\([A-Za-z]:\\.*)$");
            return path.Success ? path.Groups[1].Value : null;
        }

        /// <summary>Opens a web page in the player's Linux browser, or a steam:// address in the Linux Steam.</summary>
        public static void Open(string address) =>
            Process.Start(new ProcessStartInfo(Opener, $"\"{address}\"") { UseShellExecute = false })?.Dispose();

        /// <summary>A Linux path the way Wine shows it: /mnt/games is Z:\mnt\games. Other paths stay as they are.</summary>
        public static string InWine(string path) => path.StartsWith("/") ? Root + path.Replace('/', '\\') : path;

        /// <summary>The other way round, to show it to the player.</summary>
        public static string Outside(string path) =>
            Here && path.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase) ? path.Substring(Root.Length).Replace('\\', '/') : path;

        /// <summary>Where the Linux Steam may be. The last three are Ubuntu's own package, Flatpak and Snap.</summary>
        public static IEnumerable<string> SteamFolders() => Home == null ? new string[0] : new[]
        {
            @".local\share\Steam", @".steam\steam", @".steam\debian-installation",
            @".var\app\com.valvesoftware.Steam\.local\share\Steam", @"snap\steam\common\.local\share\Steam"
        }.Select(folder => Path.Combine(Home, folder));

        /// <summary>The player's downloads folder. It has another name in other languages, and Linux keeps that in a file.</summary>
        /// <returns>null when it can't be found.</returns>
        public static string Downloads()
        {
            if (Home == null) return null;
            foreach (var config in new[] { "WINE_HOST_XDG_CONFIG_HOME", "XDG_CONFIG_HOME" }.Select(Environment.GetEnvironmentVariable)
                         .Where(c => c != null && c.StartsWith("/")).Select(InWine).Concat(new[] { Home + @"\.config" }))
                try
                {
                    var file = Path.Combine(config, "user-dirs.dirs");
                    if (!File.Exists(file)) continue;
                    var line = Regex.Match(File.ReadAllText(file), "^\\s*XDG_DOWNLOAD_DIR\\s*=\\s*\"(.+)\"", RegexOptions.Multiline);
                    if (!line.Success) continue;
                    var folder = Regex.Replace(line.Groups[1].Value, @"\\(.)", "$1");
                    folder = folder.StartsWith("$HOME") ? Home + folder.Substring(5).Replace('/', '\\') : InWine(folder);
                    if (Directory.Exists(folder)) return Path.GetFullPath(folder).TrimEnd('\\');
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { Store.Log("Downloads folder: " + e.Message); }
            var usual = Path.Combine(Home, "Downloads");
            return Directory.Exists(usual) ? usual : null;
        }

        [DllImport("ntdll.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr wine_get_version();

        /// <summary>For the log: which Wine this is, and whether it uses its own .NET (Mono) or Microsoft's.</summary>
        public static string Version()
        {
            string wine;
            try { wine = Marshal.PtrToStringAnsi(wine_get_version()); }
            catch (EntryPointNotFoundException) { wine = "of an unknown version"; }
            return $"Wine {wine}, {(Type.GetType("Mono.Runtime") != null ? "Mono" : ".NET")} {Environment.Version}";
        }
    }
}
