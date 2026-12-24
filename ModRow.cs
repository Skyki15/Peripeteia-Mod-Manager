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
        /// <summary>The note is about something that the player should do.</summary>
        public bool Matters { get; set; } = true;
        public Brush NoteColor => (Brush)Application.Current.Resources[Matters ? "Amber" : "Dim"];
        /// <summary>What it says on the button that looks at ModDB, or null when there is none.</summary>
        public string Button { get; set; }
        public Visibility ButtonVisible => Button == null ? Visibility.Collapsed : Visibility.Visible;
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

    /// <summary>One line in the list: an installed mod, or an addon on ModDB that the player can get.</summary>
    sealed class ModRow : INotifyPropertyChanged
    {
        public static string Updates => T("Updates");
        public static string Installed => T("Installed");
        public static string More => T("More mods on ModDB");

        /// <summary>null when it isn't installed.</summary>
        public Mod Mod { get; }
        /// <summary>What ModDB shows about it. null when the manager hasn't seen it there.</summary>
        public Addon Addon { get; }
        public Age Age { get; }
        public bool HasUpdate => Age == Age.Outdated || Age == Age.Changed;
        public string Group { get; }
        public string Title { get; }
        /// <summary>The version, and who made it.</summary>
        public string Details { get; }
        public string About => Addon?.About ?? "";
        public string Status { get; }
        public Brush StatusColor { get; }

        readonly string letters, newVersion;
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
        public string GetText => !HasUpdate ? T("Get") : newVersion == null ? T("Update") : T("Update to {0}", newVersion);
        public Visibility GetVisible => Show(Mod == null || HasUpdate);
        public Visibility ModVisible => Show(Mod != null);
        public Visibility PageVisible => Show(Addon != null);
        public Visibility AboutVisible => Show(About != "");
        public Visibility StatusVisible => Show(Status != "");

        // for screen readers
        public string GetName => !HasUpdate ? T("Get {0}", Title) : newVersion == null ? T("Update {0}", Title) : T("Update {0} to {1}", Title, newVersion);
        public string SwitchName => T("{0} on or off", Title);
        public string RemoveName => T("Remove {0}", Title);
        public string PageName => T("{0} on ModDB", Title);

        /// <param name="mod">null when it isn't installed.</param>
        /// <param name="addon">null when the manager hasn't seen it on ModDB.</param>
        /// <param name="second">Another copy of a mod that is in the list already.</param>
        public ModRow(Mod mod, Addon addon, Age age, bool second = false)
        {
            Mod = mod;
            Addon = addon;
            Age = age;
            Title = mod == null ? addon.Name : mod.Main.Name != "" ? mod.Main.Name : Path.GetFileNameWithoutExtension(mod.Path);
            Details = string.Join("  ", new[] { mod != null ? mod.Main.Version : addon.Read == addon.Changed ? addon.Version : null, addon?.Author == null ? null : T("by {0}", addon.Author) }.Where(t => t != null));
            newVersion = age != Age.Outdated ? null : mod == null ? addon.Version : addon.NewerThan(mod);
            Group = HasUpdate ? Updates : mod != null ? Installed : More;
            Status = second ? T("Another copy, in {0}", (mod.On ? "plugins\\" : "plugins-off\\") + mod.Relative)
                : age == Age.Outdated ? T("Outdated")
                : age == Age.Changed ? T("Older than the last update on ModDB ({0})", Day(addon.ChangedTime.Value.ToLocalTime()))
                : age == Age.Unchanged ? T("No update since you installed it")
                : age == Age.Current ? T("Up to date")
                : age == Age.Newer ? T("Newer than on ModDB ({0})", addon.Version)
                : mod != null && ModDB.IsAddon(addon?.Page) && addon.ChangedTime is DateTime change ? T("Last update on ModDB: {0}", Day(change.ToLocalTime()))
                : "";
            StatusColor = (Brush)Application.Current.Resources[HasUpdate ? "Amber" : age == Age.Current || age == Age.Unchanged ? "Green" : "Dim"];

            letters = string.Concat(Title.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpper(w[0])));
        }

        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    }
}
