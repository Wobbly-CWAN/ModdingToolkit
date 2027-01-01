using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// A mod's offer of start places in the empty world, from <see cref="ModEmptyWorld.OfferStart"/>. Dispose it to take the
    /// offer back. May still change.
    /// </summary>
    public sealed class ModStartPlaces : IDisposable
    {
        internal readonly PluginBase Mod;
        internal readonly Func<ModPlayer, ModPlayerPlace?> Place;
        private bool disposed;

        internal ModStartPlaces(PluginBase mod, Func<ModPlayer, ModPlayerPlace?> place, string error)
        {
            Mod = mod;
            Place = place;
            Error = error;
        }

        /// <summary>The offer counts: it could be made and isn't disposed.</summary>
        public bool Active => !disposed && Error == null;

        /// <summary>Why the offer couldn't be made, for the log. Null when it could.</summary>
        public string Error { get; }

        /// <summary>
        /// A height in metres: a player lower than this comes back at this offer's place, with a new character. For floors high
        /// up, where a fall would otherwise leave them knocked out for minutes. Null (the default): off. The host looks four
        /// times a second, also at players in vehicles, and leaves a player it has brought back alone for 5 seconds. The place
        /// has to be at least 1 m above this, otherwise nobody is brought back. Of several offers, the highest value counts, and
        /// its mod's place is used: when that gives none, nothing happens.
        /// </summary>
        public float? Below { get; set; }

        /// <summary>
        /// Takes the offer back. Calling it again does nothing. Main thread only. On Game Pass a mod that can be unloaded calls it
        /// in its Unload.
        /// </summary>
        public void Dispose()
        {
            disposed = true;
            StartFeature.Remove(this);
        }
    }

    /// <summary>
    /// Behind <see cref="ModEmptyWorld.OfferStart"/>: the postfix on the game's choice of a spawn place (arrival, a player who
    /// joins and a death all ask it), and bringing back who fell below a height.
    /// </summary>
    internal static class StartFeature
    {
        private const string Log = "[empty world] ";
        private const float Every = 0.25f;

        private static readonly StartRules.Book<ModStartPlaces> Offers = new StartRules.Book<ModStartPlaces>();
        private static readonly Dictionary<uint, PlayerCharacterSpawnPoint> Points = new Dictionary<uint, PlayerCharacterSpawnPoint>();
        private static readonly Dictionary<uint, float> Rest = new Dictionary<uint, float>();
        private static readonly HashSet<string> Told = new HashSet<string>();
        private static PluginBase toolkit;
        private static PatchGroup group;
        private static float next;

        internal static void Init(PluginBase plugin)
        {
            toolkit = plugin;
            WorldEvents.UnloadingHandlers += _ => Forget();
        }

        internal static ModStartPlaces Offer(PluginBase mod, Func<ModPlayer, ModPlayerPlace?> place)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (place == null) throw new ArgumentNullException(nameof(place));
            string error = null;
            if (!NetFeature.OnMain) error = "Start places can only be offered from the main thread.";
            else if (!EmptyWorld.Supported) error = "This game version has no empty world.";
            else
            {
                if (group == null)
                    group = ModPatches.Group(toolkit, "empty world start places", g =>
                        g.Patch(g.Method(typeof(ModdableGamemode), "GetPlayerSpawnPoint", typeof(PlayerController)),
                            postfix: new HarmonyMethod(typeof(StartFeature), nameof(Postfix))));
                if (!group.Active) error = group.Error ?? "The game's choice of a start place can't be changed.";
            }
            var offer = new ModStartPlaces(mod, place, error);
            if (error == null) Offers.Add(offer);
            else ModdingToolkitPlugin.LogSource?.LogWarning(Log + Callbacks.Name(mod) + "'s start places are off: " + error);
            return offer;
        }

        internal static void Remove(ModStartPlaces offer) => Offers.Remove(offer);

        // An unloaded mod's offer would go on answering, and its Respawn would fail every time.
        private static void DropUnloaded()
        {
            foreach (var offer in Offers.All())
            {
                if (!((object)offer.Mod is UnityEngine.Object u) || u) continue;
                offer.Dispose();
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + "a mod that offered start places is gone: its offer is dropped");
            }
        }

        // A throw here would mean the player never comes: everything is inside the try, and __result is set last.
        private static void Postfix(PlayerController __0, ref PlayerCharacterSpawnPoint __result)
        {
            try
            {
                // Arriving, not the announced kind: the first spawns come while the world is still loading.
                DropUnloaded();
                if (Offers.Count == 0 || !NetFeature.IsAuthority() || __0 == null || !EmptyWorld.Arriving()) return;
                var player = Players.For(__0);
                if (player == null) return;
                if (!StartRules.First<ModStartPlaces, ModPlayerPlace>(Offers.All(), o => Ask(o, player), Threw, out var who, out var at)) return;
                var point = Point(player.NetworkId, at);
                if (point == null) return;
                __result = point;
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + ") starts at " + Callbacks.Name(who.Mod) + "'s " + at.Position.ToString("F1"));
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("start:postfix", Log + "the game's own start place stays (logged once): " + e); }
        }

        // The mod's answer; null too when it isn't a number. A throw is the caller's.
        private static ModPlayerPlace? Ask(ModStartPlaces offer, ModPlayer player)
        {
            var answer = offer.Place(player);
            return answer is ModPlayerPlace at && Finite(at.Position.x) && Finite(at.Position.y) && Finite(at.Position.z) && Finite(at.Yaw)
                ? answer : null;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static void Threw(ModStartPlaces offer, Exception e)
        {
            if (Told.Add("threw " + Callbacks.Name(offer.Mod)))
                ModdingToolkitPlugin.LogSource?.LogError(Log + Callbacks.Name(offer.Mod) + "'s start place failed (logged once): " + e);
        }

        // Kept until the world unloads: the game calls for it again after the spawn.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerCharacterSpawnPoint Point(uint player, ModPlayerPlace at)
        {
            var turned = Quaternion.Euler(0f, at.Yaw, 0f);
            if (Points.TryGetValue(player, out var point) && point != null)
            {
                point.gameObject.transform.SetPositionAndRotation(at.Position, turned);
                return point;
            }
            point = SpawnPoints.Make("ModStartPlace", at.Position, turned);
            if (point != null) Points[player] = point;
            return point;
        }

        // ------------------------------------------------------------------ below a height

        internal static void Tick()
        {
            if (Offers.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            if (now < next) return;
            next = now + Every;
            try { BringBack(now); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("start:below", Log + "bringing back who fell failed (logged once): " + e); }
        }

        private static void BringBack(float now)
        {
            if (WorldEvents.Current != WorldKind.Empty || WorldEvents.Loading || !Net.InSession || !Net.IsAuthority) return;
            DropUnloaded();
            var offers = Offers.All();
            int highest = StartRules.Highest(offers.Select(o => o.Below).ToArray());
            if (highest < 0) return;
            var offer = offers[highest];
            float below = offer.Below.Value;
            foreach (var player in Net.Players)
            {
                Rest.TryGetValue(player.NetworkId, out var until);
                if (!StartRules.Fallen(player.IsDead, player.Position?.y, PlayerMoves.Mover(player) != null, below, now, until)) continue;
                Rest[player.NetworkId] = now + StartRules.RestSeconds;
                ModPlayerPlace? answer;
                try { answer = Ask(offer, player); }
                catch (Exception e) { Threw(offer, e); continue; }
                if (!(answer is ModPlayerPlace at))
                {
                    if (Told.Add("none " + Callbacks.Name(offer.Mod)))
                        ModdingToolkitPlugin.LogSource?.LogInfo(Log + Callbacks.Name(offer.Mod) + " gave no place for a player who fell below "
                            + below + " m: they stay where they are (logged once)");
                    continue;
                }
                if (!StartRules.Usable(at.Position.y, below))
                {
                    if (Told.Add("low " + Callbacks.Name(offer.Mod)))
                        ModdingToolkitPlugin.LogSource?.LogWarning(Log + Callbacks.Name(offer.Mod) + "'s start place at height "
                            + at.Position.y.ToString("F1") + " isn't at least 1 m above Below (" + below + " m): nobody is brought back (logged once)");
                    continue;
                }
                var name = player.Name;
                PlayerMoves.Respawn(player, offer.Mod, at.Position, Quaternion.Euler(0f, at.Yaw, 0f), result =>
                {
                    // A trip that started, or a player who left or died on the way, is nothing to warn about.
                    if (result.Status == ModMoveStatus.NotInWorld || result.Status == ModMoveStatus.TargetLeft || result.Status == ModMoveStatus.Dead) return;
                    if (result.Status != ModMoveStatus.Done && Told.Add("failed " + result.Status))
                        ModdingToolkitPlugin.LogSource?.LogWarning(Log + name + " fell and couldn't be brought back: " + result.Reason
                            + " (this kind of failure is logged once)");
                });
            }
        }

        private static void Forget()
        {
            try
            {
                foreach (var point in Points.Values)
                    if (point != null) UnityEngine.Object.Destroy(point.gameObject);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + "cleaning up the start places failed: " + e); }
            Points.Clear();
            Rest.Clear();
        }
    }
}
