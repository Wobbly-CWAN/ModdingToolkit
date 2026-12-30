using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// Loads <see cref="ModIcon"/> pictures, once each. Game sprites come from a name index of every loaded sprite, built on the
    /// first miss and again at most once per scene load (the game loads more sprites with each world). PNGs are decoded once.
    /// No game types here.
    /// </summary>
    internal static class KitIcons
    {
        private const int ManyIcons = 200;
        private static readonly Dictionary<string, Sprite> index = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private static readonly HashSet<string> logged = new HashSet<string>();
        private static int made, indexedAtScene = -1, scenes;
        private static bool hooked;

        internal static void Made(ModIcon icon)
        {
            if (icon.From == ModIcon.Source.Sprite) return;   // the picture is already there: nothing to load again
            if (++made == ManyIcons + 1)
                ModdingToolkitPlugin.LogSource?.LogWarning($"Mods have made more than {ManyIcons} menu icons. Make each icon once (a static field), not in a build callback: each new one loads its picture again.");
        }

        internal static Sprite Load(ModIcon icon)
        {
            if (icon == null) return null;
            if (icon.Loaded) return icon.Loaded;
            if (!NetFeature.OnMain) return null;
            // A game sprite can go with its scene: look it up again then. Anything else is tried once.
            if (icon.Tried && icon.From != ModIcon.Source.Game) return null;
            icon.Tried = true;
            try
            {
                switch (icon.From)
                {
                    case ModIcon.Source.Game: icon.Loaded = GameSprite(icon.Name); if (!icon.Loaded) Fail(icon, "the game has no loaded sprite named '" + icon.Name + "'"); break;
                    case ModIcon.Source.Sprite: Fail(icon, "the sprite was destroyed"); break;
                    case ModIcon.Source.Png: icon.Loaded = FromBytes(icon, icon.Png); break;
                    case ModIcon.Source.Resource:
                    {
                        if (icon.Assembly == null) { Fail(icon, "no assembly given"); break; }
                        using (var s = icon.Assembly.GetManifestResourceStream(icon.Name))
                        {
                            if (s == null) { Fail(icon, $"{icon.Assembly.GetName().Name} has no embedded resource '{icon.Name}'"); break; }
                            var ms = new MemoryStream();
                            s.CopyTo(ms);
                            icon.Loaded = FromBytes(icon, ms.ToArray());
                        }
                        break;
                    }
                    case ModIcon.Source.File:
                    {
                        if (icon.Assembly == null) { Fail(icon, "no assembly given"); break; }
                        string dir = Path.GetDirectoryName(icon.Assembly.Location) ?? "";
                        string path = Path.Combine(dir, icon.Name);
                        if (!File.Exists(path)) { Fail(icon, "no file " + path); break; }
                        icon.Loaded = FromBytes(icon, File.ReadAllBytes(path));
                        break;
                    }
                }
            }
            catch (Exception e) { Fail(icon, e.GetType().Name + ": " + e.Message); }
            if (icon.Loaded) icon.Why = null;
            return icon.Loaded;
        }

        private static Sprite FromBytes(ModIcon icon, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) { Fail(icon, "no image bytes"); return null; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, bytes))
            {
                UnityEngine.Object.Destroy(tex);
                Fail(icon, "the bytes aren't a PNG or JPG Unity can read");
                return null;
            }
            tex.name = "ModIcon " + icon.Name;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            UnityEngine.Object.DontDestroyOnLoad(GameAssets.Keep(tex));
            var s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            s.name = tex.name;
            UnityEngine.Object.DontDestroyOnLoad(GameAssets.Keep(s));
            icon.Png = null;   // decoded: the bytes aren't needed again
            return s;
        }

        private static Sprite GameSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!hooked) { hooked = true; SceneManager.sceneLoaded += GameDelegate.Of<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)((s, m) => scenes++)); }
            if (index.TryGetValue(name, out var s) && s) return s;
            if (indexedAtScene == scenes && index.Count > 0) return null;
            indexedAtScene = scenes;
            index.Clear();
            foreach (var sp in Resources.FindObjectsOfTypeAll<Sprite>())
                if (sp && !string.IsNullOrEmpty(sp.name) && !index.ContainsKey(sp.name)) index[sp.name] = sp;
            return index.TryGetValue(name, out s) && s ? s : null;
        }

        private static void Fail(ModIcon icon, string why) => icon.Why = why;

        /// <summary>The picture for a row of <paramref name="owner"/>'s; one log line per icon that can't load, naming the mod.</summary>
        internal static Sprite ForRow(ModIcon icon, PluginBase owner)
        {
            var s = Load(icon);
            if (!s && icon != null && icon.Why != null && logged.Count < 500 && logged.Add(icon.From + ":" + icon.Name + "#" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(icon)))
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(owner)}] menu icon {icon.From} '{icon.Name}' can't be drawn: {icon.Why}. Its slot stays empty.");
            return s;
        }
    }
}
