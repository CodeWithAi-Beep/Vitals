using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace Vitals.Core;

public enum Verdict
{
    Safe,
    Caution,
    Keep
}

public sealed class VerdictStyle : INotifyPropertyChanged
{
    Brush _brush;
    Brush _bg;

    public string Text { get; }

    public Brush Brush
    {
        get => _brush;
        set
        {
            if (ReferenceEquals(_brush, value)) return;
            _brush = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Brush)));
        }
    }

    public Brush Bg
    {
        get => _bg;
        set
        {
            if (ReferenceEquals(_bg, value)) return;
            _bg = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Bg)));
        }
    }

    public VerdictStyle(string text, Brush brush, Brush bg)
    {
        Text = text;
        _brush = brush;
        _bg = bg;
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

public static class Theme
{
    static SolidColorBrush B(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush Text { get; private set; } = B("#E9ECF1");
    public static SolidColorBrush Muted { get; private set; } = B("#9BA3AF");
    public static SolidColorBrush TextDim { get; private set; } = B("#6E7683");
    public static SolidColorBrush Accent { get; private set; } = B("#7DC4FF");
    public static SolidColorBrush Safe { get; private set; } = B("#72CDB3");
    public static SolidColorBrush SafeBg { get; private set; } = B("#2672CDB3");
    public static SolidColorBrush Warn { get; private set; } = B("#E3BC7B");
    public static SolidColorBrush WarnBg { get; private set; } = B("#26E3BC7B");
    public static SolidColorBrush Keep { get; private set; } = B("#9BA3AF");
    public static SolidColorBrush KeepBg { get; private set; } = B("#16FFFFFF");
    public static SolidColorBrush Danger { get; private set; } = B("#EF8D99");
    public static SolidColorBrush DangerBg { get; private set; } = B("#26EF8D99");

    static readonly VerdictStyle SafeStyleValue = new("SAFE", Safe, SafeBg);
    static readonly VerdictStyle CautionStyleValue = new("CAREFUL", Warn, WarnBg);
    static readonly VerdictStyle KeepStyleValue = new("KEEP", Keep, KeepBg);

    public static VerdictStyle SafeStyle => SafeStyleValue;
    public static VerdictStyle CautionStyle => CautionStyleValue;
    public static VerdictStyle KeepStyle => KeepStyleValue;

    public static VerdictStyle Style(Verdict verdict) => verdict switch
    {
        Verdict.Safe => SafeStyleValue,
        Verdict.Caution => CautionStyleValue,
        _ => KeepStyleValue
    };

    public static SolidColorBrush BrushFromHex(string hex) => B(hex);

    /// <summary>Repoints the shared semantic brushes for the active light/dark mode.</summary>
    public static void ApplyMode(bool light)
    {
        Text = B(light ? "#1B2028" : "#E9ECF1");
        Muted = B(light ? "#5D6776" : "#9BA3AF");
        TextDim = B(light ? "#8A93A1" : "#6E7683");
        Safe = B(light ? "#1F9B7C" : "#72CDB3");
        SafeBg = B(light ? "#DCF3EC" : "#2672CDB3");
        Warn = B(light ? "#AE781C" : "#E3BC7B");
        WarnBg = B(light ? "#F9EFDB" : "#26E3BC7B");
        Keep = B(light ? "#5D6776" : "#9BA3AF");
        KeepBg = B(light ? "#E6EAF0" : "#16FFFFFF");
        Danger = B(light ? "#CE4C5D" : "#EF8D99");
        DangerBg = B(light ? "#FAE3E7" : "#26EF8D99");

        SafeStyleValue.Brush = Safe;
        SafeStyleValue.Bg = SafeBg;
        CautionStyleValue.Brush = Warn;
        CautionStyleValue.Bg = WarnBg;
        KeepStyleValue.Brush = Keep;
        KeepStyleValue.Bg = KeepBg;
    }

    /// <summary>Repoints the accent brush to the single active accent colour.</summary>
    public static void ApplyAccent(Color accent, bool light)
    {
        var ink = light
            ? Color.FromArgb(255,
                (byte)((accent.R * 0.42) + (0x1B * 0.58)),
                (byte)((accent.G * 0.42) + (0x20 * 0.58)),
                (byte)((accent.B * 0.42) + (0x28 * 0.58)))
            : accent;
        Accent = new SolidColorBrush(ink);
        Accent.Freeze();
        SafeStyleValue.Brush = Safe;
        CautionStyleValue.Brush = Warn;
        KeepStyleValue.Brush = Keep;
    }
}
