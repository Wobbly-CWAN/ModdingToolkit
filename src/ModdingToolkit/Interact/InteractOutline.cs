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
    /// <item>Per colour, a coverage mask the size of the camera's viewport: the silhouette drawn shifted in a circle, then
    /// drawn unshifted to cut the inside out, so the object itself shows as it is. Then a quad covering the camera's viewport
    /// draws the mask over the camera's image in that colour. The band goes first, the rim over its inner part.
    /// CommandBuffer.DrawRenderer draws each renderer as it is when the camera renders: live transform, skinned pose, static
    /// batch.</item>
    /// <item>Not CommandBuffer.Blit for the last step: blitting to the camera target from a camera with a viewport (split
    /// screen) doesn't map the source 1:1 onto that viewport, and the outline came out squashed and off its object. Our own
    /// quad, with SetViewport and identity matrices, maps the viewport-sized mask exactly.</item>
    /// <item>Shaders that ship with every build. The mask uses Hidden/BlitCopy with a white or clear texture, which ignores
    /// the mesh's vertex colours (Hidden/Internal-Colored multiplies by them, so a vertex-coloured mesh would tint or hide the
    /// outline; it's only the fallback). The blit uses the default UI material. A custom shader would need an AssetBundle per
    /// engine version.</item>
    /// <item>One mask per camera, since split-screen viewports can differ in size.</item>
    /// </list>
    /// </summary>
    internal static class InteractOutline
    {
        /// <summary>What to outline in one camera: the renderers, how many submeshes each, and the two colours.</summary>
        internal struct OutlineLook
        {
            internal Renderer[] Renderers;
            internal int[] SubMeshes;
            internal Color Band, Rim;
        }

        private sealed class Highlighted
        {
            internal readonly List<ModWorldObject> Objects = new List<ModWorldObject>();
            internal Color Color;
            internal OutlineLook Look;

            internal bool AnyValid()
            {
                foreach (var o in Objects) if (o.IsValid) return true;
                return false;
            }
        }

        // ModWorldObjects.Highlight, by GameRef.Key of the player's controller.
        private static readonly Dictionary<object, Highlighted> World = new Dictionary<object, Highlighted>();

        private static bool Shows(ModWorldObject o) => o != null && o.IsValid && o.IsReady;   // a tree has no renderer before its cut

        /// <summary>All of <paramref name="objects"/> in one look, its band in <paramref name="band"/> (null: the toolkit's).</summary>
        internal static void Highlight(ModPlayer player, IReadOnlyList<ModWorldObject> objects, Color? band)
        {
            if (player == null || player.GameController == null) return;
            var key = GameRef.Key(player.GameController);
            var color = band ?? ModInteract.DefaultHighlightColor;
            int count = 0;
            bool same = World.TryGetValue(key, out var old) && old.Color == color;
            for (int i = 0; objects != null && i < objects.Count; i++)
            {
                var o = objects[i];
                if (!Shows(o)) continue;
                same = same && count < old.Objects.Count && old.Objects[count] == o;
                count++;
            }
            if (count == 0) { World.Remove(key); return; }
            // The same objects, but a standing thing's copy and the game's object swap under one ModWorldObject: look again.
            if (same && count == old.Objects.Count && AllThere(old.Look.Renderers)) return;

            var made = new Highlighted { Color = color };
            var renderers = new List<Renderer>();
            var subMeshes = new List<int>();
            for (int i = 0; i < objects.Count; i++)
            {
                var o = objects[i];
                if (!Shows(o)) continue;
                made.Objects.Add(o);
                foreach (var r in InteractFeature.FindRenderers(o.GameObject))
                {
                    renderers.Add(r);
                    subMeshes.Add(InteractFeature.SubMeshCount(r));
                }
            }
            made.Look = new OutlineLook
            {
                Renderers = renderers.ToArray(), SubMeshes = subMeshes.ToArray(),
                Band = color, Rim = ModInteract.DefaultHighlightRimColor,
            };
            World[key] = made;
        }

        private static bool AllThere(Renderer[] renderers)
        {
            foreach (var r in renderers)
                if (!r) return false;
            return true;
        }

        /// <summary>The highlighted world object of this controller's player, else the target whose prompt they're shown.</summary>
        private static bool LookFor(object controller, out OutlineLook look)
        {
            if (World.Count > 0 && controller != null)
            {
                var key = GameRef.Key(controller);
                if (World.TryGetValue(key, out var w))
                {
                    if (w.AnyValid()) { look = w.Look; return true; }
                    World.Remove(key);
                }
            }
            var h = InteractFeature.ShownFor(controller);
            look = h == null || !h.Highlight ? default(OutlineLook)
                : new OutlineLook { Renderers = h.Renderers, SubMeshes = h.SubMeshes, Band = h.HighlightColor, Rim = h.HighlightRimColor };
            return look.Renderers != null;
        }

        internal static bool Ready;
        internal static string MaskShader;
        private const float BandPx = 3f, RimPx = 2f;   // at 1080 pixels of viewport height
        private const int Directions = 12;
        private static Material maskOn, maskCut, uiDefault;
        private static Texture2D clearTexture;
        private static Mesh quad;
        private static readonly int GuiZTest = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly Dictionary<ModCamera, State> States = new Dictionary<ModCamera, State>();

        private sealed class State
        {
            public Camera Camera;
            public CommandBuffer Buffer;
            public Material Band, Rim;   // the composites, one per colour: a buffer reads a material's values when it runs
            public RenderTexture Mask;   // the size of the camera's viewport
            public bool Filled;
        }

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!CamerasFeature.Ready) throw new InvalidOperationException("it needs ModCameras, which is off");
            uiDefault = Canvas.GetDefaultCanvasMaterial();
            if (uiDefault == null) throw new InvalidOperationException("no default UI material");
            clearTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, name = "ModInteract clear" };
            clearTexture.SetPixel(0, 0, Color.clear);
            clearTexture.Apply(false, true);
            quad = new Mesh { name = "ModInteract outline quad", hideFlags = HideFlags.HideAndDontSave };
            quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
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
                if (colored == null) throw new InvalidOperationException("neither Hidden/BlitCopy nor Hidden/Internal-Colored is in this build");
                maskOn = Colored(colored, Color.white);
                maskCut = Colored(colored, Color.clear);
                MaskShader = colored.name + " (vertex colours tint it)";
            }
            var hook = CamerasFeature.Hook(true, plugin, "ModInteract outline", OnCamera, int.MaxValue);
            if (!hook.Active) throw new InvalidOperationException("the camera hook didn't start: " + hook.Error);
            CamerasFeature.RemovedHandlers += Release;
            ModWorld.Unloading += _ => World.Clear();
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
            bool found = LookFor(CamerasFeature.ControllerOf(mc), out var look);
            States.TryGetValue(mc, out var st);
            if (!found || look.Renderers.Length == 0 || look.Band.a <= 0f && look.Rim.a <= 0f)
            {
                if (st != null && st.Filled) { st.Buffer.Clear(); st.Filled = false; }
                return;
            }
            if (st == null || st.Camera != cam) st = Make(mc, cam, st);
            Fill(st, cam, look);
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

        private static void Fill(State st, Camera cam, OutlineLook h)
        {
            var rect = cam.pixelRect;
            int w = Mathf.RoundToInt(rect.width), ht = Mathf.RoundToInt(rect.height);
            if (w < 1 || ht < 1) { if (st.Filled) { st.Buffer.Clear(); st.Filled = false; } return; }
            if (st.Mask == null || st.Mask.width != w || st.Mask.height != ht)
            {
                FreeMask(st);
                st.Mask = new RenderTexture(w, ht, 0, RenderTextureFormat.ARGB32) { name = "ModInteract outline mask", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                st.Mask.Create();
                st.Band.mainTexture = st.Mask;
                st.Rim.mainTexture = st.Mask;
            }
            float scale = rect.height / 1080f;
            float rim = h.Rim.a > 0f ? Mathf.Max(1f, Mathf.Round(RimPx * scale)) : 0f;
            float outer = rim + (h.Band.a > 0f ? Mathf.Max(1f, Mathf.Round(BandPx * scale)) : 0f);
            // Not GL.GetGPUProjectionMatrix: SetViewProjectionMatrices converts for the GPU and the target itself, and a second
            // conversion remaps depth twice.
            var view = cam.worldToCameraMatrix;
            var proj = Unjittered(cam, rect);

            var cb = st.Buffer;
            cb.Clear();
            float zTest = Shader.GetGlobalFloat(GuiZTest);
            if (h.Band.a > 0f) Pass(cb, h, view, proj, st, rect, outer, st.Band, h.Band);
            if (rim > 0f) Pass(cb, h, view, proj, st, rect, rim, st.Rim, h.Rim);
            cb.SetGlobalFloat(GuiZTest, zTest);
            st.Filled = true;
        }

        /// <summary>
        /// The camera's projection without a temporal AA jitter, so the outline doesn't shimmer. The game's CTAA sets
        /// nonJitteredProjectionMatrix every frame while it's on, but nothing resets it when CTAA goes off: after split-screen
        /// it kept the half-width aspect and stretched the outline 2x sideways (1.0.0.3, toolkit 0.4.2 and 0.4.3). A jitter
        /// only moves m02 and m12, by under a few pixels, so the unjittered matrix is used only when it agrees with the live
        /// one apart from that; otherwise it's stale and the live matrix is right.
        /// </summary>
        internal static Matrix4x4 Unjittered(Camera cam, Rect rect)
        {
            var live = cam.projectionMatrix;
            var nj = cam.nonJitteredProjectionMatrix;
            for (int i = 0; i < 16; i++)
            {
                if (i == 8 || i == 9) continue;   // m02 and m12 (column-major)
                if (Mathf.Abs(live[i] - nj[i]) > 1e-4f * Mathf.Max(1f, Mathf.Abs(live[i]))) return live;
            }
            if (Mathf.Abs(live.m02 - nj.m02) > 8f / Mathf.Max(1f, rect.width) || Mathf.Abs(live.m12 - nj.m12) > 8f / Mathf.Max(1f, rect.height)) return live;
            return nj;
        }

        /// <summary>The silhouette grown by <paramref name="radius"/> pixels, minus the silhouette, blitted in one colour.</summary>
        private static void Pass(CommandBuffer cb, OutlineLook h, Matrix4x4 view, Matrix4x4 proj, State st, Rect rect, float radius, Material composite, Color color)
        {
            composite.color = color;
            cb.SetRenderTarget(st.Mask);   // the whole mask is the camera's viewport
            cb.ClearRenderTarget(false, true, Color.clear);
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
            // The mask onto the camera's viewport, 1:1. UI/Default's depth test comes from a global the UI sets; Always here,
            // since the camera's depth may be bound and the quad has no meaningful depth.
            cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cb.SetViewport(rect);
            cb.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            cb.SetGlobalFloat(GuiZTest, (float)CompareFunction.Always);
            cb.DrawMesh(quad, Matrix4x4.identity, composite, 0, 0);
        }

        private static void Draw(CommandBuffer cb, OutlineLook h, Material m)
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
            FreeMask(st);
            foreach (var m in new[] { st.Band, st.Rim }) try { if (m != null) UnityEngine.Object.Destroy(m); } catch { }
        }

        private static void FreeMask(State st)
        {
            if (st.Mask == null) return;
            try { st.Mask.Release(); UnityEngine.Object.Destroy(st.Mask); } catch { }
            st.Mask = null;
        }
    }
}
