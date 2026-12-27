// Game Pass: the interop types of the game's EOS.dll. The game's code is native, so there is no IL to check.
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Epic.OnlineServices.Sessions;
using HarmonyLib;

namespace ModdingToolkit
{
    internal static class EpicHandle
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase Target(PatchGroup g)
        {
            g.Property(typeof(Epic.OnlineServices.Handle), "_InnerHandle_k__BackingField");
            return g.Need(AccessTools.DeclaredMethod(typeof(SessionModification), "Release", Type.EmptyTypes), "SessionModification.Release()");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static IntPtr Get(object m) => ModInterop.As<SessionModification>(m)._InnerHandle_k__BackingField;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Zero(object m) => ModInterop.As<SessionModification>(m)._InnerHandle_k__BackingField = IntPtr.Zero;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Check(MethodBase m)
        {
            ModdingToolkitPlugin.LogSource?.LogInfo("[game fixes] Epic hosting crash: no IL on Game Pass: the method and its handle field are there");
            return null;
        }
    }
}
