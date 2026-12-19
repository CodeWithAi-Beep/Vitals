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
        Bg = "#060910", Sidebar = "#080C14", Surface = "#0F1521", Surface2 = "#151C2B",
        Border = "#2A3548", BorderSoft = "#1C2636", Track = "#1A2332",
        Text = "#F2F5FB", TextMuted = "#A6B2C6", TextDim = "#7A869C",
        Safe = "#3FE3AC", Warn = "#F5BE63", Danger = "#FF7A8C",
        Hover = "#17FFFFFF", Pressed = "#24FFFFFF", GhostText = "#D3DBE8",
        ToggleTrack = "#222C3C", ToggleBorder = "#36435A", ToggleThumb = "#9AA6BC",
        CheckBg = "#0F1622", CheckBorder = "#354157", CheckHover = "#5A6B87",
        ScrollThumb = "#33FFFFFF", SwatchHover = "#4A5570",
        SafeSoft = "#263FE3AC", WarnSoft = "#26F5BE63", DangerSoft = "#26FF7A8C", NeutralSoft = "#14FFFFFF"
    };

    static readonly ModePalette Light = new()
    {
        Bg = "#EEF2F8", Sidebar = "#FFFFFF", Surface = "#FFFFFF", Surface2 = "#F1F5FB",
        Border = "#D5DDEA", BorderSoft = "#E3E9F3", Track = "#DDE4EE",
        Text = "#0F1724", TextMuted = "#4C5870", TextDim = "#7C879C",
        Safe = "#0C9E6C", Warn = "#B4750B", Danger = "#D83955",
        Hover = "#0F0F1B33", Pressed = "#1A0F1B33", GhostText = "#39445A",
        ToggleTrack = "#D7DFEB", ToggleBorder = "#C1CBDA", ToggleThumb = "#FFFFFF",
        CheckBg = "#FFFFFF", CheckBorder = "#C0CAD9", CheckHover = "#98A5BA",
        ScrollThumb = "#BCC7D8", SwatchHover = "#A6B2C5",
        SafeSoft = "#DCF4E9", WarnSoft = "#FAEFD5", DangerSoft = "#FAE3E8", NeutralSoft = "#EDF1F8"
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
        res["CpuArea"] = Area(Parse(p.Safe));
        res["GpuArea"] = Area(Parse(p.Warn));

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

        if (light)
        {
            SetGrad(res, "BackdropGrad", "#FBFDFF", "#E7EDF7");
            SetGrad(res, "RaisedGrad", "#F5FFFFFF", "#E8FFFFFF");
            SetGrad(res, "RaisedHover", "#FFFFFFFF", "#F5FFFFFF");
            SetGrad(res, "InsetGrad", "#0C102040", "#05102040");
            SetGrad(res, "RowWash", "#0E102040", "#00102040", horizontal: true);
            SetGrad(res, "HeaderWash", "#E6FFFFFF", "#B3FFFFFF");
            SetGrad(res, "TopWash", "#66FFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(true);
            res["SheenBrush"] = Solid("#CCFFFFFF");
            res["Hairline"] = Solid("#0F0F1B33");
            res["Vignette"] = Vignette(true);
            res["CoolGlow"] = CoolGlow(true);
            res["NoiseBrush"] = Noise(true);
        }
        else
        {
            SetGrad(res, "BackdropGrad", "#0C1524", "#04060B");
            SetGrad(res, "RaisedGrad", "#1CFFFFFF", "#0CFFFFFF");
            SetGrad(res, "RaisedHover", "#2CFFFFFF", "#15FFFFFF");
            SetGrad(res, "InsetGrad", "#12FFFFFF", "#07FFFFFF");
            SetGrad(res, "RowWash", "#0EFFFFFF", "#00FFFFFF", horizontal: true);
            SetGrad(res, "HeaderWash", "#12FFFFFF", "#00FFFFFF");
            SetGrad(res, "TopWash", "#0EFFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(false);
            res["SheenBrush"] = Solid("#2EFFFFFF");
            res["Hairline"] = Solid("#1FFFFFFF");
            res["Vignette"] = Vignette(false);
            res["CoolGlow"] = CoolGlow(false);
            res["NoiseBrush"] = Noise(false);
        }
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

            res["AccentGrad"] = Gradient(def.AccentA, def.AccentB);
            res["AccentLine"] = AccentLine(a, b);
            res["AccentSoft"] = new SolidColorBrush(Color.FromArgb(0x2B, a.R, a.G, a.B));
            res["AccentWash"] = new SolidColorBrush(Color.FromArgb(0x20, a.R, a.G, a.B));
            res["AccentHalo"] = Halo(a);
            res["AccentGlow"] = Glow(a);
            res["AuroraGlow"] = GlowAt(b, 0.82, -0.1, 0x26);
            res["HorizonGlow"] = GlowAt(b, 0.1, 1.06, 0x14);
            res["RamArea"] = Area(a);

            // Glass surfaces carry a faint bloom of the active accent.
            var light = IsLight;
            res["CardGrad"] = GlassSurface(light, a, b, hover: false, header: false);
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

    static LinearGradientBrush Area(Color c) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Alpha(c, 0x4A), 0),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

    static RadialGradientBrush Halo(Color c) => new()
    {
        Center = new Point(0.5, 0.5),
        GradientOrigin = new Point(0.5, 0.5),
        RadiusX = 0.5,
        RadiusY = 0.5,
        GradientStops =
        {
            new GradientStop(Alpha(c, 0x48), 0),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

    static RadialGradientBrush Glow(Color c) => new()
    {
        Center = new Point(0.0, -0.02),
        GradientOrigin = new Point(0.0, -0.02),
        RadiusX = 0.62,
        RadiusY = 0.9,
        GradientStops =
        {
            new GradientStop(Alpha(c, 0x2E), 0),
            new GradientStop(Alpha(c, 0x0E), 0.52),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

    static RadialGradientBrush GlowAt(Color c, double x, double y, byte peak) => new()
    {
        Center = new Point(x, y),
        GradientOrigin = new Point(x, y),
        RadiusX = 0.6,
        RadiusY = 0.82,
        GradientStops =
        {
            new GradientStop(Alpha(c, peak), 0),
            new GradientStop(Alpha(c, (byte)(peak / 3)), 0.52),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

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
    /// A frosted panel: translucent vertical fill, top light sheen, a faint
    /// bloom of both accent colours, and a soft grounding shade at the bottom.
    /// Drawn as a relative DrawingBrush so one frozen brush scales to any card.
    /// </summary>
    static DrawingBrush GlassSurface(bool light, Color a, Color b, bool hover, bool header)
    {
        var group = new DrawingGroup();

        byte top = light ? (byte)(header ? 0xEE : hover ? 0xFF : 0xF7) : (byte)(header ? 0xF0 : hover ? 0xF7 : 0xF0);
        byte mid = light ? (byte)(header ? 0xE2 : hover ? 0xFA : 0xEF) : (byte)(header ? 0xE2 : hover ? 0xEF : 0xE8);
        byte bot = light ? (byte)(header ? 0xD4 : hover ? 0xF4 : 0xE4) : (byte)(header ? 0xDC : hover ? 0xF4 : 0xF2);

        var baseFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (light)
        {
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(top, 255, 255, 255), 0));
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(mid, 255, 255, 255), 0.52));
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(bot, 243, 247, 252), 1));
        }
        else
        {
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(top, header ? (byte)30 : (byte)21, header ? (byte)41 : (byte)29, header ? (byte)58 : (byte)44), 0));
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(mid, header ? (byte)18 : (byte)14, header ? (byte)26 : (byte)21, header ? (byte)40 : (byte)33), 0.52));
            baseFill.GradientStops.Add(new GradientStop(Color.FromArgb(bot, header ? (byte)10 : (byte)8, header ? (byte)16 : (byte)12, header ? (byte)24 : (byte)19), 1));
        }
        baseFill.Freeze();

        var full = new RectangleGeometry(new Rect(0, 0, 1, 1));
        full.Freeze();
        group.Children.Add(new GeometryDrawing(baseFill, null, full));

        // Top light: a soft band that catches the upper edge like tilted glass.
        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        sheen.GradientStops.Add(new GradientStop(
            Color.FromArgb(light ? (byte)0x30 : (byte)0x12, 255, 255, 255), 0));
        sheen.GradientStops.Add(new GradientStop(
            Color.FromArgb(light ? (byte)0x0C : (byte)0x04, 255, 255, 255), 0.55));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        sheen.Freeze();
        var sheenRect = new RectangleGeometry(new Rect(0, 0, 1, header ? 0.7 : 0.5));
        sheenRect.Freeze();
        group.Children.Add(new GeometryDrawing(sheen, null, sheenRect));

        // Accent bloom, upper right.
        var bloomA = new RadialGradientBrush
        {
            Center = new Point(0.92, 0.0),
            GradientOrigin = new Point(0.92, -0.06),
            RadiusX = 0.6,
            RadiusY = 0.78,
            GradientStops =
            {
                new GradientStop(Alpha(a, light ? (byte)0x18 : (byte)0x1C), 0),
                new GradientStop(Alpha(a, light ? (byte)0x06 : (byte)0x07), 0.5),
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
            RadiusX = 0.55,
            RadiusY = 0.8,
            GradientStops =
            {
                new GradientStop(Alpha(b, light ? (byte)0x10 : (byte)0x10), 0),
                new GradientStop(Alpha(b, 0x00), 1)
            }
        };
        bloomB.Freeze();
        group.Children.Add(new GeometryDrawing(bloomB, null, full));

        // Grounding shade: the bottom edge sits in soft shadow.
        var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.6));
        shade.GradientStops.Add(new GradientStop(
            light ? Color.FromArgb(0x0E, 30, 48, 82) : Color.FromArgb(0x38, 0, 0, 0), 1));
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

    /// <summary>Brighter rim at the top-left, falling off to a dark hairline.</summary>
    static LinearGradientBrush LuminousEdge(bool light) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops = light
            ? new GradientStopCollection
            {
                new GradientStop(Parse("#FFFFFFFF"), 0),
                new GradientStop(Parse("#FFD6DFEC"), 0.35),
                new GradientStop(Parse("#FFC1CDDD"), 1)
            }
            : new GradientStopCollection
            {
                new GradientStop(Parse("#FF5D6E88"), 0),
                new GradientStop(Parse("#FF2F3C52"), 0.32),
                new GradientStop(Parse("#FF131B28"), 1)
            }
    };

    static LinearGradientBrush BevelEdge(bool light) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Parse(light ? "#FFFFFFFF" : "#66FFFFFF"), 0),
            new GradientStop(Parse(light ? "#FFEDF3FA" : "#22FFFFFF"), 0.45),
            new GradientStop(Parse(light ? "#FFC9D3E2" : "#30000000"), 1)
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
            new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.42),
            new GradientStop(Color.FromArgb(light ? (byte)0x00 : (byte)0x24, 0, 0, 0), light ? 0.8 : 0.8),
            new GradientStop(Color.FromArgb(light ? (byte)0x00 : (byte)0x52, 0, 0, 0), 1)
        }
    };

    static RadialGradientBrush CoolGlow(bool light)
    {
        var c = Parse(light ? "#D4E3FF" : "#2B4C86");
        byte a0 = light ? (byte)0x5A : (byte)0x38;
        byte a1 = light ? (byte)0x1C : (byte)0x0E;
        return new RadialGradientBrush
        {
            Center = new Point(0.94, 1.04),
            GradientOrigin = new Point(0.94, 1.04),
            RadiusX = 0.66,
            RadiusY = 0.9,
            GradientStops =
            {
                new GradientStop(Alpha(c, a0), 0),
                new GradientStop(Alpha(c, a1), 0.45),
                new GradientStop(Alpha(c, 0x00), 1)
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
        int maxA = light ? 7 : 8;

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
