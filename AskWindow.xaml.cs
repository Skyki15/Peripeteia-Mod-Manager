using System.Windows;

namespace PeripeteiaModManager
{
    /// <summary>A question or a message.</summary>
    public partial class AskWindow : Window
    {
        AskWindow(Window owner, string title, string message, string yes, string no)
        {
            InitializeComponent();
            App.DarkTitle(this);
            if (owner != null && owner.IsVisible) Owner = owner;
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Title = title;
            Message.Text = message;
            Yes.Content = yes;
            No.Content = no;
            if (no != null) return;
            No.Visibility = Visibility.Collapsed;
            Yes.IsCancel = true;        // Esc closes a message too
        }

        public static bool Ask(Window owner, string title, string message, string yes, string no = null) =>
            new AskWindow(owner, title, message, yes, no ?? Texts.T("Cancel")).ShowDialog() == true;

        public static void Say(Window owner, string title, string message) =>
            new AskWindow(owner, title, message, Texts.T("OK"), null).ShowDialog();

        void Yes_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
