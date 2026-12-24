using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static PeripeteiaModManager.Texts;

namespace PeripeteiaModManager
{
    /// <summary>
    /// ModDB inside the window. This is a normal browser (Microsoft Edge WebView2, part of Windows): the player reads the page
    /// and clicks its download button. The manager takes the finished file, closes ModDB's download window and remembers which
    /// addons were on the page, with their pictures and summaries. Apart from that it never clicks or reads anything there, and it
    /// opens no page by itself. Ads are not blocked: they pay for ModDB.
    /// On Linux there is no WebView2. There ModDB opens in the player's own browser, see the end of this file.
    /// </summary>
    public partial class MainWindow
    {
        WebView2 web;
        Task<bool> browser;             // starting, or started
        string next;                    // the page to open
        ListedMod wanted;               // the mod whose page was opened from the list
        string opened;                  // the page that is open, or was before ModDB's waiting page
        Func<string> hint = () => "";   // the line above the page
        readonly Dictionary<string, Loading> downloads = new Dictionary<string, Loading>();     // by address
        // The browser takes several hundred megabytes, so it closes when nobody has looked at it for a while.
        readonly DispatcherTimer unused = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };

        /// <summary>A file on its way, with the mod and the page that were open at the click.</summary>
        sealed class Loading
        {
            public CoreWebView2DownloadOperation Download;
            public ListedMod Mod;
            public string Page;
        }

        void ModsTab_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized) return;
            ShowTab();
            unused.Start();
        }

        async void PageTab_Checked(object sender, RoutedEventArgs e)
        {
            ShowTab();
            unused.Stop();
            await Task.Yield();         // a message opened from inside this event would hang for screen readers
            await Browse();
        }

        void ShowTab()
        {
            Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
            bool mods = ModsTab.IsChecked == true;
            ModsView.Visibility = Show(mods);
            PageView.Visibility = Show(!mods && !outside);
            OutsideView.Visibility = Show(!mods && outside);
            PlayPictures();
        }

        async Task OpenPage(ListedMod mod)
        {
            wanted = mod;
            next = mod.Page;
            hint = () => T("Scroll down and click the red \"Download Now\" button. The manager installs {0} when the download is done.", mod.Name);
            ShowHint();
            if (PageTab.IsChecked == true) await Browse();
            else PageTab.IsChecked = true;      // that opens it
        }

        void ShowHint() => Hint.Text = hint();

        async Task Browse()
        {
            if (outside)
            {
                BrowseOutside();
                return;
            }
            if (next == null)
            {
                if (browser != null) return;    // back to the page that was open before
                next = ModDB.Addons;
                hint = () => T("Download any Peripeteia mod or skin here and the manager installs it.");
                ShowHint();
            }
            if (await (browser ?? (browser = StartBrowser())))
            {
                if (next != null) web.CoreWebView2.Navigate(next);
                next = null;
                return;
            }
            if (outside) return;                            // another click has noticed it already
            outside = true;
            if (next == ModDB.Addons) next = null;          // only the tab was clicked, that shouldn't open another window
            ShowTab();
            BrowseOutside();
        }

        async Task<bool> StartBrowser()
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Store.Folder, "Browser"));
                var view = new WebView2 { DefaultBackgroundColor = Color.FromArgb(5, 11, 9) };
                view.GotFocus += (s, e) => LanguageList.IsOpen = false;     // a click on the page doesn't close the list by itself
                PageHost.Child = view;
                await view.EnsureCoreWebView2Async(environment);
                web = view;
            }
            catch (Exception e)
            {
                Store.Log("Starting the browser: " + e);
                PageHost.Child = null;
                return false;
            }
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.IsMuted = true;            // because of the ads
            core.HistoryChanged += (s, e) => BackButton.IsEnabled = core.CanGoBack;
            core.SourceChanged += (s, e) => { if (!ModDB.IsWaitingPage(core.Source)) opened = core.Source; };
            core.DOMContentLoaded += Page_Loaded;
            core.NavigationStarting += Page_Opening;
            core.NewWindowRequested += Page_WantsWindow;
            core.DownloadStarting += Download_Starting;
            core.ProcessFailed += Browser_Failed;
            return true;
        }

        void Browser_Unused(object sender, EventArgs e)
        {
            if (downloads.Count > 0) return;        // asks again in a minute
            unused.Stop();
            if (web == null) return;
            if (ModDB.Owns(web.CoreWebView2.Source)) next = web.CoreWebView2.Source;    // the tab goes on from there
            EndBrowser();
        }

        void EndBrowser()
        {
            PageHost.Child = null;
            web?.Dispose();
            web = null;
            browser = null;
        }

        void Browser_Failed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            Store.Log($"Browser problem: {e.ProcessFailedKind}, {e.Reason}");
            if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
            // it can't be used any more, the next page starts a new one
            Dispatcher.BeginInvoke(new Action(() =>
            {
                EndBrowser();
                if (downloads.Count > 0) HideProgress();
                downloads.Clear();
                ModsTab.IsChecked = true;
            }));
        }

        /// <summary>ModDB stays in this window. Everything else (ads, links) goes to the player's own browser, after a click and a question.</summary>
        void Page_Opening(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            // ModDB sends downloads on to its file servers, so being sent on is fine
            if (ModDB.Owns(e.Uri) || e.IsRedirected) return;
            e.Cancel = true;
            if (e.IsUserInitiated) Leave(e.Uri);
        }

        /// <summary>The addons on the page that the player has just opened: that's how their mods get pictures, without loading anything for it.</summary>
        async void Page_Loaded(object sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            var core = (CoreWebView2)sender;
            try
            {
                if (ModDB.Owns(core.Source) && addons.LearnPage(await core.ExecuteScriptAsync(KnownAddons.Script))) ShowAddons();
            }
            catch (Exception problem) { Store.Log("Reading the page: " + problem.Message); }    // for example because the browser has just closed
        }

        void Page_WantsWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            if (DroppedFile(e.Uri) is string file) _ = InstallFile(file);
            else if (ModDB.Owns(e.Uri)) web.CoreWebView2.Navigate(e.Uri);
            else if (e.IsUserInitiated) Leave(e.Uri);
        }

        /// <summary>Some ads look like a download button, so the player sees first where a link leads.</summary>
        void Leave(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return;
            // later, because the browser stands still until its event is over
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (AskWindow.Ask(this, T("This link leaves ModDB"), T("It leads to {0}\n\nAds can look like download buttons. ModDB's own button is red and says \"Download Now\".", uri.IdnHost), T("Open in my browser"), T("Stay here")))
                    OpenOutside(address);
            }));
        }

        /// <summary>A file that is dragged onto the web page arrives as a page to open.</summary>
        static string DroppedFile(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.IsFile && Package.CanOpen(uri.LocalPath) ? uri.LocalPath : null;

        void Download_Starting(object sender, CoreWebView2DownloadStartingEventArgs e)
        {
            e.Handled = true;       // the manager shows the progress itself
            string name = Path.GetFileName(e.ResultFilePath), page = web.CoreWebView2.Source;
            bool again = downloads.TryGetValue(e.DownloadOperation.Uri, out var before);    // it goes on after a break, see below
            // Ads can start downloads too. What comes in here gets installed, so it has to come from ModDB's own servers.
            if (ModDB.Owns(page) && ModDB.Owns(e.DownloadOperation.Uri) && Package.CanOpen(name))
            {
                e.ResultFilePath = Store.NewDownload(name);
                Follow(name, new Loading { Download = e.DownloadOperation, Mod = again ? before.Mod : wanted, Page = again ? before.Page : opened ?? page });
            }
            else
            {
                e.Cancel = true;
                Store.Log($"Not downloaded: {name} from {e.DownloadOperation.Uri} on {page}");
                Tell(T("{0} was not downloaded. The manager only takes .zip, .7z and .rar files from ModDB.", name));
            }
            if (again) return;
            // the window that says "Wait for the download to begin" has done its job. Normally it lies on top of the mod's page
            if (ModDB.IsWaitingPage(page)) web.CoreWebView2.GoBack();
            else _ = web.CoreWebView2.ExecuteScriptAsync("document.getElementById('cboxClose')?.click()");
        }

        void Follow(string name, Loading file)
        {
            // When the connection breaks, the browser tries again by itself and announces the same download once more.
            // Only the newest one counts.
            var download = file.Download;
            var address = download.Uri;
            bool Current() => downloads.TryGetValue(address, out var newest) && newest == file;
            void Show()
            {
                long done = download.BytesReceived, size = (long)(download.TotalBytesToReceive ?? 0);
                ShowProgress(name, done, size);
                if (size > 0 && done >= size) Tell(T("Windows is checking {0} for viruses.", name));     // takes half a second, but sometimes ten
            }

            downloads[address] = file;
            Show();
            download.BytesReceivedChanged += (s, e) => { if (Current() && download.State == CoreWebView2DownloadState.InProgress) Show(); };
            download.StateChanged += async (s, e) =>
            {
                if (!Current() || download.State == CoreWebView2DownloadState.InProgress) return;
                downloads.Remove(address);
                if (downloads.Count == 0) HideProgress();
                if (download.State == CoreWebView2DownloadState.Completed) await InstallFile(download.ResultFilePath, file.Mod, file.Page);
                else
                {
                    Store.Log($"Download of {name}: {download.InterruptReason}");
                    try { File.Delete(download.ResultFilePath); }
                    catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException) { }   // tidied up later
                    Tell(download.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                        ? T("The download of {0} was stopped.", name)
                        : T("The download of {0} failed. Try it again.", name));
                }
            };
        }

        void Back_Click(object sender, RoutedEventArgs e) => web?.CoreWebView2?.GoBack();

        void Reload_Click(object sender, RoutedEventArgs e) => web?.CoreWebView2?.Reload();

        void Outside_Click(object sender, RoutedEventArgs e) => OpenOutside(web?.CoreWebView2?.Source ?? ModDB.Addons);

        // ---------------------------------------------------------------- the player's own browser

        /// <summary>This window can't show ModDB. That's always so on Linux, and on a Windows without WebView2.</summary>
        bool outside = Linux.Here;
        Arrivals arrivals;              // the downloads folder
        readonly DispatcherTimer look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        /// <summary>Opens the page, and from now on waits for new files in the downloads folder.</summary>
        void BrowseOutside()
        {
            if (arrivals == null) arrivals = Arrivals.InUsualFolder();      // before the page opens, so that it knows which files are old
            look.IsEnabled = arrivals != null;
            if (next == null) wanted = null;
            else OpenOutside(next);
            next = null;
            ShowOutside();
        }

        void ShowOutside()
        {
            var folder = arrivals == null ? null : Linux.Outside(arrivals.Folder);
            OutsideTitle.Text = wanted?.Name ?? T("ModDB opens in your own browser");
            OutsideText.Text = (wanted == null ? T("Download any Peripeteia mod or skin there.") : T("The page is open in your browser. Scroll down there and click the red \"Download Now\" button."))
                + "\n\n" + (folder == null ? T("When the download is done, drag the file into this window.")
                    : (wanted == null ? T("The manager waits for the file in {0} and asks if it should install it.", folder) : T("The manager waits for the file in {0} and installs it.", folder))
                      + " " + T("If your browser saves it somewhere else, drag it into this window or click \"Install a file...\"."))
                + (Linux.Here ? "" : "\n\n" + T("The browser in this window didn't start. It needs Microsoft Edge WebView2, which is normally part of Windows."));
            AgainButton.Visibility = wanted == null ? Visibility.Collapsed : Visibility.Visible;
            AddonsButton.Style = (Style)FindResource(wanted == null ? "Main" : (object)typeof(Button));
        }

        async void Look_Tick(object sender, EventArgs e)
        {
            if (ComponentDispatcher.IsThreadModal) return;      // one question at a time
            look.Stop();
            foreach (var file in await Task.Run(arrivals.Look))
            {
                var name = Path.GetFileName(file);
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    Tell(Linux.Here ? T("{0} is new in your downloads folder. If it's a mod, unpack it and drag the folder into this window.", name)
                        : T("{0} is new in your downloads folder. If it's a mod, drag it into this window.", name));
                else if (!await Task.Run(() => Package.MayHaveMod(file)))
                    Tell(T("{0} is new in your downloads folder, but there is no mod or skin in it.", name));
                else
                {
                    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                    Activate();
                    await InstallFile(file, wanted, arrived: true);
                }
            }
            look.Start();
        }

        void Again_Click(object sender, RoutedEventArgs e) => OpenOutside(wanted.Page);

        void Addons_Click(object sender, RoutedEventArgs e)
        {
            BrowseOutside();            // no longer waits for a certain mod
            OpenOutside(ModDB.Addons);
        }
    }
}
