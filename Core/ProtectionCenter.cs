using System.Diagnostics;
using System.Reflection;

namespace Vitals.Core;

/// <summary>One switch on the Antivirus page's Protection controls card.</summary>
public sealed class ProtectionControl
{
    public string Key { get; set; }
    public string Glyph { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public bool On { get; set; }
    public bool Known { get; set; } = true;
    public bool CanChange { get; set; } = true;
    public string State { get; set; } = "on"; // on / off / unknown
    public string ActionHint { get; set; }
}

/// <summary>The live state of the protection switches, read from Windows.</summary>
public sealed class ProtectionState
{
    public DateTime At { get; set; } = DateTime.Now;
    public bool Available { get; set; }
    public bool Elevated { get; set; }
    public bool Tamper { get; set; }
    public string Summary { get; set; }
    public string Foot { get; set; }
    public List<ProtectionControl> Controls { get; set; } = new();

    public int OnCount => Controls.Count(c => c.Known && c.On);
    public int KnownCount => Controls.Count(c => c.Known);
}

/// <summary>The outcome of one switch change or definition update.</summary>
public sealed class ProtectionChangeResult
{
    public bool Ok { get; set; }
    public bool Cancelled { get; set; }
    public string Message { get; set; }
    public ProtectionState State { get; set; }
}

/// <summary>
/// The interactive layer behind the Antivirus page. It reads the on-device
/// protection preferences through the documented Windows provider and changes
/// them with the operating system's own settings command, run with
/// administrator approval when needed. Vitals never deletes files, never
/// installs a second engine and never changes anything without a confirmation.
/// </summary>
public static class ProtectionCenter
{
    const string RealtimeGlyph = "\uEA18";
    const string CloudGlyph = "\uE753";
    const string AppGlyph = "\uE7BA";
    const string FolderGlyph = "\uE8B7";
    const string WebGlyph = "\uE774";

    public static event Action Changed;

    // ------------------------------------------------------------------ read

    public static ProtectionState Read()
    {
        var state = new ProtectionState { Elevated = Admin.IsElevated };

        bool available = false;
        bool realtime = false;
        int maps = -1;
        int pua = -1;
        int folder = -1;
        int web = -1;
        bool tamper = false;

        try
        {
            object svc = Connect(out bool connected);
            if (connected)
            {
                var rows = Query(svc, "SELECT * FROM MSFT_MpPreference");
                if (rows.Count > 0)
                {
                    available = true;
                    object row = rows[0];
                    realtime = !GetBool(row, "DisableRealtimeMonitoring");
                    maps = GetInt(row, "MAPSReporting") ?? -1;
                    pua = GetInt(row, "PUAProtection") ?? -1;
                    folder = GetInt(row, "EnableControlledFolderAccess") ?? -1;
                    web = GetInt(row, "EnableNetworkProtection") ?? -1;
                }

                var statusRows = Query(svc, "SELECT * FROM MSFT_MpComputerStatus");
                if (statusRows.Count > 0)
                    tamper = GetBool(statusRows[0], "IsTamperProtected");
            }
        }
        catch { }

        state.Available = available;
        state.Tamper = tamper;

        Add(state, "realtime", RealtimeGlyph, "Real-time shield",
            "Watches apps, downloads and files the moment they open.",
            available, realtime, null);

        Add(state, "cloud", CloudGlyph, "Cloud check",
            "Checks new files against the newest threat data.",
            available && maps >= 0, maps >= 1,
            maps == 1 ? "Basic cloud checks are on." : null);

        Add(state, "pua", AppGlyph, "App & file checks",
            "Flags unwanted apps and bundled extras before they settle in.",
            available && pua >= 0, pua >= 1,
            pua == 2 ? "Currently watching only, not blocking." : null);

        Add(state, "folder", FolderGlyph, "Folder shield",
            "Stops unknown apps from changing files in your personal folders.",
            available && folder >= 0, folder >= 1,
            folder == 2 ? "Currently watching only, not blocking." : null);

        Add(state, "web", WebGlyph, "Web shield",
            "Blocks known harmful sites and downloads in supported browsers.",
            available && web >= 0, web >= 1,
            web == 2 ? "Currently watching only, not blocking." : null);

        if (!available)
            state.Summary = "Protection controls are not available on this PC right now.";
        else if (state.OnCount == state.KnownCount && state.KnownCount > 0)
            state.Summary = "All shields are on. Changes apply to this PC.";
        else
            state.Summary = $"{state.OnCount} of {state.KnownCount} shields are on. Turn one on whenever you want.";

        state.Foot = state.Elevated
            ? "Changes apply to this PC right away."
            : "Changing a control asks for administrator approval.";

        return state;
    }

    static void Add(ProtectionState state, string key, string glyph, string title, string detail,
        bool known, bool on, string note)
    {
        var control = new ProtectionControl
        {
            Key = key,
            Glyph = glyph,
            Title = title,
            Detail = string.IsNullOrWhiteSpace(note) ? detail : detail + " " + note,
            Known = known,
            On = known && on,
            CanChange = known,
            State = !known ? "unknown" : on ? "on" : "off",
            ActionHint = known
                ? $"Turn {title.ToLowerInvariant()} on or off"
                : $"{title} could not be read on this PC"
        };
        state.Controls.Add(control);
    }

    // ----------------------------------------------------------------- apply

    public static async Task<ProtectionChangeResult> ApplyAsync(string key, bool want)
    {
        string command = key switch
        {
            "realtime" => $"Set-MpPreference -DisableRealtimeMonitoring ${(want ? "false" : "true")}",
            "cloud" => $"Set-MpPreference -MAPSReporting {(want ? 2 : 0)}",
            "pua" => $"Set-MpPreference -PUAProtection {(want ? 1 : 0)}",
            "folder" => $"Set-MpPreference -EnableControlledFolderAccess {(want ? 1 : 0)}",
            "web" => $"Set-MpPreference -EnableNetworkProtection {(want ? 1 : 0)}",
            _ => null
        };

        if (command == null)
            return Fail("That control is not available.", Read());

        var (ran, cancelled) = await RunAsync(command, 90);

        ProtectionState state = null;
        ProtectionControl control = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(attempt == 0 ? 500 : 450);
            state = Read();
            control = state.Controls.FirstOrDefault(c => c.Key == key);
            if (!ran) break;
            if (control != null && control.Known && control.On == want) break;
        }
        state ??= Read();
        control ??= state.Controls.FirstOrDefault(c => c.Key == key);

        string name = control?.Title ?? "Protection";
        bool ok = ran && control != null && control.Known && control.On == want;

        string message;
        if (ok)
            message = want ? $"{name} is on" : $"{name} is off";
        else if (cancelled)
            message = "Administrator approval was cancelled, so nothing changed";
        else if (state.Tamper)
            message = $"{name} stayed as it was. Tamper protection keeps this setting locked";
        else if (!state.Available)
            message = "Windows did not confirm the change. Try again in a moment";
        else
            message = $"{name} stayed as it was. Windows did not allow the change";

        var result = new ProtectionChangeResult
        {
            Ok = ok,
            Cancelled = cancelled,
            Message = message,
            State = state
        };
        try { Changed?.Invoke(); } catch { }
        return result;
    }

    public static async Task<ProtectionChangeResult> UpdateDefinitionsAsync()
    {
        var (ran, cancelled) = await RunAsync("Update-MpSignature", 240);
        await Task.Delay(800);

        var state = Read();
        var result = new ProtectionChangeResult
        {
            Ok = ran,
            Cancelled = cancelled,
            Message = ran
                ? "Definitions are up to date"
                : cancelled
                    ? "Administrator approval was cancelled, so nothing changed"
                    : "Definitions could not be updated just now. Try again in a moment",
            State = state
        };
        try { Changed?.Invoke(); } catch { }
        return result;
    }

    static ProtectionChangeResult Fail(string message, ProtectionState state) =>
        new() { Ok = false, Message = message, State = state };

    static Task<(bool ran, bool cancelled)> RunAsync(string command, int timeoutSeconds)
    {
        return Task.Run(() =>
        {
            try
            {
                bool elevate = !Admin.IsElevated;
                string script =
                    "$ProgressPreference='SilentlyContinue'; try { " + command +
                    " -ErrorAction Stop; exit 0 } catch { exit 1 }";

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" +
                                script + "\"",
                    UseShellExecute = elevate,
                    CreateNoWindow = !elevate,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                if (elevate) psi.Verb = "runas";

                using var process = Process.Start(psi);
                if (process == null) return (false, false);

                if (!process.WaitForExit(Math.Max(10, timeoutSeconds) * 1000))
                {
                    try { process.Kill(); } catch { }
                    return (false, false);
                }

                return (process.ExitCode == 0, false);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // The user dismissed the administrator prompt.
                return (false, true);
            }
            catch
            {
                return (false, false);
            }
        });
    }

    // --------------------------------------------------------------- WMI read

    static object Connect(out bool connected)
    {
        connected = false;
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (type == null) return null;
            dynamic locator = Activator.CreateInstance(type);
            dynamic svc = locator.ConnectServer(".", "root/Microsoft/Windows/Defender");
            if (svc == null) return null;
            connected = true;
            return svc;
        }
        catch { return null; }
    }

    static List<object> Query(object svc, string wql)
    {
        var list = new List<object>();
        try
        {
            dynamic service = svc;
            dynamic results = service.ExecQuery(wql);
            if (results == null) return list;
            foreach (dynamic row in results)
                list.Add((object)row);
        }
        catch { }
        return list;
    }

    static object Prop(object row, string name)
    {
        if (row == null) return null;
        try
        {
            return row.GetType().InvokeMember(name, BindingFlags.GetProperty, null, row, null);
        }
        catch { return null; }
    }

    static bool GetBool(object row, string name) => Prop(row, name) is bool b && b;

    static int? GetInt(object row, string name)
    {
        var value = Prop(row, name);
        if (value == null) return null;
        try { return Convert.ToInt32(value); }
        catch { return null; }
    }
}
