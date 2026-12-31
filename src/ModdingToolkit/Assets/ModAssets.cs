using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Files built into a mod's DLL. Shaders come from an asset bundle embedded as <c>shaders.&lt;major.minor&gt;.bundle</c>
    /// (for one exact Unity version <c>shaders.&lt;version&gt;.bundle</c>), made with <c>tools/shaders/build-shaders.sh</c>; see
    /// the README, "Shaders". (0.8.0)
    /// </summary>
    public static class ModAssets
    {
        private sealed class Loaded
        {
            internal readonly Dictionary<string, Shader> Shaders = new Dictionary<string, Shader>();
            internal readonly Dictionary<string, ComputeShader> Computes = new Dictionary<string, ComputeShader>();
            internal string Why;   // no shaders at all, and the reason
        }

        private static readonly Dictionary<Assembly, Loaded> ByAssembly = new Dictionary<Assembly, Loaded>();
        private static readonly HashSet<string> Said = new HashSet<string>();

        /// <summary>
        /// The shader with this name (the one in its first line, "MyMod/Goo") from the shader file built into the mod's DLL.
        /// Null when it isn't there or can't run here; the log says why, once. The same object on every call. Main thread.
        /// (0.8.0)
        /// </summary>
        public static Shader LoadShader(PluginBase mod, string name)
        {
            try
            {
                var loaded = Of(mod, name);
                if (loaded == null) return null;
                if (!loaded.Shaders.TryGetValue(name, out var shader)) { Missing(mod, name, "shader", loaded.Shaders.Keys); return null; }
                if (shader.isSupported) return shader;
                Say(mod, "unsupported " + name, $"the shader \"{name}\" isn't supported by this graphics card ({SystemInfo.graphicsDeviceName})");
                return null;
            }
            catch (Exception e) { return Failed<Shader>(mod, name, e); }
        }

        /// <summary>The same for a compute shader; its name is its file's name without the ending. (0.8.0)</summary>
        public static ComputeShader LoadComputeShader(PluginBase mod, string name)
        {
            try
            {
                var loaded = Of(mod, name);
                if (loaded == null) return null;
                if (!loaded.Computes.TryGetValue(name, out var shader)) { Missing(mod, name, "compute shader", loaded.Computes.Keys); return null; }
                if (SystemInfo.supportsComputeShaders) return shader;
                Say(mod, "unsupported " + name, $"compute shaders like \"{name}\" aren't supported by this graphics card ({SystemInfo.graphicsDeviceName})");
                return null;
            }
            catch (Exception e) { return Failed<ComputeShader>(mod, name, e); }
        }

        // The mod's shaders, loaded on the first call; null (and said) when there are none. A failure is remembered.
        private static Loaded Of(PluginBase mod, string name)
        {
            if (!NetFeature.OnMain) { Say(null, "thread", "ModAssets was called from another thread; it works on the main thread only"); return null; }
            if (mod == null || name == null) { Say(null, "null", "ModAssets needs the mod and a name"); return null; }
            var assembly = mod.GetType().Assembly;
            if (!ByAssembly.TryGetValue(assembly, out var loaded))
            {
                ByAssembly[assembly] = loaded = new Loaded();
                try { Load(assembly, mod, loaded); }
                catch (Exception e)
                {
                    loaded.Why = "the shader file didn't load: " + e.GetType().Name + ": " + e.Message;
                }
            }
            if (loaded.Why == null) return loaded;
            Say(mod, "none " + name, $"no shader \"{name}\": {loaded.Why}");
            return null;
        }

        private static void Load(Assembly assembly, PluginBase mod, Loaded loaded)
        {
            var resources = assembly.GetManifestResourceNames();
            var file = BundlePick.Pick(resources, Application.unityVersion);
            if (file == null)
            {
                loaded.Why = BundlePick.Any(resources)
                    ? $"no shaders for Unity {BundlePick.Short(Application.unityVersion)} in {Callbacks.Name(mod)}"
                    : "there is no shader file in its DLL";
                return;
            }
            var bytes = new MemoryStream();
            using (var stream = assembly.GetManifestResourceStream(file)) stream.CopyTo(bytes);
            var all = Bundles.All(bytes.ToArray(), out string error);
            if (all == null) { loaded.Why = $"the shader file {file} didn't load: {error}"; return; }
            foreach (var o in all)
            {
                if (!o) continue;
                o.hideFlags |= HideFlags.DontUnloadUnusedAsset;   // the bundle is gone: a scene change must not take them
                if (o is Shader s) loaded.Shaders[s.name] = GameAssets.Keep(s);
                else if (o is ComputeShader c) loaded.Computes[c.name] = GameAssets.Keep(c);
            }
        }

        private static void Missing(PluginBase mod, string name, string kind, IEnumerable<string> there) =>
            Say(mod, kind + " " + name, $"no {kind} \"{name}\" in the shader file; it has: "
                + (there.Any() ? string.Join(", ", there.Take(10).ToArray()) : "none"));

        private static T Failed<T>(PluginBase mod, string name, Exception e) where T : class
        {
            Say(mod, "failed " + name, $"loading \"{name}\" failed: {e.GetType().Name}: {e.Message}");
            return null;
        }

        private static void Say(PluginBase mod, string key, string what)
        {
            lock (Said) if (Said.Count >= 500 || !Said.Add((mod != null ? mod.GetType().Assembly.FullName : "") + "|" + key)) return;
            ModdingToolkitPlugin.LogSource?.LogWarning("[assets] " + (mod != null ? $"[{Callbacks.Name(mod)}] " : "") + what);
        }
    }
}
