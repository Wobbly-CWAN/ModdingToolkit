// Game Pass build of the runtime adapters (see Runtime/Mono/Adapters.Mono.cs for the same names on Steam).
global using GameObj = Il2CppSystem.Object;
global using GameType = Il2CppSystem.Type;
global using GameBytes = Il2CppSystem.ArraySegment<byte>;
global using GameAction = Il2CppSystem.Action;
global using GameActionInt = Il2CppSystem.Action<int>;
global using GameActionFloat = Il2CppSystem.Action<float>;
global using GameActionHawk = Il2CppSystem.Action<HawkNetworking.HawkConnection>;
global using GameActionPlayer = Il2CppSystem.Action<PlayerController>;
global using GameActionCharacter = Il2CppSystem.Action<PlayerCharacter>;
global using GameActionSpawn = Il2CppSystem.Action<PlayerController, PlayerCharacter>;
global using GameObjectArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.GameObject>;
global using GameMenuList = Il2CppSystem.Collections.Generic.List<SandboxMenuBase>;
global using GameTextButtonList = Il2CppSystem.Collections.Generic.List<UIPlayerBasedSandBoxTextMenuButton>;
global using GameIconList = Il2CppSystem.Collections.Generic.List<MinimapIcon>;
global using GamePromptActions = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<PromptButtonAction>;

using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using System.Linq;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Events;

namespace ModdingToolkit
{
    /// <summary>BepInEx's plugin table (BepInEx 6: the IL2CPP chainloader's instance).</summary>
    internal static class PluginTable
    {
        private static Dictionary<string, PluginInfo> Table => IL2CPPChainloader.Instance.Plugins;
        internal static IEnumerable<PluginInfo> All => Table.Values;
        internal static IEnumerable<string> Guids => Table.Keys;
        internal static IEnumerable<KeyValuePair<string, PluginInfo>> ByGuid => Table;
        /// <summary>The plugin object, when it's a UnityPlugin (BepInEx 6 types PluginInfo.Instance as object).</summary>
        internal static PluginBase Instance(PluginInfo info) => info?.Instance as PluginBase;
        internal static bool TryGet(string guid, out PluginInfo info) => Table.TryGetValue(guid, out info);
        /// <summary>A plugin's GUID from its constructor on (BepInEx 6 sets PluginInfo.Instance only after construction).</summary>
        internal static string Guid(PluginBase plugin) => MetadataHelper.GetMetadata(plugin).GUID;
    }

    /// <summary>A managed delegate as the game's delegate type (an IL2CPP delegate that calls it).</summary>
    internal static class GameDelegate
    {
        // Never cached: lambdas made per row or per prompt would pile up.
        internal static T Of<T>(Delegate handler) where T : Il2CppSystem.Delegate
            => handler == null ? null : DelegateSupport.ConvertDelegate<T>(handler);

        // Cached per (type, handler): an IL2CPP delegate compares by its own target, so -= must pass the very delegate += added.
        // Only for subscriptions that are removed later (method groups, a bounded set); Forget drops the entry.
        private static readonly Dictionary<(Type, Delegate), Il2CppSystem.Delegate> kept = new Dictionary<(Type, Delegate), Il2CppSystem.Delegate>();
        internal static T Keep<T>(Delegate handler) where T : Il2CppSystem.Delegate
        {
            if (handler == null) return null;
            lock (kept)
            {
                if (!kept.TryGetValue((typeof(T), handler), out var d)) kept[(typeof(T), handler)] = d = DelegateSupport.ConvertDelegate<T>(handler);
                return (T)d;
            }
        }
        internal static void Forget(Delegate handler)
        {
            lock (kept) foreach (var k in kept.Keys.Where(k => Equals(k.Item2, handler)).ToList()) kept.Remove(k);
        }

        internal static UnityAction Ui(Action a) => a == null ? null : DelegateSupport.ConvertDelegate<UnityAction>(a);
        internal static UnityAction<T> Ui<T>(Action<T> a) => a == null ? null : DelegateSupport.ConvertDelegate<UnityAction<T>>(a);
    }

    internal static class GameTypes
    {
        internal static GameType Of(Type t) => Il2CppType.From(t);

        /// <summary>
        /// A loaded type by full name, or by its short name, as AccessTools.TypeByName finds it, but quietly: TypeByName scans
        /// every assembly, Il2Cppmscorlib's types throw on load, and HarmonyX logs a warning for each such scan and each miss.
        /// The game's assembly first, where nearly every lookup ends.
        /// </summary>
        internal static Type ByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var t = typeof(PlayerController).Assembly.GetType(name, false) ?? Type.GetType(name, false);
            if (t != null) return t;
            var all = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var a in all)
            {
                try { t = a.GetType(name, false); } catch (Exception) { t = null; }
                if (t != null) return t;
            }
            foreach (var a in all)
            {
                Type[] types;
                try { types = a.GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types; }
                catch (Exception) { continue; }
                foreach (var x in types) if (x != null && x.Name == name) return x;
            }
            return null;
        }
        internal static GameObject NewObject(string name, params Type[] components)
            => new GameObject(name, new Il2CppReferenceArray<Il2CppSystem.Type>(components.Select(Il2CppType.From).ToArray()));

        // One IL2CPP object per managed owner, alive as long as the owner: the game compares its keys by reference.
        private static readonly ConditionalWeakTable<object, Il2CppSystem.Object> keys = new ConditionalWeakTable<object, Il2CppSystem.Object>();
        internal static GameObj Key(object owner)
            => owner == null ? null : owner as Il2CppSystem.Object ?? keys.GetValue(owner, _ => new Il2CppSystem.Object());

        // A copy into an IL2CPP byte array per call (the toolkit's messages are small).
        internal static GameBytes Bytes(byte[] b, int offset, int count) => new GameBytes((Il2CppStructArray<byte>)b, offset, count);
        /// <summary>A managed copy of the segment's bytes.</summary>
        internal static byte[] Copy(GameBytes data)
        {
            var src = data.Array;
            int off = data.Offset, n = data.Count;
            var copy = new byte[n];
            for (int i = 0; i < n; i++) copy[i] = src[off + i];
            return copy;
        }
    }

    internal static partial class GameList
    {
        internal static IList<T> Items<T>(Il2CppSystem.Collections.Generic.IList<T> list)
        {
            var r = new List<T>();
            if (list == null) return r;
            int n = list.Cast<Il2CppSystem.Collections.Generic.ICollection<T>>().Count;
            for (int i = 0; i < n; i++) r.Add(list[i]);
            return r;
        }
        internal static Il2CppSystem.Collections.Generic.List<T> One<T>(T item)
        {
            var r = new Il2CppSystem.Collections.Generic.List<T>();
            r.Add(item);
            return r;
        }
        internal static bool Contains(GameObjectArray a, GameObject go)
        {
            if (a == null || go == null) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != null && a[i].Pointer == go.Pointer) return true;
            return false;
        }
        // Interfaces are classes in the interop, so Unity's GetComponentsInParent<IFoo>(List) can't be called: ask by IL2CPP type.
        internal static List<T> InParent<T>(GameObject go, bool includeInactive) where T : Il2CppObjectBase
        {
            var r = new List<T>();
            foreach (var c in go.GetComponentsInParent(Il2CppType.Of<T>(), includeInactive))
            {
                var t = c?.TryCast<T>();
                if (t != null) r.Add(t);
            }
            return r;
        }
    }

    internal static partial class GameList
    {
        /// <summary>
        /// The components on the object and its parents that implement the game interface TIface (a generated class here), as
        /// components: wrappers of their real classes, so `is` and reference comparisons work.
        /// </summary>
        internal static List<Component> ComponentsInParent<TIface>(GameObject go, bool includeInactive) where TIface : Il2CppObjectBase
        {
            var r = new List<Component>();
            foreach (var c in go.GetComponentsInParent(Il2CppType.Of<TIface>(), includeInactive)) if (c != null) r.Add(c);
            return r;
        }
    }

    /// <summary>Game and Unity interfaces are generated classes in the interop: a component is fetched by IL2CPP type and cast.</summary>
    internal static class GameCast
    {
        internal static TIface Component<TIface>(Component on) where TIface : Il2CppObjectBase
            => on.GetComponent(Il2CppType.Of<TIface>())?.TryCast<TIface>();

        /// <summary>
        /// The object as the game interface TIface, for a game field or argument of that type: a fresh, unpooled wrapper of the
        /// interface class (the fork never pools those). Null when the object's class doesn't implement it.
        /// </summary>
        internal static TIface Iface<TIface>(object o) where TIface : Il2CppObjectBase
            => o is Il2CppObjectBase b && b.Pointer != IntPtr.Zero ? b.TryCast<TIface>() : null;

        /// <summary>
        /// A value read from a game field or argument of an interface type, as the object itself: the pooled wrapper of its
        /// real class (or an injected type's own object), so reference comparisons and table keys match. An interface-typed
        /// getter returns a separate wrapper of the interface class instead.
        /// </summary>
        internal static object Real(object o)
            => o is Il2CppObjectBase b && b.Pointer != IntPtr.Zero ? Il2CppInterop.Runtime.Runtime.Il2CppObjectPool.Get<Il2CppSystem.Object>(b.Pointer) : o;
    }

    /// <summary>Rewired reads that differ between editions.</summary>
    internal static class GameInput
    {
        private static Il2CppSystem.Collections.Generic.List<Rewired.ActionElementMap> found;

        /// <summary>This player's pad button maps for an action, into <paramref name="into"/> (cleared first).</summary>
        internal static void ButtonMaps(Rewired.Player p, int action, List<Rewired.ActionElementMap> into)
        {
            into.Clear();
            // One list for good: a pad player's D-pad is asked about twice a frame.
            if (found == null) found = new Il2CppSystem.Collections.Generic.List<Rewired.ActionElementMap>();
            found.Clear();
            p.controllers.maps.GetButtonMapsWithAction(Rewired.ControllerType.Joystick, action, true, found);
            for (int i = 0; i < found.Count; i++) into.Add(found[i]);
        }

        private static readonly Rewired.ControllerType[] Types =
            { Rewired.ControllerType.Keyboard, Rewired.ControllerType.Mouse, Rewired.ControllerType.Joystick, Rewired.ControllerType.Custom };

        /// <summary>
        /// The controller this player used last, or null. Player.ControllerHelper.GetLastActiveController() has no code in the
        /// Game Pass build ("no ahead of time (AOT) code was generated"; the game's own calls to it were compiled inline), so
        /// this takes the player's last active controller of each type and keeps the one active most recently.
        /// </summary>
        internal static Rewired.Controller LastActive(Rewired.Player p)
        {
            if (p == null) return null;
            Rewired.Controller best = null;
            double bestTime = double.MinValue;
            foreach (var t in Types)
            {
                var c = p.controllers.GetLastActiveController(t);
                if (c == null) continue;
                double at = c.GetLastTimeActive();
                if (best == null || at > bestTime) { best = c; bestTime = at; }
            }
            return best;
        }
    }

    /// <summary>
    /// Unity calls that fill an array the caller passes. A managed array would be copied into a temporary IL2CPP one and the
    /// results lost, so each call fills an IL2CPP buffer kept for it and copies the results back. Main thread only.
    /// </summary>
    internal static class GameArrays
    {
        private static Il2CppStructArray<Vector3> corners;
        private static Il2CppStructArray<RaycastHit> hits;

        internal static void WorldCorners(RectTransform rt, Vector3[] into)
        {
            if (into == null || into.Length < 4) { rt.GetWorldCorners(into); return; }   // Unity logs its own error, as on Mono
            var c = corners ??= new Il2CppStructArray<Vector3>(4);
            rt.GetWorldCorners(c);
            for (int i = 0; i < 4; i++) into[i] = c[i];
        }

        internal static int RaycastNonAlloc(Ray ray, RaycastHit[] into, float distance, int mask, QueryTriggerInteraction triggers)
        {
            if (into == null) return Physics.RaycastNonAlloc(ray, (Il2CppStructArray<RaycastHit>)null, distance, mask, triggers);
            if (hits == null || hits.Length != into.Length) hits = new Il2CppStructArray<RaycastHit>(into.Length);
            int n = Physics.RaycastNonAlloc(ray, hits, distance, mask, triggers);
            for (int i = 0; i < n; i++) into[i] = hits[i];
            return n;
        }
    }

    /// <summary>
    /// A key for a game object in a toolkit table: its native pointer, so the key holds however many wrappers the object
    /// gets over its life. Managed objects key as themselves.
    /// </summary>
    internal static class GameRef
    {
        internal static object Key(object o) => o is Il2CppObjectBase b ? b.Pointer : o;
    }

    internal static class LogSources
    {
        /// <summary>BepInEx 6 re-sends Unity's log through IL2CPPUnityLogSource; GameCalls hands those lines to the console.</summary>
        internal static bool IsUnity(ILogSource s) => s is BepInEx.Unity.IL2CPP.Logging.IL2CPPUnityLogSource;
    }
}

namespace ModdingToolkit
{
    /// <summary>Il2CppSystem.Guid is a blittable 16-byte struct with System.Guid's layout: the bytes are copied as they are.</summary>
    internal static class GameGuids
    {
        private static readonly bool sameSize = System.Runtime.CompilerServices.Unsafe.SizeOf<GameGuid>() == 16;

        internal static Guid ToGuid(GameGuid g)
        {
            if (!sameSize) throw new NotSupportedException("Il2CppSystem.Guid is not 16 bytes in this interop");
            return System.Runtime.CompilerServices.Unsafe.As<GameGuid, Guid>(ref g);
        }

        internal static GameGuid ToGame(Guid g)
        {
            if (!sameSize) throw new NotSupportedException("Il2CppSystem.Guid is not 16 bytes in this interop");
            return System.Runtime.CompilerServices.Unsafe.As<Guid, GameGuid>(ref g);
        }
    }

    /// <summary>
    /// Game assets the toolkit holds only in C# (a prefab to copy later, a sprite to swap in). Unity on IL2CPP can't see
    /// .NET references, so an asset unload (every single scene load) frees an asset nothing in the game references, and a
    /// later use throws or crashes in native code. Keep marks it DontUnloadUnusedAsset, as Steam's Mono references keep it.
    /// </summary>
    internal static class GameAssets
    {
        internal static T Keep<T>(T asset) where T : UnityEngine.Object
        {
            if (!asset) return asset;
            asset.hideFlags |= UnityEngine.HideFlags.DontUnloadUnusedAsset;
            if (asset is UnityEngine.Component c && c.gameObject) c.gameObject.hideFlags |= UnityEngine.HideFlags.DontUnloadUnusedAsset;
            return asset;
        }
    }
}
