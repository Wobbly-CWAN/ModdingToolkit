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
        private static readonly Color Magenta = new Color(1f, 0f, 1f), Cyan = new Color(0f, 1f, 1f), NoRim = new Color(0f, 0f, 0f, 0f);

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

        private static bool IsColor(Color32 c, Color want) => Math.Abs(c.r - want.r * 255) < 40 && Math.Abs(c.g - want.g * 255) < 40 && Math.Abs(c.b - want.b * 255) < 40;

        private IEnumerator InteractChecks042()
        {
            Check("interact: ModInteract is available", ModInteract.Available);
            Info($"interact: the outline is {(ModInteract.HighlightAvailable ? "available" : "NOT available")}");
            Check("interact: the outline is available (Internal-Colored and the UI material exist, ModCameras is on)", ModInteract.HighlightAvailable);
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
                // ---- the use path ----
                var box = Box("button", Beside(pc, cam, 0.55f), 0.25f); boxes.Add(box);
                int uses = 0; ModPlayer user = null; bool allow = true; string mode = "normal"; string prompt = "Press the selftest box";
                var h = ModInteract.Add(this, "button", box, p =>
                {
                    uses++; user = p;
                    if (mode == "once") allow = false;
                    if (mode == "throw") throw new InvalidOperationException("selftest: a throwing onUse");
                }, new ModInteractOptions { CanUse = p => allow, Prompt = p => prompt, HighlightColor = Magenta, HighlightRimColor = Cyan });
                handles.Add(h);
                Check("interact: Add on a box with a trigger collider gives an active handle, no Error", h.Active && h.Error == null, h.ToString());
                yield return WaitFor(() => h.IsTargetedBy(p1), 3f);
                Check("interact: the game's scan picks the box, and IsTargetedBy(player 1) is true", h.IsTargetedBy(p1) && NearbyIs(pc, box), $"nearby {NearbyName(pc)}");
                yield return WaitFor(() => _lastPrompt == prompt, 1f);
                Check("interact: the prompt shows the mod's text", _lastPrompt == prompt, $"prompt \"{_lastPrompt}\"");
                prompt = null;
                yield return WaitFor(() => _lastPrompt != "Press the selftest box", 1f);
                Check("interact: a null Prompt shows the game's own text", !string.IsNullOrEmpty(_lastPrompt) && _lastPrompt != "Press the selftest box", $"prompt \"{_lastPrompt}\"");
                prompt = "Press the selftest box";

                // the outline: magenta band, cyan rim, nothing on the box itself
                int[] on = null, off = null;
                yield return Counts(cam, new[] { Magenta, Cyan }, c => on = c);
                yield return Shot("42i-outline-test-colours");
                Color32 centre = default;
                yield return CentreColor(cam, box, c => centre = c);
                h.Highlight = false;
                yield return Counts(cam, new[] { Magenta, Cyan }, c => off = c);
                h.Highlight = true;
                Info($"interact: outline pixels on {on[0]} band / {on[1]} rim; off {off[0]} / {off[1]}; box centre {centre}");
                Check("interact: the outline draws a band and a rim around the box, in player 1's view", on[0] > 150 && on[1] > 80, $"band {on[0]}, rim {on[1]}");
                Check("interact: Highlight = false draws nothing", off[0] < 5 && off[1] < 5, $"band {off[0]}, rim {off[1]}");
                Check("interact: the inside is cut out: the box itself shows, not the outline", !IsColor(centre, Magenta) && !IsColor(centre, Cyan), centre.ToString());

                // a use: once, from player 1
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                bool pressed = PressInteract(pc);
                yield return Frames(2);
                Check("interact: a use runs onUse once, with player 1", pressed && uses == 1 && user != null && user.Equals(p1) && user.IsLocal && user.LocalIndex == 0,
                    $"pressed {pressed}, uses {uses}, user {user}");
                Check("interact: after a use the key isn't held (the game's pending request is cleared)", !(bool)RequestingField.GetValue(pc.GetPlayerControllerInteractor()));

                // two presses in one frame, CanUse turning false after the first: one use
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                mode = "once"; uses = 0;
                var it = pc.GetPlayerControllerInteractor();
                var action = Nearby(pc);
                RequestEnterMethod.Invoke(it, new[] { action });
                RequestEnterMethod.Invoke(it, new[] { action });
                Check("interact: two presses on one scan, CanUse false after the first: onUse runs once", uses == 1, $"uses {uses}");
                // the prompt doesn't come back on the stale scan
                bool cameBack = false; float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 0.5f) { if (h.IsTargetedBy(p1)) cameBack = true; yield return null; }
                Check("interact: after a use that made CanUse false, the prompt and outline don't come back (fresh scan)", !cameBack && !NearbyIs(pc, box), $"came back {cameBack}, nearby {NearbyName(pc)}");
                allow = true; mode = "normal";
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                Check("interact: CanUse true again offers it again", h.IsTargetedBy(p1));

                // a throwing onUse: logged, and the next use works at once
                mode = "throw"; uses = 0;
                PressInteract(pc);
                yield return Frames(2);
                bool held = (bool)RequestingField.GetValue(it);
                mode = "normal";
                yield return WaitFor(() => h.IsTargetedBy(p1), 2f);
                bool again = PressInteract(pc);
                yield return Frames(2);
                Check("interact: a throwing onUse doesn't hold the key; the next use works at once", !held && again && uses == 2, $"held {held}, pressed again {again}, uses {uses}");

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
                Check("interact: with the player's body in front of the box, the outline still draws (on top)", h.IsTargetedBy(p1) && behind[0] > 150, $"targeted {h.IsTargetedBy(p1)}, band {behind[0]}");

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

                // a destroyed target ends the handle
                var doomed = Box("doomed", Beside(pc, cam, 0.55f), 0.25f);
                var hd = ModInteract.Add(this, "doomed", doomed, p => { });
                handles.Add(hd);
                yield return WaitFor(() => hd.IsTargetedBy(p1), 2f);
                UnityEngine.Object.Destroy(doomed);
                yield return Frames(3);
                Check("interact: destroying the target ends the handle", !hd.Active && !hd.IsTargetedBy(p1));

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
            }
        }

        private IEnumerator PriorityChecks(PlayerController pc, Camera cam, ModPlayer p1, List<GameObject> boxes, List<ModInteractable> handles, bool seatFirst)
        {
            string order = seatFirst ? "seat made first" : "seat made last";
            GameObject seat = null, button = null;
            void MakeSeat() { seat = Box("seat", Beside(pc, cam, 0.2f), 0.2f); seat.AddComponent<SelfTestSeat>(); boxes.Add(seat); }
            void MakeButton() { button = Box("priority button", Beside(pc, cam, -0.55f), 0.3f); boxes.Add(button); }
            if (seatFirst) { MakeSeat(); MakeButton(); } else { MakeButton(); MakeSeat(); }

            var plain = ModInteract.Add(this, "no priority", button, p => { });
            handles.Add(plain);
            yield return WaitFor(() => NearbyIs(pc, seat), 2f);
            Check($"interact ({order}): without PriorityRange the game's nearer seat wins", NearbyIs(pc, seat) && !plain.IsTargetedBy(p1), $"nearby {NearbyName(pc)}");
            plain.Dispose();

            var near = ModInteract.Add(this, "priority", button, p => { }, new ModInteractOptions { PriorityRange = 0.6f });
            handles.Add(near);
            yield return WaitFor(() => near.IsTargetedBy(p1), 2f);
            var hips = pc.GetPlayerTransform().position;
            float toSurface = (button.GetComponent<Collider>().ClosestPoint(hips) - hips).magnitude;
            float toSeat = (seat.transform.position - hips).magnitude, toButton = (button.transform.position - hips).magnitude;
            Check($"interact ({order}): within PriorityRange the mod's button beats the nearer seat", near.IsTargetedBy(p1) && NearbyIs(pc, button),
                $"nearby {NearbyName(pc)}; hips to seat {toSeat:0.00} m, to button {toButton:0.00} m, to its collider {toSurface:0.00} m");

            button.transform.position = Beside(pc, cam, -0.95f);   // the collider ~0.8 m away: still in the 1 m scan, out of 0.6
            yield return WaitFor(() => NearbyIs(pc, seat), 2f);
            hips = pc.GetPlayerTransform().position;
            toSurface = (button.GetComponent<Collider>().ClosestPoint(hips) - hips).magnitude;
            Check($"interact ({order}): a step out of PriorityRange gives the seat back", NearbyIs(pc, seat) && !near.IsTargetedBy(p1), $"nearby {NearbyName(pc)}; to the button's collider {toSurface:0.00} m");
            near.Dispose();
            UnityEngine.Object.Destroy(seat); UnityEngine.Object.Destroy(button);
            yield return Frames(2);
        }

        /// <summary>PriorityRange is measured along the ground inside a height band, and reaches past the game's 1 m scan.</summary>
        private IEnumerator PriorityHeightChecks(PlayerController pc, Camera cam, ModPlayer p1, List<GameObject> boxes, List<ModInteractable> handles)
        {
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
                Check("interact split-screen: each player targets their own box, and not the other's", ha.IsTargetedBy(p1) && hb.IsTargetedBy(p2) && !ha.IsTargetedBy(p2) && !hb.IsTargetedBy(p1),
                    $"1: {NearbyName(pcs[0])}, 2: {NearbyName(pcs[1])}");
                yield return Frames(4);
                yield return Capture(t => shot = t);
                int m0 = CountColor(shot, c0.Camera.rect, colA), m1 = CountColor(shot, c1.Camera.rect, colA);
                int y0 = CountColor(shot, c0.Camera.rect, colB), y1 = CountColor(shot, c1.Camera.rect, colB);
                UnityEngine.Object.Destroy(shot);
                yield return Shot("42i-split-screen");
                Check("interact split-screen: each outline draws in its own player's viewport only", m0 > 100 && m1 < 5 && y1 > 100 && y0 < 5 && baseline[picked[1]] < 5,
                    $"player 1's colour {m0} / {m1}, player 2's {y0} / {y1}; {Rects()}");
                ha.Dispose(); hb.Dispose();
            }
        }
    }
}
