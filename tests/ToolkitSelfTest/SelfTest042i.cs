// ToolkitSelfTest: checks for ModdingToolkit 0.4.2's ModInteract (toolkit-0.4.md, "ModInteract"). Uses go through the
// interactor's private RequestEnter, which is what its Update calls on the key, after the same two checks. The outline is
// checked by counting pure magenta and cyan pixels (colours the island doesn't have) in each player's viewport.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    /// <summary>A stand-in for a game interactable such as a car seat: the game's own type, order 0, always available.</summary>
    internal sealed class SelfTestSeat : ActionInteractBasic
    {
        public override bool IsAvaliableToEnter(PlayerController playerController) => enabled;
    }

    public partial class SelfTest
    {
        private static readonly FieldInfo NearbyField = AccessTools.Field(typeof(PlayerControllerInteractor), "nearbyAction");
        private static readonly FieldInfo RequestingField = AccessTools.Field(typeof(PlayerControllerInteractor), "bRequestEnterExit");
        private static readonly MethodInfo RequestEnterMethod = AccessTools.Method(typeof(PlayerControllerInteractor), "RequestEnter", new[] { typeof(IActionEnterExitInteract) });
        private static string _lastPrompt;
        // The band and rim test colours: magenta and cyan unless the scene has them (1.1's has cyan); picked from a baseline shot.
        private static Color Magenta = new Color(1f, 0f, 1f), Cyan = new Color(0f, 1f, 1f);
        private static readonly Color NoRim = new Color(0f, 0f, 0f, 0f);

        private static void PromptSpy(object __instance, object __0, string __2) { if (ReferenceEquals(__0, __instance)) _lastPrompt = __2; }

        /// <summary>Waits until every player's hips have moved less than 5 cm per quarter second for 1.5 s; reports how long it took (-1: never).</summary>
        private static IEnumerator Settle(List<PlayerController> pcs, float timeout, Action<float> took)
        {
            float t0 = Time.realtimeSinceStartup, stillSince = t0;
            Vector3[] last = null;
            while (Time.realtimeSinceStartup - t0 < timeout)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                if (pcs.Any(p => !p || !p.GetPlayerCharacter() || !p.GetPlayerTransform())) { last = null; stillSince = Time.realtimeSinceStartup; continue; }
                var now = pcs.Select(p => p.GetPlayerTransform().position).ToArray();
                bool still = last != null && now.Zip(last, (a, b) => (a - b).magnitude).All(d => d < 0.05f);
                if (!still) stillSince = Time.realtimeSinceStartup;
                else if (Time.realtimeSinceStartup - stillSince >= 1.5f) { took(Time.realtimeSinceStartup - t0); yield break; }
                last = now;
            }
            took(-1f);
        }

        private static string InteractorState(PlayerController pc)
        {
            var it = pc.GetPlayerControllerInteractor();
            string F(string name) { var f = AccessTools.Field(typeof(PlayerControllerInteractor), name); var v = f?.GetValue(it); return f == null ? "?" : v is bool bv ? bv.ToString() : (v != null && !(v is UnityEngine.Object o && !o)).ToString(); }
            return $"(local id {pc.GetLocalPlayerid()}: rewired {F("player")}, ui {F("playerBasedUI")}, input {F("bInteratorInputEnabled")}, allowed {it.IsAllowedToActionInteract()}, entered {it.HasEnteredAction()}, nearby {NearbyName(pc)})";
        }

        private static object Nearby(PlayerController pc) => NearbyField.GetValue(pc.GetPlayerControllerInteractor());
        private static bool NearbyIs(PlayerController pc, GameObject go) => Nearby(pc) is Component c && c && c.gameObject == go;
        private static string NearbyName(PlayerController pc) => Nearby(pc) is Component c && c ? c.gameObject.name : "none";

        /// <summary>
        /// A game interactable the game offers instead of ours (an NPC ice cream truck parked by the test spot on 1.2), or null.
        /// Without PriorityRange the game's nearest pick is the documented behaviour, so such a check can't be decided.
        /// </summary>
        private static string Intruder(PlayerController pc) =>
            Nearby(pc) is Component c && c && c.GetType().Name != "InteractComponent" ? $"{c.gameObject.name} ({c.GetType().Name})" : null;

        /// <summary>
        /// A check whose boxes sit by the player. On 1.2 the save spawns the player by a road, and passing traffic (an NPC ice
        /// cream truck) can knock them away or park nearer than the boxes. A failure then says nothing about ModInteract, so it
        /// is skipped with the reason: only when it failed and the player moved over 1 m since <paramref name="at"/>, or a game
        /// interactable is the nearby target. A failure with the player still in place stays a failure.
        /// </summary>
        private static void CheckStill(PlayerController pc, Vector3 at, string what, bool ok, string detail = "")
        {
            if (!ok)
            {
                float moved = (pc.GetPlayerTransform().position - at).magnitude;
                var intruder = Intruder(pc);
                if (moved > 1f || intruder != null)
                {
                    Skip(what, $"world: {(moved > 1f ? $"the player was moved {moved:0.0} m after the boxes were placed" : "a game interactable is nearer, " + intruder)}; {detail}");
                    return;
                }
            }
            Check(what, ok, detail);
        }

        /// <summary>
        /// The split-screen form of <see cref="CheckStill"/>: a failure while a game interactable is either player's nearby
        /// target is skipped with the reason.
        /// </summary>
        private static void CheckSplit(List<PlayerController> pcs, string what, bool ok, string detail = "")
        {
            var intruder = ok ? null : pcs.Select(Intruder).FirstOrDefault(x => x != null);
            if (intruder != null) { Skip(what, "world: a game interactable is nearer, " + intruder + "; " + detail); return; }
            Check(what, ok, detail);
        }

        /// <summary>
        /// Presses only when <paramref name="target"/> is what the game would use. A press with a game interactable nearer
        /// would use that instead: on 0.9.6.5 it put the player in a parked garbage truck, which drove off with them.
        /// </summary>
        private static bool PressOn(PlayerController pc, GameObject target) => NearbyIs(pc, target) && PressInteract(pc);

        /// <summary>Out of any seat the game put the player in (a press that reached a vehicle), so later stages start standing.</summary>
        internal static void LeaveSeat(PlayerController pc)
        {
            if (!pc || !pc.GetPlayerCharacter() || pc.GetPlayerTransform() == pc.GetPlayerCharacter().GetPlayerTransform()) return;
            Info("the player is seated (" + pc.GetPlayerTransform().name + "); asking the game to let them out");
            pc.GetPlayerControllerInteractor()?.ForceRequestExit();
        }

        /// <summary>The interactor's key path: the same checks UpdateActions makes, then its private RequestEnter.</summary>
        private static bool PressInteract(PlayerController pc)
        {
            var it = pc.GetPlayerControllerInteractor();
            if (!it.IsActionEnterExitNear() || !it.IsAllowedToActionInteract() || (bool)RequestingField.GetValue(it)) return false;
            RequestEnterMethod.Invoke(it, new[] { Nearby(pc) });
            return true;
        }

        private static GameObject Box(string name, Vector3 at, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "selftest " + name;
            go.transform.position = at;
            go.transform.localScale = Vector3.one * size;
            go.GetComponent<BoxCollider>().isTrigger = true;   // the scan takes triggers; a solid box at the hips would shove the ragdoll
            var r = go.GetComponent<MeshRenderer>();
            var standard = Shader.Find("Standard");
            if (standard != null) r.material = new Material(standard) { color = new Color(0.35f, 0.45f, 0.6f) };
            return go;
        }

        /// <summary>Positions beside the player (camera right) and beyond it (the body between camera and box).</summary>
        private static Vector3 Beside(PlayerController pc, Camera cam, float d) => pc.GetPlayerTransform().position + Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized * d;
        private static Vector3 Beyond(PlayerController pc, Camera cam, float d) => pc.GetPlayerTransform().position + Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized * d;

        private static int CountColor(Texture2D shot, Rect viewport, Color want)
        {
            var px = shot.GetPixels32();
            int w = shot.width, h = shot.height, n = 0;
            int x0 = Mathf.Clamp((int)(viewport.x * w), 0, w), x1 = Mathf.Clamp((int)((viewport.x + viewport.width) * w), 0, w);
            int y0 = Mathf.Clamp((int)(viewport.y * h), 0, h), y1 = Mathf.Clamp((int)((viewport.y + viewport.height) * h), 0, h);
            byte r = (byte)(want.r * 255), g = (byte)(want.g * 255), b = (byte)(want.b * 255);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    var c = px[y * w + x];
                    if (Math.Abs(c.r - r) < 40 && Math.Abs(c.g - g) < 40 && Math.Abs(c.b - b) < 40) n++;
                }
            return n;
        }

        private IEnumerator Counts(Camera cam, Color[] colors, Action<int[]> got, Rect? other = null)
        {
            yield return Frames(3);
            Texture2D shot = null;
            yield return Capture(t => shot = t);
            var rect = cam.rect;
            got(colors.Select(c => CountColor(shot, rect, c)).ToArray());
            UnityEngine.Object.Destroy(shot);
        }

        /// <summary>The colour at the box's centre on screen, which the cut must leave as the box's own.</summary>
        private IEnumerator CentreColor(Camera cam, GameObject box, Action<Color32> got)
        {
            yield return Frames(2);
            Texture2D shot = null;
            yield return Capture(t => shot = t);
            var p = cam.WorldToScreenPoint(box.transform.position);
            got(shot.GetPixel(Mathf.Clamp((int)p.x, 0, shot.width - 1), Mathf.Clamp((int)p.y, 0, shot.height - 1)));
            UnityEngine.Object.Destroy(shot);
        }

        private static readonly FieldInfo ScanTimeField = AccessTools.Field(typeof(PlayerControllerInteractor), "updateActionsTime");
        private static readonly Type FeatureType = typeof(ModInteract).Assembly.GetType("ModdingToolkit.InteractFeature");
        private static readonly Color Green = new Color(0f, 1f, 0f);

        /// <summary>The toolkit's own bookkeeping, read by reflection: live handles, the component map, priority handles.</summary>
        private static string Internals()
        {
            object F(string n) => AccessTools.Field(FeatureType, n)?.GetValue(null);
            int Count(object o) => o is System.Collections.ICollection c ? c.Count : -1;
            return $"live {Count(F("Live"))}, components {Count(F("ByComponent"))}, priority {F("priorityCount")}";
        }

        private static string OutlineShader() => (string)AccessTools.Field(typeof(ModInteract).Assembly.GetType("ModdingToolkit.InteractOutline"), "MaskShader")?.GetValue(null) ?? "?";

        /// <summary>Each local player's character on screen (its renderers' combined bounds, in front of the camera), grown by pad.</summary>
        private static List<Rect> BodyRects(Camera cam, float pad)
        {
            var list = new List<Rect>();
            foreach (var pc in LocalControllers())
            {
                var ch = pc ? pc.GetPlayerCharacter() : null;
                if (!ch) continue;
                var rs = ch.GetComponentsInChildren<Renderer>().Where(r => r && r.enabled).ToList();
                if (rs.Count == 0) continue;
                var b = rs[0].bounds;
                foreach (var r in rs) b.Encapsulate(r.bounds);
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                bool front = true;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    var sp = cam.WorldToScreenPoint(corner);
                    if (sp.z <= 0f) front = false;
                    x0 = Mathf.Min(x0, sp.x); y0 = Mathf.Min(y0, sp.y); x1 = Mathf.Max(x1, sp.x); y1 = Mathf.Max(y1, sp.y);
                }
                if (front) list.Add(Rect.MinMaxRect(x0 - pad, y0 - pad, x1 + pad, y1 + pad));
            }
            return list;
        }

        /// <summary>The object's renderers' bounds on screen, in pixels (bottom-left origin, as screenshots and WorldToScreenPoint), grown by pad.</summary>
        private static Rect ScreenBox(Camera cam, GameObject go, float pad)
        {
            var b = go.GetComponent<Renderer>().bounds;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                var s = cam.WorldToScreenPoint(corner);
                x0 = Mathf.Min(x0, s.x); y0 = Mathf.Min(y0, s.y); x1 = Mathf.Max(x1, s.x); y1 = Mathf.Max(y1, s.y);
            }
            return Rect.MinMaxRect(x0 - pad, y0 - pad, x1 + pad, y1 + pad);
        }

        /// <summary>
        /// Pixels of each colour in the camera's viewport: inside the box's padded screen rect, and outside it. "Outside" leaves
        /// out the local players' own characters: a space suit's cyan stripes move with the ragdoll between two shots (1.1 Steam
        /// counted 58 more in one run), and the outline is never drawn on a body anyway.
        /// </summary>
        private IEnumerator Where(Camera cam, GameObject box, Color[] colors, Action<int[], int[]> got)
        {
            yield return Frames(3);
            Texture2D shot = null;
            yield return Capture(t => shot = t);
            var area = ScreenBox(cam, box, 20f * Mathf.Max(1f, cam.pixelHeight / 1080f));
            var bodies = BodyRects(cam, 10f * Mathf.Max(1f, cam.pixelHeight / 1080f));
            var px = shot.GetPixels32();
            int w = shot.width, ht = shot.height;
            var vr = cam.rect;
            int vx0 = Mathf.Clamp((int)(vr.x * w), 0, w), vx1 = Mathf.Clamp((int)((vr.x + vr.width) * w), 0, w);
            int vy0 = Mathf.Clamp((int)(vr.y * ht), 0, ht), vy1 = Mathf.Clamp((int)((vr.y + vr.height) * ht), 0, ht);
            var inside = new int[colors.Length]; var outside = new int[colors.Length];
            int bx0 = int.MaxValue, by0 = int.MaxValue, bx1 = -1, by1 = -1;
            for (int y = vy0; y < vy1; y++)
                for (int x = vx0; x < vx1; x++)
                {
                    var c = px[y * w + x];
                    for (int k = 0; k < colors.Length; k++)
                        if (IsColor(c, colors[k]))
                        {
                            var at = new Vector2(x, y);
                            if (area.Contains(at)) inside[k]++;
                            else if (!bodies.Any(r => r.Contains(at))) outside[k]++;
                            if (k == 0) { bx0 = Math.Min(bx0, x); by0 = Math.Min(by0, y); bx1 = Math.Max(bx1, x); by1 = Math.Max(by1, y); }
                        }
                }
            UnityEngine.Object.Destroy(shot);
            LastWhere = $"box on screen x {area.xMin:0}-{area.xMax:0} y {area.yMin:0}-{area.yMax:0} (padded), first colour at " +
                (bx1 < 0 ? "none" : $"x {bx0}-{bx1} y {by0}-{by1}") + $", viewport {cam.pixelRect}";
            got(inside, outside);
        }

        private IEnumerator MeasureDrawn(Camera cam, GameObject box, ModInteractable h, Color32 want)
        {
            var band = h.HighlightColor; var rim = h.HighlightRimColor;
            h.HighlightRimColor = Color.clear; h.HighlightColor = want;
            h.Highlight = false;
            yield return Frames(3);
            Texture2D off = null, on = null;
            yield return Capture(x => off = x);
            h.Highlight = true;
            yield return Frames(3);
            yield return Capture(x => on = x);
            h.HighlightColor = band; h.HighlightRimColor = rim;
            var area = ScreenBox(cam, box, 20f * Mathf.Max(1f, cam.pixelHeight / 1080f));
            var a = off.GetPixels32(); var b = on.GetPixels32();
            long r = 0, g = 0, bl = 0; int n = 0;
            for (int y = Mathf.Max(0, (int)area.yMin); y < Mathf.Min(on.height, (int)area.yMax); y++)
                for (int x = Mathf.Max(0, (int)area.xMin); x < Mathf.Min(on.width, (int)area.xMax); x++)
                {
                    var p = a[y * on.width + x]; var c = b[y * on.width + x];
                    if (Math.Abs(p.r - c.r) + Math.Abs(p.g - c.g) + Math.Abs(p.b - c.b) < 30) continue;
                    r += c.r; g += c.g; bl += c.b; n++;
                }
            UnityEngine.Object.Destroy(off); UnityEngine.Object.Destroy(on);
            Info(n == 0 ? $"interact: colour on screen: no changed pixels for #{want.r:X2}{want.g:X2}{want.b:X2}"
                : $"interact: colour on screen: #{want.r:X2}{want.g:X2}{want.b:X2} draws as #{r / n:X2}{g / n:X2}{bl / n:X2} ({n} pixels; {QualitySettings.activeColorSpace} colour space, camera HDR {cam.allowHDR})");
        }

        private static string LastWhere = "";

        private static bool IsColor(Color32 c, Color want) => Math.Abs(c.r - want.r * 255) < 40 && Math.Abs(c.g - want.g * 255) < 40 && Math.Abs(c.b - want.b * 255) < 40;

        private IEnumerator InteractChecks042()
        {
            Check("interact: ModInteract is available", ModInteract.Available);
            Info($"interact: the outline is {(ModInteract.HighlightAvailable ? "available" : "NOT available")}");
            Check("interact: the outline is available (its shaders and the UI material exist, ModCameras is on)", ModInteract.HighlightAvailable, "mask shader " + OutlineShader());
            Check("interact: the outline's mask uses Hidden/BlitCopy (Internal-Colored, the fallback, is tinted by vertex colours)", OutlineShader() == "Hidden/BlitCopy", OutlineShader());
            string internals0 = Internals();
            Info("interact: toolkit bookkeeping at the start: " + internals0);
            Check("interact: the default colours are the game's selected button: pale yellow #FFF386 and dark brown #4D2600",
                (Color32)ModInteract.DefaultHighlightColor is var dc && dc.r == 255 && dc.g == 243 && dc.b == 134 && dc.a == 255 &&
                (Color32)ModInteract.DefaultHighlightRimColor is var dr && dr.r == 77 && dr.g == 38 && dr.b == 0 && dr.a == 255,
                $"{(Color32)ModInteract.DefaultHighlightColor} {(Color32)ModInteract.DefaultHighlightRimColor}");
            var defaults = new ModInteractOptions();
            Check("interact: ModInteractOptions defaults: Highlight on, the default colours, no CanUse, Prompt or PriorityRange",
                defaults.Highlight && defaults.HighlightColor == ModInteract.DefaultHighlightColor && defaults.HighlightRimColor == ModInteract.DefaultHighlightRimColor &&
                defaults.CanUse == null && defaults.Prompt == null && defaults.PriorityRange == null);
            if (!ModInteract.Available) yield break;
            var c0 = ModCameras.All.FirstOrDefault();
            var pc = LocalControllers().FirstOrDefault();
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (c0 == null || pc == null || p1 == null || NearbyField == null || RequestEnterMethod == null || RequestingField == null)
            {
                Check("interact: a camera, player 1 and the interactor's members", false, $"camera {c0 != null}, controller {(bool)pc}, player {p1 != null}, fields {NearbyField != null}/{RequestingField != null}/{RequestEnterMethod != null}");
                yield break;
            }
            var cam = c0.Camera;

            // Adds that can't work.
            var none = ModInteract.Add(this, "no target", null, p => { });
            Check("interact: Add with no target gives an inactive handle with an Error", !none.Active && none.Error != null, none.ToString());
            var spare = Box("bad options", Beside(pc, cam, 3f), 0.3f);
            var noUse = ModInteract.Add(this, "no onUse", spare, null);
            var zero = ModInteract.Add(this, "zero range", spare, p => { }, new ModInteractOptions { PriorityRange = 0f });
            var negative = ModInteract.Add(this, "negative range", spare, p => { }, new ModInteractOptions { PriorityRange = -1f });
            Check("interact: no onUse, or a PriorityRange of 0 or below, gives an inactive handle with an Error (and adds nothing)",
                !noUse.Active && noUse.Error != null && !zero.Active && zero.Error != null && !negative.Active && negative.Error != null && !spare.GetComponent<ActionInteract>(),
                $"{noUse}; {zero}; {negative}");
            UnityEngine.Object.Destroy(spare);
            var noCol = Box("no collider", Beside(pc, cam, 3f), 0.3f);
            UnityEngine.Object.DestroyImmediate(noCol.GetComponent<BoxCollider>());
            var hNoCol = ModInteract.Add(this, "no collider", noCol, p => { });
            Check("interact: a target without a collider says so in Error (and stays added)", hNoCol.Active && hNoCol.Error != null && hNoCol.Error.Contains("collider"), hNoCol.ToString());
            hNoCol.Dispose();
            var ragdoll = Box("ragdoll layer", Beside(pc, cam, 3f), 0.3f);
            ragdoll.layer = LayerMask.NameToLayer("Ragdoll");
            var hRagdoll = ModInteract.Add(this, "ragdoll layer", ragdoll, p => { });
            Check("interact: a target whose only collider is on a layer the scan skips (Ragdoll) says so in Error", hRagdoll.Error != null && hRagdoll.Error.Contains("collider"), hRagdoll.ToString());
            hRagdoll.Dispose();
            var streamed = Box("streamed out", Beside(pc, cam, 3f), 0.3f);
            streamed.GetComponent<BoxCollider>().enabled = false;   // the game switches some colliders off far away
            var hStreamed = ModInteract.Add(this, "streamed out", streamed, p => { });
            Check("interact: a collider that's only switched off (as the game does far away) is not an Error", hStreamed.Active && hStreamed.Error == null, hStreamed.ToString());
            hStreamed.Dispose();
            UnityEngine.Object.Destroy(noCol); UnityEngine.Object.Destroy(ragdoll); UnityEngine.Object.Destroy(streamed);

            var spy = new Harmony("cwan.toolkitselftest.interact");
            spy.Patch(AccessTools.Method(typeof(PlayerControllerInteractor), "ShowInteractNotification"), postfix: new HarmonyMethod(typeof(SelfTest), nameof(PromptSpy)));
            var boxes = new List<GameObject>();
            var handles = new List<ModInteractable>();
            try
            {
                // ---- no loading screen over the view (0.9.6.5 still showed one here after the earlier sections) ----
                float waitedFrom = Time.realtimeSinceStartup;
                yield return WaitFor(() => !UnitySingleton<UILoadingCanvas>.Instance.IsShowingLoading(), 90f);
                yield return Frames(10);
                Info($"interact: loading screen gone after {Time.realtimeSinceStartup - waitedFrom:0.0} s (showing now: {UnitySingleton<UILoadingCanvas>.Instance.IsShowingLoading()})");

                // ---- the test colours: the two the scene shows least ----
                {
                    yield return Frames(3);
                    Texture2D baseShot = null;
                    yield return Capture(x => baseShot = x);
                    var cands = new[] { new Color(1f, 0f, 1f), new Color(0f, 1f, 1f), new Color(1f, 0f, 0f), new Color(1f, 1f, 0f) };
                    var seen = cands.Select(c => CountColor(baseShot, cam.rect, c)).ToArray();
                    UnityEngine.Object.Destroy(baseShot);
                    var order = Enumerable.Range(0, cands.Length).OrderBy(i => seen[i]).ToArray();
                    Magenta = cands[order[0]]; Cyan = cands[order[1]];
                    Info($"interact: test colours in the view before: {string.Join(", ", seen)} (magenta, cyan, red, yellow); band {Magenta}, rim {Cyan}");
                }

                // ---- the use path ----
                var box = Box("button", Beside(pc, cam, 0.55f), 0.25f); boxes.Add(box);
                var boxAt = pc.GetPlayerTransform().position;
                int uses = 0; ModPlayer user = null; bool allow = true; string mode = "normal"; string prompt = "Press the selftest box";
                var h = ModInteract.Add(this, "button", box, p =>
                {
                    uses++; user = p;
                    if (mode == "once") allow = false;
                    if (mode == "throw") throw new InvalidOperationException("selftest: a throwing onUse");
                }, new ModInteractOptions { CanUse = p => allow, Prompt = p => prompt, HighlightColor = Magenta, HighlightRimColor = Cyan });
                handles.Add(h);
                Check("interact: Add on a box with a trigger collider gives an active handle, no Error", h.Active && h.Error == null, h.ToString());
                Check("interact: the handle reports its Mod, Name, Target and PriorityRange, and ToString names it",
                    ReferenceEquals(h.Mod, this) && h.Name == "button" && h.Target == box && h.PriorityRange == null && h.ToString().Contains("button") && h.HighlightColor == Magenta && h.HighlightRimColor == Cyan,
                    h.ToString());
                yield return WaitFor(() => h.IsTargetedBy(p1), 3f);
                CheckStill(pc, boxAt, "interact: the game's scan picks the box, and IsTargetedBy(player 1) is true", h.IsTargetedBy(p1) && NearbyIs(pc, box), $"nearby {NearbyName(pc)}");
                yield return WaitFor(() => _lastPrompt == prompt, 1f);
                Check("interact: the prompt shows the mod's text", _lastPrompt == prompt, $"prompt \"{_lastPrompt}\"");
                prompt = null;
                yield return WaitFor(() => _lastPrompt != "Press the selftest box", 1f);
                Check("interact: a null Prompt shows the game's own text", !string.IsNullOrEmpty(_lastPrompt) && _lastPrompt != "Press the selftest box", $"prompt \"{_lastPrompt}\"");
                prompt = "Press the selftest box";

                // the outline: magenta band, cyan rim, around the box on screen, nothing on the box itself
                int[] on = null, off = null, stray = null;
                yield return Where(cam, box, new[] { Magenta, Cyan }, (i, o) => { on = i; stray = o; });
                yield return Shot("42i-outline-test-colours");
                var othersWithBuffer = Resources.FindObjectsOfTypeAll<Camera>()
                    .Where(c => c && !ModCameras.All.Any(m => m.Camera == c) && c.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.AfterImageEffects).Any(b => b.name == "ModInteract outline"))
                    .Select(c => c.name).ToList();
                Check("interact: no other camera (a reflection probe's, the menu's) carries the outline's command buffer", othersWithBuffer.Count == 0, string.Join(", ", othersWithBuffer));
                Color32 centre = default;
                yield return CentreColor(cam, box, c => centre = c);
                h.Highlight = false;
                int[] offStray = null;
                yield return Where(cam, box, new[] { Magenta, Cyan }, (i, o) => { off = i; offStray = o; });
                h.Highlight = true;
                Info($"interact: outline pixels around the box {on[0]} band / {on[1]} rim, elsewhere {stray[0]} / {stray[1]}; off: around the box {off[0]} / {off[1]}, elsewhere {offStray[0]} / {offStray[1]}; box centre {centre}");
                string whereOne = LastWhere;
                // "Elsewhere" against the outline-off shot: scenery can carry a few pixels of a test colour (1.1 showed 12 red).
                CheckStill(pc, boxAt, "interact: the outline draws a band and a rim around the box, where the box is on screen",
                    on[0] > 150 && on[1] > 80 && stray[0] - offStray[0] < 10 && stray[1] - offStray[1] < 10,
                    $"around the box: band {on[0]}, rim {on[1]}; elsewhere: band {stray[0]}, rim {stray[1]} (scenery {offStray[0]} / {offStray[1]}); {whereOne}");
                Check("interact: Highlight = false draws nothing around the box", off[0] < 5 && off[1] < 5, $"band {off[0]}, rim {off[1]}");
                Check("interact: the inside is cut out: the box itself shows, not the outline", !IsColor(centre, Magenta) && !IsColor(centre, Cyan), centre.ToString());

                // A stale unjittered matrix. The game's CTAA sets nonJitteredProjectionMatrix every frame while it's on, and
                // nothing resets it when CTAA goes off: after split-screen it kept the half-width aspect and the outline was
                // drawn 2x wide, off the box (1.0.0.3). Recreated here, with an offset too so it shows wherever the box is.
                var liveProj = cam.projectionMatrix;
                var stale = liveProj; stale.m00 *= 2f; stale.m02 += 0.4f;
                bool ctaaOn = cam.GetComponents<MonoBehaviour>().Any(m => m && m.enabled && m.GetType().Name == "CTAA_PC");
                cam.nonJitteredProjectionMatrix = stale;
                int[] st = null, stStray = null;
                yield return Where(cam, box, new[] { Magenta, Cyan }, (i, o) => { st = i; stStray = o; });
                string whereStale = LastWhere;
                cam.nonJitteredProjectionMatrix = liveProj;
                Info($"interact: with a stale unjittered matrix (CTAA {(ctaaOn ? "on: it replaces the matrix every frame" : "off")}): around the box {st[0]} / {st[1]}, elsewhere {stStray[0]} / {stStray[1]}");
                CheckStill(pc, boxAt, "interact: a stale unjittered projection (CTAA switched off) doesn't move the outline off the box",
                    st[0] > 150 && st[1] > 80 && stStray[0] - offStray[0] < 10 && stStray[1] - offStray[1] < 10,
                    $"around the box {st[0]} / {st[1]}, elsewhere {stStray[0]} / {stStray[1]}; {whereStale}");
                int[] greenBase = null;
                yield return Where(cam, box, new[] { Green }, (i, o) => greenBase = i);
                h.HighlightColor = Green;
                int[] live = null, liveStray = null;
                yield return Where(cam, box, new[] { Green, Magenta }, (i, o) => { live = i; liveStray = o; });
                h.HighlightColor = Magenta;
                CheckStill(pc, boxAt, "interact: HighlightColor set on the handle shows from the next frame", live[0] - greenBase[0] > 150 && live[1] < 5,
                    $"green {live[0]} (scenery alone {greenBase[0]}), magenta {live[1]}");

                // vertex colours: a mesh whose every vertex colour is clear. Internal-Colored multiplies by them and would draw
                // nothing; the BlitCopy mask ignores them.
                var mf = box.GetComponent<MeshFilter>();
                var cube = mf.sharedMesh;
                var tinted = UnityEngine.Object.Instantiate(cube);
                tinted.colors = Enumerable.Repeat(Color.clear, tinted.vertexCount).ToArray();
                mf.sharedMesh = tinted;
                int[] vc = null, vcStray = null;
                yield return Where(cam, box, new[] { Magenta, Cyan }, (i, o) => { vc = i; vcStray = o; });
                mf.sharedMesh = cube;
                UnityEngine.Object.Destroy(tinted);
                CheckStill(pc, boxAt, "interact: a mesh with clear vertex colours still gets the whole outline", vc[0] > 150 && vc[1] > 80,
                    $"band {vc[0]}, rim {vc[1]} (mask shader {OutlineShader()})");

                // How a mid-tone comes out on screen (Easy Buttons' gold showed as about #FFEC00): the band alone, the pixels
                // that change between off and on, averaged. Information for now, not a check.
                yield return MeasureDrawn(cam, box, h, new Color32(247, 192, 0, 255));

                // a use: once, from player 1
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                bool pressed = PressOn(pc, box);
                yield return Frames(2);
                CheckStill(pc, boxAt, "interact: a use runs onUse once, with player 1", pressed && uses == 1 && user != null && user.Equals(p1) && user.IsLocal && user.LocalIndex == 0,
                    $"pressed {pressed}, uses {uses}, user {user}");
                Check("interact: after a use the key isn't held (the game's pending request is cleared)", !(bool)RequestingField.GetValue(pc.GetPlayerControllerInteractor()));

                // two presses in one frame, CanUse turning false after the first: one use. Pressed in the frame of a fresh scan,
                // so the game's cache (0.3 s) would hold the target through the next prompt update (0.1 s) without the toolkit's reset.
                var it = pc.GetPlayerControllerInteractor();
                yield return WaitFor(() => h.IsTargetedBy(p1) && (float)ScanTimeField.GetValue(it) == Time.time, 2f);
                bool freshFrame = (float)ScanTimeField.GetValue(it) == Time.time;
                mode = "once"; uses = 0;
                var action = Nearby(pc);
                if (NearbyIs(pc, box))
                {
                    RequestEnterMethod.Invoke(it, new[] { action });
                    RequestEnterMethod.Invoke(it, new[] { action });
                }
                CheckStill(pc, boxAt, "interact: two presses on one scan, CanUse false after the first: onUse runs once", uses == 1, $"uses {uses}");
                // the prompt doesn't come back on the stale scan
                bool cameBack = false; float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 0.5f) { if (h.IsTargetedBy(p1)) cameBack = true; yield return null; }
                CheckStill(pc, boxAt, "interact: after a use that made CanUse false, the prompt and outline don't come back (pressed on a fresh scan)", freshFrame && !cameBack && !NearbyIs(pc, box),
                    $"pressed on a fresh scan {freshFrame}, came back {cameBack}, nearby {NearbyName(pc)}");
                allow = true; mode = "normal";
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                var intruder = h.IsTargetedBy(p1) ? null : Intruder(pc);
                bool moved = (pc.GetPlayerTransform().position - boxAt).magnitude > 1f;
                CheckStill(pc, boxAt, "interact: CanUse true again offers it again", h.IsTargetedBy(p1), $"nearby {NearbyName(pc)}");

                // a throwing onUse: logged, and the next use works at once. Not with a game interactable nearer: the press
                // would use it (enter the truck).
                if (intruder != null || moved)
                    Skip("interact: a throwing onUse doesn't hold the key; the next use works at once",
                         "world: " + (moved ? "the player was moved off the boxes" : intruder + " is nearer"));
                else
                {
                    mode = "throw"; uses = 0;
                    PressOn(pc, box);
                    yield return Frames(2);
                    bool held = (bool)RequestingField.GetValue(it);
                    mode = "normal";
                    yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                    bool again = PressOn(pc, box);
                    yield return Frames(2);
                    CheckStill(pc, boxAt, "interact: a throwing onUse doesn't hold the key; the next use works at once", !held && again && uses == 2, $"held {held}, pressed again {again}, uses {uses}, nearby {NearbyName(pc)}");
                }

                // menus
                var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
                if (pm)
                {
                    yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                    pm.TogglePauseMenu(pc);
                    yield return WaitFor(() => pm.IsShowing(), 3f);
                    yield return Frames(6);
                    bool inMenu = h.IsTargetedBy(p1);
                    int[] menuCounts = null;
                    yield return Counts(cam, new[] { Magenta }, c => menuCounts = c);
                    if (pm.IsShowingPauseMenu()) pm.HidePauseMenu(pm.playerController);
                    Check("interact: with the pause menu open, IsTargetedBy is false and no outline draws", !inMenu && menuCounts[0] < 5, $"targeted {inMenu}, band {menuCounts[0]}");
                    yield return WaitFor(() => h.IsTargetedBy(p1), 3f);
                }
                else Skip("interact: the pause menu", "no pause canvas");

                // the body in front of the box: the outline still draws, on top
                box.transform.position = Beyond(pc, cam, 0.55f);
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                int[] behind = null;
                yield return Counts(cam, new[] { Magenta }, c => behind = c);
                yield return Shot("42i-outline-behind-body");
                CheckStill(pc, boxAt, "interact: with the player's body in front of the box, the outline still draws (on top)", h.IsTargetedBy(p1) && behind[0] > 150, $"targeted {h.IsTargetedBy(p1)}, band {behind[0]}");

                // the variants for the owner: game look, white, gold; day and night; beside and beyond the body
                yield return Variants(pc, cam, h, box);

                // Dispose
                h.Dispose();
                yield return Frames(3);
                int[] gone = null;
                yield return Counts(cam, new[] { Magenta }, c => gone = c);
                Check("interact: Dispose removes it: inactive, not targeted, no component, no outline", !h.Active && !h.IsTargetedBy(p1) && !box.GetComponent<ActionInteract>() && gone[0] < 5 && !NearbyIs(pc, box),
                    $"active {h.Active}, component {(bool)box.GetComponent<ActionInteract>()}, band {gone[0]}, nearby {NearbyName(pc)}");
                h.Dispose();
                Check("interact: a second Dispose is harmless", !h.Active);
                Check("interact: after Dispose the toolkit holds nothing for it", Internals() == internals0, Internals());

                var hq = ModInteract.Add(this, "quiet", box, p => { }, new ModInteractOptions { Highlight = false, HighlightColor = Magenta });
                handles.Add(hq);
                yield return WaitFor(() => hq.IsTargetedBy(p1), 2f);
                int[] quiet = null;
                yield return Counts(cam, new[] { Magenta }, c => quiet = c);
                CheckStill(pc, boxAt, "interact: Highlight = false in the options: offered, with no outline", hq.IsTargetedBy(p1) && !hq.Highlight && quiet[0] < 5, $"targeted {hq.IsTargetedBy(p1)}, band {quiet[0]}");
                hq.Dispose();
                yield return Frames(2);

                var late = Box("late collider", Beside(pc, cam, 0.55f), 0.25f); boxes.Add(late);
                var lateAt = pc.GetPlayerTransform().position;
                UnityEngine.Object.DestroyImmediate(late.GetComponent<BoxCollider>());
                var hl = ModInteract.Add(this, "late collider", late, p => { });
                handles.Add(hl);
                bool errorFirst = hl.Error != null;
                late.AddComponent<BoxCollider>().isTrigger = true;
                yield return WaitFor(() => hl.IsTargetedBy(p1) && hl.Error == null, 3f);
                CheckStill(pc, lateAt, "interact: a collider added after Add works, and clears the Error", errorFirst && hl.IsTargetedBy(p1) && hl.Error == null, $"error at first {errorFirst}; now {hl}");
                hl.Dispose();
                UnityEngine.Object.Destroy(late);
                yield return Frames(2);

                // a destroyed target ends the handle
                var doomed = Box("doomed", Beside(pc, cam, 0.55f), 0.25f);
                var hd = ModInteract.Add(this, "doomed", doomed, p => { });
                handles.Add(hd);
                yield return WaitFor(() => hd.IsTargetedBy(p1), 2f);
                UnityEngine.Object.Destroy(doomed);
                yield return Frames(3);
                Check("interact: destroying the target ends the handle, and the toolkit holds nothing for it", !hd.Active && !hd.IsTargetedBy(p1) && Internals() == internals0,
                    $"active {hd.Active}; {Internals()}");
                var never = Box("never active", Beside(pc, cam, 3f), 0.25f);
                never.SetActive(false);   // OnDestroy doesn't run on an object that was never active
                var hn = ModInteract.Add(this, "never active", never, p => { }, new ModInteractOptions { PriorityRange = 0.6f });
                handles.Add(hn);
                UnityEngine.Object.Destroy(never);
                yield return Frames(2);
                var probe = Box("probe", Beside(pc, cam, 3f), 0.25f); boxes.Add(probe);
                var hp = ModInteract.Add(this, "probe", probe, p => { });   // the next Add prunes the dead one
                hp.Dispose();
                Check("interact: a target destroyed without ever being active ends at the next Add", !hn.Active && Internals() == internals0, $"active {hn.Active}; {Internals()}");

                // ---- close-range priority against a game interactable whose transform is nearer ----
                yield return PriorityChecks(pc, cam, p1, boxes, handles, seatFirst: true);
                yield return PriorityChecks(pc, cam, p1, boxes, handles, seatFirst: false);
                yield return PriorityHeightChecks(pc, cam, p1, boxes, handles);

                // ---- two local players ----
                yield return SplitInteract(boxes, handles);
            }
            finally
            {
                foreach (var x in handles) x.Dispose();
                foreach (var b in boxes) if (b) UnityEngine.Object.Destroy(b);
                spy.UnpatchSelf();
                LeaveSeat(pc);
            }
        }

        private IEnumerator PriorityChecks(PlayerController pc, Camera cam, ModPlayer p1, List<GameObject> boxes, List<ModInteractable> handles, bool seatFirst)
        {
            string order = seatFirst ? "seat made first" : "seat made last";
            GameObject seat = null, button = null;
            void MakeSeat() { seat = Box("seat", Beside(pc, cam, 0.2f), 0.2f); seat.AddComponent<SelfTestSeat>(); boxes.Add(seat); }
            void MakeButton() { button = Box("priority button", Beside(pc, cam, -0.55f), 0.3f); boxes.Add(button); }
            if (seatFirst) { MakeSeat(); MakeButton(); } else { MakeButton(); MakeSeat(); }
            var at = pc.GetPlayerTransform().position;

            var plain = ModInteract.Add(this, "no priority", button, p => { });
            handles.Add(plain);
            yield return WaitFor(() => NearbyIs(pc, seat), 2f);
            CheckStill(pc, at, $"interact ({order}): without PriorityRange the game's nearer seat wins", NearbyIs(pc, seat) && !plain.IsTargetedBy(p1), $"nearby {NearbyName(pc)}");
            plain.Dispose();

            var near = ModInteract.Add(this, "priority", button, p => { }, new ModInteractOptions { PriorityRange = 0.6f });
            handles.Add(near);
            yield return WaitFor(() => near.IsTargetedBy(p1), 2f);
            var hips = pc.GetPlayerTransform().position;
            float toSurface = (button.GetComponent<Collider>().ClosestPoint(hips) - hips).magnitude;
            float toSeat = (seat.transform.position - hips).magnitude, toButton = (button.transform.position - hips).magnitude;
            CheckStill(pc, at, $"interact ({order}): within PriorityRange the mod's button beats the nearer seat", near.IsTargetedBy(p1) && NearbyIs(pc, button),
                $"nearby {NearbyName(pc)}; hips to seat {toSeat:0.00} m, to button {toButton:0.00} m, to its collider {toSurface:0.00} m");

            button.transform.position = Beside(pc, cam, -0.95f);   // the collider ~0.8 m away: still in the 1 m scan, out of 0.6
            at = pc.GetPlayerTransform().position;
            yield return WaitFor(() => NearbyIs(pc, seat), 2f);
            hips = pc.GetPlayerTransform().position;
            toSurface = (button.GetComponent<Collider>().ClosestPoint(hips) - hips).magnitude;
            CheckStill(pc, at, $"interact ({order}): a step out of PriorityRange gives the seat back", NearbyIs(pc, seat) && !near.IsTargetedBy(p1), $"nearby {NearbyName(pc)}; to the button's collider {toSurface:0.00} m");
            near.Dispose();
            UnityEngine.Object.Destroy(seat); UnityEngine.Object.Destroy(button);
            yield return Frames(2);
        }

        /// <summary>PriorityRange is measured along the ground inside a height band, and reaches past the game's 1 m scan.</summary>
        private IEnumerator PriorityHeightChecks(PlayerController pc, Camera cam, ModPlayer p1, List<GameObject> boxes, List<ModInteractable> handles)
        {
            // Alone, inside the game's 1 m scan but outside the range: the game would offer it, PriorityRange doesn't.
            var lone = Box("lone button", Beside(pc, cam, 0.9f), 0.2f); boxes.Add(lone);
            var loneAt = pc.GetPlayerTransform().position;
            var hPlain = ModInteract.Add(this, "lone, no range", lone, p => { });
            handles.Add(hPlain);
            yield return WaitFor(() => hPlain.IsTargetedBy(p1), 2f);
            bool gameSees = hPlain.IsTargetedBy(p1);
            hPlain.Dispose();
            yield return Frames(2);
            var hLone = ModInteract.Add(this, "lone, out of range", lone, p => { }, new ModInteractOptions { PriorityRange = 0.6f });
            handles.Add(hLone);
            bool offered = false; float t1 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t1 < 1f) { if (hLone.IsTargetedBy(p1)) offered = true; yield return null; }
            var hipsNow = pc.GetPlayerTransform().position;
            var q = lone.GetComponent<Collider>().ClosestPoint(hipsNow);
            CheckStill(pc, loneAt, "interact: a lone target the game's scan would offer is not offered beyond its PriorityRange", gameSees && !offered,
                $"offered without a range {gameSees}; with range 0.6: {offered}; along the ground {new Vector2(q.x - hipsNow.x, q.z - hipsNow.z).magnitude:0.00} m");
            hLone.Dispose();
            UnityEngine.Object.Destroy(lone);
            yield return Frames(2);

            var hips = pc.GetPlayerTransform().position;
            var high = Box("high button", Beside(pc, cam, 0.3f) + Vector3.up * 1.1f, 0.2f); boxes.Add(high);
            var hHigh = ModInteract.Add(this, "high button", high, p => { }, new ModInteractOptions { PriorityRange = 0.6f });
            handles.Add(hHigh);
            yield return WaitFor(() => hHigh.IsTargetedBy(p1), 2f);
            float straight = (high.GetComponent<Collider>().ClosestPoint(hips) - hips).magnitude;
            Check("interact: PriorityRange counts along the ground: a button 1 m above the hips, 0.2 m aside, is offered (outside the game's 1 m scan)",
                hHigh.IsTargetedBy(p1), $"straight-line distance to its collider {straight:0.00} m, nearby {NearbyName(pc)}");
            hHigh.Dispose();
            var above = Box("button overhead", Beside(pc, cam, 0.2f) + Vector3.up * 1.6f, 0.2f); boxes.Add(above);
            var hAbove = ModInteract.Add(this, "button overhead", above, p => { }, new ModInteractOptions { PriorityRange = 0.6f });
            handles.Add(hAbove);
            bool ever = false; float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 1f) { if (hAbove.IsTargetedBy(p1)) ever = true; yield return null; }
            Check("interact: PriorityRange skips a button more than 1.2 m above the hips", !ever, $"nearby {NearbyName(pc)}");
            hAbove.Dispose();
            UnityEngine.Object.Destroy(high); UnityEngine.Object.Destroy(above);
            yield return Frames(2);
        }

        private IEnumerator Variants(PlayerController pc, Camera cam, ModInteractable h, GameObject box)
        {
            var cycle = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            float time0 = cycle ? ModTime.TimeOfDay : -1f;
            var brown = ModInteract.DefaultHighlightRimColor;
            var variants = new[]
            {
                ("game", ModInteract.DefaultHighlightColor, brown),
                ("white", Color.white, brown),
                ("gold", (Color)new Color32(247, 192, 0, 255), brown),
            };
            try
            {
                foreach (var (time, timeName) in new[] { (90f, "day"), (250f, "night") })
                {
                    if (cycle) { cycle.SetTimeOfDay(time); yield return Frames(10); }
                    foreach (var (place, at) in new[] { ("beside", (Func<Vector3>)(() => Beside(pc, cam, 0.55f))), ("behind", () => Beyond(pc, cam, 0.55f)) })
                    {
                        box.transform.position = at();
                        foreach (var (name, band, rim) in variants)
                        {
                            h.HighlightColor = band; h.HighlightRimColor = rim;
                            yield return WaitFor(() => h.IsTargetedBy(Net.LocalPlayers.FirstOrDefault()), 2f);
                            yield return Frames(4);
                            yield return Shot($"42i-variant-{timeName}-{place}-{name}");
                        }
                    }
                }
            }
            finally
            {
                h.HighlightColor = Magenta; h.HighlightRimColor = Cyan;
                if (cycle && time0 >= 0f) cycle.SetTimeOfDay(time0);
            }
        }

        private IEnumerator SplitInteract(List<GameObject> boxes, List<ModInteractable> handles)
        {
            var joined = new Outcome();
            yield return JoinSecondPlayer(joined);
            if (!joined.Ok) { Check("interact split-screen: a second local player joins", false, Rects()); yield break; }
            yield return SplitInteractBody(boxes, handles);
            var dropped = new Outcome();
            if (_joined != null) yield return DropSecondPlayer(dropped);
        }

        private IEnumerator SplitInteractBody(List<GameObject> boxes, List<ModInteractable> handles)
        {
            {
                var pcs = LocalControllers().OrderBy(p => p.GetLocalPlayerid()).ToList();
                var c0 = ModCameras.All.FirstOrDefault(c => c.LocalPlayerId == 0);
                var c1 = ModCameras.All.FirstOrDefault(c => c.LocalPlayerId == 1);
                var p1 = Net.LocalPlayers.FirstOrDefault(p => p.LocalIndex == 0);
                var p2 = Net.LocalPlayers.FirstOrDefault(p => p.LocalIndex == 1);
                if (pcs.Count < 2 || c0 == null || c1 == null || p1 == null || p2 == null)
                {
                    Check("interact split-screen: two controllers, cameras and players", false, $"{pcs.Count} controllers, cameras {c0 != null}/{c1 != null}, players {p1 != null}/{p2 != null}");
                    yield break;
                }
                // A joining player's character lands after its camera is up, and can knock player 1 over: wait until both are still.
                float settled = -1f;
                yield return Settle(pcs, 30f, s => settled = s);
                Info($"interact split-screen: players still after {settled:0.0} s, {(pcs[0].GetPlayerTransform().position - pcs[1].GetPlayerTransform().position).magnitude:0.00} m apart");
                // Two colours neither view has before anything is outlined (player 2's suit, for one, has pure cyan in it).
                yield return Frames(10);
                Texture2D shot = null;
                yield return Capture(t => shot = t);
                var candidates = new[] { Magenta, Cyan, new Color(0f, 1f, 0f), new Color(0f, 0f, 1f), new Color(1f, 0f, 0f) };
                var baseline = candidates.Select(c => Mathf.Max(CountColor(shot, c0.Camera.rect, c), CountColor(shot, c1.Camera.rect, c))).ToArray();
                UnityEngine.Object.Destroy(shot);
                var picked = Enumerable.Range(0, candidates.Length).OrderBy(i => baseline[i]).Take(2).ToArray();
                Color colA = candidates[picked[0]], colB = candidates[picked[1]];
                Info($"interact split-screen: colours in the views before: {string.Join(", ", baseline)}; using {colA} for player 1, {colB} for player 2");

                var a = Box("player 1's", Beside(pcs[0], c0.Camera, 0.55f), 0.25f); boxes.Add(a);
                var b = Box("player 2's", Beside(pcs[1], c1.Camera, 0.55f), 0.25f); boxes.Add(b);
                var asked = new int[4];
                var ha = ModInteract.Add(this, "player 1's", a, p => { }, new ModInteractOptions { CanUse = p => { asked[Mathf.Clamp(p.LocalIndex, 0, 3)]++; return p.LocalIndex == 0; }, HighlightColor = colA, HighlightRimColor = NoRim });
                var hb = ModInteract.Add(this, "player 2's", b, p => { }, new ModInteractOptions { CanUse = p => { asked[Mathf.Clamp(p.LocalIndex, 0, 3)]++; return p.LocalIndex == 1; }, HighlightColor = colB, HighlightRimColor = NoRim });
                handles.Add(ha); handles.Add(hb);
                yield return WaitFor(() => ha.IsTargetedBy(p1) && hb.IsTargetedBy(p2), 10f);
                Info($"interact split-screen: player 2 {InteractorState(pcs[1])}; hips to its box {(pcs[1].GetPlayerTransform().position - b.transform.position).magnitude:0.00} m; " +
                     $"CanUse asked for local index 0: {asked[0]}, 1: {asked[1]}; player 1 {InteractorState(pcs[0])}");
                CheckSplit(pcs, "interact split-screen: each player targets their own box, and not the other's", ha.IsTargetedBy(p1) && hb.IsTargetedBy(p2) && !ha.IsTargetedBy(p2) && !hb.IsTargetedBy(p1),
                    $"1: {NearbyName(pcs[0])}, 2: {NearbyName(pcs[1])}");
                yield return Frames(4);
                yield return Capture(t => shot = t);
                int m0 = CountColor(shot, c0.Camera.rect, colA), m1 = CountColor(shot, c1.Camera.rect, colA);
                int y0 = CountColor(shot, c0.Camera.rect, colB), y1 = CountColor(shot, c1.Camera.rect, colB);
                UnityEngine.Object.Destroy(shot);
                int[] aIn = null, aOut = null, bIn = null, bOut = null;
                yield return Where(c0.Camera, a, new[] { colA }, (i, o) => { aIn = i; aOut = o; });
                string whereA = LastWhere;
                yield return Where(c1.Camera, b, new[] { colB }, (i, o) => { bIn = i; bOut = o; });
                string whereB = LastWhere;
                CheckSplit(pcs, "interact split-screen: each outline is where its box is in that player's view", aIn[0] > 100 && aOut[0] < 20 && bIn[0] > 100 && bOut[0] < 20,
                    $"player 1: around its box {aIn[0]}, elsewhere {aOut[0]} ({whereA}); player 2: around its box {bIn[0]}, elsewhere {bOut[0]} ({whereB})");
                yield return Shot("42i-split-screen");
                CheckSplit(pcs, "interact split-screen: each outline draws in its own player's viewport only", m0 > 100 && m1 < 20 && y1 > 100 && y0 < 20 && baseline[picked[1]] < 20,
                    $"player 1's colour {m0} / {m1}, player 2's {y0} / {y1}; {Rects()}");
                ha.Dispose(); hb.Dispose();
            }
        }
    }
}
