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
    /// <item>Into a mask the size of the screen, with the camera's viewport: the silhouette drawn shifted in a circle (the
    /// band, then the rim inside it), then drawn unshifted to cut the inside out, so the object itself shows as it is. Then
    /// the mask is blitted over the camera's image. CommandBuffer.DrawRenderer draws each renderer as it is when the camera
    /// renders: live transform, skinned pose, static batch.</item>
    /// <item>Shaders that ship with every build: Hidden/Internal-Colored for the mask, the default UI material for the blit.
    /// A custom shader would need an AssetBundle per engine version.</item>
    /// </list>
    /// </summary>
    internal static class InteractOutline
    {
        internal static bool Ready;
        private const float BandPx = 3f, RimPx = 2f;   // at 1080 pixels of viewport height
        private const int Directions = 12;
        private static Shader colored;
        private static Material uiDefault;
        private static readonly Dictionary<ModCamera, State> States = new Dictionary<ModCamera, State>();

        private sealed class State
        {
            public Camera Camera;
            public CommandBuffer Buffer;
            public RenderTexture Mask;
            public Material Band, Rim, Cut, Blit;
            public bool Filled;
        }

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!CamerasFeature.Ready) throw new InvalidOperationException("it needs ModCameras, which is off");
            colored = Shader.Find("Hidden/Internal-Colored");
            if (colored == null) throw new MissingReferenceException("the shader Hidden/Internal-Colored isn't in this build");
            uiDefault = Canvas.GetDefaultCanvasMaterial();
            if (uiDefault == null) throw new MissingReferenceException("no default UI material");
            var hook = CamerasFeature.Hook(true, plugin, "ModInteract outline", OnCamera, int.MaxValue);
            if (!hook.Active) throw new InvalidOperationException("the camera hook didn't start: " + hook.Error);
            CamerasFeature.RemovedHandlers += Release;
            Ready = true;
        }

        private static Material Colored(int src, int dst)
        {
            var m = new Material(colored) { hideFlags = HideFlags.HideAndDontSave };
            m.SetInt("_SrcBlend", src);
            m.SetInt("_DstBlend", dst);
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
                Band = Colored((int)BlendMode.One, (int)BlendMode.Zero),
                Rim = Colored((int)BlendMode.One, (int)BlendMode.Zero),
                Cut = Colored((int)BlendMode.One, (int)BlendMode.Zero),
                Blit = new Material(uiDefault) { hideFlags = HideFlags.HideAndDontSave, color = Color.white },
            };
            st.Cut.color = Color.clear;
            cam.AddCommandBuffer(CameraEvent.AfterImageEffects, st.Buffer);
            States[mc] = st;
            return st;
        }

        private static void Fill(State st, Camera cam, ModInteractable h)
        {
            int w = cam.targetTexture != null ? cam.targetTexture.width : Screen.width;
            int ht = cam.targetTexture != null ? cam.targetTexture.height : Screen.height;
            if (st.Mask == null || st.Mask.width != w || st.Mask.height != ht)
            {
                if (st.Mask != null) { st.Mask.Release(); UnityEngine.Object.Destroy(st.Mask); }
                st.Mask = new RenderTexture(w, ht, 0, RenderTextureFormat.ARGB32) { name = "ModInteract outline mask", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                st.Mask.Create();
            }
            var rect = cam.pixelRect;
            float scale = rect.height / 1080f;
            float rim = h.HighlightRimColor.a > 0f ? Mathf.Max(1f, Mathf.Round(RimPx * scale)) : 0f;
            float outer = rim + (h.HighlightColor.a > 0f ? Mathf.Max(1f, Mathf.Round(BandPx * scale)) : 0f);
            st.Band.color = h.HighlightColor;
            st.Rim.color = h.HighlightRimColor;

            var cb = st.Buffer;
            cb.Clear();
            cb.SetRenderTarget(st.Mask);
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.SetViewport(rect);
            var view = cam.worldToCameraMatrix;
            // Not GL.GetGPUProjectionMatrix: SetViewProjectionMatrices converts for the GPU and the target itself, and a second
            // conversion remaps depth twice. The unjittered matrix, so a temporal AA jitter doesn't shimmer the outline.
            var proj = cam.nonJitteredProjectionMatrix;
            if (h.HighlightColor.a > 0f) Rings(cb, h, st.Band, view, proj, rect, outer);
            if (rim > 0f) Rings(cb, h, st.Rim, view, proj, rect, rim);
            cb.SetViewProjectionMatrices(view, proj);
            Draw(cb, h, st.Cut);
            cb.Blit(st.Mask, BuiltinRenderTextureType.CameraTarget, st.Blit);
            st.Filled = true;
        }

        /// <summary>The silhouette shifted by radius and radius / 2 in a circle: a solid band of that width around it.</summary>
        private static void Rings(CommandBuffer cb, ModInteractable h, Material m, Matrix4x4 view, Matrix4x4 proj, Rect rect, float radius)
        {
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
                    Draw(cb, h, m);
                }
            }
        }

        private static void Draw(CommandBuffer cb, ModInteractable h, Material m)
        {
            foreach (var r in h.Renderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                int n = Mathf.Max(1, r.sharedMaterials.Length);
                for (int i = 0; i < n; i++) cb.DrawRenderer(r, m, i, 0);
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
            try { if (st.Mask != null) { st.Mask.Release(); UnityEngine.Object.Destroy(st.Mask); } } catch { }
            foreach (var m in new[] { st.Band, st.Rim, st.Cut, st.Blit }) try { if (m != null) UnityEngine.Object.Destroy(m); } catch { }
        }
    }
}
