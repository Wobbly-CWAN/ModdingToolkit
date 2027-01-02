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
        /// <summary>
        /// The address of the scene a Single load is bringing, from the game's pre-load until that scene is in. Null otherwise,
        /// and without the hooks. The game names the new scene as the active one only after its objects have started.
        /// </summary>
        internal static string Coming { get; private set; }
        /// <summary>Between a world's end and the next world's Loaded.</summary>
        internal static bool Loading => loading;
        /// <summary>BeginUnload is running: Unloading handlers and scope undos, with Kind still the old world.</summary>
        internal static bool Unloading => unloadingNow;
        internal static bool Freemode { get; private set; }
        internal static Action<WorldKind> LoadedHandlers, UnloadingHandlers;
        /// <summary>Goes up by one at every Loaded and Unloading: a key for anything cached per world.</summary>
        internal static int LoadCount { get; private set; }

        // awaitHawk: this load began with the game's pre-load, so Loaded waits for its Single scene to finish.
        private static bool hooked, loading = true, awaitHawk, updateFailed;
        // dispatchDepth: inside a Loaded or ActiveHereChanged dispatch. A scene load a handler starts there fires the game's
        // pre-load synchronously; its Unloading waits (pendingUnload) until the dispatch ends, so every subscriber sees
        // Loaded before Unloading. unloadingNow: BeginUnload is running (it raises Unloading while Current is still the old world).
        private static int dispatchDepth;
        private static bool pendingUnload, unloadingNow;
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
            // Closing the window from a world (Alt+F4) loads no scene; end the world before objects go, so scope undos run
            // before the game's own save in SaveGameManager.OnDestroy. Per-world settings flush after it (it skips its own quit
            // flush while this feature is on), so values Unloading handlers and undos write still reach the file.
            Application.quitting += GameDelegate.Of<GameAction>((Action)OnQuit);
            plugin.StartCoroutine(Pump());
        }

        private static void OnQuit()
        {
            // First: the unload below writes and waits for the stores' files.
            try { ModWorldStore.QuitBegins(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] starting the stores' quit limit failed: " + e); }
            try
            {
                AchievementsFeature.QuitStarted();
                BeginUnload();
                ModScope.EndAllForUnload();   // also the scopes begun during a loading screen, when there was no world to end
                EndClaims();
                MapFeature.EndAllForUnload(); MapEntries.EndAllForUnload();
                EndMarkers();
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] quit handling failed: " + e); }
            finally
            {
                try { WorldFeature.QuitFlush(); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] writing world values at quit failed: " + e); }
            }
        }

        // After the mods' Unloading handlers and scopes too: a handler still finds its markers.
        private static void EndMarkers()
        {
            try { ModRaceMarkers.EndAllForUnload(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[race markers] unload: " + e); }
        }

        // After the mods' Unloading handlers and scopes: claims tied to a scope have closed through it by now.
        private static void EndClaims()
        {
            try { PhysicsFeature.EndAllForUnload(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[physics] unload: " + e); }
            try { VehicleIndex.EndAllForUnload(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[pipeline] unload: " + e); }
        }

        /// <summary>Marks a dispatch of Loaded or ActiveHereChanged; an unload asked for inside it runs when the outermost ends.</summary>
        internal static void EnterDispatch() => dispatchDepth++;

        internal static void ExitDispatch()
        {
            if (--dispatchDepth > 0 || !pendingUnload) return;
            pendingUnload = false;
            BeginUnload();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Hook()
        {
            HawkSceneManager.onPreLoadActiveScene += GameDelegate.Of<HawkSceneManager.LoadSceneDataDelegate>((Action<LoadUnloadSceneData>)OnPreLoad);
            HawkSceneManager.onSceneLoaded += GameDelegate.Of<HawkSceneManager.LoadSceneDataDelegate>((Action<LoadUnloadSceneData>)OnHawkSceneLoaded);
        }

        private static void OnPreLoad(LoadUnloadSceneData data)
        {
            try
            {
                AchievementsFeature.LoadStarted();
                // Before the unload: a handler may look.
                if (data != null && data.loadMode == LoadSceneMode.Single)
                {
                    Coming = ComingPath(data);
                    ReturnFeature.Loading(Coming);
                }
                if (dispatchDepth > 0) pendingUnload = true; else BeginUnload();
                awaitHawk = hooked;
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] pre-load handling failed: " + e); }
        }

        private static string ComingPath(LoadUnloadSceneData data)
        {
            try { return PathOf(data); }
            catch (Exception e) { Warn("the coming scene can't be named: " + e.Message); return null; }
        }

        // Its own method: a game without GetPathRaw fails only here.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string PathOf(LoadUnloadSceneData data) => data.GetPathRaw();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnHawkSceneLoaded(LoadUnloadSceneData data)
        {
            try
            {
                if (data != null && data.loadMode == LoadSceneMode.Single)
                {
                    singleLoadedAt = Time.realtimeSinceStartup;
                    Coming = null;
                    AchievementsFeature.LoadFinished();
                    ReturnFeature.SceneIn();
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] scene-loaded handling failed: " + e); }
        }

        /// <summary>
        /// Announces the end of the current world (once) and starts waiting for the next. Unloading handlers and scope undos
        /// still see the old world (Kind, IsFreeRoam, ActiveHere); Kind reads None from the ActiveHereChanged(false) after them.
        /// </summary>
        private static void BeginUnload()
        {
            if (unloadingNow) return;   // a load started from an Unloading handler or an undo
            loading = true; loadStartedAt = Time.realtimeSinceStartup; singleLoadedAt = -1f;
            var was = Current;
            if (was == WorldKind.None)
            {
                // A load that broke off before Loaded, in the empty world: no handlers heard of that world.
                if (EmptyWorld.Protected() || HasMemory()) DropMemory();
                return;
            }
            unloadingNow = true;
            try
            {
                LoadCount++;
                Raise(UnloadingHandlers, was, "ModWorld.Unloading");
                ModScope.EndAllForUnload();
                EndClaims();
                MapFeature.EndAllForUnload(); MapEntries.EndAllForUnload();
                EndMarkers();
                ModWorldStore.UnloadAll();
            }
            finally
            {
                // After every Unloading handler (each is caught on its own in Raise), and also when something above threw.
                if (was == WorldKind.Empty || HasMemory()) DropMemory();
                Current = WorldKind.None;
                Freemode = false;
                // A game mode goes only now: one let go earlier would switch cheats back on in the old world.
                try { GameModeFeature.ClearForUnload(); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[gamemode] unload: " + e); }
                unloadingNow = false;
            }
            Here.Check();
            GameModeFeature.RaiseOwed();
        }

        private static bool HasMemory()
        {
            try { return WorldFeature.HasMemory; }
            catch { return true; }
        }

        private static void DropMemory()
        {
            try { WorldFeature.DropMemory(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] putting the island's values back failed: " + e); }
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
                if (live != Current) { awaitHawk = false; BeginUnload(); }   // in this order: a load started from a handler sets it again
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
            AchievementsFeature.LoadFinished();   // also when the game's load failed and never called back
            Current = kind;
            Coming = null;
            nextLiveCheck = now + 0.5f;
            Freemode = ReadFreemode();
            nextFreemodeCheck = now + 1f;
            try { WorldFeature.TripOver(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] taking values again failed: " + e); }
            EnterDispatch();
            GameModeFeature.EnterLoaded();
            try
            {
                LoadCount++;
                Raise(LoadedHandlers, kind, "ModWorld.Loaded");
                Here.Check();
            }
            finally
            {
                try { ExitDispatch(); }
                finally { GameModeFeature.LeaveLoaded(); }
            }
            // The host's word about game modes goes, or is applied, once every mod has heard of the world.
            if (Current != WorldKind.None)
                try { GameModeNet.WorldLoaded(); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[gamemode] after a world load: " + e); }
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

        internal static string Owner(Delegate d)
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
            var mode = lobby ? lobby.GetArcadeMode() : ArcadeMode.None;
            // A client's lobby data can stay stale after it leaves an arcade lobby for another host's world (it's reset only
            // on the main menu while disconnected), so a named world counts as arcade only for ArcadeMode.Game, as the game's
            // own pause menu decides. Arcade game scenes aren't in LoadScene (they read Invaild): any mode there means arcade.
            bool inGame = mode == ArcadeMode.Game;
            switch ((int)scene)
            {
                case (int)LoadScene.MainMenu: return WorldKind.MainMenu;
                case (int)LoadScene.Arcade_Lobby: return WorldKind.ArcadeLobby;
                case (int)LoadScene.Invaild:
                    // On 1.0.0.3 and 0.9.6.5 the game reports no scene for the main menu it boots into (seen in the self-test);
                    // Unity's active scene still says where we are.
                    var unnamed = KindRules.Unnamed((int)mode, EmptyWorld.IsHere(), UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu");
                    if (unnamed == WorldKind.MainMenu) NoteMenuFallback();
                    return unnamed;
                case (int)LoadScene.WobblyIsland: return inGame ? WorldKind.Arcade : WorldKind.Island;
                case 10: return inGame ? WorldKind.Arcade : WorldKind.Space;   // LoadScene.Space; 0.9.6.5 has no Space
                default: return inGame ? WorldKind.Arcade : WorldKind.Other;
            }
        }

        private static bool menuFallbackNoted;

        /// <summary>
        /// The game's active LoadScene, with one fix: on 1.0.0.3 and 0.9.6.5 the game reports the main menu it boots into as
        /// Invaild (its scene data path carries ".unity", so the game's own lookup misses it). There Unity's active scene name
        /// says MainMenu, and this returns MainMenu. Invaild without a GameInstance or when the game's check throws.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static LoadScene ActiveLoadScene()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (!gi) return LoadScene.Invaild;
            LoadScene scene;
            try { scene = gi.GetActiveLoadScene(); } catch { return LoadScene.Invaild; }
            if (scene == LoadScene.Invaild && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu")
            {
                var arcade = UnitySingleton<ArcadeInstance>.GetRawInstance();
                var lobby = arcade ? arcade.GetLobbyInstance() : null;
                if (!lobby || lobby.GetArcadeMode() == ArcadeMode.None) { NoteMenuFallback(); return LoadScene.MainMenu; }
            }
            return scene;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NoteMenuFallback()
        {
            if (menuFallbackNoted) return;
            menuFallbackNoted = true;
            string what;
            try { var d = HawkSceneManager.GetActiveSceneData(); what = d == null ? "no active scene data" : "active scene data '" + d.GetPathRaw() + "' (" + d.loadMode + ")"; }
            catch (Exception e) { what = "reading it failed: " + e.Message; }
            ModdingToolkitPlugin.LogSource?.LogInfo("[world] the game reports no named scene for the main menu (" + what + "); using Unity's scene name");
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
