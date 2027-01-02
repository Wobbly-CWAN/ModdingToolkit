// Steam build of the runtime adapters: plain Mono calls, so Steam behaves as before. Runtime/Il2Cpp/Adapters.Il2Cpp.cs has
// the same internal names for Game Pass.

// The game's and Unity's types that are System types on Mono and generated Il2CppSystem types on IL2CPP.
global using GameObj = System.Object;
global using GameType = System.Type;
global using GameBytes = System.ArraySegment<byte>;
global using GameAction = System.Action;
global using GameActionInt = System.Action<int>;
global using GameActionFloat = System.Action<float>;
global using GameActionHawk = System.Action<HawkNetworking.HawkConnection>;
global using GameActionPlayer = System.Action<PlayerController>;
global using GameActionCharacter = System.Action<PlayerCharacter>;
global using GameActionSpawn = System.Action<PlayerController, PlayerCharacter>;
global using GameObjectArray = UnityEngine.GameObject[];
global using GameMenuList = System.Collections.Generic.List<SandboxMenuBase>;
global using GameTextButtonList = System.Collections.Generic.List<UIPlayerBasedSandBoxTextMenuButton>;
global using GameIconList = System.Collections.Generic.List<MinimapIcon>;
global using GamePromptActions = PromptButtonAction[];

using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Events;

namespace ModdingToolkit
{
    /// <summary>BepInEx's plugin table (BepInEx 5: the static Chainloader).</summary>
    internal static class PluginTable
    {
        internal static IEnumerable<PluginInfo> All => Chainloader.PluginInfos.Values;
        internal static IEnumerable<string> Guids => Chainloader.PluginInfos.Keys;
        internal static IEnumerable<KeyValuePair<string, PluginInfo>> ByGuid => Chainloader.PluginInfos;
        internal static PluginBase Instance(PluginInfo info) => info?.Instance;
        internal static bool TryGet(string guid, out PluginInfo info) => Chainloader.PluginInfos.TryGetValue(guid, out info);
        /// <summary>A plugin's GUID from its constructor on (BepInEx 5 sets Info in BaseUnityPlugin's constructor).</summary>
        internal static string Guid(PluginBase plugin) => plugin.Info.Metadata.GUID;
    }

    /// <summary>
    /// A managed delegate as the game's delegate type. Mono: the delegate itself when it already has that type, else the
    /// same method and target as that type; nothing is kept (delegates compare by method and target, so -= with a fresh
    /// one removes it, as before).
    /// </summary>
    internal static class GameDelegate
    {
        internal static T Of<T>(Delegate handler) where T : Delegate
            => handler == null ? null : handler as T ?? (T)Delegate.CreateDelegate(typeof(T), handler.Target, handler.Method);
        /// <summary>For a subscription that's removed later: the same delegate for the same handler. Same as Of on Mono.</summary>
        internal static T Keep<T>(Delegate handler) where T : Delegate => Of<T>(handler);
        /// <summary>After the last -= of a kept handler.</summary>
        internal static void Forget(Delegate handler) { }

        /// <summary>A UnityEvent listener. Mono: the delegate as it is.</summary>
        internal static UnityAction Ui(UnityAction a) => a;
        internal static UnityAction<T> Ui<T>(UnityAction<T> a) => a;
    }

    /// <summary>Unity calls that take System.Type, object keys or byte segments.</summary>
    internal static class GameTypes
    {
        internal static GameType Of(Type t) => t;
        /// <summary>A loaded type by name: AccessTools.TypeByName.</summary>
        internal static Type ByName(string name) => HarmonyLib.AccessTools.TypeByName(name);
        internal static GameObject NewObject(string name, params Type[] components) => new GameObject(name, components);
        /// <summary>An object the game takes as an opaque key (an input handle). Mono: the object itself.</summary>
        internal static GameObj Key(object owner) => owner;
        internal static GameBytes Bytes(byte[] b, int offset, int count) => new GameBytes(b, offset, count);
        /// <summary>A copy of the segment's bytes.</summary>
        internal static byte[] Copy(GameBytes data)
        {
            var copy = new byte[data.Count];
            Buffer.BlockCopy(data.Array, data.Offset, copy, 0, data.Count);
            return copy;
        }
    }

    /// <summary>The game's collections as plain ones.</summary>
    internal static partial class GameList
    {
        internal static IList<T> Items<T>(IList<T> list) => list;
        internal static List<T> One<T>(T item) => new List<T> { item };
        internal static bool Contains(GameObjectArray a, GameObject go) => Array.IndexOf(a, go) >= 0;
        /// <summary>Components of type T (an interface included) on the object and its parents.</summary>
        internal static List<T> InParent<T>(GameObject go, bool includeInactive) where T : class
        {
            var r = new List<T>();
            go.GetComponentsInParent(includeInactive, r);
            return r;
        }
    }

    internal static partial class GameList
    {
        /// <summary>The components on the object and its parents that implement the interface TIface, as components.</summary>
        internal static List<Component> ComponentsInParent<TIface>(GameObject go, bool includeInactive) where TIface : class
        {
            var r = new List<Component>();
            foreach (var a in go.GetComponentsInParent<TIface>(includeInactive)) r.Add(a as Component);
            return r;
        }
    }

    /// <summary>Game and Unity interfaces as C# interfaces (Mono).</summary>
    internal static class GameCast
    {
        /// <summary>The component on <paramref name="on"/>'s object that implements TIface, or null.</summary>
        internal static TIface Component<TIface>(Component on) where TIface : class => on.GetComponent<TIface>();

        /// <summary>The object as the interface TIface, for a game field or argument of that type; null when it isn't one.</summary>
        internal static TIface Iface<TIface>(object o) where TIface : class => o as TIface;

        /// <summary>A value read from a game field or argument of an interface type, as the object itself (Mono: as it is).</summary>
        internal static object Real(object o) => o;
    }

    /// <summary>Rewired reads that differ between editions.</summary>
    internal static class GameInput
    {
        /// <summary>This player's pad button maps for an action, into <paramref name="into"/> (cleared first).</summary>
        internal static void ButtonMaps(Rewired.Player p, int action, List<Rewired.ActionElementMap> into)
        {
            into.Clear();
            p.controllers.maps.GetButtonMapsWithAction(Rewired.ControllerType.Joystick, action, true, into);
        }

        /// <summary>The controller this player used last, or null.</summary>
        internal static Rewired.Controller LastActive(Rewired.Player p) => p?.controllers.GetLastActiveController();
    }

    /// <summary>
    /// Unity calls that fill an array the caller passes. Mono: the call itself. On Game Pass a managed array would be copied
    /// into a temporary IL2CPP one and the results lost, so Runtime/Il2Cpp copies them back.
    /// </summary>
    internal static class GameArrays
    {
        internal static void WorldCorners(RectTransform rt, Vector3[] into) => rt.GetWorldCorners(into);

        internal static int RaycastNonAlloc(Ray ray, RaycastHit[] into, float distance, int mask, QueryTriggerInteraction triggers)
            => Physics.RaycastNonAlloc(ray, into, distance, mask, triggers);
    }

    /// <summary>A key for a game object in a toolkit table. Mono: the object itself.</summary>
    internal static class GameRef
    {
        internal static object Key(object o) => o;
    }

    internal static class LogSources
    {
        /// <summary>BepInEx's copy of Unity's log, which the console already gets from Unity's own callback.</summary>
        internal static bool IsUnity(ILogSource s) => s is UnityLogSource;
    }
}

namespace ModdingToolkit
{
    /// <summary>The game's Guid is System.Guid on Mono.</summary>
    internal static class GameGuids
    {
        internal static Guid ToGuid(GameGuid g) => g;
        internal static GameGuid ToGame(Guid g) => g;
    }

    /// <summary>Steam: Unity sees the C# references, so nothing to do (Game Pass marks the asset; Runtime/Il2Cpp/Adapters.Il2Cpp.cs).</summary>
    internal static class GameAssets
    {
        internal static T Keep<T>(T asset) where T : UnityEngine.Object => asset;
    }
}
