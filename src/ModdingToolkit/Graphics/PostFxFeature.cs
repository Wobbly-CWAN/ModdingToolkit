using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModPostFx"/>. Each volume is a global PostProcessVolume on a child object of the camera, on the
    /// camera's Player layer: the game keeps each camera's PostProcessLayer.volumeLayer equal to its culling mask, which holds
    /// only its own Player layer. CamerasFeature calls in here before raising its public events, so a mod's Added handler
    /// already finds its volume. Cameras without a PostProcessLayer get none. PP types stay internal.
    /// Before 1.1 (Unity 2020.3) the game ships a changed PostProcessLayer: unless its public bEffectsDirty is set, it rebuilds
    /// its effects at most once a second of game time, and then without resetting the effects the base settings leave off, so
    /// a volume that stops blending (weight 0, disabled, removed) leaves its values behind, and a weight below 1 blends again
    /// from last time's result. The game sets the flag when it swaps its own profile. On those builds the toolkit sets it too:
    /// once on every change it makes, and every frame on a camera where one of its volumes blends.
    /// </summary>
    internal static class PostFxFeature
    {
        internal static bool Ready;
        private static readonly List<ModVolume> Volumes = new List<ModVolume>();
        private static GameField<PostProcessLayer, bool> effectsDirty;   // the old builds' PostProcessLayer.bEffectsDirty, else null

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!CamerasFeature.Ready) throw new InvalidOperationException("it needs ModCameras, which is off");
            Probe();
            bool dirtyFlag = PatchDirtyFlag();
            Ready = true;
            ModdingToolkitPlugin.LogSource?.LogInfo("[postfx] on: mod post-processing volumes" + (dirtyFlag ? " (the game's PostProcessLayer.bEffectsDirty is set for them)" : ""));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            // Fails here, not at the first AddVolume, if the game's PP DLL lacks what this uses.
            var t = typeof(PostProcessVolume);
            const BindingFlags F = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            if (GameMembers.Field(t, "sharedProfile", F) == null || GameMembers.Field(t, "isGlobal", F) == null || GameMembers.Field(t, "weight", F) == null || GameMembers.Field(t, "priority", F) == null)
                throw new MissingFieldException("PostProcessVolume", "sharedProfile/isGlobal/weight/priority");
        }

        /// <summary>
        /// Old builds only: a prefix on PostProcessLayer.OnPreCull that sets bEffectsDirty while a mod volume blends on that
        /// camera. Stock PP (1.1 on) has no such field: nothing is patched there.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PatchDirtyFlag()
        {
            try { effectsDirty = new GameField<PostProcessLayer, bool>("bEffectsDirty"); }
            catch (MissingFieldException) { return false; }
            try
            {
                var preCull = AccessTools.Method(typeof(PostProcessLayer), "OnPreCull", Type.EmptyTypes) ?? throw new MissingMethodException("PostProcessLayer", "OnPreCull");
                new Harmony(ModdingToolkitPlugin.PluginGuid + ".postfx").Patch(preCull, prefix: new HarmonyMethod(AccessTools.Method(typeof(PostFxFeature), nameof(PreCullPrefix))));
            }
            catch (Exception e)
            {
                // Changes still mark the flag; only a weight below 1, or a profile edited while it blends, can lag or drift.
                ModdingToolkitPlugin.LogSource?.LogWarning("[postfx] PostProcessLayer.OnPreCull can't be patched: " + e.Message);
            }
            return true;
        }

        private static bool preCullBroken;

        private static void PreCullPrefix(object __instance)
        {
            if (preCullBroken || Volumes.Count == 0) return;
            try { if (BlendsOn(__instance)) MarkDirty(__instance); }
            catch (Exception e)
            {
                preCullBroken = true;
                ModdingToolkitPlugin.LogSource?.LogOnce("postfx:precull", "[postfx] keeping old builds' post-processing current stopped: " + e.Message);
            }
        }

        /// <summary>Whether one of the mods' volumes under that PostProcessLayer's camera blends now. No allocation.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool BlendsOn(object layer)
        {
            if (!(layer is PostProcessLayer ppl) || !ppl) return false;
            var t = ppl.transform;
            foreach (var v in Volumes)
                foreach (var kv in v.Volumes)
                    if (kv.Value is PostProcessVolume vol && vol && vol.isActiveAndEnabled && vol.weight > 0f && vol.transform.parent == t) return true;
            return false;
        }

        /// <summary>Old builds: the layer rebuilds its effects from the volumes, all of them, before it next renders.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MarkDirty(object layer)
        {
            if (effectsDirty != null && layer is PostProcessLayer ppl && ppl) effectsDirty[ppl] = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MarkDirtyUnder(Transform cam)
        {
            if (effectsDirty != null && cam) MarkDirty(cam.GetComponent<PostProcessLayer>());
        }

        internal static ModVolume Add(PluginBase mod, string name, float priority, Func<ModCamera, ScriptableObject> profileFor)
        {
            var v = new ModVolume(mod, name, priority, profileFor);
            if (!Ready || profileFor == null) return v;
            v.Active = true;
            Volumes.Add(v);
            foreach (var c in CamerasFeature.AllNow()) Build(v, c);
            return v;
        }

        internal static void Remove(ModVolume v)
        {
            Volumes.Remove(v);
            foreach (var comp in v.Volumes.Values) DestroyVolume(comp);
            v.Volumes.Clear();
            v.CameraWeights.Clear();
        }

        // ---- camera lifetime, called by CamerasFeature ----

        internal static void CameraAdded(ModCamera c) { foreach (var v in Volumes.ToArray()) Build(v, c); }

        /// <summary>A new id can mean another profile (profileFor sees the id) and another layer: build its volume again.</summary>
        internal static void CameraChanged(ModCamera c)
        {
            foreach (var v in Volumes.ToArray())
            {
                if (v.Volumes.TryGetValue(c, out var comp)) DestroyVolume(comp);
                v.Volumes.Remove(c);
                Build(v, c);
            }
        }

        internal static void CameraRemoved(ModCamera c)
        {
            foreach (var v in Volumes.ToArray())
            {
                if (v.Volumes.TryGetValue(c, out var comp)) DestroyVolume(comp);
                v.Volumes.Remove(c);
                v.CameraWeights.Remove(c);
            }
        }

        // ---- volumes ----

        private static void Build(ModVolume v, ModCamera c)
        {
            if (!v.Active || c == null || v.Volumes.ContainsKey(c)) return;
            ScriptableObject profile = null;
            try { profile = v.ProfileFor(c); }
            catch (Exception e) { ModSafe.Report(v.Mod, "post-processing volume " + v.Name + ": profileFor", e); return; }
            // profileFor is the mod's code: it may have disposed the volume, or built this camera's through a nested call.
            if (profile == null || !v.Active || !c.Live || v.Volumes.ContainsKey(c)) return;
            try
            {
                var comp = MakeVolume(c, profile, v.Name);
                if (comp != null) { v.Volumes[c] = comp; Apply(v, c, comp); }
            }
            catch (Exception e) { ModSafe.Report(v.Mod, "post-processing volume " + v.Name + ": making a volume", e); }
        }

        /// <summary>Every camera's volume (priority, weight, enabled). Apply calls no mod code, so the dictionary can't change.</summary>
        internal static void Refresh(ModVolume v)
        {
            if (!v.Active) return;
            foreach (var kv in v.Volumes) RefreshOne(v, kv.Key, kv.Value);
        }

        /// <summary>One camera's volume: what SetWeight needs, every frame if a mod likes, without allocating.</summary>
        internal static void RefreshOne(ModVolume v, ModCamera c)
        {
            if (v.Active && v.Volumes.TryGetValue(c, out var comp)) RefreshOne(v, c, comp);
        }

        private static void RefreshOne(ModVolume v, ModCamera c, Component comp)
        {
            if (comp == null) return;
            try { Apply(v, c, comp); }
            catch (Exception e) { ModSafe.Report(v.Mod, "post-processing volume " + v.Name + ": updating a volume", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Component MakeVolume(ModCamera c, ScriptableObject profile, string name)
        {
            var cam = c.Camera;
            if (cam == null || cam.GetComponent<PostProcessLayer>() == null) return null;
            if (!(profile is PostProcessProfile pp)) throw new ArgumentException("profileFor must return a PostProcessProfile, not " + profile.GetType().Name);
            var go = new GameObject("ModPostFx " + name);
            go.SetActive(false);
            go.layer = c.PlayerLayer;
            go.transform.SetParent(cam.transform, false);
            var vol = go.AddComponent<PostProcessVolume>();
            vol.isGlobal = true;
            vol.sharedProfile = pp;
            go.SetActive(true);
            return vol;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Apply(ModVolume v, ModCamera c, Component comp)
        {
            var vol = (PostProcessVolume)comp;
            float w = v.CameraWeights.TryGetValue(c, out var cw) ? cw : 1f;
            vol.priority = v.Priority;
            vol.weight = v.Weight * w;
            vol.enabled = v.Enabled;
            if (vol.gameObject.layer != c.PlayerLayer) vol.gameObject.layer = c.PlayerLayer;
            MarkDirtyUnder(vol.transform.parent);
        }

        private static void DestroyVolume(Component comp)
        {
            try
            {
                if (comp == null) return;
                MarkDirtyUnder(comp.transform.parent);
                comp.gameObject.SetActive(false);   // Destroy waits for the frame's end; a rebuilt volume must not blend with it meanwhile
                UnityEngine.Object.Destroy(comp.gameObject);
            }
            catch { }
        }
    }
}
