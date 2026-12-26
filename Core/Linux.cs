using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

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
        /// The first three must stay in front of the others: Noto Sans and DejaVu Sans have one sign for "ffi" and one for "ffl", and
        /// Wine writes past the end of its memory when it puts three letters together (opentype_layout_delete_glyph in its dwrite).
        /// The manager then closed or froze as soon as a mod's summary had such a word in it.
        /// </summary>
        public const string Fonts = "Liberation Sans, Arial, Tahoma, Noto Sans, DejaVu Sans";

        /// <summary>Does the same for a copy of the game that runs in the manager's Wine. Replaced in the tests, which run on Windows.</summary>
        public static Action LetBepInExStart = () =>
            Registry.SetValue(@"HKEY_CURRENT_USER\Software\Wine\AppDefaults\Peripeteia.exe\DllOverrides", "winhttp", "native,builtin");

        /// <summary>Wine writes it like this: \??\Z:\home\marie. When no drive leads there, it is \??\unix\home\marie, which .NET can't open.</summary>
        public static string HomeFrom(string variable)
        {
            var path = Regex.Match(variable ?? "", @"^\\\?\?\\([A-Za-z]:\\.*)$");
            return path.Success ? path.Groups[1].Value : null;
        }

        /// <summary>Opens a web page in the player's Linux browser, or a folder in their file manager. A steam:// address opens Steam, but only in a Wine without Proton.</summary>
        public static void Open(string address) =>
            Process.Start(new ProcessStartInfo(Opener, $"\"{address}\"") { UseShellExecute = false })?.Dispose();

        /// <summary>
        /// Hands a steam:// address to the Linux Steam the way Steam's own tools do it: an open Steam reads what is written into its
        /// pipe. winebrowser.exe only finds the pipe of a normal Steam. Flatpak and Snap give Steam a home folder of its own.
        /// </summary>
        /// <returns>false when there is no open Steam.</returns>
        public static bool TellSteam(string address)
        {
            if (Home == null) return false;
            var line = Encoding.ASCII.GetBytes($"'~/.steam/root/ubuntu12_32/steam' '{address}'\n");
            foreach (var home in new[] { "", @".var\app\com.valvesoftware.Steam", @"snap\steam\common" })
            {
                var pipe = Path.Combine(Home, home, @".steam\steam.pipe");
                int problem = WriteToPipe(pipe, line);
                Store.Log($"{address} to {Outside(pipe)}: {(problem == 0 ? "done" : $"error {problem:X}")}");
                if (problem == 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Opens a Linux pipe for nothing but writing. With new FileStream(...) Wine would open it for reading as well, and then Linux
        /// says that all is well even if nobody is at the other end.
        /// </summary>
        /// <returns>0, or what went wrong. C000000E: nobody reads it, so Steam is closed. C000000F, C0000034, C000003A: there is no such pipe.</returns>
        static int WriteToPipe(string path, byte[] text)
        {
            path = @"\??\" + path;
            var letters = Marshal.StringToHGlobalUni(path);
            var size = (ushort)(path.Length * 2);
            var name = GCHandle.Alloc(new UnicodeString { Length = size, MaximumLength = size, Buffer = letters }, GCHandleType.Pinned);
            try
            {
                var file = new ObjectAttributes { Length = Marshal.SizeOf(typeof(ObjectAttributes)), ObjectName = name.AddrOfPinnedObject(), Attributes = IgnoreCase };
                int problem = NtCreateFile(out var handle, WriteData | Synchronize, ref file, out _, IntPtr.Zero, 0, ShareAll, OpenExisting, WaitUntilDone | NoFolder, IntPtr.Zero, 0);
                if (problem != 0) return problem;
                using (var pipe = new SafeFileHandle(handle, true))
                    return NtWriteFile(pipe, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out _, text, text.Length, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                name.Free();
                Marshal.FreeHGlobal(letters);
            }
        }

        const int WriteData = 0x2, Synchronize = 0x100000, ShareAll = 7, OpenExisting = 1, WaitUntilDone = 0x20, NoFolder = 0x40, IgnoreCase = 0x40;

        [StructLayout(LayoutKind.Sequential)]
        struct UnicodeString { public ushort Length, MaximumLength; public IntPtr Buffer; }

        [StructLayout(LayoutKind.Sequential)]
        struct ObjectAttributes { public int Length; public IntPtr RootDirectory, ObjectName; public int Attributes; public IntPtr SecurityDescriptor, SecurityQualityOfService; }

        [StructLayout(LayoutKind.Sequential)]
        struct IoStatus { public IntPtr Status, Information; }

        [DllImport("ntdll.dll")]
        static extern int NtCreateFile(out IntPtr handle, int access, ref ObjectAttributes file, out IoStatus result, IntPtr size,
            int attributes, int share, int disposition, int options, IntPtr extra, int extraLength);

        [DllImport("ntdll.dll")]
        static extern int NtWriteFile(SafeFileHandle handle, IntPtr done, IntPtr routine, IntPtr context, out IoStatus result, byte[] text, int length, IntPtr offset, IntPtr key);

        /// <summary>When something about a file or folder changed the last time (UTC), and unpacking it counts. Its other times are its author's.</summary>
        /// <returns>null when nobody knows.</returns>
        public static DateTime? Changed(string path)
        {
            using (var file = CreateFileW(path, ReadTimes, ShareAll, IntPtr.Zero, OpenExistingFile, FoldersToo, IntPtr.Zero))
                return !file.IsInvalid && GetFileInformationByHandleEx(file, 0, out var times, Marshal.SizeOf(typeof(Times))) && times.Changed > 0 ? DateTime.FromFileTimeUtc(times.Changed) : (DateTime?)null;
        }

        const int ReadTimes = 0x80, OpenExistingFile = 3, FoldersToo = 0x2000000;

        [StructLayout(LayoutKind.Sequential)]
        struct Times { public long Created, Used, Written, Changed; public int Attributes; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string path, int access, int share, IntPtr security, int disposition, int options, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out Times times, int size);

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
