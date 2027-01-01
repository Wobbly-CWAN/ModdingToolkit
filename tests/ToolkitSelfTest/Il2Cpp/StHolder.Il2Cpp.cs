namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // A plugin isn't a Unity object on Game Pass and mods can't be unloaded there: nothing to destroy.
        private ModdingToolkit.UnityPlugin MakeHolder() => null;
        private static void DestroyHolder(ModdingToolkit.UnityPlugin holder) { }
    }
}
