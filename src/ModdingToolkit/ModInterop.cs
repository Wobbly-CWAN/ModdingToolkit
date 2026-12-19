using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What differs between the editions, done once for both, so one mod source builds and works on Steam and Game Pass. On
    /// Steam (Mono) the game uses .NET's own types and most of these are the plain call. On Game Pass (IL2CPP) the game's types
    /// are the interop copies (<c>Il2CppSystem.Guid</c>, <c>Il2CppSystem.Action</c>), its events are add and remove methods,
    /// and the mod's own components have to be registered with IL2CPP; these take care of it. <c>GameGuid</c> is
    /// WobblyCWAN.Sdk's alias for the game's Guid type in the edition being built.
    /// </summary>
    public static partial class ModInterop
    {
        /// <summary>The game's Guid as a <see cref="Guid"/>. The same value on Steam.</summary>
        public static Guid ToGuid(this GameGuid guid) => GameGuids.ToGuid(guid);

        /// <summary>A <see cref="Guid"/> as the game's Guid, for a game method, field or event. The same value on Steam.</summary>
        public static GameGuid ToGame(this Guid guid) => GameGuids.ToGame(guid);

        // ------------------------------------------------------------------ game events

        /// <summary>
        /// Adds <paramref name="handler"/> to a game event or a game field of a delegate type on <paramref name="owner"/>, found by
        /// name (write it with nameof, which compiles on both editions), on Steam and Game Pass. The handler takes the game's
        /// parameters, except that it may take System.Guid where the game passes its Guid, and object (or a base type) for any
        /// parameter. A result the handler returns is ignored when the game's delegate returns nothing; when the game's delegate
        /// returns something and the handler doesn't, the game gets the default. It runs guarded: an exception is logged once
        /// for <paramref name="mod"/> and never reaches the game, so the game's other handlers still run. Dispose the returned
        /// hook to remove the handler (on Game Pass a plain -= removes nothing). Never throws: when the owner is null, the member
        /// is missing on this game version, the handler doesn't fit it, or the owner can't hold it safely, the hook is off
        /// (<see cref="ModHook.Active"/> false, <see cref="ModHook.Error"/> says why) and one line is logged.
        /// </summary>
        /// <example><code>
        /// var hook = ModInterop.Hook(this, pc, nameof(PlayerController.onPersistentDataLoaded),
        ///     (PlayerController p, SavePlayerPersistentData d) => Loaded(p));
        /// ...
        /// hook.Dispose();
        /// </code></example>
        public static ModHook Hook(PluginBase mod, object owner, string member, Delegate handler)
            => HookSites.Hook(mod, owner, null, member, handler);

        /// <summary>As the instance overload, for a static event or static field of <paramref name="type"/>.</summary>
        public static ModHook Hook(PluginBase mod, Type type, string member, Delegate handler)
            => HookSites.Hook(mod, null, type, member, handler);

        /// <summary>
        /// Adds a listener to a UnityEvent (a button's onClick, a game UnityEvent&lt;T&gt;), on both editions. Same rules as the
        /// other overloads: guarded, removed by Dispose, never throws.
        /// </summary>
        public static ModHook Hook(PluginBase mod, UnityEngine.Events.UnityEventBase unityEvent, Delegate handler)
            => HookSites.HookUnityEvent(mod, unityEvent, handler);

        // ------------------------------------------------------------------ the mod's own components

        /// <summary>
        /// Adds the mod's own component T to <paramref name="go"/>, on both editions. Game Pass: T is registered with IL2CPP
        /// first, once, with its mod-made base classes. T needs no (IntPtr) constructor. Steam: go.AddComponent&lt;T&gt;().
        /// If T derives from a game class, on Game Pass that class's own field initialisers and constructor don't run on the new
        /// object (its fields start as null or 0); set what you need in Awake. Null when <paramref name="go"/> is null or T can't
        /// be registered (logged once). Main thread only.
        /// </summary>
        public static T AddComponent<T>(GameObject go) where T : Component => GameComponents.Add<T>(go);

        /// <summary>
        /// As <see cref="AddComponent{T}(GameObject)"/>, for a type known at run time (the mod's own, or a game type found by
        /// name). Null when either argument is null, the type isn't a component, or it can't be registered (logged once).
        /// </summary>
        public static Component AddComponent(GameObject go, Type type) => GameComponents.Add(go, type);

        /// <summary>
        /// Registers the mod's component type with IL2CPP ahead of use: before Unity can create one without AddComponent (a
        /// prefab you build carrying it), or to declare the game and Unity interfaces it implements, which Game Pass has to be
        /// told (<paramref name="interfaces"/>; IEventSystemHandler is added for them, which ExecuteEvents needs). The first
        /// registration of a type counts: interfaces given later are ignored. True once registered, always true on Steam.
        /// Logs once and returns false when registration fails; AddComponent then returns null.
        /// </summary>
        public static bool Register<T>(params Type[] interfaces) where T : Component => GameComponents.Register(typeof(T), interfaces);

        // ------------------------------------------------------------------ game methods with nullable and other edition-specific parameters

        /// <summary>
        /// A game method by name, declared on <paramref name="type"/> or a base type, static or instance, any visibility.
        /// <paramref name="parameters"/> are its leading parameter types written as on Steam (typeof(Vector3?),
        /// typeof(Action&lt;HawkNetworkBehaviour&gt;), typeof(Guid), typeof(PromptButtonAction[]), typeof(object)); on Game Pass they're
        /// matched to the interop's types. Parameters after them must be optional, so a game build that added a trailing
        /// optional parameter still matches; when several overloads fit, the shortest wins (logged once). With no types, the
        /// name must be unique. Null, with one log line, when this game version has no such method (feature off, as everywhere in
        /// the toolkit). Never throws.
        /// </summary>
        public static MethodInfo Method(Type type, string name, params Type[] parameters) => GameMethods.Lookup(type, name, parameters);

        /// <summary>
        /// Calls a game method with .NET arguments, on both editions: nullable values (null, or the value), .NET delegates for
        /// the game's delegate parameters, System.Guid for the game's Guid, strings, arrays of the game's element type,
        /// System.Type, numbers that widen (an int for a float), and the game's own objects. Trailing optional parameters left
        /// out take their defaults. <paramref name="instance"/> is null for a static method. A nullable result comes back as
        /// null or the value, the game's Guid as System.Guid. When <paramref name="method"/> is null (<see cref="Method"/> found
        /// nothing), does nothing and returns null. Throws <see cref="ArgumentException"/> when an argument can't be converted or
        /// is missing, or the method needs an instance (a bug in the mod, the same on every build); the game method's own
        /// exception comes back as from a direct call. A delegate passed here isn't guarded: it behaves as one passed directly.
        /// ref and out parameters aren't supported. To pass a single null argument, write <c>(object)null</c>.
        /// </summary>
        public static object Call(MethodInfo method, object instance, params object[] args)
            => method == null ? null : GameInvoke.Call(method, instance, args ?? new object[0]);

        // ------------------------------------------------------------------ assets, casts, collections

        /// <summary>
        /// Keeps a game asset you hold only in C# (a prefab to copy later, a sprite, a font) loaded. Game Pass: Unity can't see
        /// .NET references, so the asset unload on every scene load frees it, and a later use throws or crashes; this marks it
        /// DontUnloadUnusedAsset (and a component's GameObject). DontDestroyOnLoad doesn't protect a sprite or texture. Steam:
        /// Unity sees the reference, nothing to do. The asset stays loaded for the rest of the session. Returns the asset.
        /// </summary>
        public static T Keep<T>(T asset) where T : UnityEngine.Object => GameAssets.Keep(asset);

        /// <summary>
        /// The object as T (a game class, a Unity type, a game interface, or the mod's own component), or null when it isn't
        /// one. Steam: <c>o as T</c>. Game Pass: checks the IL2CPP class, so it also works on a value typed as a base class or on
        /// an interface wrapper. Never throws.
        /// </summary>
        public static T As<T>(object o) where T : class => GameCasts.As<T>(o);

        /// <summary>
        /// A copy of a game collection's items: a List, an array, a HashSet, a Queue, as the game keeps it; empty for null.
        /// Game Pass reads the IL2CPP collection; its Guids come back as System.Guid when T is Guid. An item that isn't a T comes
        /// back as null (or default), so the count and the order are the game's.
        /// </summary>
        public static IReadOnlyList<T> Items<T>(object gameCollection) => GameCollections.Items<T>(gameCollection);

        /// <summary>
        /// The components on <paramref name="go"/> and its children that are, derive from, or implement <paramref name="type"/>
        /// (a game interface works on both editions). Inactive children are included when asked. Empty for a null object or
        /// type. Never throws.
        /// </summary>
        public static IReadOnlyList<Component> Components(GameObject go, Type type, bool includeInactive = false)
            => GameCollections.Components(go, type, includeInactive);
    }
}
