namespace Vitals.Core;

/// <summary>
/// Release notes bundled with the installed build. The What's new panel in
/// Settings shows these in-app, so reading them never opens a browser.
/// </summary>
public static class ReleaseNotes
{
    public const string Current =
        "Vitals 2.1.1 - highlights\n" +
        "\u2022 Always run as administrator: a new toggle on Settings > Access lets Vitals restart itself elevated each time it starts, so administrator actions (stop services, change power plans, park background apps) work without a separate step. Off by default; the one-shot Run as administrator button remains.\n" +
        "\u2022 New Storage page: every fixed drive with used and free space meters, plus a one-click folder scan that shows which folders in your profile use the most room, with Open shortcuts. Sizes are measured on this PC only - nothing is uploaded or deleted from the page.\n" +
        "\u2022 Low-space guidance: the Dashboard health card now names a nearly full drive first and points you to Storage, so you can review what is taking space before cleanup.\n" +
        "\u2022 Battery status on Optimize: laptops show charge level, whether they are plugged in, charging or on battery, and the estimated time left when Windows reports it.\n" +
        "\u2022 No accounts, no telemetry, no background updater, and reduced-motion support. Vitals stays calm, local and reversible.";
}
