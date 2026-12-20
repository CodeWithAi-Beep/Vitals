namespace Vitals.Core;

/// <summary>
/// Release notes bundled with the installed build. The What's new panel in
/// Settings shows these in-app, so reading them never opens a browser.
/// </summary>
public static class ReleaseNotes
{
    public const string Current =
        "Vitals 1.9.0 - highlights\n" +
        "\u2022 Clean soft-UI look with soft black and soft white backgrounds, gentle raised surfaces and one accent colour you choose.\n" +
        "\u2022 Floating navigation pill on the left: hover it to see every page name.\n" +
        "\u2022 One long search bar in the top bar opens the command palette (Ctrl+K) to jump to any page.\n" +
        "\u2022 Vitals Shield: protection status, quick and full scans, background install checks and break-in watch, all read-only.\n" +
        "\u2022 Calm, plain-language pages across Dashboard, Memory, Services, Startup, Cleanup, Optimize, Gaming, Pulse, History and Settings.\n" +
        "\u2022 Administrator access is shown clearly in Settings so you always know why Vitals asks for it.\n" +
        "\u2022 Release notes open right inside Vitals, never in a browser.\n" +
        "\u2022 Reduced-motion support, no accounts, no telemetry and no background updater.";
}
