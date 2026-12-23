using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PeripeteiaModManager
{
    /// <summary>
    /// The newest addons on ModDB with their current pictures. This is the RSS feed that ModDB offers for programs, not the web page.
    /// It only has the ten newest, so the mod list names the pictures of the others.
    /// </summary>
    sealed class Feed
    {
        /// <summary>Only the tests change this.</summary>
        public static string Address = "https://rss.moddb.com/games/peripeteia/addons/feed/rss.xml";
        static string Saved => Path.Combine(Store.Folder, "addons.xml");

        sealed class Addon
        {
            public string Name, Page, Picture;
        }

        readonly List<Addon> addons = new List<Addon>();

        public static Feed Parse(string text)
        {
            var feed = new Feed();
            foreach (var item in XDocument.Parse(text).Descendants("item"))
            {
                // the feed names a large picture, ModDB's own list of addons shows the small one
                var picture = item.Element("enclosure")?.Attribute("url")?.Value.Replace("/thumb_620x2000/", "/crop_120x90/");
                if (Pictures.IsAddress(picture))
                    feed.addons.Add(new Addon { Name = item.Element("title")?.Value.Trim(), Page = item.Element("link")?.Value.Trim(), Picture = picture });
            }
            return feed;
        }

        /// <param name="page">The mod's page on ModDB, or null when it isn't known. Then the name has to be the same.</param>
        /// <returns>The address of the mod's picture, or null.</returns>
        public string Picture(string page, string name) =>
            addons.FirstOrDefault(a => string.Equals(page == null ? a.Name : a.Page, page ?? name, StringComparison.OrdinalIgnoreCase))?.Picture;

        /// <summary>The feed as it was the last time.</summary>
        public static Feed Local()
        {
            try { if (File.Exists(Saved)) return Parse(File.ReadAllText(Saved)); }
            catch (Exception e) { Store.Log($"{Saved}: {e.Message}"); }
            return new Feed();
        }

        /// <returns>null when there is nothing newer. The feed asks programs to wait three hours before they load it again.</returns>
        public static async Task<Feed> Download()
        {
            try
            {
                if (File.Exists(Saved) && File.GetLastWriteTime(Saved) > DateTime.Now.AddHours(-3)) return null;
                var text = await Web.GetText(Address).ConfigureAwait(false);
                var feed = Parse(text);
                File.WriteAllText(Saved, text);
                return feed;
            }
            catch (Exception e) { Store.Log($"Addon feed from ModDB: {e.Message}"); return null; }
        }
    }
}
