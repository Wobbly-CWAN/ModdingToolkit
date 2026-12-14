using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModdingToolkit
{
    /// <summary>
    /// The outline a <see cref="ModInteractable"/> gets for the local player whose prompt shows it: a hard-edged band (and an
    /// optional inner line) around the target's silhouette, drawn on top of everything, in that player's view only. The
    /// look follows the game's selected buttons: a dark brown rim with a pale yellow band outside it.
    /// <list type="bullet">
    /// <item>One CommandBuffer per gameplay camera, at AfterImageEffects (after post-processing, so bloom and tonemapping
    /// don't change the colours). It's refilled each frame from a ModCameras before-render hook, with that camera's player's
    /// target, so the camera's matrices are final (shake included).</item>
    /// <item>Per colour, a coverage mask the size of the screen, in the camera's viewport: the silhouette drawn shifted in a
    /// circle, then drawn unshifted to cut the inside out, so the object itself shows as it is. Then the mask is blitted over
    /// the camera's image in that colour. The band goes first, the rim over its inner part. CommandBuffer.DrawRenderer draws
    /// each renderer as it is when the camera renders: live transform, skinned pose, static batch.</item>
    /// <item>Shaders that ship with every build. The mask uses Hidden/BlitCopy with a white or clear texture, which ignores
    /// the mesh's vertex colours (Hidden/Internal-Colored multiplies by them, so a vertex-coloured mesh would tint or hide the
    /// outline; it's only the fallback). The blit uses the default UI material. A custom shader would need an AssetBundle per
    /// engine version.</item>
    /// <item>Cameras render one after another, so they share one mask.</item>
    /// </list>
    /// </summary>
    internal static class InteractOutline
    {
        internal static bool Ready;
        internal static string MaskShader;
        private const float BandPx = 3f, RimPx = 2f;   // at 1080 pixels of viewport height
        private const int Directions = 12;
        private static Material maskOn, maskCut, uiDefault;
        private static Texture2D clearTexture;
        private static RenderTexture mask;
        private static readonly Dictionary<ModCamera, State> States = new Dictionary<ModCamera, State>();

        private sealed class State
        {
            public Camera Camera;
            public CommandBuffer Buffer;
            public Material Band, Rim;   // the composites, one per colour: a buffer reads a material's values when it runs
            public bool Filled;
        }

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!CamerasFeature.Ready) throw new InvalidOperationException("it needs ModCameras, which is off");
            uiDefault = Canvas.GetDefaultCanvasMaterial();
            if (uiDefault == null) throw new MissingReferenceException("no default UI material");
            clearTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, name = "ModInteract clear" };
            clearTexture.SetPixel(0, 0, Color.clear);
            clearTexture.Apply(false, true);
            var blit = Shader.Find("Hidden/BlitCopy");
            if (blit != null)
            {
                maskOn = new Material(blit) { hideFlags = HideFlags.HideAndDontSave, mainTexture = Texture2D.whiteTexture };
                maskCut = new Material(blit) { hideFlags = HideFlags.HideAndDontSave, mainTexture = clearTexture };
                MaskShader = blit.name;
            }
            else
            {
                var colored = Shader.Find("Hidden/Internal-Colored");
                if (colored == null) throw new MissingReferenceException("neither Hidden/BlitCopy nor Hidden/Internal-Colored is in this build");
                maskOn = Colored(colored, Color.white);
                maskCut = Colored(colored, Color.clear);
                MaskShader = colored.name + " (vertex colours tint it)";
            }
            var hook = CamerasFeature.Hook(true, plugin, "ModInteract outline", OnCamera, int.MaxValue);
            if (!hook.Active) throw new InvalidOperationException("the camera hook didn't start: " + hook.Error);
            CamerasFeature.RemovedHandlers += Release;
            Ready = true;
        }

        private static Material Colored(Shader shader, Color color)
        {
            var m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, color = color };
            m.SetInt("_SrcBlend", (int)BlendMode.One);
            m.SetInt("_DstBlend", (int)BlendMode.Zero);
            m.SetInt("_Cull", (int)CullMode.Off);
            m.SetInt("_ZWrite", 0);
            m.SetInt("_ZTest", (int)CompareFunction.Always);
            return m;
        }

        private static void OnCamera(ModCamera mc)
        {
            try { Render(mc); }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogOnce("interact:outline", "[interact] the outline failed: " + e.Message);
                if (States.TryGetValue(mc, out var st) && st.Filled) { try { st.Buffer.Clear(); } catch { } st.Filled = false; }
            }
        }

        private static void Render(ModCamera mc)
        {
            var cam = mc.Camera;
            if (cam == null) return;
            var h = InteractFeature.ShownFor(CamerasFeature.ControllerOf(mc));
            States.TryGetValue(mc, out var st);
            if (h == null || !h.Highlight || h.Renderers.Length == 0 || h.HighlightColor.a <= 0f && h.HighlightRimColor.a <= 0f)
            {
                if (st != null && st.Filled) { st.Buffer.Clear(); st.Filled = false; }
                return;
            }
            if (st == null || st.Camera != cam) st = Make(mc, cam, st);
            Fill(st, cam, h);
        }

        private static State Make(ModCamera mc, Camera cam, State old)
        {
            if (old != null) Free(old);
            var st = new State
            {
                Camera = cam,
                Buffer = new CommandBuffer { name = "ModInteract outline" },
                Band = new Material(uiDefault) { hideFlags = HideFlags.HideAndDontSave },
                Rim = new Material(uiDefault) { hideFlags = HideFlags.HideAndDontSave },
            };
            cam.AddCommandBuffer(CameraEvent.AfterImageEffects, st.Buffer);
            States[mc] = st;
            return st;
        }

        private static void Fill(State st, Camera cam, ModInteractable h)
        {
            int w = cam.targetTexture != null ? cam.targetTexture.width : Screen.width;
            int ht = cam.targetTexture != null ? cam.targetTexture.height : Screen.height;
            if (mask == null || mask.width != w || mask.height != ht)
            {
                if (mask != null) { mask.Release(); UnityEngine.Object.Destroy(mask); }
                mask = new RenderTexture(w, ht, 0, RenderTextureFormat.ARGB32) { name = "ModInteract outline mask", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                mask.Create();
            }
            var rect = cam.pixelRect;
            float scale = rect.height / 1080f;
            float rim = h.HighlightRimColor.a > 0f ? Mathf.Max(1f, Mathf.Round(RimPx * scale)) : 0f;
            float outer = rim + (h.HighlightColor.a > 0f ? Mathf.Max(1f, Mathf.Round(BandPx * scale)) : 0f);
            // Not GL.GetGPUProjectionMatrix: SetViewProjectionMatrices converts for the GPU and the target itself, and a second
            // conversion remaps depth twice. The unjittered matrix, so a temporal AA jitter doesn't shimmer the outline.
            var view = cam.worldToCameraMatrix;
            var proj = cam.nonJitteredProjectionMatrix;

            var cb = st.Buffer;
            cb.Clear();
            if (h.HighlightColor.a > 0f) Pass(cb, h, view, proj, rect, outer, st.Band, h.HighlightColor);
            if (rim > 0f) Pass(cb, h, view, proj, rect, rim, st.Rim, h.HighlightRimColor);
            st.Filled = true;
        }

        /// <summary>The silhouette grown by <paramref name="radius"/> pixels, minus the silhouette, blitted in one colour.</summary>
        private static void Pass(CommandBuffer cb, ModInteractable h, Matrix4x4 view, Matrix4x4 proj, Rect rect, float radius, Material composite, Color color)
        {
            composite.color = color;
            cb.SetRenderTarget(mask);
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.SetViewport(rect);
            float px = 2f / rect.width, py = 2f / rect.height;
            for (int ring = 0; ring < 2; ring++)
            {
                float r = ring == 0 ? radius : Mathf.Max(1f, radius * 0.5f);
                if (ring == 1 && r >= radius) break;
                for (int d = 0; d < Directions; d++)
                {
                    float a = d * (2f * Mathf.PI / Directions);
                    var shift = Matrix4x4.Translate(new Vector3(Mathf.Cos(a) * r * px, Mathf.Sin(a) * r * py, 0f));
                    cb.SetViewProjectionMatrices(view, shift * proj);
                    Draw(cb, h, maskOn);
                }
            }
            cb.SetViewProjectionMatrices(view, proj);
            Draw(cb, h, maskCut);
            cb.Blit(mask, BuiltinRenderTextureType.CameraTarget, composite);
        }

        private static void Draw(CommandBuffer cb, ModInteractable h, Material m)
        {
            var renderers = h.Renderers;
            var subMeshes = h.SubMeshes;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                int n = i < subMeshes.Length ? subMeshes[i] : 1;
                for (int s = 0; s < n; s++) cb.DrawRenderer(r, m, s, 0);
            }
        }

        private static void Release(ModCamera mc)
        {
            if (!States.TryGetValue(mc, out var st)) return;
            States.Remove(mc);
            Free(st);
        }

        private static void Free(State st)
        {
            try { if (st.Camera != null) st.Camera.RemoveCommandBuffer(CameraEvent.AfterImageEffects, st.Buffer); } catch { }
            try { st.Buffer.Release(); } catch { }
            foreach (var m in new[] { st.Band, st.Rim }) try { if (m != null) UnityEngine.Object.Destroy(m); } catch { }
        }
    }
}
