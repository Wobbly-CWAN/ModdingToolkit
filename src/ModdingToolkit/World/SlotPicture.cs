using System;
using System.Reflection;
using HarmonyLib;

namespace ModdingToolkit
{
    /// <summary>
    /// A save in the empty world keeps the slot's picture: the game takes a new one at every save, and it would show the
    /// lawn. Only the picture is put back, the save itself goes through. Nothing thrown here may get out: the game calls
    /// PreSave outside its own try, so the slot wouldn't be saved.
    /// </summary>
    internal static class SlotPicture
    {
        /// <summary>Saves whose picture was put back.</summary>
        internal static int Kept { get; private set; }

        /// <summary>For the self-test: throws inside both patches.</summary>
        internal static bool TestThrow;

        private static bool warned;

        internal static void Init()
        {
            var pre = AccessTools.DeclaredMethod(typeof(SaveSlotInfoData), "PreSave", Type.EmptyTypes)
                      ?? throw new MissingMethodException("SaveSlotInfoData", "PreSave");
            if (GameCalls.NativeBodyEmpty(pre))
            {
                ModdingToolkitPlugin.LogSource?.LogInfo("[slot picture] SaveSlotInfoData.PreSave is empty here; not patched");
                return;
            }
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".slotpicture");
            harmony.Patch(pre, prefix: new HarmonyMethod(typeof(SlotPicture), nameof(Prefix)),
                               postfix: new HarmonyMethod(typeof(SlotPicture), nameof(Postfix)));
        }

        // Void, so it can't skip the game's method.
        private static void Prefix(SaveSlotInfoData __instance, out object __state)
        {
            __state = null;
            try
            {
                if (TestThrow) throw new InvalidOperationException("self-test fault");
                if (EmptyWorld.Protected()) __state = GameCalls.SlotPicture(__instance);
            }
            catch (Exception e) { Failed(e); }
        }

        private static void Postfix(SaveSlotInfoData __instance, object __state)
        {
            try
            {
                if (TestThrow) throw new InvalidOperationException("self-test fault");
                if (__state == null) return;
                GameCalls.SetSlotPicture(__instance, __state);
                Kept++;
            }
            catch (Exception e) { Failed(e); }
        }

        private static void Failed(Exception e)
        {
            if (warned) return;
            warned = true;
            ModdingToolkitPlugin.LogSource?.LogWarning("[slot picture] the picture couldn't be kept (later failures aren't logged): " + e);
        }
    }
}
