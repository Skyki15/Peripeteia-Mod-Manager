using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace PeripeteiaModManager
{
    /// <summary>One mod in modlist.json. README.md explains the fields.</summary>
    [DataContract]
    sealed class ListedMod
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "author")] public string Author { get; set; }
        [DataMember(Name = "guid")] public string Guid { get; set; }
        [DataMember(Name = "version")] public string Version { get; set; }
        [DataMember(Name = "worksWith")] public string WorksWith { get; set; }
        [DataMember(Name = "about")] public string About { get; set; }
        [DataMember(Name = "page")] public string Page { get; set; }
        [DataMember(Name = "md5")] public string Md5 { get; set; }
        [DataMember(Name = "picture")] public string Picture { get; set; }
    }

    /// <summary>
    /// The list of known mods with their newest versions. It lives on GitHub, so it can change without a new manager.
    /// Without internet the last downloaded list is used, or the one that came with the manager.
    /// </summary>
    [DataContract]
    sealed class ModList
    {
        const string Url = "https://raw.githubusercontent.com/Skyki15/Peripeteia-Mod-Manager/main/modlist.json";
        static string Bundled => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "modlist.json");
        static string Saved => Path.Combine(Store.Folder, "modlist.json");

        /// <summary>The day of the last change, like 2026-12-23.</summary>
        [DataMember(Name = "updated")] public string Updated { get; set; }
        /// <summary>Name of the newest game update.</summary>
        [DataMember(Name = "gameUpdate")] public string GameUpdate { get; set; }
        /// <summary>Newest version of this manager, and where to get it.</summary>
        [DataMember(Name = "managerVersion")] public string ManagerVersion { get; set; }
        [DataMember(Name = "managerPage")] public string ManagerPage { get; set; }
        [DataMember(Name = "mods")] public List<ListedMod> Mods { get; set; }

        public static ModList Parse(string text)
        {
            var list = Json.Read<ModList>(text);
            if (list?.Mods == null) throw new SerializationException("no \"mods\" in the list");
            foreach (var bad in list.Mods.Where(m => m == null || string.IsNullOrWhiteSpace(m.Name) || string.IsNullOrWhiteSpace(m.Guid)
                                                     || string.IsNullOrWhiteSpace(m.Version) || !ModDB.IsPage(m.Page)).ToList())
            {
                Store.Log($"Mod list: \"{bad?.Name}\" left out, it needs a name, a guid, a version and a page on moddb.com");
                list.Mods.Remove(bad);
            }
            foreach (var mod in list.Mods.Where(m => m.Picture != null && !Pictures.IsAddress(m.Picture)))
            {
                Store.Log($"Mod list: the picture of \"{mod.Name}\" has to be on {Pictures.Server}");
                mod.Picture = null;
            }
            return list;
        }

        public ListedMod Find(Mod mod) => Mods.FirstOrDefault(m => mod.Has(m.Guid));

        /// <summary>The newest list on this computer.</summary>
        public static ModList Local()
        {
            var lists = new[] { Saved, Bundled }.Select(Load).Where(l => l != null).ToList();
            return lists.OrderByDescending(l => l.Updated ?? "", StringComparer.Ordinal).FirstOrDefault()?.WithPictures()
                   ?? new ModList { Mods = new List<ListedMod>() };
        }

        /// <summary>A mod that has no picture in this list gets the one from the list that came with the manager.</summary>
        ModList WithPictures()
        {
            var bundled = Load(Bundled);
            foreach (var mod in Mods.Where(m => m.Picture == null))
                mod.Picture = bundled?.Mods.FirstOrDefault(m => m.Guid == mod.Guid)?.Picture;
            return this;
        }

        static ModList Load(string file)
        {
            try { return File.Exists(file) ? Parse(File.ReadAllText(file)) : null; }
            catch (Exception e) { Store.Log($"{file}: {e.Message}"); return null; }
        }

        /// <returns>null when the list can't be reached or has a mistake in it.</returns>
        public static async Task<ModList> Download()
        {
            try
            {
                var text = await Web.GetText(Url).ConfigureAwait(false);
                var list = Parse(text);
                File.WriteAllText(Saved, text);
                return list.WithPictures();
            }
            catch (Exception e) { Store.Log($"Mod list from GitHub: {e.Message}"); return null; }
        }
    }

    static class ModDB
    {
        public const string Addons = "https://www.moddb.com/games/peripeteia/addons";

        /// <summary>True for addresses of ModDB (IndieDB and DBolical belong to it).</summary>
        public static bool Owns(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http")
            && new[] { "moddb.com", "indiedb.com", "dbolical.com" }.Any(h => uri.Host == h || uri.Host.EndsWith("." + h));

        /// <summary>The page that says "Wait for the download to begin". ModDB normally shows it on top of the mod's page.</summary>
        public static bool IsWaitingPage(string address) => Owns(address) && new Uri(address).AbsolutePath.Contains("/start/");

        public static bool IsPage(string address) => Owns(address) && address.StartsWith("https://");
    }
}
