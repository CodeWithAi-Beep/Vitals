using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

public static class ThemeManager
{
    public const string ModeSystem = "system";
    public const string ModeLight = "light";
    public const string ModeDark = "dark";

    static readonly ModePalette Dark = new()
    {
        Bg = "#070812", Sidebar = "#090B1A", Surface = "#121428", Surface2 = "#191C36",
        Border = "#313866", BorderSoft = "#232A50", Track = "#1D2242",
        Text = "#F4F6FF", TextMuted = "#ACB6DA", TextDim = "#7F8BB4",
        Safe = "#3FE3AC", Warn = "#F6C05E", Danger = "#FF7A8C",
        Hover = "#17FFFFFF", Pressed = "#26FFFFFF", GhostText = "#D8DDF5",
        ToggleTrack = "#262C52", ToggleBorder = "#3C4680", ToggleThumb = "#A6B0D6",
        CheckBg = "#12162E", CheckBorder = "#3B4578", CheckHover = "#6470AC",
        ScrollThumb = "#38FFFFFF", SwatchHover = "#55609C",
        SafeSoft = "#263FE3AC", WarnSoft = "#26F6C05E", DangerSoft = "#26FF7A8C", NeutralSoft = "#16FFFFFF"
    };

    static readonly ModePalette Light = new()
    {
        Bg = "#EEF1FA", Sidebar = "#FFFFFF", Surface = "#FFFFFF", Surface2 = "#F3F5FD",
        Border = "#D3DAEE", BorderSoft = "#E2E7F6", Track = "#DCE2F3",
        Text = "#0F1728", TextMuted = "#4B5778", TextDim = "#7B86A4",
        Safe = "#0C9E6C", Warn = "#B4750B", Danger = "#D83955",
        Hover = "#100F1B33", Pressed = "#1B0F1B33", GhostText = "#384467",
        ToggleTrack = "#D8DFF4", ToggleBorder = "#C2CCE8", ToggleThumb = "#FFFFFF",
        CheckBg = "#FFFFFF", CheckBorder = "#BFC9E4", CheckHover = "#98A5C4",
        ScrollThumb = "#BCC7DE", SwatchHover = "#A2AECB",
        SafeSoft = "#DCF4E9", WarnSoft = "#FAEFD5", DangerSoft = "#FAE3E8", NeutralSoft = "#EDF1FA"
    };

    public static readonly IReadOnlyList<ThemeDef> All = new List<ThemeDef>
    {
        new()
        {
            Id = "aurora", Name = "Aurora", Hint = "Mint and indigo",
            AccentA = "#2FE0C8", AccentB = "#7C8CF8"
        },
        new()
        {
            Id = "ocean", Name = "Ocean", Hint = "Sky and cobalt",
            AccentA = "#38BDF8", AccentB = "#6366F1"
        },
        new()
        {
            Id = "violet", Name = "Violet", Hint = "Lilac and rose",
            AccentA = "#C084FC", AccentB = "#F472B6"
        },
        new()
        {
            Id = "ember", Name = "Ember", Hint = "Amber and coral",
            AccentA = "#FBBF24", AccentB = "#FB7185"
        },
        new()
        {
            Id = "forest", Name = "Forest", Hint = "Leaf and teal",
            AccentA = "#4ADE80", AccentB = "#22D3EE"
        },
        new()
        {
            Id = "steel", Name = "Steel", Hint = "Ice and graphite",
            AccentA = "#A5B4FC", AccentB = "#67E8F9"
        }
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
        res["CpuArea"] = Area(Parse(p.Safe), 0x56);
        res["GpuArea"] = Area(Parse(p.Warn), 0x56);

        Theme.ApplyMode(IsLight);
    }

    /// <summary>Rebuilds the frosted glass surfaces for the active light/dark palette.</summary>
    static void ApplyDepth(ResourceDictionary res, bool light)
    {
        var a = Current.ColorA;
        var b = Current.ColorB;

        res["CardGrad"] = GlassSurface(light, a, b, hover: false, header: false);
        res["CardHoverGrad"] = GlassSurface(light, a, b, hover: true, header: false);
        res["HeaderGlass"] = GlassSurface(light, a, b, hover: false, header: true);
        res["CardEdge"] = LuminousEdge(light);

        ApplyAux(res, light);

        if (light)
        {
            SetGrad3(res, "BackdropGrad", "#FCFBFF", "#F1F2FC", "#E5EAFB");
            SetGrad(res, "RaisedGrad", "#F5FFFFFF", "#E8FFFFFF");
            SetGrad(res, "RaisedHover", "#FFFFFFFF", "#F5FFFFFF");
            SetGrad(res, "InsetGrad", "#0D142A66", "#05142A66");
            SetGrad(res, "RowWash", "#0E142A66", "#00142A66", horizontal: true);
            SetGrad(res, "HeaderWash", "#E6FFFFFF", "#B3FFFFFF");
            SetGrad(res, "TopWash", "#66FFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(true);
            res["SheenBrush"] = Solid("#CCFFFFFF");
            res["Hairline"] = Solid("#10142A66");
            res["Vignette"] = Vignette(true);
            res["NoiseBrush"] = Noise(true);
        }
        else
        {
            SetGrad3(res, "BackdropGrad", "#12102E", "#0B0B20", "#05060F");
            SetGrad(res, "RaisedGrad", "#20FFFFFF", "#0EFFFFFF");
            SetGrad(res, "RaisedHover", "#32FFFFFF", "#18FFFFFF");
            SetGrad(res, "InsetGrad", "#16FFFFFF", "#08FFFFFF");
            SetGrad(res, "RowWash", "#10FFFFFF", "#00FFFFFF", horizontal: true);
            SetGrad(res, "HeaderWash", "#14FFFFFF", "#00FFFFFF");
            SetGrad(res, "TopWash", "#16B9A8FF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(false);
            res["SheenBrush"] = Solid("#38FFFFFF");
            res["Hairline"] = Solid("#22FFFFFF");
            res["Vignette"] = Vignette(false);
            res["NoiseBrush"] = Noise(false);
        }
    }

    /// <summary>
    /// Vivid companion gradients. The active accent drives buttons, gauges and
    /// meters; these fixed hues give plaques and KPI tiles the multi-colour
    /// neon-glass variety of modern dashboard concepts.
    /// </summary>
    static void ApplyAux(ResourceDictionary res, bool light)
    {
        res["AuxTeal"] = Vivid("#2DD4BF", "#38BDF8", light);
        res["AuxAmber"] = Vivid("#FBBF24", "#FB923C", light);
        res["AuxViolet"] = Vivid("#8B5CF6", "#E879F9", light);
        res["AuxIndigo"] = Vivid("#6366F1", "#38BDF8", light);
        res["AuxRose"] = Vivid("#FB7185", "#F472B6", light);

        // Tinted wells behind glyphs and suggestion rows.
        res["AuxTealSoft"] = Tint(Parse("#2DD4BF"), light ? (byte)0x22 : (byte)0x2C);
        res["AuxAmberSoft"] = Tint(Parse("#FBBF24"), light ? (byte)0x24 : (byte)0x2C);
        res["AuxVioletSoft"] = Tint(Parse("#A78BFA"), light ? (byte)0x22 : (byte)0x30);
        res["AuxIndigoSoft"] = Tint(Parse("#818CF8"), light ? (byte)0x22 : (byte)0x30);
        res["AuxRoseSoft"] = Tint(Parse("#FB7185"), light ? (byte)0x22 : (byte)0x2E);
    }

    static SolidColorBrush Tint(Color c, byte a)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    static void ApplyAccent(string id)
    {
        var def = All.FirstOrDefault(t => t.Id == id) ?? All[0];
        Current = def;

        var res = Application.Current?.Resources;
        if (res != null)
        {
            var a = def.ColorA;
            var b = def.ColorB;
            bool light = IsLight;

            res["AccentGrad"] = Gradient(def.AccentA, def.AccentB);
            res["AccentText"] = AccentTextBrush(a, b, light);
            res["AccentLine"] = AccentLine(a, b);
            res["AccentSoft"] = new SolidColorBrush(Color.FromArgb(light ? (byte)0x30 : (byte)0x36, a.R, a.G, a.B));
            res["AccentWash"] = new SolidColorBrush(Color.FromArgb(light ? (byte)0x1E : (byte)0x28, a.R, a.G, a.B));
            res["AccentHalo"] = Halo(a, light ? (byte)0x46 : (byte)0x70);
            res["AccentGlow"] = GlowAt(a, 0.0, -0.04, light ? (byte)0x26 : (byte)0x66, 0.86, 1.1);
            res["AuroraGlow"] = GlowAt(b, 0.86, -0.14, light ? (byte)0x22 : (byte)0x5C, 0.82, 1.05);

            // Nebula is the second accent leaned toward fuchsia; Dawn leans the
            // first accent toward warm rose. Together they give every accent a
            // deep violet / magenta / cyan atmosphere like a glass dashboard.
            var nebula = Mix(b, Parse("#C026D3"), 0.58);
            var dawn = Mix(a, Parse("#FB7185"), 0.45);
            res["NebulaGlow"] = GlowAt(nebula, 0.7, 0.46, light ? (byte)0x20 : (byte)0x4C, 0.7, 0.86);
            res["DawnGlow"] = GlowAt(dawn, 0.12, 1.02, light ? (byte)0x18 : (byte)0x38, 0.72, 0.82);
            res["HorizonGlow"] = GlowAt(Mix(a, b, 0.5), 0.02, 1.08, light ? (byte)0x14 : (byte)0x3A, 0.72, 0.9);
            res["CoolGlow"] = CoolGlow(light, b);

            // Top edge of each glass card picks up a hint of the active accent.
            res["CardEdge"] = LuminousEdge(light, a, b);

            res["RamArea"] = Area(a, light ? (byte)0x3E : (byte)0x56);
            res["CpuArea"] = Area(light ? Parse("#0C9E6C") : Parse("#3FE3AC"), light ? (byte)0x3C : (byte)0x56);

            var glass = GlassSurface(light, a, b, hover: false, header: false);
            res["CardGrad"] = glass;
            res["CardHoverGrad"] = GlassSurface(light, a, b, hover: true, header: false);
            res["HeaderGlass"] = GlassSurface(light, a, b, hover: false, header: true);
        }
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
        res[key] = new SolidColorBrush(Parse(hex));

    static SolidColorBrush Solid(string hex) => new(Parse(hex));

    static LinearGradientBrush Frozen(LinearGradientBrush brush)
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

    static LinearGradientBrush Vivid(string a, string b, bool light)
    {
        // On white glass the light stops stay saturated so plaques keep their punch.
        var ca = Parse(a);
        var cb = Parse(b);
        if (light)
        {
            cb = Mix(cb, Parse("#1E1B4B"), 0.10);
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(ca, 0),
                new GradientStop(cb, 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static void SetGrad3(ResourceDictionary res, string key, string top, string mid, string bottom)
    {
        res[key] = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Parse(top), 0),
                new GradientStop(Parse(mid), 0.52),
                new GradientStop(Parse(bottom), 1)
            }
        };
    }

    static void SetGrad(ResourceDictionary res, string key, string a, string b, bool horizontal = false)
    {
        res[key] = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Parse(a), 0),
                new GradientStop(Parse(b), 1)
            }
        };
    }

    static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    static LinearGradientBrush Area(Color c, byte peak = 0x4A) => new()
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

    static RadialGradientBrush Halo(Color c, byte peak = 0x48) => new()
    {
        Center = new Point(0.5, 0.5),
        GradientOrigin = new Point(0.5, 0.5),
        RadiusX = 0.5,
        RadiusY = 0.5,
        GradientStops =
        {
            new GradientStop(Alpha(c, peak), 0),
            new GradientStop(Alpha(c, (byte)(peak / 3)), 0.55),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

    static RadialGradientBrush GlowAt(Color c, double x, double y, byte peak, double rx = 0.6, double ry = 0.82) => new()
    {
        Center = new Point(x, y),
        GradientOrigin = new Point(x, y),
        RadiusX = rx,
        RadiusY = ry,
        GradientStops =
        {
            new GradientStop(Alpha(c, peak), 0),
            new GradientStop(Alpha(c, (byte)(peak * 0.42)), 0.48),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

    /// <summary>Accent ink for gradient section labels; darkened for light glass.</summary>
    static LinearGradientBrush AccentTextBrush(Color a, Color b, bool light)
    {
        var da = light ? Mix(a, Parse("#1E1B4B"), 0.42) : a;
        var db = light ? Mix(b, Parse("#1E1B4B"), 0.34) : b;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(da, 0),
                new GradientStop(db, 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static LinearGradientBrush AccentLine(Color a, Color b) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 0),
        GradientStops =
        {
            new GradientStop(Alpha(a, 0x00), 0),
            new GradientStop(Alpha(a, 0xCC), 0.18),
            new GradientStop(Alpha(b, 0xCC), 0.82),
            new GradientStop(Alpha(b, 0x00), 1)
        }
    };

    // ------------------------------------------------------------ glass surfaces

    /// <summary>
    /// A frosted panel: translucent indigo glass fill, a bright top sheen,
    /// visible blooms of both accent colours and a grounding shade at the
    /// bottom. Drawn as a relative DrawingBrush so one frozen brush scales to
    /// any card without a blur effect or extra render pass.
    /// </summary>
    static DrawingBrush GlassSurface(bool light, Color a, Color b, bool hover, bool header)
    {
        var group = new DrawingGroup();

        byte top = light ? (byte)(header ? 0xEE : hover ? 0xFF : 0xF8) : (byte)(header ? 0xF4 : hover ? 0xFA : 0xF2);
        byte mid = light ? (byte)(header ? 0xE2 : hover ? 0xFA : 0xF0) : (byte)(header ? 0xE8 : hover ? 0xF2 : 0xEC);
        byte bot = light ? (byte)(header ? 0xD4 : hover ? 0xF4 : 0xE5) : (byte)(header ? 0xDE : hover ? 0xF6 : 0xF4);

        var baseFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (light)
        {
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(top, 255, 255, 255), 0));
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(mid, 255, 255, 255), 0.52));
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(bot, 243, 245, 253), 1));
        }
        else
        {
            // Indigo-ink glass, slightly lifted and lightened on hover / header.
            baseFill.GradientStops.Add(new GradientStop(
                Color.FromArgb(top, header ? (byte)36 : hover ? (byte)40 : (byte)32, header ? (byte)38 : hover ? (byte)42 : (byte)34, header ? (byte)82 : hover ? (byte)88 : (byte)72), 0));
            baseFill.GradientStops.Add(new GradientStop(
                Color.FromArgb(mid, header ? (byte)20 : hover ? (byte)22 : (byte)17, header ? (byte)22 : hover ? (byte)24 : (byte)19, header ? (byte)50 : hover ? (byte)54 : (byte)44), 0.52));
            baseFill.GradientStops.Add(new GradientStop(
                Color.FromArgb(bot, header ? (byte)11 : hover ? (byte)13 : (byte)9, header ? (byte)12 : hover ? (byte)14 : (byte)10, header ? (byte)28 : hover ? (byte)32 : (byte)22), 1));
        }
        baseFill.Freeze();

        var full = new RectangleGeometry(new Rect(0, 0, 1, 1));
        full.Freeze();
        group.Children.Add(new GeometryDrawing(baseFill, null, full));

        // Top light: a soft tilted-glass band that catches the upper edge.
        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        sheen.GradientStops.Add(new GradientStop(
            Color.FromArgb(light ? (byte)0x34 : (byte)0x22, 255, 255, 255), 0));
        sheen.GradientStops.Add(new GradientStop(
            Color.FromArgb(light ? (byte)0x0E : (byte)0x09, 255, 255, 255), 0.55));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        sheen.Freeze();
        var sheenRect = new RectangleGeometry(new Rect(0, 0, 1, header ? 0.72 : 0.46));
        sheenRect.Freeze();
        group.Children.Add(new GeometryDrawing(sheen, null, sheenRect));

        // Accent bloom, upper right.
        var bloomA = new RadialGradientBrush
        {
            Center = new Point(0.9, 0.0),
            GradientOrigin = new Point(0.9, -0.08),
            RadiusX = 0.72,
            RadiusY = 0.9,
            GradientStops =
            {
                new GradientStop(Alpha(a, light ? (byte)0x20 : (byte)0x3A), 0),
                new GradientStop(Alpha(a, light ? (byte)0x0A : (byte)0x12), 0.5),
                new GradientStop(Alpha(a, 0x00), 1)
            }
        };
        bloomA.Freeze();
        group.Children.Add(new GeometryDrawing(bloomA, null, full));

        // Accent bloom, lower left, in the second colour.
        var bloomB = new RadialGradientBrush
        {
            Center = new Point(0.0, 1.0),
            GradientOrigin = new Point(-0.04, 1.06),
            RadiusX = 0.62,
            RadiusY = 0.86,
            GradientStops =
            {
                new GradientStop(Alpha(b, light ? (byte)0x16 : (byte)0x28), 0),
                new GradientStop(Alpha(b, light ? (byte)0x05 : (byte)0x08), 0.55),
                new GradientStop(Alpha(b, 0x00), 1)
            }
        };
        bloomB.Freeze();
        group.Children.Add(new GeometryDrawing(bloomB, null, full));

        // Grounding shade: the bottom edge sits in soft shadow.
        var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.6));
        shade.GradientStops.Add(new GradientStop(
            light ? Color.FromArgb(0x10, 30, 48, 92) : Color.FromArgb(0x44, 2, 2, 12), 1));
        shade.Freeze();
        group.Children.Add(new GeometryDrawing(shade, null, full));

        group.Freeze();
        var brush = new DrawingBrush(group)
        {
            Stretch = Stretch.Fill,
            Viewbox = new Rect(0, 0, 1, 1),
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewport = new Rect(0, 0, 1, 1),
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Luminous rim: light at the top, tinted by the accent, dark at the base.</summary>
    static LinearGradientBrush LuminousEdge(bool light, Color? a = null, Color? b = null)
    {
        var ca = a ?? Parse("#2FE0C8");
        var cb = b ?? Parse("#7C8CF8");
        var rim = Mix(ca, cb, 0.5);
        if (light)
        {
            return new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Parse("#FFFFFFFF"), 0),
                    new GradientStop(Mix(Parse("#DCE3F7"), rim, 0.14), 0.38),
                    new GradientStop(Parse("#FFC4CEE6"), 1)
                }
            };
        }

        return new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Mix(Parse("#A4AEE8"), rim, 0.22), 0),
                new GradientStop(Mix(Parse("#434C8A"), rim, 0.16), 0.34),
                new GradientStop(Parse("#FF161B3A"), 1)
            }
        };
    }

    static LinearGradientBrush BevelEdge(bool light) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Parse(light ? "#FFFFFFFF" : "#70FFFFFF"), 0),
            new GradientStop(Parse(light ? "#FFEDF1FC" : "#26FFFFFF"), 0.45),
            new GradientStop(Parse(light ? "#FFC9D2EA" : "#30000000"), 1)
        }
    };

    static RadialGradientBrush Vignette(bool light) => new()
    {
        Center = new Point(0.5, 0.42),
        GradientOrigin = new Point(0.5, 0.42),
        RadiusX = 0.82,
        RadiusY = 1.0,
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.44),
            new GradientStop(Color.FromArgb(light ? (byte)0x00 : (byte)0x1C, 0, 2, 10), light ? 0.8 : 0.8),
            new GradientStop(Color.FromArgb(light ? (byte)0x00 : (byte)0x4A, 0, 1, 8), 1)
        }
    };

    static RadialGradientBrush CoolGlow(bool light, Color b)
    {
        var cool = Mix(b, Parse(light ? "#C7B8FF" : "#4F46E5"), light ? 0.5 : 0.6);
        return new RadialGradientBrush
        {
            Center = new Point(0.95, 1.04),
            GradientOrigin = new Point(0.95, 1.04),
            RadiusX = 0.7,
            RadiusY = 0.94,
            GradientStops =
            {
                new GradientStop(Alpha(cool, light ? (byte)0x3A : (byte)0x44), 0),
                new GradientStop(Alpha(cool, light ? (byte)0x14 : (byte)0x16), 0.48),
                new GradientStop(Alpha(cool, 0x00), 1)
            }
        };
    }

    /// <summary>
    /// Tiny film-grain tile: gives the frosted surfaces a tactile, matte finish
    /// and hides gradient banding on large dark fields.
    /// </summary>
    static ImageBrush Noise(bool light)
    {
        const int size = 96;
        var rng = new Random(0x5A17);
        var pixels = new byte[size * size * 4];
        byte v = light ? (byte)16 : (byte)255;
        int maxA = light ? 7 : 9;

        for (int i = 0; i < size * size; i++)
        {
            byte a = (byte)rng.Next(0, maxA);
            pixels[i * 4] = v;
            pixels[i * 4 + 1] = v;
            pixels[i * 4 + 2] = v;
            pixels[i * 4 + 3] = a;
        }

        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bmp.Freeze();
        var brush = new ImageBrush(bmp)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None
        };
        brush.Freeze();
        return brush;
    }

    static LinearGradientBrush Gradient(string a, string b) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 1),
        GradientStops =
        {
            new GradientStop(Parse(a), 0),
            new GradientStop(Parse(b), 1)
        }
    };
}
