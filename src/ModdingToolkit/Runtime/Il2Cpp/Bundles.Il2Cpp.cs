using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Game Pass build of Runtime/Mono/Bundles.Mono.cs. The generic LoadAllAssets&lt;T&gt; is stripped there (it
    /// throws), so the untyped one is called and each object cast.</summary>
    internal static class Bundles
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<Object> All(byte[] bytes, out string error)
        {
            error = null;
            var bundle = AssetBundle.LoadFromMemory(bytes);
            if (!bundle) { error = "Unity refused it (the log above may say why)"; return null; }
            try
            {
                var all = new List<Object>();
                Add<Shader>(bundle, all);
                Add<ComputeShader>(bundle, all);
                return all;
            }
            finally { bundle.Unload(false); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Add<T>(AssetBundle bundle, List<Object> into) where T : Object
        {
            var found = bundle.LoadAllAssets(Il2CppType.Of<T>());
            if (found == null) return;
            for (int i = 0; i < found.Length; i++)
                if (GameCasts.As<T>(found[i]) is T one) into.Add(one);
        }
    }
}
