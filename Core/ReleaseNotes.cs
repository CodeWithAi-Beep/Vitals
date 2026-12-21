namespace Vitals.Core;

/// <summary>
/// Release notes bundled with the installed build. The What's new panel in
/// Settings shows these in-app, so reading them never opens a browser.
/// </summary>
public static class ReleaseNotes
{
    public const string Current =
        "Vitals 2.0.0 - highlights\n" +
        "\u2022 Smoother on slower PCs: heavy shadow effects are gone, so pages, the side rail and the top bar animate with opacity and gentle slides only.\n" +
        "\u2022 The side rail now opens on mouse hover with a quick zoom: the page name appears while hovering, then the rail tucks back to its icons.\n" +
        "\u2022 New top bar: the Vitals badge sits at the top with a Dashboard button and a Back button beside it, next to the small search icon.\n" +
        "\u2022 Gaming mode does more for your game: raises the game's CPU priority, asks Windows to run it on the high-performance GPU, and frees idle memory automatically every 5, 10, 15 or 30 minutes while the session runs.\n" +
        "\u2022 CPU usage page replaces Background services: see the apps using the most CPU and Calm them (lower priority and efficiency mode) or end them - both reversible where possible.\n" +
        "\u2022 Every gaming change is put back when you end the session: settings, power plan, parked apps, game priority and graphics preference.\n" +
        "\u2022 Calm soft-UI look, Vitals Shield protection, reduced-motion support, no accounts, no telemetry and no background updater.";
}
