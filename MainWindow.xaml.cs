using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using static PeripeteiaModManager.Texts;

namespace PeripeteiaModManager
{
    /// <summary>The list of mods and everything that changes the game folder. The ModDB part is in MainWindow.Browser.cs.</summary>
    public partial class MainWindow : Window
    {
        readonly Settings settings = Store.LoadSettings();
        readonly SemaphoreSlim work = new SemaphoreSlim(1, 1);     // one change to the game folder at a time
        Game game;
        string shown;                                              // what the list shows now
        List<Mod> mine = new List<Mod>();                          // the player's mods in it, each one once
        int scans;
        CancellationTokenSource loaderDownload;
        bool toldAboutWardrobe;                                    // once is enough
        readonly KnownAddons addons = KnownAddons.Load();
        readonly Stopwatch sinceFeed = new Stopwatch();
        readonly Mod me = Myself();
        readonly Dictionary<string, Task<Picture>> pictures = new Dictionary<string, Task<Picture>>();      // by address
        readonly List<Picture> moving = new List<Picture>();
        readonly Stopwatch clock = new Stopwatch();
        // ModDB's GIFs have up to 50 frames a second. 15 are enough at this size and take far less work.
        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(66) };

        /// <param name="folder">The game folder to use instead of the one that is found.</param>
        public MainWindow(string folder)
        {
            App.Use(Find(settings.Language));
            InitializeComponent();
            App.DarkTitle(this);
            ShowLanguage();
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);       // small laptop screens
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            game = folder == null ? Game.Find(settings.GameFolder) : Game.IsGame(folder) ? new Game(folder) : null;
            Loaded += Window_Loaded;
            Activated += Window_Activated;
            Activated += (s, e) => PlayPictures();
            Deactivated += (s, e) => PlayPictures();
            Closing += Window_Closing;
            frames.Tick += (s, e) => { foreach (var picture in moving.Where(p => p.Moves)) picture.Show(clock.Elapsed); };
            unused.Tick += Browser_Unused;
            look.Tick += Look_Tick;
        }

        async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await Refresh();
            await LoadFeed();
        }

        async void Window_Activated(object sender, EventArgs e)
        {
            if (!IsLoaded) return;
            if (work.CurrentCount > 0) await Refresh();
            // the manager can stay open for days, and the first try can fail
            if (sinceFeed.Elapsed > TimeSpan.FromMinutes(5)) await LoadFeed();
        }

        /// <summary>New addons come by themselves. For updates the player has to open ModDB's list, see Look_Click.</summary>
        async Task LoadFeed()
        {
            sinceFeed.Reset();          // it stands still until this is over, so there is only one at a time
            int before = addons.Changes;
            await addons.LoadFeed();
            sinceFeed.Start();
            if (addons.Changes != before && work.CurrentCount > 0) await Refresh();
        }

        /// <summary>The manager itself, as if it were one of the mods.</summary>
        static Mod Myself()
        {
            var file = Assembly.GetExecutingAssembly().Location;
            var me = new Mod { Path = file, IsFolder = true, Plugins = new List<Plugin> { new Plugin { File = file, Guid = "", Name = "", Version = Web.ManagerVersion } } };
            me.ReadTime();
            return me;
        }

        void Window_Closing(object sender, CancelEventArgs e)
        {
            if (work.CurrentCount > 0) return;
            e.Cancel = true;
            Tell(T("Files are being copied. Close the manager when that is done."));
        }

        // ---------------------------------------------------------------- the language

        void ShowLanguage()
        {
            var row = new LanguageRow(Now);
            LanguageFlag.Source = row.Flag;
            LanguageName.Text = Now.OwnName;
        }

        void Language_Click(object sender, RoutedEventArgs e)
        {
            LanguageRows.ItemsSource = Languages.Select(l => new LanguageRow(l)).ToList();
            LanguageList.IsOpen = true;
        }

        void LanguageList_Opened(object sender, EventArgs e)
        {
            // the click that closes the list would open it again
            LanguageButton.IsHitTestVisible = false;
            LanguageList.HorizontalOffset = LanguageButton.ActualWidth - ((FrameworkElement)LanguageList.Child).ActualWidth;
            LanguageRows.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        void LanguageList_Closed(object sender, EventArgs e) =>
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => LanguageButton.IsHitTestVisible = true));

        void LanguageList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            LanguageList.IsOpen = false;
            LanguageButton.Focus();
        }

        async void LanguageRow_Click(object sender, RoutedEventArgs e)
        {
            var language = ((LanguageRow)((FrameworkElement)sender).DataContext).Language;
            LanguageList.IsOpen = false;
            LanguageButton.Focus();
            if (language == Now) return;
            App.Use(language);
            settings.Language = language.Name;
            Store.Save(settings);

            // the texts in MainWindow.xaml change by themselves, these don't
            ShowLanguage();
            ShowHint();
            if (OutsideTitle.Text != "") ShowOutside();
            if (work.CurrentCount > 0 && Progress.Visibility != Visibility.Visible) Tell("");
            shown = null;
            await Refresh();
        }

        // ---------------------------------------------------------------- showing

        async Task Refresh()
        {
            var current = game;
            int scan = ++scans;
            var installed = new List<Mod>();
            var skins = new List<Skin>();
            try
            {
                if (current != null)
                {
                    installed = await Task.Run(() => Mod.In(current));
                    addons.RecallTime(installed);
                    skins = await Task.Run(() => Skin.In(Skin.Home(current, installed)));
                }
            }
            catch (Exception e)
            {
                Store.Log("Reading the mods: " + e);
                Tell(T("The mods in the game folder can't be read: {0}", e.Message));
            }
            if (scan != scans) return;      // a newer look at the folder is on its way

            FolderButton.Content = game == null ? T("Choose the game folder") : Linux.Outside(game.Folder);
            OpenFolderButton.Visibility = game == null ? Visibility.Collapsed : Visibility.Visible;
            ShowNotice();

            var last = addons.Looked;
            string lastLook = last is DateTime time ? T("Last checked: {0}", time.Date == DateTime.Today ? time.ToString("t", Now.Culture) : Day(time)) : T("Not checked yet");

            var now = addons.Changes + "|" + lastLook + "|" + string.Join("|", installed.Select(m => m.Path + m.On + m.Main.Version + m.Main.Md5).Concat(skins.Select(s => s.Folder + s.Name + s.Author)));
            if (now == shown) return;
            shown = now;

            var rows = new List<ModRow>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in installed.OrderByDescending(m => m.On).ThenByDescending(m => m.Main.Version, Comparer<string>.Create(Versions.Compare)))
            {
                bool second = !seen.Add(mod.Main.Guid);
                var addon = second ? null : addons.Of(mod);
                rows.Add(new ModRow(mod, addon, addon?.AgeOf(mod, addons.PackOf(mod)) ?? Age.Unknown, second));
            }
            mine = rows.Where(r => seen.Remove(r.Mod.Main.Guid)).Select(r => r.Mod).ToList();
            // a collection of skins doesn't have a line of its own while it's up to date, only its skins do
            foreach (var addon in addons.Offered.Except(rows.Select(r => r.Addon)).ToList())
                if (addon.AgeOf(installed, skins) is var age && age != Age.Current) rows.Add(new ModRow(null, addon, age));

            var lines = new List<object>();
            foreach (var group in new[] { ModRow.Updates, ModRow.Installed, ModRow.More })
            {
                var part = rows.Where(r => r.Group == group).OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (group == ModRow.More && skins.Count > 0)
                {
                    var wardrobe = Skin.WardrobeIn(installed);
                    lines.Add(new Heading
                    {
                        Text = T("Skins for Marie's Wardrobe"), Count = skins.Count,
                        Note = wardrobe == null ? T("They need that mod, and it isn't installed.") : wardrobe.On ? null : T("That mod is switched off.")
                    });
                    lines.AddRange(skins.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).Select(s => new SkinRow { Skin = s, Works = wardrobe != null && wardrobe.On }));
                }
                var heading = new Heading { Text = group, Count = part.Count };
                if (group == ModRow.Updates && mine.Count > 0)
                {
                    heading.Note = lastLook;
                    heading.Matters = last == null || DateTime.Now - last > TimeSpan.FromDays(1);
                    heading.Button = T("Check for updates");
                }
                if (group == ModRow.More && last == null) heading.Button = T("Show all");     // the feed only has the newest
                if (part.Count == 0 && heading.Button == null) continue;
                lines.Add(heading);
                lines.AddRange(part);
            }
            Rows.ItemsSource = lines;
            Rows.UpdateLayout();            // PlayPictures looks at where the lines are
            foreach (var row in rows) _ = ShowPicture(row);
            PlayPictures();
            ShowManagerUpdate();
        }

        async Task ShowPicture(ModRow row)
        {
            var address = row.Addon?.Picture ?? (row.Addon == null ? null : Pictures.Kept(row.Addon.Page));
            if (address == null) return;
            if (!pictures.TryGetValue(address, out var loading)) pictures[address] = loading = Picture.Load(address);
            row.Picture = await loading;
            if (row.Picture == null) pictures.Remove(address);      // tries again when the list is drawn the next time
            PlayPictures();
        }

        void ShowManagerUpdate()
        {
            var page = addons.At(ModDB.Manager);
            var age = page?.AgeOf(me);
            ManagerUpdate.Inlines.Clear();
            if (age == Age.Changed) ManagerUpdate.Inlines.Add(T("This manager was updated on ModDB ({0})", Day(page.ChangedTime.Value.ToLocalTime())));
            else if (age == Age.Outdated) ManagerUpdate.Inlines.Add(T("Version {0} of this manager is out", page.Version));
        }

        /// <summary>Animated pictures only move where the player can see them, so the manager does nothing while the game runs.</summary>
        void PlayPictures()
        {
            bool InSight(ModRow row)
            {
                if (!(Rows.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement line)) return false;
                double top = line.TranslatePoint(new Point(), ModsView).Y;
                return top < ModsView.ActualHeight && top + line.ActualHeight > 0;
            }
            moving.Clear();
            if (IsActive && ModsTab.IsChecked == true) moving.AddRange(Rows.Items.OfType<ModRow>().Where(r => r.Picture != null && r.Picture.Moves && InSight(r)).Select(r => r.Picture));
            frames.IsEnabled = moving.Count > 0;
            if (frames.IsEnabled) clock.Start(); else clock.Stop();
        }

        void ModsView_ScrollChanged(object sender, ScrollChangedEventArgs e) => PlayPictures();

        /// <summary>The bar at the top when mods can't work yet.</summary>
        void ShowNotice()
        {
            string text = null, button = null;
            if (game == null)
            {
                text = T("Peripeteia wasn't found on this PC. Show the manager where it is.");
                button = T("Choose the game folder");
            }
            else
                switch (game.CheckLoader())
                {
                    case Loader.Missing:
                        text = T("BepInEx is missing. Mods need it to run.");
                        button = T("Install BepInEx");
                        break;
                    case Loader.Wrong:
                        text = T("This BepInEx is not the one for Peripeteia, so no mod will load.");
                        button = T("Install the right one");
                        break;
                    case Loader.NeverStarted when game.IsInLinuxSteam:
                        text = T("On Linux, mods need a launch option. In Steam, right-click Peripeteia, open its properties and paste this into the launch options:\n{0}\nThen start the game once. The first start takes a few minutes and needs the internet.", Linux.LaunchOptions);
                        button = T("Copy the launch option");
                        break;
                    case Loader.NeverStarted:
                        text = T("Start the game once so that BepInEx can set itself up. The first start takes a few minutes and needs the internet.");
                        break;
                }
            Notice.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            NoticeText.Text = text;
            NoticeButton.Content = button;
            NoticeButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
        }

        void Tell(string text) => StatusText.Text = text;

        void ShowProgress(string name, long done, long size)
        {
            string Megabytes(long bytes) => (bytes / 1048576.0).ToString("0.0", Now.Culture);
            Tell(size > 0 ? T("Downloading {0}, {1} of {2} MB", name, Megabytes(done), Megabytes(size)) : T("Downloading {0}, {1} MB", name, Megabytes(done)));
            Progress.IsIndeterminate = size <= 0;
            Progress.Value = size > 0 ? (double)done / size : 0;
            Progress.Visibility = CancelButton.Visibility = Visibility.Visible;
        }

        void HideProgress() => Progress.Visibility = CancelButton.Visibility = Visibility.Collapsed;

        // ---------------------------------------------------------------- changing the game folder

        bool HaveGame()
        {
            if (game == null) ChooseFolder();
            return game != null;
        }

        /// <summary>Unpacks a file and installs it. Any mod for Peripeteia will do, it only asks when something about the file is odd.</summary>
        /// <param name="wanted">The addon that the player was about to get.</param>
        /// <param name="page">The page from which the manager downloaded it. It cleans up such a file. null when it's the player's own.</param>
        /// <param name="arrived">The manager found it in the downloads folder. It could come from anywhere, so it only takes what was wanted without a question.</param>
        async Task InstallFile(string file, Addon wanted = null, string page = null, bool arrived = false)
        {
            await Task.Yield();     // lets the browser or Explorer go on before a question opens
            if (!HaveGame()) { Tell(T("Nothing was installed.")); return; }
            var target = game;
            bool skinsWait = false;
            await work.WaitAsync();
            try
            {
                Tell(T("Installing {0}...", Path.GetFileName(file)));
                using (var package = await Task.Run(() => Package.Open(file)))
                {
                    var present = await Task.Run(() => Mod.In(target));
                    bool pack = package.Mods.Count > 1;
                    var md5 = await Task.Run(() => File.Exists(file) ? Package.Md5(file) : null);       // it can be a folder
                    var from = addons.Source(md5, page);
                    var doubts = new List<string>();
                    if (arrived && from == null)
                    {
                        var known = package.Mods.Select(addons.Of).Where(a => a != null).ToList();
                        bool expected = wanted != null && (known.Contains(wanted) || KnownAddons.IsNameOf(wanted, file));
                        if (expected || known.Count == 0) from = wanted;
                        if (!expected) doubts.Add(T("{0} is new in your downloads folder. In it: {1}.", Path.GetFileName(file), package.Contents));
                    }
                    var stays = await Task.Run(() => package.KeepNewer(present));
                    doubts.AddRange(package.Doubts(present, await Task.Run(target.Classes)));
                    if (doubts.Count > 0 && !AskWindow.Ask(this, T("Install this file?"), string.Join("\n\n", doubts.Concat(stays)), T("Install")))
                        Tell(T("Nothing was installed."));
                    else
                    {
                        Tell(string.Join(" ", stays.Prepend(await Task.Run(() => package.Install(target)))));
                        addons.Installed(from, md5, package.Mods, package.SkinFolders, pack);
                        addons.RememberTime(package.Mods, package.Since);
                        if (from != null && from == wanted && from == this.wanted)
                        {
                            this.wanted = null;     // it's here now
                            SayUsual();
                            ModsTab.IsChecked = true;
                        }
                        skinsWait = package.Skins.Count > 0 && Skin.WardrobeIn(await Task.Run(() => Mod.In(target))) == null;
                    }
                }
                if (page != null) File.Delete(file);
            }
            catch (Exception e)
            {
                Tell(T("Nothing was installed."));
                Store.Log($"Installing {file}: {e}");
                if (page == null) AskWindow.Say(this, T("Not installed"), Explain(e));
                else if (AskWindow.Ask(this, T("Not installed"), Explain(e), T("Show the downloaded file"), T("Close")))
                    Process.Start("explorer.exe", $"/select,\"{file}\"");
            }
            finally { work.Release(); }
            await Refresh();

            if (!skinsWait || toldAboutWardrobe) return;
            toldAboutWardrobe = true;
            if (AskWindow.Ask(this, T("The skins need a mod"), T("The skins are installed, but only the mod Marie's Wardrobe can show them, and you don't have it yet."), T("Get it on ModDB"), T("Not now")))
                await OpenPage(addons.Wardrobe());
        }

        async Task Change(Func<string> change)
        {
            await work.WaitAsync();
            try { Tell(await Task.Run(change)); }
            catch (Exception e)
            {
                Store.Log(e.ToString());
                AskWindow.Say(this, T("That didn't work"), Explain(e));
            }
            finally { work.Release(); }
            shown = null;       // a switch that failed has to go back
            await Refresh();
        }

        static string Explain(Exception e) => e is UserError error ? error.Shown
            : T("{0}\n\nNothing was changed. If the game or another program is using these files, close it and try again.", e.Message);

        // ---------------------------------------------------------------- buttons

        static ModRow RowOf(object sender) => (ModRow)((FrameworkElement)sender).DataContext;

        async void Get_Click(object sender, RoutedEventArgs e)
        {
            if (HaveGame()) await OpenPage(RowOf(sender).Addon);
        }

        async void Page_Click(object sender, RoutedEventArgs e) => await OpenPage(RowOf(sender).Addon);

        async void Switch_Changed(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            bool on = ((CheckBox)sender).IsChecked == true;
            if (on == row.IsOn) return;     // the list is only being drawn
            await Change(() => { row.Mod.Switch(game, on); return on ? T("{0} is on the next time you start the game.", row.Title) : T("{0} is off the next time you start the game.", row.Title); });
        }

        async void Remove_Click(object sender, RoutedEventArgs e)
        {
            var row = RowOf(sender);
            int skins = Rows.Items.OfType<SkinRow>().Count(s => s.Skin.Folder.StartsWith(row.Mod.Path + "\\", StringComparison.OrdinalIgnoreCase));
            if (AskWindow.Ask(this, T("Remove this mod?"), T("{0} goes to the Recycle Bin, with everything in its folder:\n{1}", row.Title, Linux.Outside(row.Mod.Path))
                    + (skins == 0 ? "" : "\n\n" + (skins == 1 ? T("Your skin is in that folder too.") : T("Your {0} skins are in that folder too.", skins)))
                    + "\n\n" + T("Its settings stay, in case you install it again."), T("Remove")))
                await Change(() => { row.Mod.Remove(game); return T("{0} is in the Recycle Bin.", row.Title); });
        }

        async void RemoveSkin_Click(object sender, RoutedEventArgs e)
        {
            var skin = ((SkinRow)((FrameworkElement)sender).DataContext).Skin;
            if (AskWindow.Ask(this, T("Remove this skin?"), T("{0} goes to the Recycle Bin:\n{1}", skin.Name, Linux.Outside(skin.Folder)), T("Remove")))
                await Change(() => { skin.Remove(); return T("{0} is in the Recycle Bin.", skin.Name); });
        }

        async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (!HaveGame()) return;
            await work.WaitAsync();     // a mod may still be on its way into the folder
            try
            {
                game.Start();
                Tell(game.IsInLinuxSteam ? T("Steam starts Peripeteia.") : T("Peripeteia is starting."));
            }
            catch (Exception problem)
            {
                Store.Log("Starting the game: " + problem);
                AskWindow.Say(this, T("The game didn't start"), (problem as UserError)?.Shown ?? problem.Message);
            }
            finally { work.Release(); }
        }

        async void InstallFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = T("Install a mod or skin you downloaded"), Filter = T("Mods") + " (*.zip, *.7z, *.rar)|*.zip;*.7z;*.rar" };
            if (Linux.Here) dialog.InitialDirectory = Linux.Downloads();    // Wine would start in its own folders
            if (dialog.ShowDialog(this) == true) await InstallFile(dialog.FileName);
        }

        static string[] Dropped(DragEventArgs e) => (e.Data.GetData(DataFormats.FileDrop) as string[] ?? new string[0])
            .Where(f => Package.CanOpen(f) || SavedPage.Is(f)).ToArray();

        void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = Dropped(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        async void Window_Drop(object sender, DragEventArgs e)
        {
            var files = Dropped(e);
            Activate();
            foreach (var file in files)
                if (Package.CanOpen(file)) await InstallFile(file);
                else await ReadSaved(file, true);
        }

        async void NoticeButton_Click(object sender, RoutedEventArgs e)
        {
            if (game == null) ChooseFolder();
            else if (game.CheckLoader() == Loader.NeverStarted) CopyLaunchOptions();
            else await InstallBepInEx();
        }

        void CopyLaunchOptions()
        {
            try
            {
                Clipboard.SetText(Linux.LaunchOptions);
                Tell(T("Copied. Paste it into Peripeteia's launch options in Steam."));
            }
            catch (ExternalException problem)       // another program doesn't let go of the clipboard
            {
                Store.Log("Copying: " + problem.Message);
                Tell(T("It couldn't be copied. Try it again, or type it as it stands at the top."));
            }
        }

        async Task InstallBepInEx()
        {
            var file = Store.NewDownload("BepInEx.zip");
            NoticeButton.IsEnabled = false;
            loaderDownload = new CancellationTokenSource();
            try
            {
                await Web.Download(Web.BepInEx, file, (done, size) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (loaderDownload != null) ShowProgress("BepInEx", done, size);
                })), loaderDownload.Token);
            }
            catch (Exception problem)
            {
                Tell(T("BepInEx wasn't installed."));
                File.Delete(file);
                if (loaderDownload.IsCancellationRequested) return;
                Store.Log("Downloading BepInEx: " + problem);
                if (AskWindow.Ask(this, T("BepInEx couldn't be downloaded"),
                        T("Check your internet connection and try again. Or get the file named \"BepInEx-Unity.IL2CPP-win-x64\" from its page and drag it into this window."), T("Open the page")))
                    OpenOutside(Web.BepInExPage);
                return;
            }
            finally
            {
                loaderDownload = null;
                HideProgress();
                NoticeButton.IsEnabled = true;
            }
            await InstallFile(file, page: Web.BepInExPage);
        }

        void Cancel_Click(object sender, RoutedEventArgs e)
        {
            loaderDownload?.Cancel();
            foreach (var file in downloads.Values.ToList()) file.Download.Cancel();
        }

        void Folder_Click(object sender, RoutedEventArgs e) => ChooseFolder();

        void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            // not with UseShellExecute: Windows could take "...\Peripeteia" for a Peripeteia.exe next to the folder
            if (Linux.Here) Linux.Open(game.Folder);
            else Process.Start("explorer.exe", $"\"{game.Folder}\"")?.Dispose();
        }

        async void ChooseFolder()
        {
            var dialog = new OpenFileDialog { Title = T("Where is Peripeteia.exe?"), Filter = "Peripeteia.exe|Peripeteia.exe", InitialDirectory = game?.Folder ?? Linux.Home };
            if (dialog.ShowDialog(this) != true) return;
            game = new Game(Path.GetDirectoryName(dialog.FileName));
            settings.GameFolder = game.Folder;
            Store.Save(settings);
            await Refresh();
        }

        async void ManagerUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (outside) OpenOutside(ModDB.Manager);
            else await OpenPage(addons.At(ModDB.Manager));
        }

        /// <summary>Hands an address over to Windows. Only the tests change this.</summary>
        static Action<string> Browser = address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();

        /// <summary>Opens a web page in the player's own browser.</summary>
        static void OpenOutside(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return;
            if (Linux.Here) Linux.Open(uri.AbsoluteUri);
            else Browser(uri.AbsoluteUri);
        }
    }
}
