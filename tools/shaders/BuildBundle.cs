using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Builds a mod's shader bundle the way the game needs it: gamma colour space, Windows 64-bit, Direct3D 11 only (the
// game's shaders are D3D11 only). Run by build-shaders.sh, which copies the mod's shader folder to Assets/<its name>.
// A bundle loads only on the Unity version that built it (or a later patch of it).
public static class CwanBuildBundle
{
    public static void Build()
    {
        PlayerSettings.colorSpace = ColorSpace.Gamma;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });

        var folder = Environment.GetEnvironmentVariable("CWAN_SHADERS");
        // Every shader and compute shader in the folder (the .cginc files are included by them).
        var assets = Directory.GetFiles("Assets/" + folder)
            .Where(f => f.EndsWith(".shader") || f.EndsWith(".compute"))
            .Select(f => f.Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        if (assets.Length == 0) { Debug.LogError("CWAN: no .shader or .compute file in " + folder); EditorApplication.Exit(1); return; }
        const string outDir = "Bundles";
        Directory.CreateDirectory(outDir);
        var builds = new[] { new AssetBundleBuild { assetBundleName = folder.ToLowerInvariant(), assetNames = assets } };
        var manifest = BuildPipeline.BuildAssetBundles(outDir, builds,
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
            BuildTarget.StandaloneWindows64);
        if (manifest == null) { Debug.LogError("CWAN: bundle build failed"); EditorApplication.Exit(1); return; }
        var version = Application.unityVersion.Split('.');
        File.WriteAllText("built-as.txt", "shaders." + version[0] + "." + version[1] + ".bundle");
        Debug.Log("CWAN: built " + string.Join(", ", manifest.GetAllAssetBundles()) + " from " + string.Join(", ", assets));
    }
}
