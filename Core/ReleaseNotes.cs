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
        "\u2022 The side rail stays a slim icon strip: hover any icon and its page name pops out beside it while the icon zooms in a little.\n" +
        "\u2022 The Vitals mark sits on its own in the top-left corner with a slow ripple, and the Dashboard, Back and Search buttons sit together on the right of the top bar.\n" +
        "\u2022 Gaming mode does more for your game: raises the game's CPU priority, asks Windows to run it on the high-performance GPU, and frees idle memory automatically every 5, 10, 15 or 30 minutes while the session runs.\n" +
        "\u2022 CPU usage page replaces Background services: see the apps using the most CPU and Calm them (lower priority and efficiency mode) or end them - both reversible where possible.\n" +
        "\u2022 Every gaming change is put back when you end the session: settings, power plan, parked apps, game priority and graphics preference.\n" +
        "\u2022 Calm soft-UI look, Vitals Shield protection, reduced-motion support, no accounts, no telemetry and no background updater.";
}
