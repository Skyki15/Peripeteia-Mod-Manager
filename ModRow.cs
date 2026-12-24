using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PeripeteiaModManager.Texts;

namespace PeripeteiaModManager
{
    /// <summary>One line in the list of languages.</summary>
    sealed class LanguageRow
    {
        public LanguageInfo Language { get; }
        public ImageSource Flag { get; }
        /// <summary>Each name in the font of its own language.</summary>
        public FontFamily Fonts { get; }
        public Brush Color => (Brush)Application.Current.Resources[Language == Now ? "Green" : "Text"];

        public LanguageRow(LanguageInfo language)
        {
            Language = language;
            Flag = new BitmapImage(new Uri($"pack://application:,,,/PeripeteiaModManager;component/Languages/{language.Name}.png"));
            Fonts = new FontFamily(language.Fonts(Linux.Here ? Linux.Fonts : "Segoe UI"));
        }
    }

    /// <summary>The line above a group of mods.</summary>
    sealed class Heading
    {
        public string Text { get; set; }
        public int Count { get; set; }
        public string Note { get; set; }
    }

    /// <summary>One line in the list for a skin.</summary>
    sealed class SkinRow
    {
        public Skin Skin { get; set; }
        /// <summary>Marie's Wardrobe is there and switched on.</summary>
        public bool Works { get; set; }
        public string Title => Skin.Name;
        public string Details => Skin.Author == null ? "" : T("by {0}", Skin.Author);
        public double Strength => Works ? 1 : 0.55;
        public string RemoveName => T("Remove {0}", Title);
    }

    /// <summary>One line in the list: an installed mod, a mod from the mod list, or both. An installed one doesn't have to be in the mod list.</summary>
    sealed class ModRow : INotifyPropertyChanged
    {
        public static string Updates => T("Updates");
        public static string Installed => T("Installed");
        public static string More => T("More mods on ModDB");

        public Mod Mod { get; }
        public ListedMod Listed { get; }
        public bool HasUpdate { get; }
        public string Group { get; }
        public string Title { get; }
        /// <summary>The version, and who made it.</summary>
        public string Details => version + ((author ?? addon?.Author) is string who ? "  " + T("by {0}", who) : "");
        /// <summary>The sentence from the mod list, which is short and translated, or else ModDB's summary.</summary>
        public string About => second ? "" : HasSentence ? T(Listed.About) : addon?.About ?? "";
        /// <summary>A summary can be long. Two lines of it are as high as the picture.</summary>
        public double AboutHeight => HasSentence ? double.PositiveInfinity : 37;
        bool HasSentence => !string.IsNullOrWhiteSpace(Listed?.About);
        public string Status { get; }
        public Brush StatusColor { get; }

        readonly string letters, version, author;
        readonly bool second;
        Addon addon;
        Picture picture;
        public event PropertyChangedEventHandler PropertyChanged;
        /// <summary>What ModDB shows about the mod. null as long as the manager hasn't seen it there.</summary>
        public Addon Addon
        {
            get => addon;
            set
            {
                addon = value;
                foreach (var name in new[] { nameof(Details), nameof(About), nameof(AboutVisible), nameof(PageVisible) })
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            }
        }
        /// <summary>The one in the mod list is only for an addon that the manager hasn't seen on ModDB yet.</summary>
        public string PictureAddress => addon?.Picture ?? Listed?.Picture;
        /// <summary>The mod with its page on ModDB, for a mod outside of the mod list as well. null when it has none.</summary>
        public ListedMod OnModDB => Listed ?? (addon == null || second ? null : new ListedMod { Name = Title, Guid = Mod.Main.Guid, Page = addon.Page });
        /// <summary>Comes later than the rest, because it may have to be downloaded. Until then the mod's initials are shown.</summary>
        public Picture Picture
        {
            get => picture;
            set
            {
                picture = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Letters)));
            }
        }
        public string Letters => picture == null ? letters : "";

        public double Strength => Mod == null || Mod.On ? 1 : 0.55;
        public bool IsOn => Mod != null && Mod.On;
        public string GetText => HasUpdate ? T("Update to {0}", Listed.Version) : T("Get");
        public Visibility GetVisible => Show(Mod == null || HasUpdate);
        public Visibility ModVisible => Show(Mod != null);
        public Visibility PageVisible => Show(OnModDB != null);
        public Visibility AboutVisible => Show(About != "");
        public Visibility StatusVisible => Show(Status != "");

        // for screen readers
        public string GetName => HasUpdate ? T("Update {0} to {1}", Title, Listed.Version) : T("Get {0}", Title);
        public string SwitchName => T("{0} on or off", Title);
        public string RemoveName => T("Remove {0}", Title);
        public string PageName => T("{0} on ModDB", Title);

        /// <param name="mod">null when it isn't installed.</param>
        /// <param name="listed">null when it isn't in the mod list.</param>
        /// <param name="gameUpdate">The newest game update.</param>
        /// <param name="second">Another copy of a mod that is in the list already.</param>
        public ModRow(Mod mod, ListedMod listed, string gameUpdate, bool second)
        {
            Mod = mod;
            this.second = second;
            Listed = second ? null : listed;
            Title = listed?.Name ?? (mod.Main.Name != "" ? mod.Main.Name : Path.GetFileNameWithoutExtension(mod.Path));
            version = mod?.Main.Version ?? listed.Version;
            author = string.IsNullOrWhiteSpace(listed?.Author) ? null : listed.Author;

            int age = Listed != null && mod != null ? Versions.Compare(mod.Main.Version, Listed.Version) : 0;
            HasUpdate = age < 0;
            Group = HasUpdate ? Updates : mod != null ? Installed : More;

            // Only the newest version is known to work or not, and an old one needs its update anyway.
            bool untested = Listed != null && !string.IsNullOrEmpty(Listed.WorksWith) && !string.IsNullOrEmpty(gameUpdate)
                            && !string.Equals(Listed.WorksWith, gameUpdate, StringComparison.OrdinalIgnoreCase);
            Status = second ? T("Another copy, in {0}", (mod.On ? "plugins\\" : "plugins-off\\") + mod.Relative)
                : mod == null || Listed == null ? ""
                : HasUpdate ? T("Outdated")
                : age > 0 ? T("Newer than the mod list ({0})", Listed.Version)
                : T("Up to date");
            if (untested)
            {
                var warning = T("Not tested with the {0} update of the game yet", gameUpdate);
                Status = Status == "" ? warning : T("{0}. {1}", Status, warning);
            }
            StatusColor = (Brush)Application.Current.Resources[HasUpdate || untested ? "Amber" : age == 0 && Listed != null ? "Green" : "Dim"];

            letters = string.Concat(Title.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpper(w[0])));
        }

        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    }
}
