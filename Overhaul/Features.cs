namespace Overhaul
{
    // Systems moved to the 3.0 line (branch v3.0): off here, compiled constants with no config,
    // setting or command to turn them back on. v3.0 sets both to true.
    internal static class Features
    {
        // Overhaul staffs and their recipes, spells, magic power, eitr from food and eitr dishes, mage sets,
        // spell effects, the grimoire stand and the grimoire window with its key.
        internal const bool Magic = false;
        // The class window and its key.
        internal const bool Classes = false;
        // Graphics that add to the picture without saving work, off everywhere: the far view (terrain, forest and its
        // server tree sync, buildings, lights, sea, shadows) and the Overhaul weather (volumetric clouds, sky, light
        // shafts, lightning, snow, puddles, fireflies). Their settings rows stay inert. The real optimisations stay on.
        // The o_ console commands (admin tools and o_opti): only in builds for our own server, never in a public release.
        internal const bool DevCommands = false;
        internal const bool FarView = false;
        internal const bool Weather = false;
    }
}
