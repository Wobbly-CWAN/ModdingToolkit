using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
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

        // Unity leaves out a shader's fog variants because this project has no scene with fog, and the game has fog.
        // Its two modes are linear and exponential.
        var graphics = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
        graphics.FindProperty("m_FogStripping").intValue = 1;      // 1 is "Custom"
        graphics.FindProperty("m_FogKeepLinear").boolValue = true;
        graphics.FindProperty("m_FogKeepExp").boolValue = true;
        graphics.FindProperty("m_FogKeepExp2").boolValue = false;
        // Instancing variants go too unless a material in the bundle uses them, and a mod makes its materials in code.
        graphics.FindProperty("m_InstancingStripping").intValue = 2;   // 2 is "Keep All"
        graphics.ApplyModifiedPropertiesWithoutUndo();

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
        var noFog = assets.Where(a => a.EndsWith(".shader") && AsksForFog(File.ReadAllText(a)))
            .Select(a => AssetDatabase.LoadAssetAtPath<Shader>(a).name)
            .Where(n => !CwanFogCount.Shaders.Contains(n)).ToArray();
        if (noFog.Length > 0)
        {
            Debug.LogError("CWAN: fog variants are missing, so the game's fog would not show on: " + string.Join(", ", noFog));
            EditorApplication.Exit(1);
            return;
        }
        var version = Application.unityVersion.Split('.');
        File.WriteAllText("built-as.txt", "shaders." + version[0] + "." + version[1] + ".bundle");
        Debug.Log("CWAN: built " + string.Join(", ", manifest.GetAllAssetBundles()) + " from " + string.Join(", ", assets));
    }

    // multi_compile_fog, or a surface shader (Unity adds fog to it unless it says nofog).
    static bool AsksForFog(string source)
    {
        var code = Regex.Replace(source, @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.IsMatch(code, @"#pragma[ \t]+(multi_compile_fog\b|surface\b(?![^\n]*\bnofog\b))");
    }
}

// Notes which shaders keep at least one fog variant, after Unity's own stripping.
class CwanFogCount : IPreprocessShaders
{
    public static readonly HashSet<string> Shaders = new HashSet<string>();

    public int callbackOrder => 0;

    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        var linear = new ShaderKeyword("FOG_LINEAR");
        var exp = new ShaderKeyword("FOG_EXP");
        if (data.Any(d => d.shaderKeywordSet.IsEnabled(linear) || d.shaderKeywordSet.IsEnabled(exp))) Shaders.Add(shader.name);
    }
}
