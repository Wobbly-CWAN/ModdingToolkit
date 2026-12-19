// ToolkitSelfTest: checks for ModdingToolkit 0.4.3's ModMap (toolkit-0.4.md, "ModMap"). The game's side is read from the
// scene's MinimapIconRenderer (its private icon list) and the icon's own getters; what's drawn is checked by counting a
// pure test colour (one the scene doesn't have, picked from a baseline shot) in each player's viewport, where the minimap is.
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
    public partial class SelfTest
    {
        private static ModMapIcon _menuIcon, _reloadIcon, _waitIcon;
        private static bool _waitHadMap;
        private static int _rendererBefore;


        /// <summary>
        /// Every registered icon to map-icons-(label).tsv in the shots folder: what a mod listing the game's icons would see
        /// (category, sprite, title, info asset, owning components, path). Input for ModMap's game-icon kinds.
        /// </summary>
        private void DumpIcons(string label)
        {
            try
            {
                var rows = new List<string> { "path\tcategory\tsprite\ttitle\tinfoAsset\tcomponents\tposition\tvisibility\tglobal\tarea" };
                var byCat = new Dictionary<string, int>();
                foreach (var i in Registered())
                {
                    if (!i) continue;
                    var go = i.gameObject;
                    var path = new List<string>(); for (var t = go.transform; t; t = t.parent) path.Insert(0, t.name);
                    var comps = new List<string>();
                    for (var t = go.transform; t && comps.Count < 12; t = t.parent)
                        foreach (var c in t.GetComponents<Component>())
                        {
                            if (!c || c is Transform || c is MinimapIcon) continue;
                            var n = c.GetType().Name;
                            if (!comps.Contains(n)) comps.Add(n);
                        }
                    string title = null; try { title = i.GetInfoData()?.GetTitle(); } catch (Exception) { }
                    var asset = StFields.TryRef(() => StFields.InfoData(i));
                    var cat = i.GetMinimapCategory().ToString();
                    byCat[cat] = byCat.TryGetValue(cat, out var n0) ? n0 + 1 : 1;
                    var pos = i.GetIconTransform() ? i.GetIconTransform().position : go.transform.position;
                    rows.Add(string.Join("\t", go.scene.name + "/" + string.Join("/", path), cat, i.GetIconSprite() ? i.GetIconSprite().name : "-",
                        (title ?? "-").Replace("\t", " ").Replace("\n", " "), asset ? asset.name : "-", string.Join(",", comps),
                        $"{pos.x:0},{pos.y:0},{pos.z:0}", i.GetPlayerVisibility().ToString(), i.IsGlobalVisible().ToString(), StFields.Try(() => StFields.Area(i))?.ToString() ?? "?"));
                }
                var dir = System.IO.Path.Combine(BepInEx.Paths.GameRootPath, GetType().Assembly.GetName().Name + "-shots");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "map-icons-" + label + ".tsv"), rows);
                Info($"map: dumped {rows.Count - 1} icons ({label}): " + string.Join(", ", byCat.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)));
            }
            catch (Exception e) { Info("map: icon dump failed: " + e.Message); }
        }

        private static MinimapIconRenderer MapRenderer() => UnityEngine.Object.FindObjectOfType<MinimapIconRenderer>();

        private static List<MinimapIcon> Registered() =>
            MapRenderer() is MinimapIconRenderer r && r ? StFields.TryRef(() => StFields.Icons(r)) ?? new List<MinimapIcon>() : new List<MinimapIcon>();

        /// <summary>The renderer's icon list can be read on this game version.</summary>
        private static bool IconsReadable(MinimapIconRenderer r) => StFields.TryRef(() => StFields.Icons(r)) != null;

        /// <summary>The game's icon behind a handle: the registered one drawing this sprite (each test icon gets its own sprite).</summary>
        private static MinimapIcon GameIcon(Sprite s) => Registered().FirstOrDefault(i => i && i.GetIconSprite() == s);

        private static Sprite TestSprite(Color c)
        {
            var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color32[32 * 32];
            for (int i = 0; i < px.Length; i++) px[i] = c;
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 100f);
        }

        private static float Flat(Vector3 a, Vector3 b) { a.y = 0; b.y = 0; return Vector3.Distance(a, b); }

        /// <summary>
        /// Pixels near each colour in the minimap corner of the camera's viewport (bottom left: a quarter of its width, under half
        /// its height; the scene's own colours, like the astronaut suit's cyan, stay out). Looser than CountColor: the minimap
        /// lightens icons a little (pure magenta draws as 255,50,255 on 1.2), so each channel may be off by up to 90.
        /// </summary>
        private IEnumerator MapCounts(Camera cam, Color[] colors, Action<int[]> got)
        {
            yield return Frames(3);
            Texture2D shot = null;
            yield return Capture(t => shot = t);
            var px = shot.GetPixels32();
            int w = shot.width, hgt = shot.height;
            var v = cam.rect;
            int x0 = Mathf.Clamp((int)(v.x * w), 0, w), x1 = Mathf.Clamp((int)((v.x + v.width * 0.25f) * w), 0, w);
            int y0 = Mathf.Clamp((int)(v.y * hgt), 0, hgt), y1 = Mathf.Clamp((int)((v.y + v.height * 0.45f) * hgt), 0, hgt);
            var n = new int[colors.Length];
            for (int k = 0; k < colors.Length; k++)
            {
                int r = (int)(colors[k].r * 255), g = (int)(colors[k].g * 255), b = (int)(colors[k].b * 255);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        var c = px[y * w + x];
                        if (Math.Abs(c.r - r) <= 90 && Math.Abs(c.g - g) <= 90 && Math.Abs(c.b - b) <= 90) n[k]++;
                    }
            }
            UnityEngine.Object.Destroy(shot);
            got(n);
        }

        // ---- main menu: an icon waits for a map, then ends with the world it was added in ----

        private IEnumerator MenuMapChecks043()
        {
            Check("map: ModMap is available", ModMap.Available);
            Check("map: no map on the main menu (HasMap false)", !ModMap.HasMap);
            var d = new ModMapIconOptions();
            Check("map: ModMapIconOptions defaults: Gameplay, every local player, no follow, no edge clamp, no title or description",
                d.Category == ModMapCategory.Gameplay && d.ShowTo == null && d.Follow == null && !d.ClampToMinimapEdge && d.Title == null && d.Description == null);
            if (!ModMap.Available) yield break;
            _menuIcon = ModMap.Add(this, "menu", Vector3.zero, TestSprite(Color.white));
            Check("map: an icon added on the main menu is active, waiting for a map", _menuIcon.Active && _menuIcon.Error == null, _menuIcon.ToString());
            yield return Frames(2);
            Check("map: nothing is made for it while there's no map", GameObject.Find("ModdingToolkit map icons") is var root && (!root || root.transform.childCount == 0));
        }

        // ---- island ----

        private IEnumerator MapChecks043()
        {
            if (!ModMap.Available) { Check("map: ModMap is available", false); yield break; }
            if (_menuIcon != null) Check("map: the main menu's icon ended when the island loaded", !_menuIcon.Active, _menuIcon.ToString());
            Check("map: the island has a map (HasMap)", ModMap.HasMap);
            var renderer = MapRenderer();
            var pc = LocalPcs().FirstOrDefault();
            var p1 = Net.LocalPlayers.FirstOrDefault();
            var c0 = ModCameras.All.FirstOrDefault();
            bool iconsField = renderer && IconsReadable(renderer);
            if (!renderer || pc == null || p1 == null || c0 == null || !iconsField)
            {
                Check("map: the renderer, player 1, its camera and the renderer's icon list", false, $"renderer {(bool)renderer}, controller {(bool)pc}, player {p1 != null}, camera {c0 != null}, field {iconsField}");
                yield break;
            }
            _rendererBefore = renderer.GetInstanceID();
            var cam = c0.Camera;
            Info($"map: {Registered().Count} game icons registered; Rewired players {Rewired.ReInput.players.playerCount} (all {Rewired.ReInput.players.allPlayerCount})");
            DumpIcons("island");
            var cats = new[] { MinimapCategory.Gameplay, MinimapCategory.Player, MinimapCategory.Jobs, MinimapCategory.ActiveJob, MinimapCategory.Shop, MinimapCategory.Waypoint, MinimapCategory.Mission };
            Info("map: player 1's categories off a job: " + string.Join(", ", cats.Select(c => $"{c} {(renderer.IsShowingCategory(pc, c) ? "shown" : "hidden")}")));
            Check("map: player 1's map shows Gameplay off a job, and not ActiveJob (as ModMapCategory's docs say)",
                renderer.IsShowingCategory(pc, MinimapCategory.Gameplay) && !renderer.IsShowingCategory(pc, MinimapCategory.ActiveJob));

            // Game sprites.
            var present = ModMap.GameSprite("present");
            var waypoint = ModMap.GameSprite("waypoint");
            var player = ModMap.GameSprite("player");
            Info($"map: game sprites: present {(present ? present.name : "none")}, waypoint {(waypoint ? waypoint.name : "none")}, player {(player ? player.name : "none")}");
            Check("map: GameSprite gives the present, waypoint and player icons on the island", present && waypoint && player);
            Check("map: GameSprite ignores case, and gives null for an unknown name", ModMap.GameSprite("PRESENT") == present && ModMap.GameSprite("no such icon") == null);

            // Adds that can't work.
            var noSprite = ModMap.Add(this, "no sprite", Vector3.zero, null);
            var deadFollow = ModMap.Add(this, "dead follow", Vector3.zero, TestSprite(Color.white), new ModMapIconOptions { Follow = FindDestroyedTransform() });
            Check("map: no sprite, or an already destroyed object to follow, gives an inactive handle with an Error",
                !noSprite.Active && noSprite.Error != null && !deadFollow.Active && deadFollow.Error != null && deadFollow.Error.Contains("destroyed"), $"{noSprite}; {deadFollow}");

            // No loading screen over the minimap: 0.9.6.5 shows one when split-screen ends (the interact section before this).
            float waitedFrom = Time.realtimeSinceStartup;
            yield return WaitFor(() => !UnitySingleton<UILoadingCanvas>.Instance.IsShowingLoading(), 90f);
            yield return Frames(10);
            Info($"map: loading screen gone after {Time.realtimeSinceStartup - waitedFrom:0.0} s");

            // The test colour: one the scene doesn't show now.
            var candidates = new[] { new Color(1f, 0f, 1f), new Color(0f, 1f, 1f), new Color(1f, 0f, 0f), new Color(0f, 0f, 1f) };
            int[] base0 = null;
            yield return MapCounts(cam, candidates, n => base0 = n);
            int pick = Array.IndexOf(base0, base0.Min());
            var colour = candidates[pick];
            Info($"map: baseline pixels per test colour (magenta, cyan, red, blue): {string.Join(", ", base0)}; using {colour}");

            // One icon, 25 m ahead.
            var fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            var at = pc.GetPlayerTransform().position + fwd * 25f;
            var sprite = TestSprite(colour);
            var h = ModMap.Add(this, "test", at, sprite, new ModMapIconOptions { Title = "Self-test icon", Description = "ModMap" });
            Check("map: Add gives an active handle with no Error", h.Active && h.Error == null, h.ToString());
            yield return Frames(4);
            var icon = GameIcon(sprite);
            Check("map: the icon is registered with the scene's map renderer", icon);
            if (!icon) { h.Dispose(); yield break; }
            var info = icon.GetInfoData();
            Check("map: Gameplay category, the title for the full map's popup, shown to player 1",
                icon.GetMinimapCategory() == MinimapCategory.Gameplay && info != null && StFields.TryRef(() => StFields.Title(info)) == "Self-test icon" && icon.IsVisible(pc) && h.IsShownTo(p1),
                $"category {icon.GetMinimapCategory()}, title {(info != null ? StFields.TryRef(() => StFields.Title(info)) : "none")}, visible {icon.IsVisible(pc)}");
            Check("map: Position reads where it was put", Flat(h.Position, at) < 0.01f, $"{h.Position} vs {at}");
            yield return new WaitForSecondsRealtime(1f);
            int[] shown = null;
            yield return MapCounts(cam, new[] { colour }, n => shown = n);
            yield return Shot("map-icon-shown");
            Check("map: Hide(player 1) hides it from them", h.Hide(p1) && !icon.IsVisible(pc) && !h.IsShownTo(p1));
            yield return new WaitForSecondsRealtime(1f);
            int[] hidden = null;
            yield return MapCounts(cam, new[] { colour }, n => hidden = n);
            Info($"map: test colour pixels: baseline {base0[pick]}, shown {shown[0]}, hidden {hidden[0]}");
            Check("map: the icon is drawn on player 1's minimap, and goes when hidden", shown[0] - hidden[0] >= 30 && hidden[0] <= base0[pick] + 10,
                $"baseline {base0[pick]}, shown {shown[0]}, hidden {hidden[0]}");
            Check("map: Show(player 1) shows it again; Show and Hide of null are false", h.Show(p1) && icon.IsVisible(pc) && !h.Show(null) && !h.Hide(null));

            // Moving it.
            var to = at + fwd * 10f;
            h.Position = to;
            yield return Frames(8);   // the renderer re-reads icons every third frame
            Check("map: setting Position moves where the game draws it", Flat(icon.GetIconPosition(), to) < 0.01f && Flat(h.Position, to) < 0.01f, $"{icon.GetIconPosition()} vs {to}");

            // Options.
            var mission = ModMap.Add(this, "mission", at, TestSprite(Color.grey), new ModMapIconOptions { Category = ModMapCategory.Mission, ClampToMinimapEdge = true });
            var nobody = ModMap.Add(this, "nobody", at, TestSprite(Color.black), new ModMapIconOptions { ShowTo = new ModPlayer[0] });
            yield return Frames(4);
            var mi = GameIcon(mission.Sprite());
            var ni = GameIcon(nobody.Sprite());
            Check("map: Category Mission and the edge clamp reach the game's icon", mi && mi.GetMinimapCategory() == MinimapCategory.Mission && mi.GetClampToMinimap() != PlayerVisibility.None,
                mi ? $"{mi.GetMinimapCategory()}, clamp {mi.GetClampToMinimap()}" : "not registered");
            Check("map: ShowTo empty shows it to nobody; Show(player 1) then shows it", ni && !ni.IsVisible(pc) && !nobody.IsShownTo(p1) && nobody.Show(p1) && ni.IsVisible(pc));
            mission.Dispose(); nobody.Dispose();

            // Following an object.
            var box = Box("map follow", at, 0.3f);
            var follow = ModMap.Add(this, "follow", Vector3.zero, TestSprite(Color.yellow), new ModMapIconOptions { Follow = box.transform });
            yield return Frames(4);
            var fi = GameIcon(follow.Sprite());
            box.transform.position = at + Vector3.right * 7f;
            yield return Frames(8);
            Check("map: a following icon is drawn where its object is", follow.Active && fi && Flat(fi.GetIconPosition(), box.transform.position) < 0.01f && Flat(follow.Position, box.transform.position) < 0.01f,
                fi ? $"{fi.GetIconPosition()} vs {box.transform.position}" : "not registered");
            Check("map: a following icon's object stays under the toolkit's root, not in the followed object", fi && fi.transform.parent && fi.transform.parent.name == "ModdingToolkit map icons",
                fi && fi.transform.parent ? fi.transform.parent.name : "none");
            box.SetActive(false);
            yield return new WaitForSecondsRealtime(0.8f);
            bool offHidden = fi && !fi.IsGlobalVisible();
            box.SetActive(true);
            yield return new WaitForSecondsRealtime(0.8f);
            Check("map: a following icon hides while its object is switched off, and comes back", offHidden && fi && fi.IsGlobalVisible() && follow.Active);
            var moved = ModMap.Add(this, "follow then move", Vector3.zero, TestSprite(Color.magenta), new ModMapIconOptions { Follow = box.transform });
            yield return Frames(4);
            moved.Position = at;
            yield return Frames(8);
            var mvi = GameIcon(moved.Sprite());
            Check("map: setting Position on a following icon stops following", mvi && Flat(mvi.GetIconPosition(), at) < 0.01f && mvi.GetIconTransform() == mvi.transform,
                mvi ? $"{mvi.GetIconPosition()} vs {at}" : "not registered");
            moved.Dispose();
            UnityEngine.Object.Destroy(box);
            yield return new WaitForSecondsRealtime(1.2f);
            Check("map: it ends when the object is destroyed, and leaves the renderer", !follow.Active && !Registered().Any(i => i && i.GetIconSprite() == follow.Sprite()), follow.ToString());

            // Disposing.
            h.Dispose();
            yield return Frames(2);
            Check("map: Dispose ends it and takes it off the map; a second Dispose is fine", !h.Active && !GameIcon(sprite) && !h.Show(p1), h.ToString());
            h.Dispose();

            // Kept for the world reload: it must end then. And one added while the reload's loading screen is up (Kind None),
            // which must show once the new world's map is there.
            _reloadIcon = ModMap.Add(this, "reload", at, TestSprite(Color.green));
            StartCoroutine(AddDuringLoad());
        }

        private IEnumerator AddDuringLoad()
        {
            // The reload goes island, main menu, island: add it on the way back in (an icon added on the way out belongs to the
            // main menu and ends with it, as documented).
            float t0 = Time.realtimeSinceStartup;
            while (ModWorld.Kind != WorldKind.MainMenu)
            {
                if (Time.realtimeSinceStartup - t0 > 900f) yield break;
                yield return null;
            }
            while (ModWorld.Kind != WorldKind.None)
            {
                if (Time.realtimeSinceStartup - t0 > 900f) yield break;
                yield return null;
            }
            _waitHadMap = ModMap.HasMap;
            _waitIcon = ModMap.Add(this, "added while loading", Vector3.zero, TestSprite(new Color(1f, 0.5f, 0f)));
        }

        /// <summary>A transform that's destroyed but not null as a reference.</summary>
        private static Transform FindDestroyedTransform()
        {
            var go = new GameObject("selftest destroyed");
            var t = go.transform;
            UnityEngine.Object.DestroyImmediate(go);
            return t;
        }

        // ---- split-screen ----

        /// <summary>Moves a joined local player beside player 1 when the game spawned them far off (player 2's spawn spot comes
        /// from the save, and a hosted session earlier in the run can leave it anywhere), so an icon near player 1 is on both
        /// minimaps.</summary>
        private IEnumerator BesidePlayer1(PlayerController pc1, PlayerController pc2, string what)
        {
            float d = Vector3.Distance(pc1.GetPlayerTransform().position, pc2.GetPlayerTransform().position);
            if (d < 30f) yield break;
            if (!MovePlayer(pc2, pc1.GetPlayerTransform().position + Vector3.right * 3f + Vector3.up)) { Info($"{what}: player 2 is {d:F0} m away and couldn't be moved"); yield break; }
            Info($"{what}: player 2 spawned {d:F0} m away; moved beside player 1");
            yield return new WaitForSecondsRealtime(1f);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool MovePlayer(PlayerController pc, Vector3 at) { try { return MovePlayerCore(pc, at); } catch (Exception) { return false; } }

        // Its own method: a game version without SetPlayerPosition fails at JIT here, inside MovePlayer's try.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool MovePlayerCore(PlayerController pc, Vector3 at)
        {
            var ch = pc.GetPlayerCharacter();
            if (!ch) return false;
            ch.SetPlayerPosition(at);
            return true;
        }

        private IEnumerator MapSplitChecks043()
        {
            if (!ModMap.Available) yield break;
            var p1 = Net.LocalPlayers.FirstOrDefault();
            var pc1 = LocalPcs().FirstOrDefault();
            var c0 = ModCameras.All.FirstOrDefault();
            if (p1 == null || pc1 == null || c0 == null) { Check("map split: player 1 and its camera", false); yield break; }
            var candidates = new[] { new Color(1f, 0f, 1f), new Color(0f, 1f, 1f), new Color(1f, 0f, 0f), new Color(0f, 0f, 1f) };
            var fwd = Vector3.ProjectOnPlane(c0.Camera.transform.forward, Vector3.up).normalized;
            var at = pc1.GetPlayerTransform().position + fwd * 25f;
            Color colour = candidates[0];
            Sprite sprite = null;
            ModMapIcon h = null;
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            if (!joined.Ok || LastJoined == null) { Check("map split: a second local player joins", false); yield break; }
            var pc2 = LastJoined;
            yield return BesidePlayer1(pc1, pc2, "map split");
            var cams = ModCameras.All.ToList();
            var cam1 = cams.FirstOrDefault(c => c.Player != null && c.Player.Equals(p1))?.Camera;
            var p2 = Net.LocalPlayers.FirstOrDefault(p => !p.Equals(p1));
            var cam2 = cams.FirstOrDefault(c => c.Player != null && p2 != null && c.Player.Equals(p2))?.Camera;
            if (cam1 == null || cam2 == null || p2 == null)
            {
                Check("map split: both players and their cameras", false, $"cam1 {cam1 != null}, cam2 {cam2 != null}, p2 {p2 != null}");
            }
            else
            {
                // The colour neither viewport has.
                int[] b1 = null, b2 = null;
                yield return MapCounts(cam1, candidates, n => b1 = n);
                yield return MapCounts(cam2, candidates, n => b2 = n);
                int pick = Enumerable.Range(0, candidates.Length).OrderBy(i => b1[i] + b2[i]).First();
                colour = candidates[pick];
                sprite = TestSprite(colour);
                h = ModMap.Add(this, "split", at, sprite);
                yield return new WaitForSecondsRealtime(1.2f);
                var icon = GameIcon(sprite);
                Check("map split: an every-player icon is shown to both local players", icon && icon.IsVisible(pc1) && icon.IsVisible(pc2) && h.IsShownTo(p1) && h.IsShownTo(p2));
                int[] s1 = null, s2 = null;
                yield return MapCounts(cam1, new[] { colour }, n => s1 = n);
                yield return MapCounts(cam2, new[] { colour }, n => s2 = n);
                yield return Shot("map-split-both");
                h.Hide(p2);
                yield return new WaitForSecondsRealtime(1f);
                int[] h1 = null, h2 = null;
                yield return MapCounts(cam1, new[] { colour }, n => h1 = n);
                yield return MapCounts(cam2, new[] { colour }, n => h2 = n);
                yield return Shot("map-split-p1-only");
                Info($"map split: test colour pixels: baseline {b1[pick]}/{b2[pick]}, both shown {s1[0]}/{s2[0]}, player 2 hidden {h1[0]}/{h2[0]}");
                Check("map split: drawn on both minimaps; Hide(player 2) takes it off theirs only",
                    s1[0] - b1[pick] >= 20 && s2[0] - b2[pick] >= 20 && h1[0] - b1[pick] >= 20 && h2[0] <= b2[pick] + 10,
                    $"baseline {b1[pick]}/{b2[pick]}, both {s1[0]}/{s2[0]}, p2 hidden {h1[0]}/{h2[0]}");
                h.Show(p2);
                yield return Frames(2);
            }
            int mask2 = (int)PlayerVisibilityRenderer.GetPlayerMask(pc2);
            var dropped = new Outcome();
            yield return DropLocalPlayer(dropped);
            Check("map split: the second player drops out", dropped.Ok);
            yield return new WaitForSecondsRealtime(1.2f);
            if (h != null)
            {
                var icon = GameIcon(sprite);
                Check("map split: after player 2 leaves, the icon no longer carries their bit (the next player with that id would inherit it)",
                    icon && ((int)icon.GetPlayerVisibility() & mask2) == 0 && icon.IsVisible(pc1),
                    icon ? $"visibility {icon.GetPlayerVisibility()}, player 2's bit {mask2}" : "not registered");
                h.Dispose();
            }

            // An icon added with one player, then a player joins: they get it too.
            var late = ModMap.Add(this, "late", at, TestSprite(Color.white));
            var again = new Outcome();
            yield return JoinLocalPlayer(again);
            if (again.Ok && LastJoined != null)
            {
                yield return new WaitForSecondsRealtime(1.2f);
                var li = GameIcon(late.Sprite());
                Check("map split: a local player who joins later sees the every-player icons", li && li.IsVisible(LastJoined), li ? li.GetPlayerVisibility().ToString() : "not registered");
                var d = new Outcome();
                yield return DropLocalPlayer(d);
            }
            else Check("map split: a second local player joins again", false);
            late.Dispose();
        }

        // ---- after TimeReloadChecks041 left the world and loaded it again ----

        private IEnumerator MapReloadChecks043()
        {
            if (!ModMap.Available || _reloadIcon == null) yield break;
            if (!_worldReloaded) { Skip("map after a world load: icons across the unload and the next load", "the world didn't load again: time on a reload stopped before it"); _reloadIcon.Dispose(); _waitIcon?.Dispose(); yield break; }
            Check("map: an icon ends when its world unloads", !_reloadIcon.Active, _reloadIcon.ToString());
            if (_waitIcon == null) Check("map: an icon was added during the reload's loading screen", false);
            else
            {
                Info($"map: during the loading screen into the island HasMap read {_waitHadMap}");
                var wi = GameIcon(_waitIcon.Sprite());
                var pc0 = LocalPcs().FirstOrDefault();
                Check("map: an icon added during a loading screen shows once the new world's map is there", _waitIcon.Active && wi && pc0 && wi.IsVisible(pc0),
                    $"{_waitIcon}; registered {(bool)wi}");
                _waitIcon.Dispose();
            }
            var renderer = MapRenderer();
            Info($"map: the map renderer {(renderer && renderer.GetInstanceID() != _rendererBefore ? "is a new one" : "is the same one")} after the world load");
            var pc = LocalPcs().FirstOrDefault();
            var sprite = TestSprite(Color.cyan);
            var h = ModMap.Add(this, "after reload", pc ? pc.GetPlayerTransform().position : Vector3.zero, sprite);
            yield return Frames(4);
            Check("map: after the world load a new icon registers with the new renderer", h.Active && GameIcon(sprite) && pc && GameIcon(sprite).IsVisible(pc), h.ToString());
            h.Dispose();
            yield return Frames(2);
            Check("map: no toolkit icon is left over", GameObject.Find("ModdingToolkit map icons") is var root && (!root || root.transform.childCount == 0)
                && !Registered().Any(i => i && i.name.StartsWith("ModMap ")),
                GameObject.Find("ModdingToolkit map icons") is var r2 && r2 ? string.Join(", ", r2.GetComponentsInChildren<Transform>().Skip(1).Select(t => t.name)) : "");
        }
    }

    internal static class ModMapIconTestExtensions
    {
        private static readonly FieldInfo SpriteField = AccessTools.Field(typeof(ModMapIcon), "Sprite");
        /// <summary>The handle's sprite (internal in the toolkit): how the test finds its game icon.</summary>
        internal static Sprite Sprite(this ModMapIcon h) => SpriteField?.GetValue(h) as Sprite;
    }
}
