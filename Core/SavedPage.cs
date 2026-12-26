using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PeripeteiaModManager
{
    /// <summary>
    /// A web page that the player's own browser has saved. That's how ModDB's list of addons gets here when this window can't show it.
    /// </summary>
    static class SavedPage
    {
        public static bool Is(string file) => new[] { ".html", ".htm", ".mhtml", ".mht" }.Any(e => file.EndsWith(e, StringComparison.OrdinalIgnoreCase));

        /// <returns>The page's HTML, or null when the file can't be read.</returns>
        public static string Read(string file)
        {
            try
            {
                var text = File.ReadAllText(file);
                return Path.GetExtension(file).StartsWith(".mht", StringComparison.OrdinalIgnoreCase) ? FirstPart(text) : text;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Store.Log($"Reading {file}: {e.Message}");
                return null;
            }
        }

        /// <summary>A page with all its pictures in one file is written like an e-mail. The first part is the page, and it has =3D for every = in it.</summary>
        static string FirstPart(string text)
        {
            var border = Regex.Match(text, "boundary=\"([^\"]+)\"").Groups[1].Value;
            var parts = text.Split(new[] { "--" + border }, 3, StringSplitOptions.None);
            if (border == "" || parts.Length < 3) return null;
            var page = new Regex(@"\r?\n\r?\n").Split(parts[1], 2).Last();
            return Regex.Replace(Regex.Replace(page, @"=[ \t]*\r?\n", ""), "(=[0-9A-Fa-f]{2})+",
                m => Encoding.UTF8.GetString(m.Value.Split('=').Skip(1).Select(b => Convert.ToByte(b, 16)).ToArray()));
        }

        /// <summary>Browsers put a page's pictures into a folder next to it.</summary>
        /// <param name="source">The picture's address on the page.</param>
        /// <returns>The picture's file, or null when it isn't there.</returns>
        public static string Beside(string file, string source)
        {
            if (source == null) return null;
            try
            {
                string folder = Path.GetDirectoryName(file).TrimEnd('\\') + "\\", picture = Path.GetFullPath(folder + Uri.UnescapeDataString(source));
                return picture.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && File.Exists(picture) ? picture : null;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException) { return null; }     // Windows doesn't allow such a name
        }
    }
}
