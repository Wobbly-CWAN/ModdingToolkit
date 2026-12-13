using System;
using System.Collections;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// The game-touching part of <see cref="ModWorld"/>. Hooks HawkSceneManager's pre-load and loaded delegates (public
    /// static fields on 0.9.6.5 to 1.2): the pre-load fires for every Single load, arcade games included, before the old
    /// scene goes. Loaded is announced from a per-frame check once the new scene and, on the island, its extra scenes are in.
    /// If the hooks are missing, the check alone drives both events from the live scene (later, but never wrong).
    /// </summary>
    internal static class WorldEvents
    {
        internal static bool Ready { get; private set; }
        internal static WorldKind Current { get; private set; }
        internal static bool Freemode { get; private set; }
        internal static Action<WorldKind> LoadedHandlers, UnloadingHandlers;

        // awaitHawk: this load began with the game's pre-load, so Loaded waits for its Single scene to finish.
        private static bool hooked, loading = true, awaitHawk, updateFailed;
        private static float loadStartedAt, singleLoadedAt = -1f, nextLiveCheck, nextFreemodeCheck;

        private const float IslandGrace = 2f, LoadGiveUp = 30f, UnhookedSettle = 1f;

        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[world] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            _ = ReadKind();   // throws on a game without the types it reads: the feature stays off
            try { Hook(); hooked = true; }
            catch (Exception e) { Warn("scene events unavailable (" + e.GetType().Name + ": " + e.Message + "); world changes are seen up to a second late"); }
            loadStartedAt = Time.realtimeSinceStartup;
            Ready = true;
            plugin.StartCoroutine(Pump());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Hook()
        {
            HawkSceneManager.onPreLoadActiveScene += OnPreLoad;
            HawkSceneManager.onSceneLoaded += OnHawkSceneLoaded;
        }

        private static void OnPreLoad(LoadUnloadSceneData data)
        {
            try { BeginUnload(); awaitHawk = hooked; }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] pre-load handling failed: " + e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnHawkSceneLoaded(LoadUnloadSceneData data)
        {
            try { if (data != null && data.loadMode == LoadSceneMode.Single) singleLoadedAt = Time.realtimeSinceStartup; }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] scene-loaded handling failed: " + e); }
        }

        /// <summary>Announces the end of the current world (once) and starts waiting for the next.</summary>
        private static void BeginUnload()
        {
            var was = Current;
            loading = true; loadStartedAt = Time.realtimeSinceStartup; singleLoadedAt = -1f;
            if (was == WorldKind.None) return;
            Current = WorldKind.None;
            Freemode = false;
            Raise(UnloadingHandlers, was, "ModWorld.Unloading");
            ModScope.EndAllForUnload();
            Here.Check();
        }

        private static IEnumerator Pump()
        {
            while (true)
            {
                yield return null;
                bool failed = false;
                try { Step(); }
                catch (Exception e) { if (!updateFailed) ModdingToolkitPlugin.LogSource?.LogError("[world] update failed (later failures aren't logged): " + e); updateFailed = failed = true; }
                if (failed) yield return new WaitForSecondsRealtime(1f);
            }
        }

        private static void Step()
        {
            float now = Time.realtimeSinceStartup;
            if (loading) TryAnnounce(now);
            else if (now >= nextLiveCheck)
            {
                // A change the pre-load hook didn't see (no hook on this build, or a load path that skips it).
                nextLiveCheck = now + 0.5f;
                var live = ReadKind();
                if (live != Current) { BeginUnload(); awaitHawk = false; }
            }
            if (now >= nextFreemodeCheck)
            {
                nextFreemodeCheck = now + 1f;
                Freemode = Current != WorldKind.None && ReadFreemode();
            }
            Here.Tick(now);
        }

        private static void TryAnnounce(float now)
        {
            if (singleLoadedAt < 0f)
            {
                // Waiting for the Single scene the pre-load announced. Otherwise (no hooks on this build, the boot before the
                // first load, or a change the live check caught without a scene load) take the live scene once it settles.
                if (awaitHawk && now - loadStartedAt < LoadGiveUp) return;
                if (now - loadStartedAt < UnhookedSettle || !SafeFinishedLoading()) return;
                singleLoadedAt = now;
            }
            var kind = ReadKind();
            if (kind == WorldKind.None)
            {
                if (now - singleLoadedAt > LoadGiveUp) { singleLoadedAt = -1f; loadStartedAt = now; awaitHawk = false; }   // read the live scene from now on
                return;
            }
            // The island's extra scenes (City, Docks, Farm, ... 18 on 1.2) are queued together on WorldManager's first Update, so
            // the scene queue can be empty for a moment before they're even requested. Wait for the queue to drain with Docks
            // in (or, on a build without Docks, after a grace period).
            if (kind == WorldKind.Island
                && !(SafeFinishedLoading() && (DocksLoaded() || now - singleLoadedAt >= IslandGrace))
                && now - singleLoadedAt < LoadGiveUp) return;
            loading = false; awaitHawk = false;
            Current = kind;
            nextLiveCheck = now + 0.5f;
            Freemode = ReadFreemode();
            nextFreemodeCheck = now + 1f;
            Raise(LoadedHandlers, kind, "ModWorld.Loaded");
            Here.Check();
        }

        private static void Raise(Action<WorldKind> handlers, WorldKind kind, string what)
        {
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<WorldKind>)d)(kind); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{Owner(d)}] {what} handler failed: {e}"); }
            }
        }

        private static string Owner(Delegate d)
        {
            try { return d.Method.DeclaringType?.Assembly.GetName().Name ?? "?"; } catch { return "?"; }
        }

        // ---- game reads, each its own method so a missing member fails only that call ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static WorldKind ReadKind()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (!gi) return WorldKind.None;
            var scene = gi.GetActiveLoadScene();
            var arcade = UnitySingleton<ArcadeInstance>.GetRawInstance();
            var lobby = arcade ? arcade.GetLobbyInstance() : null;
            bool arcadeGame = lobby && lobby.GetArcadeMode() != ArcadeMode.None;
            switch ((int)scene)
            {
                case (int)LoadScene.MainMenu: return WorldKind.MainMenu;
                case (int)LoadScene.Arcade_Lobby: return WorldKind.ArcadeLobby;
                case (int)LoadScene.Invaild: return arcadeGame ? WorldKind.Arcade : WorldKind.None;   // arcade games map to Invaild
                case (int)LoadScene.WobblyIsland: return arcadeGame ? WorldKind.Arcade : WorldKind.Island;
                case 10: return arcadeGame ? WorldKind.Arcade : WorldKind.Space;   // LoadScene.Space; 0.9.6.5 has no Space
                default: return arcadeGame ? WorldKind.Arcade : WorldKind.Other;
            }
        }

        private static bool ReadFreemode()
        {
            try { return ReadFreemodeRaw(); } catch { return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadFreemodeRaw()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            return gi && gi.GetGamemode() is FreemodeGamemode;
        }

        private static bool SafeFinishedLoading()
        {
            if (!hooked) return true;
            try { return FinishedLoading(); } catch { return true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FinishedLoading() => HawkSceneManager.HasFinishedAllSceneAsyncLoading();

        private static bool DocksLoaded()
        {
            var s = SceneManager.GetSceneByName("WobblyIsland_Docks");
            return s.IsValid() && s.isLoaded;
        }

        internal static int SafeSlot()
        {
            try { return GameWorld.ActiveSlot(); } catch { return 0; }
        }
    }
}
