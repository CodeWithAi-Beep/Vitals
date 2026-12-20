using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class ThemeDef
{
    public string Id { get; init; }
    public string Name { get; init; }
    public string Hint { get; init; }
    public string AccentA { get; init; }
    public string AccentB { get; init; }

    public Color ColorA => ThemeManager.Parse(AccentA);
    public Color ColorB => ThemeManager.Parse(AccentB);
}

sealed class ModePalette
{
    public string Bg { get; init; }
    public string Sidebar { get; init; }
    public string Surface { get; init; }
    public string Surface2 { get; init; }
    public string Border { get; init; }
    public string BorderSoft { get; init; }
    public string Track { get; init; }
    public string Text { get; init; }
    public string TextMuted { get; init; }
    public string TextDim { get; init; }
    public string Safe { get; init; }
    public string Warn { get; init; }
    public string Danger { get; init; }
    public string Hover { get; init; }
    public string Pressed { get; init; }
    public string GhostText { get; init; }
    public string ToggleTrack { get; init; }
    public string ToggleBorder { get; init; }
    public string ToggleThumb { get; init; }
    public string CheckBg { get; init; }
    public string CheckBorder { get; init; }
    public string CheckHover { get; init; }
    public string ScrollThumb { get; init; }
    public string SwatchHover { get; init; }
    public string SafeSoft { get; init; }
    public string WarnSoft { get; init; }
    public string DangerSoft { get; init; }
    public string NeutralSoft { get; init; }
}

/// <summary>
/// Calm two-colour soft UI: a clean soft-black or soft-white base plus one accent.
/// Surfaces read as pressed out of the backdrop (light top rim, soft bottom-right
/// shadow); the backdrop itself is flat and clean, with no grain or glow layers.
/// </summary>
public static class ThemeManager
{
    public const string ModeSystem = "system";
    public const string ModeLight = "light";
    public const string ModeDark = "dark";

    static readonly ModePalette Dark = new()
    {
        Bg = "#17191D", Sidebar = "#17191D", Surface = "#1B1E23", Surface2 = "#20242A",
        Border = "#2E333C", BorderSoft = "#262A32", Track = "#131518",
        Text = "#E9ECF1", TextMuted = "#9BA3AF", TextDim = "#6E7683",
        Safe = "#72CDB3", Warn = "#E3BC7B", Danger = "#EF8D99",
        Hover = "#12FFFFFF", Pressed = "#1EFFFFFF", GhostText = "#D8DCE3",
        ToggleTrack = "#131518", ToggleBorder = "#2A2E36", ToggleThumb = "#D9DDE4",
        CheckBg = "#141619", CheckBorder = "#383D47", CheckHover = "#7C8797",
        ScrollThumb = "#40FFFFFF", SwatchHover = "#6E7988",
        SafeSoft = "#2672CDB3", WarnSoft = "#26E3BC7B", DangerSoft = "#26EF8D99", NeutralSoft = "#16FFFFFF"
    };

    static readonly ModePalette Light = new()
    {
        Bg = "#EEF1F5", Sidebar = "#EEF1F5", Surface = "#F3F5F8", Surface2 = "#FFFFFF",
        Border = "#D3D9E2", BorderSoft = "#E1E5EC", Track = "#DEE2E9",
        Text = "#1B2028", TextMuted = "#5D6776", TextDim = "#8A93A1",
        Safe = "#1F9B7C", Warn = "#AE781C", Danger = "#CE4C5D",
        Hover = "#0E1B2028", Pressed = "#181B2028", GhostText = "#343C48",
        ToggleTrack = "#DDE2EA", ToggleBorder = "#C9D0DA", ToggleThumb = "#FFFFFF",
        CheckBg = "#F2F4F7", CheckBorder = "#C3CBD6", CheckHover = "#8C98A9",
        ScrollThumb = "#B5BFCD", SwatchHover = "#A1ADBD",
        SafeSoft = "#DCF3EC", WarnSoft = "#F9EFDB", DangerSoft = "#FAE3E7", NeutralSoft = "#FFFFFF"
    };

    public static readonly IReadOnlyList<ThemeDef> All = new List<ThemeDef>
    {
        new() { Id = "aurora", Name = "Sky", Hint = "Soft sky blue", AccentA = "#7DC4FF", AccentB = "#A8DAFF" },
        new() { Id = "ocean", Name = "Cobalt", Hint = "Clear cobalt blue", AccentA = "#5F9DFF", AccentB = "#8AB9FF" },
        new() { Id = "violet", Name = "Lilac", Hint = "Quiet lilac", AccentA = "#B29CFF", AccentB = "#CDBDFF" },
        new() { Id = "ember", Name = "Amber", Hint = "Warm soft amber", AccentA = "#F0BE71", AccentB = "#FFD79B" },
        new() { Id = "forest", Name = "Sage", Hint = "Calm sage green", AccentA = "#70D2B6", AccentB = "#9AE3CE" },
        new() { Id = "steel", Name = "Steel", Hint = "Cool pale steel", AccentA = "#B4C5D9", AccentB = "#D1DDEB" }
    };

    static string _mode = ModeSystem;

    public static ThemeDef Current { get; private set; } = All[0];

    /// <summary>Active setting: "system", "light" or "dark".</summary>
    public static string Mode => _mode;

    /// <summary>True when the palette currently drawn is the light one.</summary>
    public static bool IsLight => _mode == ModeLight || (_mode == ModeSystem && SystemPrefersLight());

    public static void Initialize()
    {
        _mode = NormalizeMode(StateStore.State.ThemeMode);
        ApplyPalette();
        ApplyAccent(StateStore.State.Theme);
        WatchSystem();
    }

    public static void Apply(string id, bool persist = true)
    {
        ApplyPalette();
        ApplyAccent(id);

        if (persist)
        {
            StateStore.State.Theme = Current.Id;
            StateStore.Save();
        }

        NotifyWindow();
    }

    public static void SetMode(string mode)
    {
        _mode = NormalizeMode(mode);
        ApplyPalette();
        ApplyAccent(Current.Id);

        StateStore.State.ThemeMode = _mode;
        StateStore.Save();

        NotifyWindow();
    }

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    static void ApplyPalette()
    {
        var p = IsLight ? Light : Dark;
        var res = Application.Current?.Resources;
        if (res == null) return;

        Set(res, "Bg", p.Bg);
        Set(res, "Sidebar", p.Sidebar);
        Set(res, "Surface", p.Surface);
        Set(res, "Surface2", p.Surface2);
        Set(res, "Border", p.Border);
        Set(res, "BorderSoft", p.BorderSoft);
        Set(res, "TrackBrush", p.Track);
        Set(res, "Text", p.Text);
        Set(res, "TextMuted", p.TextMuted);
        Set(res, "TextDim", p.TextDim);
        Set(res, "SafeBrush", p.Safe);
        Set(res, "WarnBrush", p.Warn);
        Set(res, "DangerBrush", p.Danger);
        Set(res, "Hover", p.Hover);
        Set(res, "Pressed", p.Pressed);
        Set(res, "GhostText", p.GhostText);
        Set(res, "ToggleTrack", p.ToggleTrack);
        Set(res, "ToggleBorder", p.ToggleBorder);
        Set(res, "ToggleThumb", p.ToggleThumb);
        Set(res, "CheckBg", p.CheckBg);
        Set(res, "CheckBorder", p.CheckBorder);
        Set(res, "CheckHover", p.CheckHover);
        Set(res, "ScrollThumb", p.ScrollThumb);
        Set(res, "SwatchHover", p.SwatchHover);
        Set(res, "SafeSoft", p.SafeSoft);
        Set(res, "WarnSoft", p.WarnSoft);
        Set(res, "DangerSoft", p.DangerSoft);
        Set(res, "NeutralSoft", p.NeutralSoft);

        ApplyDepth(res, IsLight);
        Theme.ApplyMode(IsLight);
        Theme.ApplyAccent(Current.ColorA, IsLight);
    }

    /// <summary>Rebuilds the clean backdrop, soft-UI surfaces and shadows for the active mode.</summary>
    static void ApplyDepth(ResourceDictionary res, bool light)
    {
        var a = Current.ColorA;

        // Flat backdrop: proper soft black or soft white. No glows, no grain, no vignette.
        res["BackdropGrad"] = Solid(light ? "#EEF1F5" : "#17191D");
        res["AuroraGlow"] = Transparent();
        res["AccentGlow"] = Transparent();
        res["NebulaGlow"] = Transparent();
        res["DawnGlow"] = Transparent();
        res["HorizonGlow"] = Transparent();
        res["CoolGlow"] = Transparent();
        res["AccentHalo"] = Transparent();
        res["Vignette"] = Transparent();
        res["TopWash"] = Solid("#00000000");
        res["NoiseBrush"] = Solid("#00000000");

        ApplySurfaces(res, light);

        // Soft shadows: the dark side falls bottom-right, the light side is the top-left rim.
        res["SoftShadow"] = Shadow(Parse(light ? "#7C8798" : "#000000"), light ? 0.40 : 0.58, 7, 20);
        res["SoftShadowSmall"] = Shadow(Parse(light ? "#7C8798" : "#000000"), light ? 0.36 : 0.52, 3, 9);
        ApplyAccentShadow(res, light, a);

        if (light)
        {
            SetGrad(res, "RaisedGrad", "#FAFBFD", "#E5E9F0");
            SetGrad(res, "RaisedHover", "#FFFFFF", "#ECF0F5");
            SetGrad(res, "InsetGrad", "#DBE0E8", "#F1F3F7");
            SetGrad(res, "RowWash", "#0C1B2028", "#001B2028", horizontal: true);
            SetGrad(res, "HeaderWash", "#CCFFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(true);
            res["SheenBrush"] = Solid("#B8FFFFFF");
            res["Hairline"] = Solid("#181B2028");
        }
        else
        {
            SetGrad(res, "RaisedGrad", "#262A31", "#191C21");
            SetGrad(res, "RaisedHover", "#2D323A", "#1F2329");
            SetGrad(res, "InsetGrad", "#111317", "#1E2127");
            SetGrad(res, "RowWash", "#0CFFFFFF", "#00FFFFFF", horizontal: true);
            SetGrad(res, "HeaderWash", "#0EFFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(false);
            res["SheenBrush"] = Solid("#24FFFFFF");
            res["Hairline"] = Solid("#1CFFFFFF");
        }
    }

    static void ApplySurfaces(ResourceDictionary res, bool light)
    {
        res["CardGrad"] = SoftSurface(light, hover: false, header: false);
        res["CardHoverGrad"] = SoftSurface(light, hover: true, header: false);
        res["HeaderGlass"] = SoftSurface(light, hover: false, header: true);
        res["CardEdge"] = Rim(light);
    }

    static void ApplyAccentShadow(ResourceDictionary res, bool light, Color a)
    {
        var tint = light ? Mix(a, Parse("#2A3340"), 0.35) : a;
        res["SoftShadowAccent"] = Shadow(tint, light ? 0.40 : 0.42, 4, 14);
    }

    /// <summary>
    /// Keeps every legacy accent key resolvable, but maps all of them onto the
    /// single active accent. No fixed rainbow hues remain.
    /// </summary>
    static void ApplyAux(ResourceDictionary res, bool light, Color a)
    {
        var grad = Gradient(Mix(a, Colors.White, 0.08), Mix(a, Colors.White, 0.30));
        res["AuxTeal"] = grad;
        res["AuxAmber"] = grad;
        res["AuxViolet"] = grad;
        res["AuxIndigo"] = grad;
        res["AuxRose"] = grad;

        var soft = new SolidColorBrush(Alpha(a, light ? (byte)0x24 : (byte)0x2A));
        soft.Freeze();
        res["AuxTealSoft"] = soft;
        res["AuxAmberSoft"] = soft;
        res["AuxVioletSoft"] = soft;
        res["AuxIndigoSoft"] = soft;
        res["AuxRoseSoft"] = soft;
    }

    static void ApplyAccent(string id)
    {
        var def = All.FirstOrDefault(t => t.Id == id) ?? All[0];
        Current = def;

        var res = Application.Current?.Resources;
        if (res == null)
        {
            Theme.ApplyAccent(def.ColorA, IsLight);
            return;
        }

        var a = def.ColorA;
        var b = Mix(def.ColorB, Colors.White, 0.10);
        bool light = IsLight;

        res["AccentGrad"] = Gradient(Mix(a, Colors.White, 0.06), b);
        res["AccentText"] = AccentTextBrush(a, light);
        res["AccentLine"] = AccentLine(a, b);

        var soft = new SolidColorBrush(Alpha(a, light ? (byte)0x26 : (byte)0x2E));
        soft.Freeze();
        res["AccentSoft"] = soft;

        var wash = new SolidColorBrush(Alpha(a, light ? (byte)0x1C : (byte)0x24));
        wash.Freeze();
        res["AccentWash"] = wash;

        res["RamArea"] = Area(a, light ? (byte)0x36 : (byte)0x4C);
        res["CpuArea"] = Area(a, light ? (byte)0x30 : (byte)0x42);
        res["GpuArea"] = Area(a, light ? (byte)0x2E : (byte)0x3E);

        ApplyAccentShadow(res, light, a);
        ApplyAux(res, light, a);
        Theme.ApplyAccent(a, light);
    }

    static void NotifyWindow()
    {
        if (Application.Current?.MainWindow is MainWindow window)
        {
            window.SyncThemeSwatches();
            window.SyncModePills();
            window.RefreshForTheme();
        }

        try { App.RefreshTrayTheme(); } catch { }
    }

    static string NormalizeMode(string mode) =>
        mode is ModeLight or ModeDark or ModeSystem ? mode : ModeSystem;

    static bool SystemPrefersLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 1;
        }
        catch { return false; }
    }

    static void WatchSystem()
    {
        try
        {
            SystemEvents.UserPreferenceChanged += (_, _) =>
            {
                if (_mode != ModeSystem) return;
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    ApplyPalette();
                    ApplyAccent(Current.Id);
                    NotifyWindow();
                });
            };
        }
        catch { }
    }

    static void Set(ResourceDictionary res, string key, string hex) =>
        res[key] = Frozen(new SolidColorBrush(Parse(hex)));

    static SolidColorBrush Solid(string hex) => Frozen(new SolidColorBrush(Parse(hex)));

    static T Frozen<T>(T brush) where T : Freezable
    {
        brush.Freeze();
        return brush;
    }

    static Color Mix(Color x, Color y, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(255,
            (byte)Math.Round(x.R * (1 - t) + y.R * t),
            (byte)Math.Round(x.G * (1 - t) + y.G * t),
            (byte)Math.Round(x.B * (1 - t) + y.B * t));
    }

    static void SetGrad(ResourceDictionary res, string key, string a, string b, bool horizontal = false)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Parse(a), 0),
                new GradientStop(Parse(b), 1)
            }
        };
        brush.Freeze();
        res[key] = brush;
    }

    static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    static DropShadowEffect Shadow(Color color, double opacity, double depth, double blur)
    {
        var fx = new DropShadowEffect
        {
            Color = color,
            Direction = 315,
            ShadowDepth = depth,
            BlurRadius = blur,
            Opacity = opacity,
            RenderingBias = RenderingBias.Quality
        };
        fx.Freeze();
        return fx;
    }

    static LinearGradientBrush Area(Color c, byte peak = 0x48)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Alpha(c, peak), 0),
                new GradientStop(Alpha(c, (byte)(peak / 3)), 0.62),
                new GradientStop(Alpha(c, 0x00), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static RadialGradientBrush Transparent()
    {
        var brush = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Accent ink for section labels; darkened in light mode for contrast.</summary>
    static LinearGradientBrush AccentTextBrush(Color a, bool light)
    {
        var ink = light ? Mix(a, Parse("#1B2028"), 0.55) : Mix(a, Colors.White, 0.10);
        var ink2 = light ? Mix(a, Parse("#1B2028"), 0.42) : Mix(a, Colors.White, 0.26);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(ink, 0),
                new GradientStop(ink2, 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static LinearGradientBrush AccentLine(Color a, Color b)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(Alpha(a, 0x00), 0),
                new GradientStop(Alpha(a, 0xAA), 0.22),
                new GradientStop(Alpha(b, 0xAA), 0.78),
                new GradientStop(Alpha(b, 0x00), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static LinearGradientBrush Gradient(Color a, Color b)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(a, 0),
                new GradientStop(b, 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    // ------------------------------------------------------------ soft-UI surfaces

    /// <summary>
    /// Clean soft-UI panel: a quiet vertical gradient lifted from the backdrop,
    /// lighter at the top edge where the light would catch it. Flat, no grain.
    /// </summary>
    static LinearGradientBrush SoftSurface(bool light, bool hover, bool header)
    {
        string top, mid, bot;
        if (light)
        {
            top = hover ? "#FFFFFF" : "#FAFBFD";
            mid = hover ? "#F6F8FA" : "#F2F4F8";
            bot = hover ? "#F1F4F7" : "#EDF0F4";
        }
        else
        {
            top = hover ? "#282C33" : header ? "#22262C" : "#212429";
            mid = hover ? "#22262A" : header ? "#1D2025" : "#1C1F24";
            bot = hover ? "#1E2228" : header ? "#1A1D22" : "#191C21";
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Parse(top), 0),
                new GradientStop(Parse(mid), 0.52),
                new GradientStop(Parse(bot), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Soft-UI rim: a light top-left edge settling into a quiet bottom edge.</summary>
    static LinearGradientBrush Rim(bool light)
    {
        Color top = light ? Color.FromArgb(0xFF, 255, 255, 255) : Color.FromArgb(0x38, 255, 255, 255);
        Color mid = light ? Color.FromArgb(0xFF, 0xEC, 0xEF, 0xF4) : Color.FromArgb(0x14, 255, 255, 255);
        Color bot = light ? Color.FromArgb(0xFF, 0xD4, 0xDA, 0xE4) : Color.FromArgb(0x08, 0, 0, 0);

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(top, 0),
                new GradientStop(mid, 0.42),
                new GradientStop(bot, 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static LinearGradientBrush BevelEdge(bool light)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Parse(light ? "#FFFFFFFF" : "#4DFFFFFF"), 0),
                new GradientStop(Parse(light ? "#FFEDF0F5" : "#1AFFFFFF"), 0.45),
                new GradientStop(Parse(light ? "#FFD0D7E1" : "#0A000000"), 1)
            }
        };
        brush.Freeze();
        return brush;
    }
}
