using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PeripeteiaModManager
{
    /// <summary>What the player has, compared with the addon on ModDB.</summary>
    enum Age
    {
        Unknown,
        /// <summary>ModDB has another file.</summary>
        Outdated,
        /// <summary>ModDB has changed the addon after this version of the mod. Only its page tells whether there is a new file.</summary>
        Changed,
        /// <summary>ModDB hasn't changed the addon since the player got it.</summary>
        Unchanged,
        Current,
        Newer
    }

    /// <summary>A mod or a skin on this PC, and the addon's file that it came in.</summary>
    [DataContract]
    sealed class Part
    {
        /// <summary>The mod's guid, or null for a skin.</summary>
        [DataMember(Name = "guid", EmitDefaultValue = false)] public string Guid { get; set; }
        /// <summary>The MD5 of the mod's DLL. When the player's DLL is another one, it came from somewhere else.</summary>
        [DataMember(Name = "dll", EmitDefaultValue = false)] public string Dll { get; set; }
        /// <summary>The name of the skin's folder, or null for a mod.</summary>
        [DataMember(Name = "skin", EmitDefaultValue = false)] public string Skin { get; set; }
        /// <summary>The MD5 of the addon's file.</summary>
        [DataMember(Name = "file")] public string File { get; set; }
        /// <summary>There were several mods in the file.</summary>
        [DataMember(Name = "pack", EmitDefaultValue = false)] public bool Pack { get; set; }
        /// <summary>The addon's last change at that time, or null when the manager didn't know it. The other mods in a pack can be old ones, but they can't be newer than this.</summary>
        [DataMember(Name = "made", EmitDefaultValue = false)] public string Made { get; set; }
        /// <summary>The player installed it without the manager. Then it's the file that ModDB had when the manager saw the mod for the first time.</summary>
        [DataMember(Name = "byHand", EmitDefaultValue = false)] public bool ByHand { get; set; }

        public bool Is(Mod mod) => Guid != null && mod.Plugins.Any(p => p.Guid.Equals(Guid, StringComparison.OrdinalIgnoreCase) && p.Md5 == Dll);
        public bool Is(Skin skin) => Path.GetFileName(skin.Folder).Equals(Skin, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>When the file came to this PC that a mod was in. Windows lets the manager write that down in the mod's DLL, Linux doesn't.</summary>
    [DataContract]
    sealed class Came
    {
        [DataMember(Name = "guid")] public string Guid { get; set; }
        [DataMember(Name = "dll")] public string Dll { get; set; }
        /// <summary>In ticks (UTC).</summary>
        [DataMember(Name = "since")] public long Since { get; set; }
    }

    /// <summary>One addon as ModDB shows it, and what the player has got from it.</summary>
    [DataContract]
    sealed class Addon
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "page")] public string Page { get; set; }
        /// <summary>The address of its picture.</summary>
        [DataMember(Name = "picture", EmitDefaultValue = false)] public string Picture { get; set; }
        /// <summary>ModDB's summary, or as much of it as the manager has seen.</summary>
        [DataMember(Name = "about", EmitDefaultValue = false)] public string About { get; set; }
        /// <summary>The time of the last change, the way ModDB writes it: 2026-12-24T15:01:16+00:00</summary>
        [DataMember(Name = "changed", EmitDefaultValue = false)] public string Changed { get; set; }

        // only the addon's own page has these

        /// <summary>Who uploaded it.</summary>
        [DataMember(Name = "author", EmitDefaultValue = false)] public string Author { get; set; }
        /// <summary>The name of its file.</summary>
        [DataMember(Name = "file", EmitDefaultValue = false)] public string File { get; set; }
        [DataMember(Name = "md5", EmitDefaultValue = false)] public string Md5 { get; set; }
        /// <summary>Which <see cref="Changed"/> the page had when the manager read it. When it's another one now, the file may be another one too.</summary>
        [DataMember(Name = "read", EmitDefaultValue = false)] public string Read { get; set; }
        /// <summary>When that was, in ticks (UTC).</summary>
        [DataMember(Name = "readTime", EmitDefaultValue = false)] public long ReadTime { get; set; }

        /// <summary>ModDB doesn't have it any more. It can come back, for example after a new file was checked there.</summary>
        [DataMember(Name = "gone", EmitDefaultValue = false)] public bool Gone { get; set; }

        List<Part> parts;
        [DataMember(Name = "parts")] public List<Part> Parts { get => parts ?? (parts = new List<Part>()); set => parts = value; }

        /// <summary>This program's own page.</summary>
        public bool IsManager => Page.Equals(ModDB.Manager, StringComparison.OrdinalIgnoreCase);
        /// <summary>The name of its file without ".zip".</summary>
        public string FileTitle => Regex.Replace(File ?? "", @"\.\w*$", "");
        /// <summary>Authors write it into the name of the file or of the addon. null when they don't, then only the file itself tells whether it's new.</summary>
        public string Version => Versions.In(FileTitle) ?? Versions.In(Name);
        /// <summary>Nothing has changed since the manager read the page, so <see cref="Version"/> and <see cref="Md5"/> are the newest.</summary>
        public bool IsRead => Read != null && Read == Changed;
        public DateTime? ChangedTime => Time(Changed);

        public static DateTime? Time(string text) =>
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.UtcDateTime : (DateTime?)null;

        /// <param name="pack">The file with several mods that it came in, or null.</param>
        public Age AgeOf(Mod mod, Part pack = null)
        {
            if (!ModDB.IsAddon(Page)) return Age.Unknown;       // elsewhere on ModDB a new version is a new page
            var part = Parts.FirstOrDefault(p => p.Is(mod));
            bool sure = part != null && Md5 != null, same = sure && part.File == Md5;
            int numbers = Version == null ? 0 : Versions.Compare(Versions.In(mod.Main.Version) ?? mod.Main.Version, Version);
            var age = sure && !part.ByHand ? same ? Age.Current : Age.Outdated
                : Version != null ? numbers < 0 ? Age.Outdated : numbers > 0 ? Age.Newer : Age.Current
                : sure && !same ? Age.Outdated : Age.Unknown;
            if (age == Age.Outdated || age != Age.Unknown && IsRead) return age;
            // Nobody knows which file ModDB has now, or how old the player's one is. But the day of the last change says a lot.
            if (!(ChangedTime is DateTime change)) return Age.Unknown;
            if (pack != null) return (Time(pack.Made) ?? mod.Since) < change ? Age.Changed : Age.Unknown;      // who knows which one its author took
            bool wasNewest = !IsRead && (same || age == Age.Current);
            return mod.Since > change ? Age.Unchanged : mod.Unpacked || wasNewest ? Age.Changed : Age.Unknown;
        }

        /// <summary>The same for an addon that has no mod of its own in the list, such as a collection of skins.</summary>
        /// <returns>Unknown when the player has nothing from it.</returns>
        public Age AgeOf(IEnumerable<Mod> mods, IEnumerable<Skin> skins)
        {
            var have = Parts.Where(p => !p.ByHand && (mods.Any(p.Is) || skins.Any(p.Is))).ToList();
            return have.Count == 0 ? Age.Unknown : have.All(p => p.File != Md5) ? Age.Outdated : Read != Changed ? Age.Changed : Age.Current;
        }

        /// <summary>The version that an update brings. null when nobody knows it: a file with several mods has several versions in it.</summary>
        public string NewerThan(Mod mod) =>
            Read == Changed && Version != null && !Parts.Any(p => p.Pack && p.Is(mod)) && Versions.Compare(Versions.In(mod.Main.Version) ?? mod.Main.Version, Version) < 0 ? Version : null;
    }

    /// <summary>
    /// The addons that the manager has seen on ModDB. From here every mod gets its picture, its summary, its page and its updates by itself,
    /// nobody has to add it anywhere.
    /// They come from the pages that the player opens in the ModDB tab or saves with another browser, and the newest ones also from ModDB's feed.
    /// </summary>
    [DataContract]
    sealed class KnownAddons
    {
        static string Saved => Path.Combine(Store.Folder, "addons.json");

        [DataMember(Name = "addons")] public List<Addon> Addons { get; set; }
        /// <summary>When the feed was loaded the last time, in ticks (UTC).</summary>
        [DataMember(Name = "feedTime", EmitDefaultValue = false)] public long FeedTime { get; set; }
        /// <summary>When the manager saw the addons with the last changes, in ticks (UTC).</summary>
        [DataMember(Name = "listTime", EmitDefaultValue = false)] public long ListTime { get; set; }
        /// <summary>When the mods came here that the manager has installed. Only on Linux, where the files themselves don't tell.</summary>
        [DataMember(Name = "came", EmitDefaultValue = false)] public List<Came> Came { get; set; }
        /// <summary>When the player has looked for updates the last time, or null.</summary>
        public DateTime? Looked => ListTime == 0 ? (DateTime?)null : new DateTime(ListTime, DateTimeKind.Utc).ToLocalTime();
        /// <summary>Goes up with everything new, so that the window knows when to draw its list again.</summary>
        public int Changes { get; private set; }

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
            Changes++;
            try { File.WriteAllText(Saved, Json.Write(this)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Store.Log($"{Saved}: {e.Message}"); }
        }

        // ---------------------------------------------------------------- learning from ModDB

        /// <summary>Gets the newest addons. The feed asks programs to wait three hours before they load it again.</summary>
        public async Task LoadFeed()
        {
            if (Math.Abs(DateTime.UtcNow.Ticks - FeedTime) < TimeSpan.FromHours(3).Ticks) return;
            try
            {
                foreach (var addon in ModDB.InFeed(await Web.GetText(ModDB.Feed))) Learn(addon);
                FeedTime = DateTime.UtcNow.Ticks;
                Save();
            }
            catch (Exception e) { Store.Log($"The newest addons on ModDB: {e.Message}"); }
        }

        /// <summary>Takes everything from a page that is open in the ModDB tab: a list of addons, or the page of one.</summary>
        /// <param name="time">When that was (UTC). null means now.</param>
        /// <returns>true when the last changes of all addons were on it.</returns>
        public bool LearnPage(string address, string html, DateTime? time = null)
        {
            long when = (time ?? DateTime.UtcNow).Ticks;
            var listed = ModDB.List(html).Select(Learn).Where(a => a != null).ToList();
            var own = ModDB.Own(html);
            if (own != null) Learn(own);
            bool isList = ModDB.IsList(address), isWhole = isList && listed.Count > 0 && listed.Count < ModDB.MostInList;
            bool hasChanges = isWhole || isList && listed.Count > 0 && address.Contains(ModDB.ByChange);
            bool isNewest = when >= ListTime;       // a saved page can be an old one
            if (hasChanges && isNewest) ListTime = when;
            if (isWhole && isNewest)
                foreach (var addon in Addons.Where(a => ModDB.IsAddon(a.Page) && !listed.Contains(a))) addon.Gone = true;
            if (own != null || listed.Count > 0) Save();
            else if (isList) Store.Log("No addons in ModDB's list. Maybe it first asks whether there is a human in front of it.");
            return hasChanges;
        }

        /// <summary>The same for a page that the player's own browser has saved. Only ModDB's list of addons counts.</summary>
        /// <param name="html">What <see cref="SavedPage.Read"/> has found in the file.</param>
        public bool LearnSaved(string file, string html)
        {
            if (html == null || !(ModDB.ListOn(html) is string address)) return false;
            // browsers write their own copies of the pictures into the page, so it doesn't say any more where ModDB has them
            foreach (var addon in ModDB.List(html))
                if (SavedPage.Beside(file, addon.Picture) is string picture) Pictures.Keep(Plain(addon.Page), picture);
            var saved = File.GetLastWriteTimeUtc(file);
            return LearnPage(address, html, saved < DateTime.UtcNow ? saved : DateTime.UtcNow);
        }

        /// <param name="seen">From the feed or a list, or with everything from its own page.</param>
        /// <returns>The addon as it's known now, or null when it isn't one.</returns>
        Addon Learn(Addon seen)
        {
            var page = Plain(seen.Page);
            if (page == null || seen.Name == null) return null;
            var known = At(page);
            if (known == null) Addons.Add(known = new Addon { Page = page });
            known.Name = seen.Name;
            known.Picture = Small(seen.Picture) ?? known.Picture;
            known.About = Fuller(known.About, seen.About);
            known.Gone = false;
            if (string.CompareOrdinal(seen.Changed, known.Changed) > 0)
            {
                // On its first day an addon's own page doesn't say that it was changed, only the list does. The manager may have read the page after that.
                if (known.IsRead && Addon.Time(seen.Changed) is DateTime change && change - known.ChangedTime < TimeSpan.FromDays(1) && change.Ticks < known.ReadTime) known.Read = seen.Changed;
                known.Changed = seen.Changed;
            }
            if (seen.File != null)
            {
                known.Author = seen.Author;
                known.File = seen.File;
                known.Md5 = seen.Md5;
                known.Read = known.Changed;
                known.ReadTime = DateTime.UtcNow.Ticks;
            }
            return known;
        }

        /// <summary>Lists cut long summaries off and put "..." there, which must not replace a longer one.</summary>
        static string Fuller(string known, string seen) =>
            seen == null || known != null && seen.EndsWith("...") && known.StartsWith(seen.Substring(0, seen.Length - 3), StringComparison.Ordinal) ? known : seen;

        /// <summary>
        /// When there is no version in the name of an addon's file, nobody can say how old a mod is that was installed by hand.
        /// But as soon as ModDB has another file, a mod that was here before is outdated.
        /// </summary>
        public void Remember(IEnumerable<Mod> mods)
        {
            foreach (var mod in mods)
            {
                var addon = Of(mod);
                if (addon?.Md5 == null || addon.Version != null || !addon.IsRead || addon.Parts.Any(p => p.Is(mod))) continue;
                addon.Parts.RemoveAll(p => p.ByHand && mod.Has(p.Guid));
                addon.Parts.Add(new Part { Guid = mod.Main.Guid, Dll = mod.Main.Md5, File = addon.Md5, ByHand = true });
                Save();
            }
        }

        // ---------------------------------------------------------------- what the player has

        /// <summary>The addon that a file is from, or null. The file itself says it best, wherever the player got it.</summary>
        /// <param name="page">The page on which the manager downloaded it, or null.</param>
        public Addon Source(string md5, string page)
        {
            var at = At(page);
            return md5 == null || at?.Md5 == md5 ? at : Addons.FirstOrDefault(a => a.Md5 == md5) ?? at;
        }

        /// <summary>Remembers what was installed from an addon. The mods in it can have quite different names.</summary>
        /// <param name="addon">null when the file is from somewhere else.</param>
        /// <param name="skins">Their folders in the game.</param>
        /// <param name="pack">There were several mods in the file.</param>
        public void Installed(Addon addon, string md5, IReadOnlyList<Mod> mods, IEnumerable<string> skins, bool pack)
        {
            if (addon == null) return;
            if (!pack)
                foreach (var other in Addons) other.Parts.RemoveAll(p => !p.Pack && mods.Any(m => m.Has(p.Guid)));
            addon.Md5 = md5;
            addon.Parts = mods.Select(m => new Part { Guid = m.Main.Guid, Dll = m.Main.Md5, File = md5, Pack = pack, Made = pack ? addon.Changed : null })
                .Concat(skins.Select(s => new Part { Skin = Path.GetFileName(s), File = md5 })).ToList();
            Save();
        }

        /// <summary>Remembers how old a file was that the manager has installed, see <see cref="Came"/>.</summary>
        public void RememberTime(IEnumerable<Mod> installed, DateTime since)
        {
            if (!Linux.Here) return;
            if (Came == null) Came = new List<Came>();
            foreach (var mod in installed)
            {
                Came.RemoveAll(c => mod.Has(c.Guid));
                Came.Add(new Came { Guid = mod.Main.Guid, Dll = mod.Main.Md5, Since = since.Ticks });
            }
            Save();
        }

        /// <summary>Gives the mods the time that the manager has remembered.</summary>
        public void RecallTime(IEnumerable<Mod> mods)
        {
            foreach (var mod in mods)
                if (Came?.FirstOrDefault(c => mod.Main.Guid.Equals(c.Guid, StringComparison.OrdinalIgnoreCase) && mod.Main.Md5 == c.Dll) is Came came) mod.Since = new DateTime(came.Since, DateTimeKind.Utc);
        }

        /// <summary>Those that the player can get.</summary>
        public IEnumerable<Addon> Offered => Addons.Where(a => !a.Gone && ModDB.IsAddon(a.Page) && !a.IsManager);

        /// <summary>The mod that shows the skins. The manager may not have seen it on ModDB yet.</summary>
        public Addon Wardrobe() => At(Skin.WardrobePage) ?? Learn(new Addon { Name = "Marie's Wardrobe", Page = Skin.WardrobePage });

        public Addon At(string page) => Plain(page) is string plain ? Addons.FirstOrDefault(a => a.Page.Equals(plain, StringComparison.OrdinalIgnoreCase)) : null;

        /// <summary>
        /// The mod's addon, or null when the manager hasn't seen it on ModDB. The page it was downloaded from counts most, then its names.
        /// When it came in a file with several mods, that is the last choice: it can have an addon of its own.
        /// </summary>
        public Addon Of(Mod mod)
        {
            var there = Addons.Where(a => !a.Gone).ToList();
            return there.FirstOrDefault(a => a.Parts.Any(p => !p.Pack && !p.ByHand && mod.Has(p.Guid)))
                   ?? Named(mod, there.Where(a => ModDB.IsAddon(a.Page)).ToList())
                   ?? there.FirstOrDefault(a => a.Parts.Any(p => p.Pack && p.Is(mod)));
        }

        /// <summary>The file with several mods that it came in, or null.</summary>
        public Part PackOf(Mod mod) => Addons.SelectMany(a => a.Parts).FirstOrDefault(p => p.Pack && p.Is(mod));

        /// <summary>The addon with the mod's name, or almost its name. Nothing is better than something wrong, so there must be no doubt.</summary>
        static Addon Named(Mod mod, List<Addon> addons)
        {
            Addon Only(IEnumerable<Addon> some) => some.Take(2).ToList() is var two && two.Count == 1 ? two[0] : null;
            string name = mod.Main.Name, key = Key(name);
            var same = key == "" ? new List<Addon>() : addons.Where(a => Key(a.Name) == key).ToList();
            if ((Only(same) ?? same.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) is Addon found) return found;

            // authors also use different names for the mod, its files and its page. Short ones could mean anything
            var names = new[] { name, Path.GetFileNameWithoutExtension(mod.Main.File), mod.IsFolder ? Path.GetFileName(mod.Path) : "", mod.Main.Guid.Split('.').Last() }
                .Select(Key).Where(k => k.Length > 2).ToList();
            return Only(addons.Where(a => new[] { a.Name, a.FileTitle, a.Page.Split('/').Last() }.Select(Key).Intersect(names).Any()));
        }

        /// <summary>The file is called like the addon. Browsers write (1) behind the name when there is one like that already.</summary>
        public static bool IsNameOf(Addon addon, string file) =>
            Key(Regex.Replace(Path.GetFileNameWithoutExtension(file), @" ?\(\d+\)$", "")) is var key && key != "" && key == Key(addon.Name);

        /// <summary>
        /// A name without its version, spaces, signs, [tags], plurals and the words that don't say which mod it is:
        /// "Peripeteia Sliding Addon" and "SlidingMod-1.1" are both "sliding", "[ABC] Bug Fixes" and "BugFix" are both "bugfix".
        /// </summary>
        static string Key(string name)
        {
            name = Regex.Replace(name, @"\[[^\]]*\]|['\u2019]", "");        // Marie's, Maries
            name = Regex.Replace(name, @"v?\d+(\.\d+)+|\.\d+$", " ", RegexOptions.IgnoreCase);
            return string.Concat(Regex.Split(name, @"[^\p{L}\p{N}]+|(?<=\p{Ll})(?=\p{Lu})")
                .Select(word => Regex.Replace(word.ToLowerInvariant(), "(?<=x|z|ch|sh|ss)es$|(?<=[^s])s$", ""))
                .Where(word => !new[] { "peripeteia", "addon", "mod", "plugin" }.Contains(word)));
        }

        /// <summary>A page's address without the parts after ? and #, or null when it isn't on ModDB.</summary>
        static string Plain(string page) => ModDB.IsPage(page) ? new Uri(page).GetLeftPart(UriPartial.Path).TrimEnd('/') : null;

        /// <summary>ModDB has each picture in several sizes. This is the one in its own list of addons. null when it isn't an addon's picture.</summary>
        static string Small(string picture)
        {
            var small = Regex.Replace(picture ?? "", @"/(cache/)?images/downloads/([\d/]+)/((thumb|crop)_\d+x\d+/)?([^/]+)$", "/cache/images/downloads/$2/crop_120x90/$5");
            return Pictures.IsAddress(small) && small.Contains("/downloads/") ? small : null;
        }
    }
}
