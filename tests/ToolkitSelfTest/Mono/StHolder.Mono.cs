using BepInEx;
using UnityEngine;

namespace ToolkitSelfTest
{
    // A mod that can be destroyed while it holds a game mode. The process filter keeps BepInEx from loading it at start;
    // the self-test adds it itself.
    [BepInPlugin("cwan.toolkitselftest.holder", "Self-test holder", "0.0.1")]
    [BepInProcess("never-loaded-by-bepinex.exe")]
    internal sealed class StHolder : BaseUnityPlugin { }

    public partial class SelfTest
    {
        private BaseUnityPlugin MakeHolder() => gameObject.AddComponent<StHolder>();
        private static void DestroyHolder(BaseUnityPlugin holder) => Destroy(holder);
    }
}
