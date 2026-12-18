using System.Windows;
using System.Windows.Media;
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
        Bg = "#0A0C11", Sidebar = "#0D1017", Surface = "#121722", Surface2 = "#171D29",
        Border = "#242D3D", BorderSoft = "#1C2331", Track = "#1D2533",
        Text = "#EDF1F9", TextMuted = "#9AA5BA", TextDim = "#707C93",
        Safe = "#3DDBA1", Warn = "#F3B95A", Danger = "#FF7285",
        Hover = "#1C2230", Pressed = "#242C3D", GhostText = "#C3CADA",
        ToggleTrack = "#252C3B", ToggleBorder = "#333C50", ToggleThumb = "#8A93A7",
        CheckBg = "#151A24", CheckBorder = "#2C3446", CheckHover = "#4A5670",
        ScrollThumb = "#2A3244", SwatchHover = "#3B465C",
        SafeSoft = "#10302A", WarnSoft = "#332813", DangerSoft = "#3A1620", NeutralSoft = "#1C2333"
    };

    static readonly ModePalette Light = new()
    {
        Bg = "#F3F5FA", Sidebar = "#FFFFFF", Surface = "#FFFFFF", Surface2 = "#EEF2F9",
        Border = "#DCE2ED", BorderSoft = "#E8EDF5", Track = "#E3E9F2",
        Text = "#11151C", TextMuted = "#4E5872", TextDim = "#78839A",
        Safe = "#0E9F6E", Warn = "#B4780C", Danger = "#D63A57",
        Hover = "#E7ECF5", Pressed = "#DCE3EF", GhostText = "#3D475C",
        ToggleTrack = "#D7DDE8", ToggleBorder = "#C3CBD9", ToggleThumb = "#FFFFFF",
        CheckBg = "#FFFFFF", CheckBorder = "#C3CBD9", CheckHover = "#A9B3C4",
        ScrollThumb = "#C3CBD9", SwatchHover = "#AEB8C8",
        SafeSoft = "#E1F6EC", WarnSoft = "#FBF0D6", DangerSoft = "#FBE4E8", NeutralSoft = "#EEF2F9"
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

    /// <summary>Rebuilds the lit-glass surfaces for the active light/dark palette.</summary>
    static void ApplyDepth(ResourceDictionary res, bool light)
    {
        if (light)
        {
            SetGrad(res, "BackdropGrad", "#F8FAFD", "#E9EEF7");
            SetGrad(res, "CardGrad", "#FFFFFF", "#F2F6FC");
            SetGrad(res, "CardHoverGrad", "#FFFFFF", "#EAF0F9");
            SetGrad(res, "CardEdge", "#FFFFFF", "#D3DCEA");
            SetGrad(res, "RaisedGrad", "#FFFFFF", "#E7EEF7");
            SetGrad(res, "RaisedHover", "#FFFFFF", "#F5F8FD");
            SetGrad(res, "InsetGrad", "#EEF2F9", "#F9FBFE");
            SetGrad(res, "RowWash", "#0A0F1726", "#000F1726", horizontal: true);
            SetGrad(res, "HeaderWash", "#C8FFFFFF", "#00FFFFFF");
            SetGrad(res, "TopWash", "#40FFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(true);
            res["SheenBrush"] = Solid("#B3FFFFFF");
            res["Hairline"] = Solid("#12000000");
            res["Vignette"] = Vignette(true);
            res["CoolGlow"] = CoolGlow(true);
        }
        else
        {
            SetGrad(res, "BackdropGrad", "#0D1119", "#07090D");
            SetGrad(res, "CardGrad", "#1C2433", "#10151E");
            SetGrad(res, "CardHoverGrad", "#222C3D", "#121824");
            SetGrad(res, "CardEdge", "#3A465A", "#121821");
            SetGrad(res, "RaisedGrad", "#242E3E", "#141A25");
            SetGrad(res, "RaisedHover", "#2C374A", "#18202D");
            SetGrad(res, "InsetGrad", "#0B1019", "#141B27");
            SetGrad(res, "RowWash", "#0AFFFFFF", "#00FFFFFF", horizontal: true);
            SetGrad(res, "HeaderWash", "#0DFFFFFF", "#00FFFFFF");
            SetGrad(res, "TopWash", "#0AFFFFFF", "#00FFFFFF");
            res["PlaqueEdge"] = BevelEdge(false);
            res["SheenBrush"] = Solid("#26FFFFFF");
            res["Hairline"] = Solid("#14FFFFFF");
            res["Vignette"] = Vignette(false);
            res["CoolGlow"] = CoolGlow(false);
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
            res["AccentSoft"] = new SolidColorBrush(Color.FromArgb(0x26, a.R, a.G, a.B));
            res["AccentWash"] = new SolidColorBrush(Color.FromArgb(0x1A, a.R, a.G, a.B));
            res["AccentHalo"] = Halo(a);
            res["AccentGlow"] = Glow(a);
            res["RamArea"] = Area(a);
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
            new GradientStop(Alpha(c, 0x38), 0),
            new GradientStop(Alpha(c, 0x00), 1)
        }
    };

    static RadialGradientBrush Glow(Color c) => new()
    {
        Center = new Point(0.03, 0),
        GradientOrigin = new Point(0.03, 0),
        RadiusX = 0.72,
        RadiusY = 1.05,
        GradientStops =
        {
            new GradientStop(Alpha(c, 0x3A), 0),
            new GradientStop(Alpha(c, 0x12), 0.5),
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

    static LinearGradientBrush BevelEdge(bool light) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        {
            new GradientStop(Parse(light ? "#FFFFFFFF" : "#55FFFFFF"), 0),
            new GradientStop(Parse(light ? "#FFEAF0F8" : "#1AFFFFFF"), 0.45),
            new GradientStop(Parse(light ? "#FFC9D3E2" : "#30000000"), 1)
        }
    };

    static RadialGradientBrush Vignette(bool light) => new()
    {
        Center = new Point(0.5, 0.42),
        GradientOrigin = new Point(0.5, 0.42),
        RadiusX = 0.78,
        RadiusY = 0.98,
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.38),
            new GradientStop(Color.FromArgb(light ? (byte)0x0A : (byte)0x33, 0, 0, 0), light ? 0.82 : 0.78),
            new GradientStop(Color.FromArgb(light ? (byte)0x14 : (byte)0x66, 0, 0, 0), 1)
        }
    };

    static RadialGradientBrush CoolGlow(bool light)
    {
        var c = Parse(light ? "#D7E6FF" : "#203653");
        byte a0 = light ? (byte)0x55 : (byte)0x50;
        byte a1 = light ? (byte)0x18 : (byte)0x18;
        return new RadialGradientBrush
        {
            Center = new Point(0.92, 1.03),
            GradientOrigin = new Point(0.92, 1.03),
            RadiusX = 0.62,
            RadiusY = 0.85,
            GradientStops =
            {
                new GradientStop(Alpha(c, a0), 0),
                new GradientStop(Alpha(c, a1), 0.45),
                new GradientStop(Alpha(c, 0x00), 1)
            }
        };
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
