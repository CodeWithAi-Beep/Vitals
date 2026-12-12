using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Vitals.Core;

namespace Vitals.Dialogs;

public partial class ConfirmWindow : Window
{
    public bool Confirmed { get; private set; }

    public ConfirmWindow()
    {
        InitializeComponent();
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    public static bool Ask(Window owner, string title, string message, IEnumerable<string> details,
        string confirmText = "Confirm", string cancelText = "Cancel", bool danger = true)
    {
        var dialog = new ConfirmWindow();

        if (owner != null)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.ConfirmButton.Content = confirmText;
        dialog.CancelButton.Content = cancelText;

        if (danger)
        {
            dialog.IconBg.Background = Theme.BrushFromHex("#341A20");
            dialog.IconGlyph.Foreground = Theme.BrushFromHex("#FF6B7A");
            dialog.ConfirmButton.Style = (Style)dialog.FindResource("DangerBtn");
        }
        else
        {
            dialog.IconBg.Background = Theme.BrushFromHex("#10302A");
            dialog.IconGlyph.Foreground = Theme.BrushFromHex("#34D399");
            dialog.ConfirmButton.Style = (Style)dialog.FindResource("PrimaryBtn");
        }

        var list = details?.ToList() ?? new List<string>();
        if (list.Count == 0)
        {
            dialog.DetailsHost.Visibility = Visibility.Collapsed;
        }
        else
        {
            dialog.DetailsList.ItemsSource = list;
        }

        dialog.ShowDialog();
        return dialog.Confirmed;
    }

    void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
