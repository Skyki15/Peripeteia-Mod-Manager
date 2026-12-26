using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PeripeteiaModManager
{
    /// <summary>
    /// ModDB's pages. ModDB only shows them to browsers, not to programs. So the manager never loads one by itself: it reads those that the
    /// player opens in the ModDB tab, or saves with another browser. What ModDB has for programs is a feed with the newest addons, without their files and changes.
    /// </summary>
    static class ModDB
    {
        const string Site = "https://www.moddb.com", ListPath = "/games/peripeteia/addons";
        public const string Addons = Site + ListPath;
        /// <summary>The same list, with the last change at the top. This is ModDB's own link "Updated".</summary>
        public const string Updates = Addons + "?" + ByChange, ByChange = "sort=dateup-desc";
        /// <summary>The page of this manager.</summary>
        public const string Manager = Addons + "/peripeteia-mod-manager";
        /// <summary>The rest is on more pages.</summary>
        public const int MostInList = 30;
        /// <summary>Only the tests change this.</summary>
        public static string Feed = "https://rss.moddb.com/games/peripeteia/addons/feed/rss.xml";

        /// <summary>True for addresses of ModDB (IndieDB and DBolical belong to it).</summary>
        public static bool Owns(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http")
            && new[] { "moddb.com", "indiedb.com", "dbolical.com" }.Any(h => uri.Host == h || uri.Host.EndsWith("." + h));

        /// <summary>The page that says "Wait for the download to begin". ModDB normally shows it on top of the mod's page.</summary>
        public static bool IsWaitingPage(string address) => Owns(address) && new Uri(address).AbsolutePath.Contains("/start/");

        public static bool IsPage(string address) => Owns(address) && address.StartsWith("https://");

        /// <summary>The page of an addon for Peripeteia.</summary>
        public static bool IsAddon(string address) => address != null && address.StartsWith(Addons + "/", StringComparison.OrdinalIgnoreCase);

        /// <summary>The first page of all addons, in any order. When the player has filtered it, some can be missing.</summary>
        public static bool IsList(string address) => Owns(address) && Regex.IsMatch(new Uri(address).PathAndQuery, $"^{ListPath}/?(\\?sort=[^&]*)?$");

        /// <summary>
        /// Which list of addons that is on a page that a browser has saved. Not every browser writes the address into the file, so this goes by the page itself.
        /// </summary>
        /// <returns>The list's address, or null when it's another page or only a part of the addons.</returns>
        public static string ListOn(string html)
        {
            var form = Regex.Match(html, "<form\\s[^>]*name=\"filterform\".*?</form>", RegexOptions.Singleline).Value;
            if (Attribute(form, "action")?.TrimEnd('/') != Addons || !html.Contains("</html>")) return null;
            if (Regex.IsMatch(form, "name=\"kw\"[^>]*\\svalue=\"[^\"]") || Regex.IsMatch(form, "<option\\s+value=\"[^\"]+\"[^>]*\\sselected")) return null;     // filtered
            var changes = List(html).Select(a => a.Changed).ToList();
            if (html.Contains(ListPath + "/page/") && changes.Count < MostInList) return null;      // the last page
            return changes.SequenceEqual(changes.OrderByDescending(c => c, StringComparer.Ordinal)) ? Updates : Addons;
        }

        /// <summary>The newest addons, with their whole summary.</summary>
        public static List<Addon> InFeed(string xml) => XDocument.Parse(xml).Descendants("item").Select(i => new Addon
        {
            Name = Line(i.Element("title")?.Value),
            Page = i.Element("link")?.Value.Trim(),
            Picture = i.Element("enclosure")?.Attribute("url")?.Value,
            About = Line(i.Descendants(XName.Get("description", "http://search.yahoo.com/mrss/")).FirstOrDefault()?.Value)
        }).ToList();

        /// <summary>The addons for Peripeteia in one of ModDB's lists, with the time of their last change and the beginning of their summary.</summary>
        public static List<Addon> List(string html)
        {
            var found = new List<Addon>();
            foreach (var part in Regex.Split(html, "<div\\s+class=\"row rowcontent").Skip(1))
            {
                string row = part.Substring(0, Math.Max(0, part.IndexOf("</div>", StringComparison.Ordinal)));
                var title = Regex.Match(row, "<h4>\\s*(<a\\s[^>]*>)(.*?)</a>", RegexOptions.Singleline);
                string page = Attribute(title.Groups[1].Value, "href");
                if (page != null && page.StartsWith("/")) page = Site + page;
                if (!IsAddon(page)) continue;
                found.Add(new Addon
                {
                    Name = Text(title.Groups[2].Value),
                    Page = page,
                    Picture = Attribute(Regex.Match(row, "<img\\s[^>]*>").Value, "src"),
                    About = Text(Regex.Match(row, "<p>(.*?)</p>", RegexOptions.Singleline).Groups[1].Value),
                    Changed = Attribute(row, "datetime")
                });
            }
            return found;
        }

        /// <summary>The addon that a page is about, with everything that ModDB says about it and its file. null when it's another kind of page.</summary>
        public static Addon Own(string html)
        {
            int start = html.IndexOf("id=\"downloadsinfo\"", StringComparison.Ordinal);
            if (start < 0) return null;
            var box = html.Substring(start);
            string Row(string title) => Regex.Match(box, $"<h5>{title}</h5>\\s*<span class=\"summary\">(.*?)</span>", RegexOptions.Singleline).Groups[1].Value;
            // the lines that chat programs use for a preview of a link
            string Preview(string what) => Attribute(Regex.Match(html, $"<meta [^>]*property=\"og:{what}\"[^>]*>").Value, "content");
            var about = Regex.Match(html, "<p id=\"downloadsummary\"[^>]*>(.*?)</p>", RegexOptions.Singleline).Groups[1].Value;
            return new Addon
            {
                Name = Text(Regex.Match(box, "<span class=\"heading\">(.*?)</span>", RegexOptions.Singleline).Groups[1].Value) ?? Preview("title"),
                Page = Preview("url"),
                Picture = Preview("image"),
                About = Text(Regex.Replace(about, "<a [^>]*>Read more.*?</a>", "")) ?? Preview("description"),     // in a browser the page adds that link
                Changed = Attribute(Row("Updated"), "datetime") ?? Attribute(Row("Added"), "datetime"),
                Author = Text(Row("Uploader")),
                File = Text(Row("Filename")),
                Md5 = Text(Row("MD5 Hash"))?.ToLowerInvariant()
            };
        }

        /// <returns>null when it isn't there, or empty.</returns>
        static string Attribute(string tag, string name) => Text(Regex.Match(tag, $"\\s{name}=\"([^\"]*)\"").Groups[1].Value);

        /// <summary>A piece of HTML as plain text in one line, or null when there is no text in it.</summary>
        static string Text(string html) => Line(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", "")));

        static string Line(string text) => string.IsNullOrWhiteSpace(text) ? null : Regex.Replace(text.Trim(), @"\s+", " ");
    }
}
