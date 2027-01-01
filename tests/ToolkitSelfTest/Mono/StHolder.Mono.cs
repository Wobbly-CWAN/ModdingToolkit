using BepInEx;
using UnityEngine;

namespace ToolkitSelfTest
{
    // A mod to destroy while it holds a game mode. BepInEx loads one, which does nothing and is never touched (a plugin it
    // skips would abort the run); the self-test adds a second one to destroy.
    [BepInPlugin("cwan.toolkitselftest.holder", "Self-test holder", "0.0.1")]
    internal sealed class StHolder : BaseUnityPlugin { }

    public partial class SelfTest
    {
        private BaseUnityPlugin MakeHolder() => gameObject.AddComponent<StHolder>();
        private static void DestroyHolder(BaseUnityPlugin holder) => Destroy(holder);
    }
}
