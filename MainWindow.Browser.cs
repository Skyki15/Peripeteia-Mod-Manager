using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PeripeteiaModManager
{
    /// <summary>
    /// ModDB inside the window. This is a normal browser (Microsoft Edge WebView2, part of Windows): the player reads the page
    /// and clicks its download button. The manager takes the finished file and closes ModDB's download window. Apart from that it
    /// never clicks or reads anything on the page. Ads are not blocked: they pay for ModDB.
    /// </summary>
    public partial class MainWindow
    {
        WebView2 web;
        Task<bool> browser;             // starting, or started
        string next;                    // the page to open
        ListedMod wanted;               // the mod whose page was opened from the list
        readonly Dictionary<string, CoreWebView2DownloadOperation> downloads = new Dictionary<string, CoreWebView2DownloadOperation>();
        // The browser takes several hundred megabytes, so it closes when nobody has looked at it for a while.
        readonly DispatcherTimer unused = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };

        void ModsTab_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized) return;
            PageView.Visibility = Visibility.Collapsed;
            ModsView.Visibility = Visibility.Visible;
            PlayPictures();
            unused.Start();
        }

        async void PageTab_Checked(object sender, RoutedEventArgs e)
        {
            ModsView.Visibility = Visibility.Collapsed;
            PageView.Visibility = Visibility.Visible;
            PlayPictures();
            unused.Stop();
            await Task.Yield();         // a message opened from inside this event would hang for screen readers
            await Browse();
        }

        async Task OpenPage(string address, ListedMod mod)
        {
            wanted = mod;
            next = address;
            Hint.Text = $"Scroll down and click the red \"Download Now\" button. The manager installs {mod.Name} when the download is done.";
            if (PageTab.IsChecked == true) await Browse();
            else PageTab.IsChecked = true;      // that opens it
        }

        async Task Browse()
        {
            if (next == null)
            {
                if (browser != null) return;    // back to the page that was open before
                next = ModDB.Addons;
                Hint.Text = "Download any Peripeteia mod or skin here and the manager installs it.";
            }
            if (await (browser ?? (browser = StartBrowser())))
            {
                if (next != null) web.CoreWebView2.Navigate(next);
                next = null;
                return;
            }
            var address = next;
            browser = null;
            next = null;
            ModsTab.IsChecked = true;
            if (address != null && AskWindow.Ask(this, "ModDB can't open in this window",
                    "The built-in browser didn't start. It needs Microsoft Edge WebView2, which is normally part of Windows.\n\nYou can open the page in your own browser instead: download the mod there and drag the file into this window.", "Open my browser"))
                OpenOutside(address);
        }

        async Task<bool> StartBrowser()
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Store.Folder, "Browser"));
                var view = new WebView2 { DefaultBackgroundColor = Color.FromArgb(5, 11, 9) };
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
                if (AskWindow.Ask(this, "This link leaves ModDB", $"It leads to {uri.IdnHost}\n\nAds can look like download buttons. ModDB's own button is red and says \"Download Now\".", "Open in my browser", "Stay here"))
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
            bool again = downloads.ContainsKey(e.DownloadOperation.Uri);    // it goes on after a break, see below
            if (ModDB.Owns(page) && Package.CanOpen(name))
            {
                e.ResultFilePath = Store.NewDownload(name);
                Follow(e.DownloadOperation, name, wanted);
            }
            else
            {
                e.Cancel = true;
                Store.Log($"Not downloaded: {name} from {page}");
                Tell($"{name} was not downloaded. The manager only takes .zip, .7z and .rar files from ModDB.");
            }
            if (again) return;
            // the window that says "Wait for the download to begin" has done its job. Normally it lies on top of the mod's page
            if (ModDB.IsWaitingPage(page)) web.CoreWebView2.GoBack();
            else _ = web.CoreWebView2.ExecuteScriptAsync("document.getElementById('cboxClose')?.click()");
        }

        void Follow(CoreWebView2DownloadOperation download, string name, ListedMod mod)
        {
            // When the connection breaks, the browser tries again by itself and announces the same download once more.
            // Only the newest one counts.
            var address = download.Uri;
            bool Current() => downloads.TryGetValue(address, out var newest) && newest == download;
            void Show()
            {
                long done = download.BytesReceived, size = (long)(download.TotalBytesToReceive ?? 0);
                ShowProgress("Downloading " + name, done, size);
                if (size > 0 && done >= size) Tell($"Windows is checking {name} for viruses.");     // takes half a second, but sometimes ten
            }

            downloads[address] = download;
            Show();
            download.BytesReceivedChanged += (s, e) => { if (Current() && download.State == CoreWebView2DownloadState.InProgress) Show(); };
            download.StateChanged += async (s, e) =>
            {
                if (!Current() || download.State == CoreWebView2DownloadState.InProgress) return;
                downloads.Remove(address);
                if (downloads.Count == 0) HideProgress();
                if (download.State == CoreWebView2DownloadState.Completed) await InstallFile(download.ResultFilePath, mod, true);
                else
                {
                    Store.Log($"Download of {name}: {download.InterruptReason}");
                    try { File.Delete(download.ResultFilePath); }
                    catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException) { }   // tidied up later
                    Tell(download.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                        ? $"The download of {name} was stopped."
                        : $"The download of {name} failed. Try it again.");
                }
            };
        }

        void Back_Click(object sender, RoutedEventArgs e) => web?.CoreWebView2?.GoBack();

        void Reload_Click(object sender, RoutedEventArgs e) => web?.CoreWebView2?.Reload();

        void Outside_Click(object sender, RoutedEventArgs e) => OpenOutside(web?.CoreWebView2?.Source ?? ModDB.Addons);
    }
}
