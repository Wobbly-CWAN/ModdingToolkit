// Stand-ins for ModRaceMarkers.cs: the little of Unity, the game and the toolkit it uses. RaceMarkerGame notes what is
// asked of the game and answers when a test says so.
global using PluginBase = ModdingToolkit.StubPlugin;

using System;
using System.Collections.Generic;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => default;
        public static Vector3 up => new Vector3(0f, 1f, 0f);
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => new Quaternion(0f, 0f, 0f, 1f);
    }

    internal static class Time
    {
        internal static float realtimeSinceStartup;
    }

    public class Object
    {
        internal bool Destroyed;
        public static implicit operator bool(Object o) => !ReferenceEquals(o, null) && !o.Destroyed;
    }
}

namespace HawkNetworking
{
    /// <summary>A destroyed one is == null, as Unity's objects are.</summary>
    internal sealed class HawkNetworkBehaviour
    {
        internal bool UnityGone;
        public static bool operator ==(HawkNetworkBehaviour a, HawkNetworkBehaviour b) =>
            ReferenceEquals(b, null) ? ReferenceEquals(a, null) || a.UnityGone : ReferenceEquals(a, b);
        public static bool operator !=(HawkNetworkBehaviour a, HawkNetworkBehaviour b) => !(a == b);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
}

namespace ModdingToolkit
{
    public sealed class StubPlugin : UnityEngine.Object
    {
        internal readonly string Name;
        internal StubPlugin(string name) { Name = name; }
    }

    public sealed class ModPlayer
    {
        internal uint NetworkId, ConnectionId;
        internal bool IsLocal = true, IsValid = true;
        internal Vector3? Position;
        internal object GameController;
    }

    internal static class Net
    {
        internal static bool IsAuthority = true;
        internal static readonly List<ModPlayer> LocalPlayers = new List<ModPlayer>(), Guests = new List<ModPlayer>();
        internal static int Reads;

        internal static IReadOnlyList<ModPlayer> Players
        {
            get
            {
                Reads++;
                var all = new List<ModPlayer>(LocalPlayers);
                all.AddRange(Guests);
                return all;
            }
        }
    }

    internal static class WorldEvents
    {
        internal static bool Unloading;
    }

    internal static class ModWorld
    {
        internal static WorldKind Kind;
        internal static bool IsPlayable => KindRules.Playable(Kind);

        /// <summary>A mod's Unloading handler.</summary>
        internal static event Action Closing;

        // In WorldEvents' order: the mods' handlers, then the markers.
        internal static void Unload()
        {
            WorldEvents.Unloading = true;
            try
            {
                Closing?.Invoke();
                Closing = null;
                ModRaceMarkers.EndAllForUnload();
            }
            finally { WorldEvents.Unloading = false; }
        }
    }

    /// <summary>The area check the markers are given.</summary>
    internal static class TestArea
    {
        internal static bool Loaded = true;
        internal static Func<bool> Leaving;

        internal static void Reset()
        {
            Loaded = true;
            Leaving = null;
        }

        internal static string At(Vector3 position) => Loaded && !(Leaving?.Invoke() ?? false) ? "square" : null;
    }

    internal static class RaceMarkerGame
    {
        internal sealed class Spawned
        {
            internal ModRaceMarkerKind Kind;
            internal Vector3 Place;
            internal Quaternion Turn;
            internal Action<HawkNetworkBehaviour> Done;
            internal HawkNetworkBehaviour Made;

            /// <summary>The game's callback, with a new object.</summary>
            internal HawkNetworkBehaviour Answer()
            {
                Made = new HawkNetworkBehaviour();
                Done(Made);
                return Made;
            }
        }

        internal static readonly List<Spawned> Spawns = new List<Spawned>();
        internal static readonly List<(HawkNetworkBehaviour Nb, ModPlayer Player, short[] Nodes)> Messages =
            new List<(HawkNetworkBehaviour, ModPlayer, short[])>();
        internal static readonly List<HawkNetworkBehaviour> Removed = new List<HawkNetworkBehaviour>();
        internal static readonly HashSet<HawkNetworkBehaviour> Started = new HashSet<HawkNetworkBehaviour>();
        internal static bool IsKnown = true, Answers = true, Gives = true, Shows = true;
        internal static bool? Box = true;
        internal static bool MeasureThrows, DestroyThrows;   // once each

        internal static void Reset()
        {
            Spawns.Clear();
            Messages.Clear();
            Removed.Clear();
            Started.Clear();
            IsKnown = Answers = Gives = Shows = true;
            Box = true;
            MeasureThrows = DestroyThrows = false;
        }

        internal static bool Known(ModRaceMarkerKind kind) => IsKnown;
        internal static bool? Measured(ModRaceMarkerKind kind)
        {
            if (!MeasureThrows) return Box;
            MeasureThrows = false;
            throw new InvalidOperationException("the game's fault");
        }

        internal static void Spawn(ModRaceMarkerKind kind, Vector3 place, Quaternion turn, Action<HawkNetworkBehaviour> done)
        {
            var spawned = new Spawned { Kind = kind, Place = place, Turn = turn, Done = done };
            Spawns.Add(spawned);
            if (!Answers) return;
            if (Gives) spawned.Answer();
            else done(null);
        }

        internal static bool Alive(HawkNetworkBehaviour nb) => nb != null && !Removed.Contains(nb);

        /// <summary>The game destroyed it.</summary>
        internal static void Kill(HawkNetworkBehaviour nb) => nb.UnityGone = true;
        internal static bool JobStarted(HawkNetworkBehaviour nb) => Started.Contains(nb);

        internal static void Destroy(HawkNetworkBehaviour nb)
        {
            if (DestroyThrows)
            {
                DestroyThrows = false;
                throw new InvalidOperationException("another mod's listener");
            }
            if (nb != null) Removed.Add(nb);
        }

        internal static bool Show(HawkNetworkBehaviour nb, ModPlayer player, short[] nodes)
        {
            Messages.Add((nb, player, nodes));
            return Shows;
        }
    }
}
