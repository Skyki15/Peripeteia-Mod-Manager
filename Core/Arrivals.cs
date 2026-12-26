using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace PeripeteiaModManager
{
    /// <summary>
    /// Notices the mods and saved pages that the player's own browser puts into the downloads folder. Browsers only give a file its real name
    /// when it is complete, so a new file just has to stay the same from one look to the next.
    /// </summary>
    sealed class Arrivals
    {
        public string Folder { get; }
        readonly Dictionary<string, string> known;      // files that were there before or have been reported, with their size and time
        Dictionary<string, string> before;              // what the last look showed

        /// <summary>Everything that is in the folder now is old.</summary>
        public Arrivals(string folder)
        {
            Folder = folder;
            before = Files();
            known = new Dictionary<string, string>(before, before.Comparer);
        }

        /// <returns>The files that have come since. Each one is reported once.</returns>
        public List<string> Look()
        {
            Dictionary<string, string> now;
            try { now = Files(); }
            catch (Win32Exception) { return new List<string>(); }       // a drive that is gone for a moment

            bool In(Dictionary<string, string> files, KeyValuePair<string, string> file) => files.TryGetValue(file.Key, out var stamp) && stamp == file.Value;
            var come = now.Where(f => In(before, f) && !In(known, f) && IsFree(f.Key)).ToList();
            foreach (var file in come) known[file.Key] = file.Value;
            before = now;
            return come.Select(f => f.Key).ToList();
        }

        /// <summary>Windows locks a file as long as somebody writes it.</summary>
        static bool IsFree(string file)
        {
            try { using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// The .zip, .7z and .rar files and web pages in the folder. Asks Windows directly, because .NET gives up on the whole folder when one name in it
        /// has a character that only Linux allows, like |
        /// </summary>
        Dictionary<string, string> Files()
        {
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var search = FindFirstFileW(Path.Combine(Folder, "*"), out var entry);
            if (search == new IntPtr(-1)) throw new Win32Exception();
            try
            {
                do
                {
                    bool usable = (entry.Attributes & FileAttributes.Directory) == 0 && entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
                    // Firefox reserves the name with an empty file
                    if (usable && (Package.IsArchive(entry.Name) || SavedPage.Is(entry.Name)) && (entry.SizeLow | entry.SizeHigh) != 0)
                        files[Path.Combine(Folder, entry.Name)] = $"{entry.SizeHigh}|{entry.SizeLow}|{entry.Written}";
                } while (FindNextFileW(search, out entry));
            }
            finally { FindClose(search); }
            return files;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct Entry
        {
            public FileAttributes Attributes;
            public long Created, Used, Written;
            public uint SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileW(string path, out Entry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFileW(IntPtr search, out Entry entry);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr search);

        // ---------------------------------------------------------------- where to look

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid folder, uint flags, IntPtr token);

        /// <summary>Looks into the folder that browsers download to, if the player hasn't told them otherwise.</summary>
        /// <returns>null when it can't be found.</returns>
        public static Arrivals InUsualFolder()
        {
            try
            {
                var folder = Linux.Here ? Linux.Downloads() : SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero);
                return folder == null ? null : new Arrivals(folder);
            }
            catch (Exception e) when (e is ExternalException || e is IOException)      // a Win32Exception is one too
            {
                Store.Log("Downloads folder: " + e.Message);
                return null;
            }
        }
    }
}
