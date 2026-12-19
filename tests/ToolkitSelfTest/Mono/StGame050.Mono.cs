// Steam side of the 0.5.0 sections' edition helpers (SelfTest050.cs). Mono's collector sees every field, so the
// has-references helpers have nothing to check here.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ToolkitSelfTest
{
    internal static partial class StGame
    {
        internal static bool? HasReferences(Type t) => null;

        internal static Component AddRawSeat(GameObject go) => go.AddComponent<St5RawSeat>();

        /// <summary>The event's current delegate, invoked as the game does. A field-like event is only invokable by its class.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RaiseOnInteract(ActionInteract a, PlayerController pc)
        {
#pragma warning disable CWAN006 // the event's backing field; Steam only, the Game Pass file uses the interop's property
            var f = typeof(ActionInteract).GetField("onInteract", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
#pragma warning restore CWAN006
            (f?.GetValue(a) as Action<PlayerController>)?.Invoke(pc);
        }

        internal static void AddRawHandler(ActionInteract a, Action<PlayerController> h) => a.onInteract += h;

        internal static void InvokeConverted(Action<PlayerController> h) => h(null);

        internal static object WeakOnInteract(ActionInteract a) => null;

        internal static bool OnInteractAlive(object weak, ActionInteract a) => true;

        internal static void CollectWithPressure()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        internal static bool Same(object a, object b) => ReferenceEquals(a, b);

        internal static object GameList(Transform[] items) => new List<Transform>(items);

        internal static object GameArray(Transform[] items) => items;

        internal static object GameGuidList(Guid[] items) => new List<Guid>(items);

        internal static object GameInts(int[] items) => new HashSet<int>(items);
    }
}
