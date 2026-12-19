using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModPostFx"/>. Each volume is a global PostProcessVolume on a child object of the camera, on the
    /// camera's Player layer: the game keeps each camera's PostProcessLayer.volumeLayer equal to its culling mask, which holds
    /// only its own Player layer. CamerasFeature calls in here before raising its public events, so a mod's Added handler
    /// already finds its volume. Cameras without a PostProcessLayer get none. PP types stay internal.
    /// </summary>
    internal static class PostFxFeature
    {
        internal static bool Ready;
        private static readonly List<ModVolume> Volumes = new List<ModVolume>();

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!CamerasFeature.Ready) throw new InvalidOperationException("it needs ModCameras, which is off");
            Probe();
            Ready = true;
            ModdingToolkitPlugin.LogSource?.LogInfo("[postfx] on: mod post-processing volumes");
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
        }

        private static void DestroyVolume(Component comp)
        {
            try
            {
                if (comp == null) return;
                comp.gameObject.SetActive(false);   // Destroy waits for the frame's end; a rebuilt volume must not blend with it meanwhile
                UnityEngine.Object.Destroy(comp.gameObject);
            }
            catch { }
        }
    }
}
