using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// A square's old scene stays loaded while it waits to be removed, and the game (1.0 on) counts the square as loaded again
    /// as soon as somebody is back. What's made in that scene goes with it, and joined players aren't told. This notes the
    /// scenes whose removal the game has queued; everything that asks whether a square is there asks here too.
    /// </summary>
    internal static class SquareWatch
    {
        private const string Log = "[squares] ";

        internal static bool Wait = true;   // off only in tests

        private static readonly SquareRules Rules = new SquareRules();
        private static PatchGroup group;
        private static FieldInfo pending, unloading;
        // Games before 1.0 queue the caller's own object (in a Queue), and coming back turns the removal into a load: nothing is
        // noted there. Not told by the object's mode: a joined PC passes objects with mode Unload on every version.
        private static bool ownObjects;
        private static bool seen, healedSaid, failed;

        internal static int Count => Rules.Count;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            group = ModPatches.Group(plugin, "squares on their way out", g =>
            {
                pending = g.Field(typeof(HawkSceneManager), "pendingLoadingUnloading");
                unloading = g.Field(typeof(HawkSceneManager), "unloadingScenes");
                g.Patch(g.Method(typeof(HawkSceneManager), "UnloadSceneAsync", typeof(LoadUnloadSceneData)),
                    postfix: new HarmonyMethod(typeof(SquareWatch), nameof(Unloads)));
            });
            if (!group.Active) return;
            ownObjects = SquareRules.CancelsRemovals(pending.FieldType);
            if (ownObjects) ModdingToolkitPlugin.LogSource?.LogInfo(Log + "this game cancels a removal when somebody is back: nothing to wait for");
            SceneManager.sceneLoaded += GameDelegate.Keep<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)OnLoaded);
        }

        internal static bool Leaving(Scene s)
        {
            try
            {
                if (!Wait || group == null || !group.Active || !s.IsValid() || !Rules.Has(s.handle)) return false;
                return Asked(s);
            }
            catch (Exception e) { Error(e); return false; }
        }

        // A method of its own: the closure is made at the start of the method that captures, so scenes never noted allocate nothing.
        private static bool Asked(Scene s)
        {
            bool gone = Rules.Leaving(s.handle, Time.frameCount, () => StillGoing(s.name), out bool healed);
            if (healed && !healedSaid)
            {
                healedSaid = true;
                ModdingToolkitPlugin.LogSource?.LogWarning(Log + $"the game never removed {s.name}; it counts as loaded again");
            }
            return gone;
        }

        // Both are needed: during the slow part the game counts as finished, and during the unload itself the scene isn't in the list.
        private static bool StillGoing(string name) =>
            !HawkSceneManager.HasFinishedAllSceneAsyncLoading()
            || ModInterop.Items<LoadUnloadSceneData>(unloading.GetValue(null)).Any(d => d != null && d.GetName() == name);

        private static void Unloads(LoadUnloadSceneData __0)
        {
            try
            {
                if (ownObjects || __0 == null) return;
                var s = SceneManager.GetSceneByName(__0.GetName());
                if (s.IsValid()) Rules.Note(s.handle);
                if (!seen)
                {
                    seen = true;
                    ModdingToolkitPlugin.LogSource?.LogInfo(Log + "removals are seen");
                }
            }
            catch (Exception e) { Error(e); }
        }

        private static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                // A new world is in. Not on ModWorld.Unloading: the old scenes still exist then.
                if (mode == LoadSceneMode.Single) Rules.Clear();
                if (ownObjects) return;
                // The scene was queued for removal before it existed (load, unload, load): there was no handle to note then.
                foreach (var d in ModInterop.Items<LoadUnloadSceneData>(pending.GetValue(null)))
                {
                    if (d == null || d.mode != LoadUnloadSceneData.LoadUnloadSceneMode.Unload || d.GetName() != scene.name) continue;
                    Rules.Note(scene.handle);
                    break;
                }
            }
            catch (Exception e) { Error(e); }
        }

        private static void Error(Exception e)
        {
            if (failed) return;
            failed = true;
            ModdingToolkitPlugin.LogSource?.LogError(Log + "failed (later failures aren't logged): " + e);
        }
    }
}
