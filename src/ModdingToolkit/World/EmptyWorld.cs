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

        /// <summary>Takes everybody from the empty world to the island. As <see cref="Go"/>.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModWorldTrip Leave(PluginBase mod) => EmptyWorld.Go(mod, true);
    }

    /// <summary>The toolkit's side of <see cref="ModEmptyWorld"/>.</summary>
    internal static class EmptyWorld
    {
        private static PluginBase toolkit;
        private static bool calls, named, pending, menuWarned;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            toolkit = plugin;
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
                        else EmptyWorldGame.Load();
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
