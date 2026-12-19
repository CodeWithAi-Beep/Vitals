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

    public static SolidColorBrush Text { get; private set; } = B("#E9EDF6");
    public static SolidColorBrush Muted { get; private set; } = B("#8A93A7");
    public static SolidColorBrush TextDim { get; private set; } = B("#5C6579");
    public static SolidColorBrush Accent { get; private set; } = B("#34E0C4");
    public static SolidColorBrush Safe { get; private set; } = B("#34D399");
    public static SolidColorBrush SafeBg { get; private set; } = B("#10302A");
    public static SolidColorBrush Warn { get; private set; } = B("#F0B34A");
    public static SolidColorBrush WarnBg { get; private set; } = B("#332813");
    public static SolidColorBrush Keep { get; private set; } = B("#8A94A8");
    public static SolidColorBrush KeepBg { get; private set; } = B("#1A1F2B");
    public static SolidColorBrush Danger { get; private set; } = B("#FF6B7A");
    public static SolidColorBrush DangerBg { get; private set; } = B("#341A20");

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
        Text = B(light ? "#0F1724" : "#F2F5FB");
        Muted = B(light ? "#4C5870" : "#A6B2C6");
        TextDim = B(light ? "#7C879C" : "#7A869C");
        Accent = B(light ? "#0FA98F" : "#2FE0C8");
        Safe = B(light ? "#0C9E6C" : "#3FE3AC");
        SafeBg = B(light ? "#DCF4E9" : "#263FE3AC");
        Warn = B(light ? "#B4750B" : "#F5BE63");
        WarnBg = B(light ? "#FAEFD5" : "#26F5BE63");
        Keep = B(light ? "#5B6577" : "#A6B2C6");
        KeepBg = B(light ? "#EDF1F8" : "#1FFFFFFF");
        Danger = B(light ? "#D83955" : "#FF7A8C");
        DangerBg = B(light ? "#FAE3E8" : "#26FF7A8C");

        SafeStyleValue.Brush = Safe;
        SafeStyleValue.Bg = SafeBg;
        CautionStyleValue.Brush = Warn;
        CautionStyleValue.Bg = WarnBg;
        KeepStyleValue.Brush = Keep;
        KeepStyleValue.Bg = KeepBg;
    }
}
