// Game Pass side of the 0.5.0 sections' edition helpers (SelfTest050.cs): raw IL2CPP reads the toolkit's API doesn't
// offer, for checking what the toolkit does (has_references, a field's delegate surviving a collection).
using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    internal static partial class StGame
    {
        /// <summary>IL2CPP's has_references for the class of <paramref name="t"/>, or null when it has none (not registered).</summary>
        internal static bool? HasReferences(Type t)
        {
            var k = Il2CppClassPointerStore.GetNativeClassPointer(t);
            return k == IntPtr.Zero ? (bool?)null : IL2CPP.il2cpp_class_has_references(k);
        }

        /// <summary>A St5RawSeat, registered with ClassInjector directly (no has-references repair). Null if that fails.</summary>
        internal static Component AddRawSeat(GameObject go)
        {
            try
            {
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp<St5RawSeat>()) ClassInjector.RegisterTypeInIl2Cpp<St5RawSeat>();
                return go.AddComponent<St5RawSeat>();
            }
            catch (Exception e) { Debug.LogWarning("st5: raw registration failed: " + e.Message); return null; }
        }

        /// <summary>The event's current delegate, invoked as the game does (nothing happens when it's null).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RaiseOnInteract(ActionInteract a, PlayerController pc)
        {
            var d = a.onInteract;
            if (d != null) d.Invoke(pc);
        }

        /// <summary>Adds a converted handler through the game's add_onInteract and drops every managed reference to it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AddRawHandler(ActionInteract a, Action<PlayerController> h)
            => a.add_onInteract(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<PlayerController>>(h));

        /// <summary>A converted delegate held by its wrapper, invoked directly.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void InvokeConverted(Action<PlayerController> h)
        {
            var d = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<PlayerController>>(h);
            d.Invoke(null);
            GC.KeepAlive(d);
        }

        private sealed class WeakField
        {
            internal IntPtr Handle;
            internal IntPtr Original;
        }

        /// <summary>The raw pointer in the object's onInteract field (no wrapper made, so nothing extra keeps it alive).</summary>
        private static unsafe IntPtr RawOnInteract(ActionInteract a)
        {
            var f = IL2CPP.GetIl2CppField(Il2CppClassPointerStore<ActionInteract>.NativeClassPtr, "onInteract");
            if (f == IntPtr.Zero || a == null || a.Pointer == IntPtr.Zero) return IntPtr.Zero;
            uint off = IL2CPP.il2cpp_field_get_offset(f);
            return *(IntPtr*)((byte*)a.Pointer + off);
        }

        /// <summary>A weak IL2CPP handle on the delegate in the object's onInteract field (null if the field is empty).</summary>
        internal static object WeakOnInteract(ActionInteract a)
        {
            var p = RawOnInteract(a);
            return p == IntPtr.Zero ? null : new WeakField { Handle = IL2CPP.il2cpp_gchandle_new_weakref(p, false), Original = p };
        }

        /// <summary>
        /// Whether the delegate <see cref="WeakOnInteract"/> saw is still alive and still in the field. A collected one's weak
        /// handle reads null. Frees the handle.
        /// </summary>
        internal static bool OnInteractAlive(object weak, ActionInteract a)
        {
            if (!(weak is WeakField w)) return false;
            var target = IL2CPP.il2cpp_gchandle_get_target(w.Handle);
            IL2CPP.il2cpp_gchandle_free(w.Handle);
            return target != IntPtr.Zero && target == w.Original && RawOnInteract(a) == w.Original;
        }

        /// <summary>
        /// .NET and IL2CPP collections, twice, with 50,000 throwaway delegate-sized IL2CPP objects in between so freed cells get
        /// reused (the probe's pressure). The objects are allocated raw and never invoked.
        /// </summary>
        internal static void CollectWithPressure()
        {
            var k = Il2CppClassPointerStore<Il2CppSystem.Action<PlayerController>>.NativeClassPtr;
            for (int round = 0; round < 2; round++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                IL2CPP.il2cpp_gc_collect(0);
                if (k != IntPtr.Zero) for (int i = 0; i < 50000; i++) IL2CPP.il2cpp_object_new(k);
            }
            IL2CPP.il2cpp_gc_collect(0);
        }

        /// <summary>Same IL2CPP object (two wrappers of one pointer are separate managed objects).</summary>
        internal static bool Same(object a, object b)
        {
            if (a is Il2CppObjectBase x && b is Il2CppObjectBase y) return x.Pointer == y.Pointer;
            return ReferenceEquals(a, b);
        }

        internal static object GameList(Transform[] items)
        {
            var l = new Il2CppSystem.Collections.Generic.List<Transform>();
            foreach (var t in items) l.Add(t);
            return l;
        }

        internal static object GameArray(Transform[] items) => new Il2CppReferenceArray<Transform>(items);

        internal static object GameGuidList(Guid[] items)
        {
            var l = new Il2CppSystem.Collections.Generic.List<Il2CppSystem.Guid>();
            foreach (var g in items) l.Add(g.ToGame());
            return l;
        }

        internal static object GameInts(int[] items) => new Il2CppStructArray<int>(items);
    }
}
