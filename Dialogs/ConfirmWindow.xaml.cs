using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Vitals.Controls;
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
        Loaded += (_, _) => PlayEntrance();
    }

    void PlayEntrance()
    {
        ModalRoot.BeginAnimation(UIElement.OpacityProperty, null);
        ModalScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ModalScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        if (!Motion.Enabled)
        {
            ModalRoot.Opacity = 1;
            ModalScale.ScaleX = 1;
            ModalScale.ScaleY = 1;
            return;
        }

        ModalRoot.Opacity = 0;
        ModalScale.ScaleX = 0.965;
        ModalScale.ScaleY = 0.965;
        ModalRoot.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        var zoom = new CubicEase { EasingMode = EasingMode.EaseOut };
        ModalScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = zoom });
        ModalScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.965, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = zoom });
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
            // Vivid rose plaque with a dark glyph, mirroring the DangerBtn.
            dialog.IconBg.SetResourceReference(Border.BackgroundProperty, "DangerGrad");
            dialog.IconHalo.SetResourceReference(System.Windows.Shapes.Ellipse.FillProperty, "DangerGrad");
            dialog.IconGlyph.Foreground = Theme.BrushFromHex("#1A0510");
            dialog.ConfirmButton.Style = (Style)dialog.FindResource("DangerBtn");
        }
        else
        {
            // Normal confirmations follow the active accent.
            dialog.IconBg.SetResourceReference(Border.BackgroundProperty, "AccentGrad");
            dialog.IconHalo.SetResourceReference(System.Windows.Shapes.Ellipse.FillProperty, "AccentGrad");
            dialog.IconGlyph.Foreground = Theme.BrushFromHex("#04120F");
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
