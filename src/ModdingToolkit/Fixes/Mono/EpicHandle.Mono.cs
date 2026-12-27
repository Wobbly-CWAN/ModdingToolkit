// Steam build (the Crossplay exe): the game's EOS types by name, since games 0.9.6.5 and 1.0.0.3 have no EOS.dll.
using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ModdingToolkit
{
    internal static class EpicHandle
    {
        private static FieldInfo handle;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase Target(PatchGroup g)
        {
            // Never TypeByName: a miss there looks through every assembly.
            var type = g.Need(Type.GetType("Epic.OnlineServices.Sessions.SessionModification, EOS", false), "type Epic.OnlineServices.Sessions.SessionModification");
            var owner = g.Need(type.Assembly.GetType("Epic.OnlineServices.Handle"), "type Epic.OnlineServices.Handle");
            handle = owner.GetField("<InnerHandle>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (handle == null || handle.FieldType != typeof(IntPtr)) throw new MissingFieldException("Epic.OnlineServices.Handle", "<InnerHandle>k__BackingField");
            return g.Need(AccessTools.DeclaredMethod(type, "Release", Type.EmptyTypes), "SessionModification.Release()");
        }

        internal static IntPtr Get(object m) => (IntPtr)handle.GetValue(m);

        internal static void Zero(object m) => handle.SetValue(m, IntPtr.Zero);

        /// <summary>Null when the method is still the one the fix was written against, else why not.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Check(MethodBase m)
        {
            var calls = PatchProcessor.GetOriginalInstructions(m)   // the original, whatever other mods' transpilers do
                .Where(i => i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt).Select(i => (i.operand as MethodBase)?.Name).ToList();
            return calls.Count == 2 && calls[0] == "get_InnerHandle" && calls[1] == "EOS_SessionModification_Release"
                ? null : "SessionModification.Release changed";
        }
    }
}
