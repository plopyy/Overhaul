namespace Overhaul
{
    // Systems of the 3.0 line: on here (v3.0), off on main (2.4), compiled constants with no config,
    // setting or command to switch them.
    internal static class Features
    {
        // Overhaul staffs and their recipes, spells, magic power, eitr from food and eitr dishes, mage sets,
        // spell effects, the grimoire stand and the grimoire window with its key.
        internal const bool Magic = true;
        // The class window and its key.
        internal const bool Classes = true;
        // Graphics that add to the picture without saving work, off everywhere: the far view (terrain, forest and its
        // server tree sync, buildings, lights, sea, shadows) and the Overhaul weather (volumetric clouds, sky, light
        // shafts, lightning, snow, puddles, fireflies). Their settings rows stay inert. The real optimisations stay on.
        // The o_ console commands (admin tools and o_opti): only in builds for our own server, never in a public release.
        internal const bool DevCommands = true;
        internal const bool FarView = false;
        internal const bool Weather = false;
    }
}
