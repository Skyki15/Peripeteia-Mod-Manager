using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PeripeteiaModManager
{
    public partial class App : Application
    {
        /// <summary>
        /// For trying things out: --game "folder" uses another game folder and --data "folder" keeps
        /// the settings, log and browser data somewhere else.
        /// </summary>
        void Start(object sender, StartupEventArgs e)
        {
            string Option(string name)
            {
                int i = Array.IndexOf(e.Args, name);
                return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;
            }

            Store.Open(Option("--data"));
            Store.Log($"Peripeteia Mod Manager {Web.ManagerVersion} started");
            if (Linux.Here) Store.Log($"On Linux: {Linux.Version()}, home folder {Linux.Home ?? "unknown"}, downloads in {Linux.Downloads() ?? "an unknown folder"}");
            DispatcherUnhandledException += (s, problem) =>
            {
                Store.Log(problem.Exception.ToString());
                AskWindow.Say(MainWindow, Texts.T("Something went wrong"), Texts.T("{0}\n\nThe details are in {1}", problem.Exception.Message, Store.LogFile));
                problem.Handled = true;
            };
            MainWindow = new MainWindow(Option("--game"));
            MainWindow.Show();
        }

        /// <summary>From now on everything is said in this language. What is on the screen already has to be drawn again.</summary>
        internal static void Use(LanguageInfo language)
        {
            Texts.Now = language;
            Current.Resources["Font"] = new FontFamily(language.Fonts(Linux.Here ? Linux.Fonts : "Segoe UI"));
            Current.Resources["HeadFont"] = new FontFamily(language.Fonts(Linux.Here ? Linux.Fonts : "Bahnschrift, Segoe UI"));
            TExtension.ShowAgain();
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        /// <summary>Gives a window a dark title bar (Windows 10 2004 and newer, older ones ignore it).</summary>
        internal static void DarkTitle(Window window) => window.SourceInitialized += (s, e) =>
        {
            int on = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref on, sizeof(int));
        };
    }
}
