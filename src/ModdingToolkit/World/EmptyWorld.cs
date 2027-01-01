using System;
using System.Collections;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's empty sandbox scene, a big lawn made for its arcade sandbox (<see cref="WorldKind.Empty"/>): the host takes
    /// everybody there from the island and back. Players without mods come along. No money or achievements are given there and
    /// per-world settings and files aren't written. The game goes on saving as it does anywhere. May still change.
    /// </summary>
    public static class ModEmptyWorld
    {
        /// <summary>
        /// This game version names the scene and has the calls used for it. False for a moment after the game starts, while its
        /// data loads. Main thread.
        /// </summary>
        public static bool Available => EmptyWorld.Available;

        /// <summary>
        /// Takes everybody from the island to the empty world. Host or alone. The load starts one frame later, so it can be
        /// called from a <see cref="ModWorld.Loaded"/> handler. Never throws for a trip that can't start now: see
        /// <see cref="ModWorldTrip.Status"/>. Main thread.
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModWorldTrip Go(PluginBase mod) => EmptyWorld.Go(mod, false);

        /// <summary>
        /// Takes everybody from the empty world to the island. As <see cref="Go"/>. After a trip made with <see cref="Go"/>,
        /// players start on the island where they left it from, on foot, friends without mods too. Who left from a vehicle or
        /// from the air stands on the ground below, and who left from a floor built by a mod on the ground under it; higher
        /// than 100 m above the ground, they start at the game's own place. So does who joined there, who left dead, swimming
        /// in deep water, over deep water, in a cutscene, in a race or inside a house, a cave or a sewer, and everybody whose
        /// place isn't free. A mod that wants another place teleports after <see cref="ModWorld.Loaded"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModWorldTrip Leave(PluginBase mod) => EmptyWorld.Go(mod, true);

        /// <summary>
        /// Where this player's feet were when they left the island with <see cref="Go"/>, and the way they looked. On a floor
        /// built by a mod that is the floor's height. Nothing may be standing there now: move a player there only when your own
        /// floor is right under the place, otherwise leave them where they are. Null: on a PC that isn't the host, for a player
        /// who joined or joined again in the empty world, for one who left dead, swimming in deep water, in a cutscene or in a
        /// race, and for one who left inside a house, a cave or a sewer. Kept until the next trip starts or the island they came
        /// back to is unloaded; never written to a file. Main thread: null from any other.
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="player"/> is null.</exception>
        public static ModPlayerPlace? LeftFrom(ModPlayer player) => ReturnFeature.LeftFrom(player);

        /// <summary>
        /// Says where players start in the empty world: on arrival, when they join or join again, and when they come back after
        /// a death or with <see cref="ModPlayer.Respawn(PluginBase, System.Action{ModMoveResult})"/>. With
        /// <see cref="ModStartPlaces.Below"/> also after a fall. It counts on the host, for every player, friends without mods
        /// too. The offer stays over trips until disposed.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <paramref name="place"/> runs on the host's main thread and may be asked more than once for one arrival, so it
        /// shouldn't change anything. Null, a throw (logged once) or a position that isn't a number leaves the game's own place.
        /// The position is checked by nobody but the mod: it must be on a floor and clear of walls and water.
        /// </para>
        /// <para>
        /// On arrival it's asked early, before <see cref="ModWorld.Loaded"/>: <see cref="ModWorld.Kind"/> is still None, the
        /// player has no character or position yet, their name can be empty, and nothing the mod builds after Loaded is there.
        /// A player who starts on a floor that comes later falls; <see cref="ModStartPlaces.Below"/>, or a Respawn after
        /// building, brings them up.
        /// </para>
        /// <para>
        /// Of several offers the first answer wins, in the order the offers were made, as with
        /// <see cref="ModPlayerRespawns.Offer"/>: a mod that has nothing to say for a player returns null, and the next one is
        /// asked. A game mode that shares the world with a map should therefore give no answer while it isn't running.
        /// With friends too: a map that offered first wins over a mode that offers later, so a mode offers in Awake and returns
        /// null until it runs.
        /// <see cref="ModPlayerRespawns.Offer"/> isn't asked in the empty world.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> or <paramref name="place"/> is null.</exception>
        public static ModStartPlaces OfferStart(PluginBase mod, Func<ModPlayer, ModPlayerPlace?> place) => StartFeature.Offer(mod, place);
    }

    /// <summary>The toolkit's side of <see cref="ModEmptyWorld"/>.</summary>
    internal static class EmptyWorld
    {
        private static PluginBase toolkit;
        private static bool calls, named, pending, menuWarned;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            toolkit = plugin;
            StartFeature.Init(plugin);
            ReturnFeature.Init(plugin);
            try { EmptyWorldGame.Check(); calls = true; }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogInfo("[empty world] not on this game version (" + e.GetType().Name + ": " + e.Message + ")");
                return;
            }
            plugin.StartCoroutine(Pump());
        }

        /// <summary>The loaded scene is the empty world, on any PC, also while it loads. False when that can't be read.</summary>
        internal static bool IsHere()
        {
            try { return EmptyWorldGame.IsHere(); }
            catch { return false; }
        }

        /// <summary>
        /// Nothing done here may reach the real world: the scene is the empty world and it isn't the arcade's own sandbox
        /// game, which uses the same scene and behaves as any arcade game. True when the arcade mode can't be read.
        /// </summary>
        internal static bool Protected()
        {
            if (!IsHere()) return false;
            try { return KindRules.Protects(EmptyWorldGame.Mode()); }
            catch { return true; }
        }

        /// <summary>
        /// As <see cref="Protected"/>, but of the scene that is coming while one loads. For the first spawns: they come before
        /// the game names the new scene as the active one.
        /// </summary>
        internal static bool Arriving()
        {
            var coming = WorldEvents.Coming;
            if (coming == null) return Protected();
            if (!string.Equals(coming, EmptyWorldGame.Address, StringComparison.Ordinal)) return false;
            try { return KindRules.Protects(EmptyWorldGame.Mode()); }
            catch { return true; }
        }

        /// <summary>This game has the calls and isn't switched off. Unlike <see cref="Available"/>, known from the start.</summary>
        internal static bool Supported => calls && EmptyWorldRules.AllowedOn(GameInfo.Version);

        internal static bool Available
        {
            get
            {
                if (!calls || !WorldEvents.Ready || !EmptyWorldRules.AllowedOn(GameInfo.Version)) return false;
                // A yes is kept; a no is asked again, since the game's data loads late.
                if (!named)
                {
                    try { named = EmptyWorldGame.SceneNamed(); }
                    catch (Exception e) { Error("reading the game's scene list failed", e); }
                }
                return named;
            }
        }

        private static bool Busy() => pending || WorldEvents.Loading || EmptyWorldGame.ScenesLoading();

        private static ModWorldTripStatus Now(bool leaving)
        {
            bool host = Net.IsAuthority;
            return leaving
                ? EmptyWorldRules.Leave(WorldEvents.Current, host, Busy())
                : EmptyWorldRules.Go(Available, host, Busy(), WorldEvents.Current, EmptyWorldGame.NoArcade());
        }

        internal static ModWorldTrip Go(PluginBase mod, bool leaving)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var status = ModWorldTripStatus.Failed;
            try
            {
                if (!NetFeature.OnMain) ModdingToolkitPlugin.LogSource?.LogWarning($"[empty world] {Callbacks.Name(mod)} asked for a trip off the main thread");
                else if (!leaving && !Available) status = ModWorldTripStatus.Unavailable;   // nothing else is read on such a game
                else status = Now(leaving);
                if (status == ModWorldTripStatus.Started)
                {
                    toolkit.StartCoroutine(NextFrame(Callbacks.Name(mod), leaving));
                    pending = true;
                }
            }
            catch (Exception e) { Error("the trip couldn't start", e); status = ModWorldTripStatus.Failed; }
            return EmptyWorldRules.Answer(status, leaving);
        }

        // A load started inside a Loaded handler would get its Unloading after the game's save (ModWorld.Unloading), so it
        // waits one frame, and everything is asked again. A map square that started streaming meanwhile is no loading screen:
        // it's waited out for up to 10 s.
        private static IEnumerator NextFrame(string who, bool leaving)
        {
            float until = -1f;
            while (true)
            {
                yield return null;
                pending = false;
                if (until < 0f) until = Time.realtimeSinceStartup + 10f;
                try
                {
                    var status = Now(leaving);
                    if (status == ModWorldTripStatus.Loading && !WorldEvents.Loading && Time.realtimeSinceStartup < until)
                    {
                        pending = true;
                        continue;
                    }
                    if (status != ModWorldTripStatus.Started)
                        ModdingToolkitPlugin.LogSource?.LogWarning($"[empty world] {who}'s trip was dropped: {EmptyWorldRules.Answer(status, leaving).Reason}");
                    else
                    {
                        ModdingToolkitPlugin.LogSource?.LogInfo($"[empty world] {who}: " + (leaving ? "back to the island" : "to the empty world"));
                        if (leaving) EmptyWorldGame.LoadIsland();
                        else
                        {
                            ReturnFeature.Take();
                            EmptyWorldGame.Load();
                        }
                    }
                }
                catch (Exception e) { Error("the world couldn't be loaded", e); }
                yield break;
            }
        }

        // Every second, not once per player: the menu is on again after a player rejoins.
        private static IEnumerator Pump()
        {
            while (true)
            {
                yield return new WaitForSecondsRealtime(1f);
                try
                {
                    ReturnFeature.Tick();
                    if (WorldEvents.Current == WorldKind.Empty && Net.IsAuthority) EmptyWorldGame.SandboxMenuOff();
                }
                catch (Exception e)
                {
                    if (!menuWarned) Error("switching the sandbox's menu off failed (later failures aren't logged)", e);
                    menuWarned = true;
                }
            }
        }

        private static void Error(string what, Exception e) => ModdingToolkitPlugin.LogSource?.LogError("[empty world] " + what + ": " + e);
    }
}
