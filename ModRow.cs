using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace PeripeteiaModManager
{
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
        public string Details => Skin.Author == null ? "" : "by " + Skin.Author;
        public double Strength => Works ? 1 : 0.55;
        public string RemoveName => $"Remove {Title}";
    }

    /// <summary>One line in the list: an installed mod, a mod from the mod list, or both.</summary>
    sealed class ModRow : INotifyPropertyChanged
    {
        public const string Updates = "Updates", Installed = "Installed", More = "More mods on ModDB";

        public Mod Mod { get; }
        public ListedMod Listed { get; }
        public bool HasUpdate { get; }
        public string Group { get; }
        public string Title { get; }
        public string Details { get; }
        public string About { get; }
        public string Status { get; }
        public Brush StatusColor { get; }

        readonly string letters;
        Picture picture;
        public event PropertyChangedEventHandler PropertyChanged;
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
        public string GetText => HasUpdate ? $"Update to {Listed.Version}" : "Get";
        public Visibility GetVisible => Show(Mod == null || HasUpdate);
        public Visibility ModVisible => Show(Mod != null);
        public Visibility PageVisible => Show(Listed != null);
        public Visibility AboutVisible => Show(About != "");
        public Visibility StatusVisible => Show(Status != "");

        // for screen readers
        public string GetName => $"{GetText} {Title}";
        public string SwitchName => $"{Title} on or off";
        public string RemoveName => $"Remove {Title}";
        public string PageName => $"{Title} on ModDB";

        /// <param name="mod">null when it isn't installed.</param>
        /// <param name="listed">null when it isn't in the mod list.</param>
        /// <param name="gameUpdate">The newest game update.</param>
        /// <param name="second">Another copy of a mod that is in the list already.</param>
        public ModRow(Mod mod, ListedMod listed, string gameUpdate, bool second)
        {
            Mod = mod;
            Listed = second ? null : listed;
            Title = listed?.Name ?? (mod.Main.Name != "" ? mod.Main.Name : Path.GetFileNameWithoutExtension(mod.Path));
            var version = mod?.Main.Version ?? listed.Version;
            Details = version + (string.IsNullOrWhiteSpace(listed?.Author) ? "" : $"  by {listed.Author}");
            About = second ? "" : listed?.About ?? "";

            int age = Listed != null && mod != null ? Versions.Compare(mod.Main.Version, Listed.Version) : 0;
            HasUpdate = age < 0;
            Group = HasUpdate ? Updates : mod != null ? Installed : More;

            // Only the newest version is known to work or not, and an old one needs its update anyway.
            bool untested = Listed != null && !string.IsNullOrEmpty(Listed.WorksWith) && !string.IsNullOrEmpty(gameUpdate)
                            && !string.Equals(Listed.WorksWith, gameUpdate, StringComparison.OrdinalIgnoreCase);
            Status = second ? $"Another copy, in {(mod.On ? "plugins" : "plugins-off")}\\{mod.Relative}"
                : mod == null ? ""
                : Listed == null ? "Not in the mod list, so there is no way to tell if it's outdated"
                : HasUpdate ? "Outdated"
                : age > 0 ? $"Newer than the mod list ({Listed.Version})"
                : "Up to date";
            if (untested) Status += (Status == "" ? "" : ". ") + $"Not tested with the {gameUpdate} update of the game yet";
            StatusColor = (Brush)Application.Current.Resources[HasUpdate || untested ? "Amber" : age == 0 && Listed != null ? "Green" : "Dim"];

            letters = string.Concat(Title.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpper(w[0])));
        }

        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    }
}
