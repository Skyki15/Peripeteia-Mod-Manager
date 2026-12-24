using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PeripeteiaModManager
{
    /// <summary>One addon as ModDB shows it.</summary>
    [DataContract]
    sealed class Addon
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "page")] public string Page { get; set; }
        /// <summary>The address of its picture.</summary>
        [DataMember(Name = "picture")] public string Picture { get; set; }
        /// <summary>The guids of the mods that were downloaded there.</summary>
        [DataMember(Name = "mods", EmitDefaultValue = false)] public List<string> Mods { get; set; }
    }

    /// <summary>
    /// The addons that the manager has seen on ModDB. From here every mod gets its picture and its page by itself, nobody has to add it anywhere.
    /// They come from the RSS feed that ModDB offers for programs, which only has the ten newest, and from the pages that the player
    /// opens in the ModDB tab. The manager never opens a page for this.
    /// </summary>
    [DataContract]
    sealed class KnownAddons
    {
        /// <summary>Only the tests change this.</summary>
        public static string Feed = "https://rss.moddb.com/games/peripeteia/addons/feed/rss.xml";
        static string Saved => Path.Combine(Store.Folder, "addons.json");

        /// <summary>
        /// Runs in the page that is open in the ModDB tab: which addons are in a list there, and which one is the page about?
        /// The "og:" lines are the ones that chat programs use for a preview of a link.
        /// </summary>
        public const string Script = @"(() => {
            const about = what => document.querySelector(`meta[property=""og:${what}""]`)?.content;
            return [...document.querySelectorAll('a.image[href*=""/games/peripeteia/""] > img')]
                .map(i => ({ name: i.parentNode.title, page: i.parentNode.href, picture: i.src }))
                .concat({ name: about('title'), page: about('url'), picture: about('image') });
        })()";

        /// <summary>When the feed was loaded the last time, in ticks (UTC).</summary>
        [DataMember(Name = "feedLoaded")] public long FeedLoaded { get; set; }
        [DataMember(Name = "addons")] public List<Addon> Addons { get; set; }

        public static KnownAddons Load()
        {
            try
            {
                if (File.Exists(Saved) && Json.Read<KnownAddons>(File.ReadAllText(Saved)) is KnownAddons known && known.Addons != null) return known;
            }
            catch (Exception e) { Store.Log($"{Saved}: {e.Message}"); }
            return new KnownAddons { Addons = new List<Addon>() };
        }

        void Save()
        {
            try { File.WriteAllText(Saved, Json.Write(this)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Store.Log($"{Saved}: {e.Message}"); }
        }

        /// <summary>Looks for new addons and changed pictures. The feed asks programs to wait three hours before they load it again.</summary>
        public async Task LoadFeed()
        {
            if (Math.Abs(DateTime.UtcNow.Ticks - FeedLoaded) < TimeSpan.FromHours(3).Ticks) return;
            try
            {
                var feed = XDocument.Parse(await Web.GetText(Feed));
                FeedLoaded = DateTime.UtcNow.Ticks;
                Learn(feed.Descendants("item").Select(i => new Addon
                {
                    Name = i.Element("title")?.Value.Trim(),
                    Page = i.Element("link")?.Value.Trim(),
                    Picture = i.Element("enclosure")?.Attribute("url")?.Value
                }));
                Save();
            }
            catch (Exception e) { Store.Log($"Addon feed from ModDB: {e.Message}"); }
        }

        /// <param name="found">What <see cref="Script"/> has found on a page.</param>
        /// <returns>Whether something was new.</returns>
        public bool LearnPage(string found) => Learn(Json.Read<List<Addon>>(found) ?? new List<Addon>());

        bool Learn(IEnumerable<Addon> seen)
        {
            bool news = false;
            foreach (var addon in seen)
            {
                string page = Plain(addon.Page), picture = Small(addon.Picture);
                if (page == null || !Pictures.IsAddress(picture) || !picture.Contains("/downloads/")) continue;     // the other pictures belong to games, news or members
                var known = At(page);
                if (known != null && known.Name == addon.Name && known.Picture == picture) continue;
                if (known == null) Addons.Add(known = new Addon { Page = page });
                known.Name = addon.Name;
                known.Picture = picture;
                news = true;
            }
            if (news) Save();
            return news;
        }

        /// <summary>Remembers which page mods came from. Their own names can be quite different from the name on ModDB.</summary>
        /// <param name="mods">Those that aren't in the mod list. It knows the pages of the others.</param>
        /// <param name="pack">There were several mods in the file. Then the page is only for those that have no addon of their own.</param>
        public void Installed(IEnumerable<Mod> mods, string page, bool pack)
        {
            var addon = At(page);
            if (addon == null) return;
            foreach (var mod in mods.Select(m => m.Main).Where(m => !pack || Of(m.Guid, m.Name) == null))
            {
                foreach (var other in Addons) other.Mods?.RemoveAll(guid => guid.Equals(mod.Guid, StringComparison.OrdinalIgnoreCase));
                (addon.Mods = addon.Mods ?? new List<string>()).Add(mod.Guid);
            }
            Save();
        }

        /// <param name="page">The mod's page, or null when it isn't in the mod list.</param>
        /// <param name="guid">null when it isn't installed.</param>
        /// <returns>The mod's addon, or null when the manager hasn't seen it on ModDB yet.</returns>
        public Addon Find(string page, string guid, string name) => page == null ? Of(guid, name) : At(page);

        Addon Of(string guid, string name) => Addons.FirstOrDefault(a => a.Mods != null && a.Mods.Contains(guid, StringComparer.OrdinalIgnoreCase)) ?? Named(name);

        Addon At(string page) => Plain(page) is string plain ? Addons.FirstOrDefault(a => a.Page.Equals(plain, StringComparison.OrdinalIgnoreCase)) : null;

        /// <summary>The addon with this name, or almost this name. No picture is better than a wrong one, so there must be no doubt.</summary>
        Addon Named(string name)
        {
            var key = Key(name);
            if (key == "") return null;
            var same = Addons.Where(a => a.Page.StartsWith(ModDB.Addons + "/", StringComparison.OrdinalIgnoreCase) && Key(a.Name) == key).ToList();
            return same.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? (same.Count == 1 ? same[0] : null);
        }

        /// <summary>A name without spaces, signs and the words that don't say which mod it is: "Peripeteia Sliding Addon" and "SlidingMod" are both "sliding".</summary>
        static string Key(string name) => string.Concat(Regex.Split(name ?? "", @"[^\p{L}\p{N}]+|(?<=\p{Ll})(?=\p{Lu})")
            .Select(word => word.ToLowerInvariant()).Where(word => word != "peripeteia" && word != "addon" && word != "mod"));

        /// <summary>A page's address without the parts after ? and #, or null when it isn't on ModDB.</summary>
        static string Plain(string page) => ModDB.IsPage(page) ? new Uri(page).GetLeftPart(UriPartial.Path).TrimEnd('/') : null;

        /// <summary>ModDB has each picture in several sizes. This is the one in its own list of addons.</summary>
        static string Small(string picture) =>
            Regex.Replace(picture ?? "", @"/(cache/)?images/downloads/([\d/]+)/((thumb|crop)_\d+x\d+/)?([^/]+)$", "/cache/images/downloads/$2/crop_120x90/$5");
    }
}
