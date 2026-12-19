// ToolkitSelfTest: the 0.4.7 restyle after the owner's hands-on pass (2026-12-19): checkbox and input rows drawn plain (no
// button look), the game's own text box for fields, button rows in windows sized to their text, the window title centred,
// the footer (a main action beside Cancel, each sized to its label), the help band without its dark strip, taller button
// rows on the Tab menu, and the page's scroll kept when a value changes (a pad's left/right through the game's own event
// system, then the mod's refresh), on the Tab menu and in a window. Screenshots for the owner.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private bool _rToggle, _rCheck;
        private int _rChoice, _rPicks, _rFarBuilds;
        private float _rStep, _rSlide = 1f;
        private string _rText = "";
        private readonly bool[] _rFar = new bool[40];
        private readonly float[] _rFarStep = new float[40];

        private void BuildEveryRow047c(MenuPage p)
        {
            p.Info("ST every row kind a window draws, after the owner's look pass.");
            p.AddHeader("ST Rows");
            p.AddButton("ST Action", () => _rPicks++).Help = "ST an action button";
            p.AddSubMenu("ST Sub page", s => s.AddButton("ST inner", () => { }));
            p.AddToggle("ST Toggle", () => _rToggle, v => _rToggle = v);
            p.AddChoice("ST Choice", new[] { "Ant", "Bee", "Cat" }, () => _rChoice, i => _rChoice = i);
            p.AddStepper("ST Stepper", () => _rStep, v => _rStep = v, 1f, 0f, 9f);
            p.AddSlider("ST Slider", () => _rSlide, v => _rSlide = v, 0.5f, 0f, 5f, "0.0", " x");
            p.AddCheckbox("ST Checkbox", () => _rCheck, v => _rCheck = v);
            p.AddInput("ST Name", () => _rText, t => _rText = t, new MenuInputOptions { Placeholder = "ST type a name" });
            p.AddNote("ST a note under the rows, as mods explain things.");
            p.AddSeparator();
            p.AddTextView("ST text view line 1\nST text view line 2\nST text view line 3", 2);
            var items = new List<MenuListItem> { new MenuListItem("ST Item one") { Value = "1" }, new MenuListItem("ST Item two") { Value = "2" } };
            p.AddList(items, it => _rPicks++);
        }

        /// <summary>A long page whose rows refresh the page when they change, as the Cheats Menu's do.</summary>
        private void BuildFar047c(MenuPage p)
        {
            _rFarBuilds++;
            var w = p.Window; var pl = p.Player;
            System.Action refresh = () => { if (w != null) w.Refresh(); else ModMenu.Refresh(pl); };
            for (int i = 1; i <= 26; i++)
            {
                int k = i;
                if (i % 3 == 0) p.AddStepper("ST Far step " + i, () => _rFarStep[k], v => { _rFarStep[k] = v; refresh(); }, 1f, 0f, 9f);
                else p.AddToggle("ST Far " + i, () => _rFar[k], v => { _rFar[k] = v; refresh(); });
            }
        }

        /// <summary>The row with the player's cursor, in a window or on the Tab menu.</summary>
        private static GameObject FocusedRow(ModPlayer p) => KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Object;

        private static ScrollRect ScrollOf(GameObject row) => row ? row.GetComponentInParent<ScrollRect>() : null;

        /// <summary>Scrolls the rows so <paramref name="row"/> sits at the top edge of the view (whole, but far from centred).</summary>
        private static float ScrollRowToTop(GameObject row)
        {
            var sr = ScrollOf(row);
            if (!sr || !sr.content || !sr.viewport) return -1f;
            Canvas.ForceUpdateCanvases();
            var rt = (RectTransform)row.transform;
            float top = -sr.content.InverseTransformPoint(rt.TransformPoint(new Vector3(0f, rt.rect.yMax, 0f))).y;
            float max = Mathf.Max(0f, sr.content.rect.height - sr.viewport.rect.height);
            float y = Mathf.Clamp(top - 2f, 0f, max);
            sr.velocity = Vector2.zero;
            sr.content.anchoredPosition = new Vector2(sr.content.anchoredPosition.x, y);
            return y;
        }

        /// <summary>A pad's left/right on the selected row through the game's own event system (PlayerEventSystem.OnMove: it centres the row, then the row's OnUIMove).</summary>
        private static bool GamePadMove(GameObject row, int dir)
        {
            if (!row) return false;
            var es = UnityEngine.Object.FindObjectsOfType<PlayerEventSystem>().FirstOrDefault(e => e && e.GetSelected() == row);
            var onMove = HarmonyLib.AccessTools.Method(typeof(PlayerEventSystem), "OnMove", new[] { typeof(Selectable), typeof(AxisEventData), typeof(AxisEventData) });
            if (!es || onMove == null) return false;
            var e1 = new AxisEventData(EventSystem.current) { moveDir = dir < 0 ? MoveDirection.Left : MoveDirection.Right, moveVector = new Vector2(dir, 0f) };
            var e2 = new AxisEventData(EventSystem.current) { moveDir = MoveDirection.None, moveVector = Vector2.zero };
            onMove.Invoke(es, new object[] { row.GetComponent<Selectable>(), e1, e2 });
            return true;
        }

        /// <summary>One scroll check: the row at the top of the view, a pad move on it and the page's refresh, the rows don't move.</summary>
        private IEnumerator KeepScroll047c(ModPlayer p, string where, string label, System.Func<bool> changed, System.Action refresh = null, int dir = 1)
        {
            Check($"{where}: the cursor goes to '{label}'", KitProbe.Focus(p, label));
            yield return Frames(2);
            var row = FocusedRow(p);
            var sr = ScrollOf(row);
            float y0 = ScrollRowToTop(row);
            yield return Frames(3);
            float before = sr ? sr.content.anchoredPosition.y : -1f;
            int kept0 = KitProbe.MovesKept;
            bool moved = GamePadMove(row, dir);
            refresh?.Invoke();        // a mod refreshing its page after the change (the window's rows do it in their setters)
            yield return Frames(4);
            row = FocusedRow(p);
            float after = sr ? sr.content.anchoredPosition.y : -2f;
            Check($"{where}: a pad's {(dir < 0 ? "left" : "right")} on '{label}' (the game's own event system) changes it", moved && changed(), $"moved {moved}");
            Check($"{where}: changing '{label}' and the page's refresh keep the scroll where it was", sr && y0 > 0f && Mathf.Abs(after - before) < 0.5f,
                $"before {before:0.0}, after {after:0.0}, put back {KitProbe.MovesKept - kept0}x");
            Check($"{where}: the cursor stays on '{label}'", KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Label == label, KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Label);
            // Enter or A on it (a press cycles it), then the refresh: same.
            KitProbe.Press(p, label);
            refresh?.Invoke();
            yield return Frames(4);
            float pressed = sr ? sr.content.anchoredPosition.y : -3f;
            Check($"{where}: a press on '{label}' and the refresh keep the scroll too", Mathf.Abs(pressed - before) < 0.5f, $"before {before:0.0}, after {pressed:0.0}");
        }

        // ================================================================== main menu: the custom game window's footer and title

        private IEnumerator FooterChecks047c(IReadOnlyList<KitProbeRow> rows)
        {
            Check("restyle: the custom game window has no Start row: Start is the footer's", !rows.Any(r => r.Kind == "button" && r.Label == "Start") && rows.Count(r => r.Kind == "footer") == 1,
                string.Join(" | ", rows.Select(r => r.Kind + ":" + r.Label)));
            Check("restyle: the close button reads \"Cancel\" beside Start", KitProbe.CloseLabel(null) == "Cancel", KitProbe.CloseLabel(null));
            var frame = Floats(KitProbe.Frame(null));
            var start = Floats(KitProbe.RowRect(null, "Start"));
            var cancel = Floats(KitProbe.RowRect(null, "#close"));
            if (frame.Length == 4 && start.Length == 4 && cancel.Length == 4)
            {
                Check("restyle: Start sits left of Cancel on the same line", start[0] + start[2] <= cancel[0] + 1f && Mathf.Abs((start[1] + start[3] / 2f) - (cancel[1] + cancel[3] / 2f)) < 2f,
                    $"start {KitProbe.RowRect(null, "Start")}, cancel {KitProbe.RowRect(null, "#close")}");
                Check("restyle: the footer buttons are sized to their labels, not stretched (each under a quarter of the frame)", start[2] < frame[2] * 0.25f && cancel[2] < frame[2] * 0.25f,
                    $"start {start[2]:0}, cancel {cancel[2]:0}, frame {frame[2]:0}");
                float mid = (start[0] + cancel[0] + cancel[2]) / 2f, frameMid = frame[0] + frame[2] / 2f;
                Info($"restyle: footer centre {mid:0}, frame centre {frameMid:0}");
                float tc = KitProbe.TitleCentre(null);
                Check("restyle: the title's letters are centred on the frame", tc > 0f && Mathf.Abs(tc - frameMid) < frame[2] * 0.01f + 4f, $"title {tc:0}, frame {frameMid:0}");
            }
            else Check("restyle: the footer and frame rects read", false, $"{KitProbe.Frame(null)} / {KitProbe.RowRect(null, "Start")} / {KitProbe.RowRect(null, "#close")}");
            KitProbe.Focus(null, "Start");
            yield return Frames(2);
            Check("restyle: the cursor reaches Start (the end of the rows' round), and its help shows", KitProbe.Rows(null).FirstOrDefault(r => r.Kind == "footer")?.Focused == true && (KitProbe.Help(null) ?? "").Contains("save slot"),
                KitProbe.Help(null));
            var sel = KitProbe.Selected(null)?.GetComponent<Selectable>();
            var up = sel ? sel.navigation.selectOnUp : null;
            Check("restyle: up from Start goes to the last row", up && KitProbe.Rows(null).LastOrDefault(r => r.Kind != "footer" && r.Object && r.Object.GetComponent<Selectable>())?.Object == up.gameObject, up ? up.name : "none");
            CheckPlainRow047c(null, "ST Friendly fire", "custom game");
            CheckField047c(null, "ST Server name", "custom game");
            KitProbe.Focus(null, "ST Friendly fire");
            yield return Frames(2);
            ShowFocus(null);
            yield return Wait(0.3f);
        }

        /// <summary>
        /// The cursor row's highlight as a player sees it: the game draws it only for a pad, the kit for the keyboard, and a test
        /// run has used neither, so the row is told it's selected here (screenshots only).
        /// </summary>
        private static void ShowFocus(ModPlayer p)
        {
            var go = FocusedRow(p);
            if (go) ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.selectHandler);
        }

        private static Transform WindowRootOf(GameObject go)
        {
            for (var t = go ? go.transform : null; t; t = t.parent) if (t.name.StartsWith("Kit window:")) return t;
            return null;
        }

        private static float[] Floats(string s)
        {
            if (string.IsNullOrEmpty(s)) return new float[0];
            var parts = s.Split(' ');
            var list = new List<float>();
            foreach (var x in parts) if (float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f)) list.Add(f);
            return list.ToArray();
        }

        /// <summary>A checkbox or input row has no button look: its background image has no sprite and shows nothing; its label is ink until focused.</summary>
        private static void CheckPlainRow047c(ModPlayer p, string label, string where)
        {
            var r = KitProbe.Rows(p).FirstOrDefault(x => x.Label == label);
            var go = r?.Object;
            var img = go ? go.GetComponent<Image>() : null;
            var sel = go ? go.GetComponent<Selectable>() : null;
            Check($"restyle ({where}): '{label}' is a plain row (no button background, the label tinted by the selection)",
                img && !img.sprite && img.color.a < 0.01f && sel && sel.transition == Selectable.Transition.ColorTint && sel.targetGraphic is TMP_Text,
                img ? $"sprite {(img.sprite ? img.sprite.name : "none")}, alpha {img.color.a:0.00}, transition {sel?.transition}" : "no row");
        }

        /// <summary>An input row's box is the game's text box sprite (Keyboard_Text), not white.</summary>
        private static void CheckField047c(ModPlayer p, string label, string where)
        {
            var go = KitProbe.Rows(p).FirstOrDefault(x => x.Label == label)?.Object;
            var box = go ? go.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i && i.name == "Field") : null;
            bool sprite = box && box.sprite && box.sprite.name.StartsWith("Keyboard_Text");
            Check($"restyle ({where}): '{label}' draws in the game's text box (Keyboard_Text, sliced), not a white box",
                box && sprite && box.type == Image.Type.Sliced, box ? $"sprite {(box.sprite ? box.sprite.name : "none")}, colour {box.color}" : "no field");
        }

        // ================================================================== in a world

        private IEnumerator RestyleChecks047c()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("restyle: a local player", false); yield break; }
            if (_wsActive != null) _wsActive.Value = true;

            // ---- the Tab menu: taller button rows, the icon inside the button, the band without a strip ----
            yield return OpenMenu(p1);
            KitProbe.OpenEntry(p1, KitEntry); yield return Frames(3);
            var btn = KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Kit button");
            var brt = btn?.Object ? (RectTransform)btn.Object.transform : null;
            var icon = brt ? brt.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i && i.name == "Icon" && i.gameObject.activeSelf) : null;
            Check("restyle (tab menu): a button row is 76 tall (66 before), its icon inside with room", brt && Mathf.Abs(brt.rect.height - 76f) < 0.5f && icon && icon.rectTransform.rect.height <= brt.rect.height - 24f,
                brt ? $"row {brt.rect.height:0}, icon {(icon ? icon.rectTransform.rect.height : 0f):0}" : "no row");
            var arrow = KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Kit toggle")?.Object;
            Check("restyle (tab menu): arrow rows keep their height (66)", arrow && Mathf.Abs(((RectTransform)arrow.transform).rect.height - 66f) < 0.5f);
            var band = brt ? brt.root.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i && i.name == "Kit help and hints (ModdingToolkit)" && i.gameObject.activeInHierarchy) : null;
            Check("restyle (tab menu): the help band has no dark strip", band && band.color.a < 0.01f, band ? band.color.ToString() : "no band");
            KitProbe.Focus(p1, "ST Kit button"); yield return Frames(2);
            ShowFocus(p1); yield return Wait(0.3f);
            yield return Shot("047c-tab-menu");

            // ---- the Tab menu: a value change doesn't move the page ----
            float step0 = _kStep;
            yield return KeepScroll047c(p1, "restyle (tab menu)", "ST Kit stepper", () => _kStep != step0, () => ModMenu.Refresh(p1));
            ModMenu.Refresh(p1);   // the mod's own refresh, again on its own
            yield return Frames(3);
            yield return CloseMenu(p1);

            // ---- a window: every row kind ----
            var tabs = new List<ModWindowTab> { new ModWindowTab("ST Every row", BuildEveryRow047c), new ModWindowTab("ST Long", BuildFar047c) };
            var w = ModUI.OpenWindow(this, p1, "ST Restyle", tabs, null, new ModWindowOptions { Size = ModWindowSize.Large });
            yield return Frames(4);
            Check("restyle (window): it opens", w.Active && KitProbe.Window(p1) == w);
            var frame = Floats(KitProbe.Frame(p1));
            var act = Floats(KitProbe.RowRect(p1, "ST Action"));
            var sub = Floats(KitProbe.RowRect(p1, "ST Sub page"));
            var chk = Floats(KitProbe.RowRect(p1, "ST Checkbox"));
            if (frame.Length == 4 && act.Length == 4 && sub.Length == 4 && chk.Length == 4)
            {
                Check("restyle (window): button rows are sized to their text, not window-wide (under half the rows' width)", act[2] < chk[2] * 0.5f && sub[2] < chk[2] * 0.5f && act[2] > 0f,
                    $"action {act[2]:0}, sub {sub[2]:0}, rows {chk[2]:0}");
                Check("restyle (window): button rows start at the rows' left edge", Mathf.Abs(act[0] - chk[0]) < 1f, $"{act[0]:0} vs {chk[0]:0}");
                float tc = KitProbe.TitleCentre(p1), frameMid = frame[0] + frame[2] / 2f;
                Check("restyle (window): the title's letters are centred on the frame", tc > 0f && Mathf.Abs(tc - frameMid) < frame[2] * 0.01f + 4f, $"title {tc:0}, frame {frameMid:0}");
            }
            else Check("restyle (window): the rects read", false, $"{KitProbe.Frame(p1)} / {KitProbe.RowRect(p1, "ST Action")} / {KitProbe.RowRect(p1, "ST Checkbox")}");
            Check("restyle (window): a window without a footer action has a \"Close\" button and no footer row", KitProbe.CloseLabel(p1) == "Close" && !KitProbe.Rows(p1).Any(r => r.Kind == "footer"), KitProbe.CloseLabel(p1));
            CheckPlainRow047c(p1, "ST Checkbox", "window");
            CheckPlainRow047c(p1, "ST Name", "window");
            CheckField047c(p1, "ST Name", "window");
            CheckPlainRow047c(p1, "ST Item one", "window list item");
            var itemObj = KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Item one")?.Object;
            var itemVal = itemObj ? itemObj.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t && t.name == "Value") : null;
            Check("restyle (window): a list item's value is in ink, readable on the plain row", itemVal && itemVal.color.r < 0.2f, itemVal ? itemVal.color.ToString() : "no value");
            var wbtn = KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Action")?.Object;
            var wimg = wbtn ? wbtn.GetComponent<Image>() : null;
            Check("restyle (window): a button row keeps the button look", wimg && wimg.sprite && wimg.color.a > 0.9f);
            var wroot = WindowRootOf(wbtn);
            var wband = wroot ? wroot.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i && i.name == "Kit help and hints (ModdingToolkit)" && i.gameObject.activeInHierarchy) : null;
            Check("restyle (window): the help band has no dark strip", wband && wband.color.a < 0.01f, wband ? wband.color.ToString() : "no band");
            KitProbe.Focus(p1, "ST Action"); yield return Frames(2);
            ScrollRowToTop(FocusedRow(p1));
            ShowFocus(p1); yield return Wait(0.3f);
            yield return Shot("047c-window-every-row-top");
            KitProbe.Focus(p1, "ST Checkbox"); yield return Frames(2);
            ShowFocus(p1); yield return Wait(0.3f);
            var lbl = KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Checkbox")?.Object?.GetComponent<Selectable>()?.targetGraphic;
            var tint = lbl ? lbl.canvasRenderer.GetColor() : Color.clear;
            Check("restyle (window): a focused plain row shows it the Options way (its label turns white)", tint.r > 0.95f && tint.g > 0.95f, tint.ToString());
            yield return Shot("047c-window-every-row");
            var sr0 = ScrollOf(FocusedRow(p1));
            if (sr0) { sr0.verticalNormalizedPosition = 0f; yield return Frames(2); }
            yield return Shot("047c-window-every-row-bottom");
            KitProbe.Press(p1, "ST Name"); yield return Frames(2);
            KitProbe.FeedKeys("Typed name"); yield return Frames(2);
            yield return Shot("047c-window-typing");
            KitProbe.FeedKeys("", KeyCode.Return); yield return Frames(3);
            Check("restyle (window): typing still sets the input row", _rText == "Typed name", $"'{_rText}'");

            // ---- a window: a value change doesn't move the page ----
            KitProbe.SwitchTab(p1, 1); yield return Frames(3);
            Check("restyle (window): the long page scrolls (more rows than fit)", ScrollOf(KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Far 1")?.Object) is ScrollRect lsr && lsr.content.rect.height > lsr.viewport.rect.height + 100f);
            bool far0 = _rFar[17];
            int builds0 = _rFarBuilds;
            yield return KeepScroll047c(p1, "restyle (window)", "ST Far 17", () => _rFar[17] != far0);
            Check("restyle (window): the rows' setters refreshed the page (as a mod's do)", _rFarBuilds > builds0, $"{_rFarBuilds - builds0} builds");
            float fs0 = _rFarStep[21];
            yield return KeepScroll047c(p1, "restyle (window)", "ST Far step 21", () => _rFarStep[21] != fs0);
            w.Close(); yield return Frames(2);

            // ---- the Tab menu in a 2-way split (the owner's split check) ----
            var r2 = new Outcome();
            yield return JoinLocalPlayer(r2);
            if (!r2.Ok) { Check("restyle: player 2 joins", false); yield break; }
            yield return Wait(2f);
            var players = Net.LocalPlayers.ToList();
            foreach (var p in players) yield return OpenMenu(p);
            foreach (var p in players) KitProbe.OpenEntry(p, KitEntry);
            yield return Frames(3);
            foreach (var p in players) KitProbe.Focus(p, "ST Kit button");
            yield return Frames(3);
            Check("restyle (tab menu, 2-way split): every player's hints line fits", players.All(p => KitProbe.HintsFit(p)), string.Join(" | ", players.Select(p => KitProbe.Hints(p))));
            yield return Shot("047c-tab-menu-split-2");
            if (players.Count > 1)
            {
                float s1 = _kStep;
                var p2 = players[1];
                yield return KeepScroll047c(p2, "restyle (tab menu, split P2)", "ST Kit stepper", () => _kStep != s1, () => ModMenu.Refresh(p2), -1);   // left: player 1's moves left it at its top
            }
            foreach (var p in players) yield return CloseMenu(p);
            yield return DropJoinedPlayers();
        }
    }
}
