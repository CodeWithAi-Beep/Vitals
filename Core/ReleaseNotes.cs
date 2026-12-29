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
        "\u2022 The Vitals mark sits on its own in the top-left corner with a slow ripple, and the Back and Search buttons sit together on the right of the top bar.\n" +
        "\u2022 Gaming mode does more for your game: raises the game's CPU priority, asks Windows to run it on the high-performance GPU, frees idle memory automatically every 5, 10, 15 or 30 minutes, and restores every change on End session.\n" +
        "\u2022 Automatic help on the gaming page: boost when a game starts, end the session and restore settings when it closes, remember each game's Park/Close setup, and Keep game first calms background apps that spike while you play.\n" +
        "\u2022 The gaming HUD shows VRAM in use, pre-flight warns when graphics memory is nearly full, and one calm advisory covers sustained high GPU/CPU heat or starting on battery.\n" +
        "\u2022 Cleanup can now run itself: the new Auto clean strip on the Cleanup page's Everyday view (hidden in Deep clean) offers Off (default), Every 6h, Every 12h or Every 24h, shows when the next clean is due, and cleans only safe Everyday items - the Recycle Bin, Deep clean items and anything marked CAREFUL are never touched automatically.\n" +
        "\u2022 CPU usage page replaces Background services: see the apps using the most CPU and Calm them (lower priority and efficiency mode) or end them - both reversible where possible.\n" +
        "\u2022 GPU usage page sits right after CPU usage: live 3D load and card VRAM, the apps using the graphics card right now with their GPU share and memory, search, and the same Calm / Restore / End actions.\n" +
        "\u2022 Calm soft-UI look, Vitals Shield protection, reduced-motion support, no accounts, no telemetry and no background updater.";
}
