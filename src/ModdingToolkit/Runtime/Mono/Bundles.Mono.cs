using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Reads the shaders out of an asset bundle held in memory (Game Pass: Runtime/Il2Cpp/Bundles.Il2Cpp.cs).</summary>
    internal static class Bundles
    {
        /// <summary>Every shader and compute shader; null with <paramref name="error"/> when the bundle doesn't load. The
        /// bundle is unloaded again, the assets stay.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<Object> All(byte[] bytes, out string error)
        {
            error = null;
            var bundle = AssetBundle.LoadFromMemory(bytes);
            if (!bundle) { error = "Unity refused it (the log above may say why)"; return null; }
            try
            {
                var all = new List<Object>();
                all.AddRange(bundle.LoadAllAssets(typeof(Shader)));
                all.AddRange(bundle.LoadAllAssets(typeof(ComputeShader)));
                return all;
            }
            finally { bundle.Unload(false); }
        }
    }
}
