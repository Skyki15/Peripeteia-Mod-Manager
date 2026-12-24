using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PeripeteiaModManager
{
    /// <summary>A skin for the mod Marie's Wardrobe: a folder with a skin.txt, and pictures or a model next to it.</summary>
    sealed class Skin
    {
        /// <summary>The guid of Marie's Wardrobe.</summary>
        public const string Wardrobe = "community.peripeteia.characterskinchanger";
        public const string WardrobePage = ModDB.Addons + "/maries-wardrobe";

        public string Folder, Name, Author;

        /// <returns>null when Marie's Wardrobe wouldn't show it.</returns>
        public static Skin Read(string folder)
        {
            var file = Path.Combine(folder, "skin.txt");
            if (!File.Exists(file)) return null;
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var line in File.ReadLines(file).Take(500).Select(l => l.Trim()).Where(l => !l.StartsWith("#") && !l.StartsWith("//")))
                {
                    int equals = line.IndexOf('=');
                    if (equals > 0 && equals < line.Length - 1) values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Store.Log($"Reading {file}: {e.Message}"); }
            string Value(string key) => values.TryGetValue(key, out var value) ? value : null;
            return Value("base") == null ? null : new Skin { Folder = folder, Name = Value("name") ?? Path.GetFileName(folder), Author = Value("author") };
        }

        /// <summary>Marie's Wardrobe, the copy that is switched on if there are two. null when it isn't installed.</summary>
        public static Mod WardrobeIn(IEnumerable<Mod> mods) => mods.Where(m => m.Has(Wardrobe)).OrderByDescending(m => m.On).FirstOrDefault();

        /// <summary>Where Marie's Wardrobe looks for skins: next to its DLL. Without the mod it's the place where the mod will be.</summary>
        public static string Home(Game game, IEnumerable<Mod> mods)
        {
            var dll = WardrobeIn(mods)?.Plugins.First(p => p.Guid.Equals(Wardrobe, StringComparison.OrdinalIgnoreCase)).File;
            return Path.Combine(dll == null ? Path.Combine(game.Plugins, "MariesWardrobe") : Path.GetDirectoryName(dll), "Skins");
        }

        public static List<Skin> In(string home) =>
            Directory.Exists(home) ? Directory.GetDirectories(home).Select(Read).Where(s => s != null).ToList() : new List<Skin>();

        public void Remove()
        {
            Trash.Put(Folder);
            Store.Log($"Removed the skin {Name} ({Folder})");
        }
    }
}
