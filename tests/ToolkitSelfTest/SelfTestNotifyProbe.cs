// ToolkitSelfTest: a design probe for ModNotify (D67), not a test. It runs only with `Only = notifyprobe` in the config, so
// a normal run never includes it. It shows the game's own per-player prompt with 5 and 8 long choices and an 8-line
// description, dumps the prompt's hierarchy (rects, layout groups, fitters, text settings), the gameplay canvas's top
// levels (where the minimap and the money counter sit) and screenshots single-player, two-way and four-way split-screen.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private bool ProbeWanted => (_only?.Value ?? "").Contains("notifyprobe");

        private IEnumerator NotifyProbe()
        {
            var pc = LocalControllers().FirstOrDefault();
            if (pc == null) { Info("probe: no local player"); yield break; }
            var pbui = pc.GetPlayerBasedUI();
            var promptCanvas = pbui.GetUIPromptCanvas();
            var basic = AccessTools.Field(typeof(UIPlayerBasedPromptCanvas), "basicPrompt").GetValue(promptCanvas) as Component;
            Info($"probe: screen {Screen.width}x{Screen.height}; basic prompt {(basic ? basic.name : "none")}");
            Info("probe: prompt canvas scaler " + Scaler(promptCanvas.GetComponentInParent<Canvas>()));

            string desc = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"Line {i} of the description: vote for where the next race goes."));
            string[] five = { "Harbour sprint", "Mountain climb", "Desert loop", "Space station dash", "City streets" };
            string[] eight = five.Concat(new[] { "Island tour, the long way round", "Docks figure of eight", "Skip this vote" }).ToArray();

            foreach (var set in new[] { five, eight })
            {
                promptCanvas.ShowPrompt("Vote: the next race", desc, set.Select(t => new PromptButtonAction(t, null)).ToArray());
                yield return new WaitForSecondsRealtime(1.5f);
                Info($"probe: --- prompt with {set.Length} choices, single view ---\n" + Dump(basic.transform, 0, 7));
                yield return Shot($"probe-prompt-{set.Length}-single");
                promptCanvas.HidePrompt();
                yield return new WaitForSecondsRealtime(1f);
            }

            var gameplay = pbui.GetUIGameplayCanvas();
            Info("probe: --- gameplay canvas, 3 levels ---\n" + Dump(gameplay.transform, 0, 3, components: false));
            Info("probe: gameplay canvas scaler " + Scaler(gameplay.GetComponentInParent<Canvas>()));
            var map = pbui.GetMapCanvas();
            if (map) Info("probe: --- map canvas, 3 levels ---\n" + Dump(map.transform, 0, 3, components: false));

            // Split-screen: up to three more local players.
            for (int n = 0; n < 3; n++)
            {
                var joined = new Outcome();
                yield return JoinSecondPlayer(joined);
                Info($"probe: join {n + 2}: {(joined.Ok ? "ok" : "failed")}; {Rects()}");
                if (!joined.Ok) break;
                yield return new WaitForSecondsRealtime(3f);
                int players = LocalControllers().Count;
                if (players == 2 || players == 4)
                {
                    foreach (var p in LocalControllers())
                        p.GetPlayerBasedUI().GetUIPromptCanvas().ShowPrompt("Vote: the next race", desc, eight.Select(t => new PromptButtonAction(t, null)).ToArray());
                    yield return new WaitForSecondsRealtime(1.5f);
                    var b0 = AccessTools.Field(typeof(UIPlayerBasedPromptCanvas), "basicPrompt").GetValue(LocalControllers()[0].GetPlayerBasedUI().GetUIPromptCanvas()) as Component;
                    Info($"probe: --- prompt with 8 choices, {players} players, player 1 ---\n" + Dump(b0.transform, 0, 4));
                    yield return Shot($"probe-prompt-8-split{players}");
                    foreach (var p in LocalControllers()) p.GetPlayerBasedUI().GetUIPromptCanvas().HidePrompt();
                    yield return new WaitForSecondsRealtime(1f);
                    yield return Shot($"probe-hud-split{players}");
                }
            }
        }

        private static string Scaler(Canvas c)
        {
            if (!c) return "no canvas";
            var s = c.GetComponent<CanvasScaler>();
            var cam = c.worldCamera;
            return $"{c.name}: mode {c.renderMode}, scale {c.scaleFactor:0.###}, cam rect {(cam ? cam.rect.ToString() : "-")}, pixel {(cam ? cam.pixelRect.ToString() : "-")}"
                 + (s ? $"; scaler {s.uiScaleMode}, ref {s.referenceResolution}, match {s.matchWidthOrHeight:0.##}, screenMatch {s.screenMatchMode}" : "; no scaler");
        }

        private static string Dump(Transform t, int depth, int maxDepth, bool components = true)
        {
            var sb = new StringBuilder();
            DumpInto(sb, t, depth, maxDepth, components);
            return sb.ToString();
        }

        private static void DumpInto(StringBuilder sb, Transform t, int depth, int maxDepth, bool components)
        {
            if (!t) return;
            var rt = t as RectTransform;
            sb.Append(new string(' ', depth * 2)).Append(t.gameObject.activeSelf ? "" : "(off) ").Append(t.name);
            if (rt) sb.Append($"  rect {rt.rect.width:0}x{rt.rect.height:0} anchors {V(rt.anchorMin)}-{V(rt.anchorMax)} pivot {V(rt.pivot)} pos {V(rt.anchoredPosition)}");
            sb.Append('\n');
            if (components)
            {
                foreach (var c in t.GetComponents<Component>())
                {
                    string d = Describe(c);
                    if (d != null) sb.Append(new string(' ', depth * 2 + 4)).Append(d).Append('\n');
                }
            }
            if (depth >= maxDepth) { if (t.childCount > 0) sb.Append(new string(' ', depth * 2 + 2)).Append($"… {t.childCount} children\n"); return; }
            for (int i = 0; i < t.childCount; i++) DumpInto(sb, t.GetChild(i), depth + 1, maxDepth, components);
        }

        private static string V(Vector2 v) => $"({v.x:0.##},{v.y:0.##})";

        private static string Describe(Component c)
        {
            switch (c)
            {
                case HorizontalOrVerticalLayoutGroup g:
                    return $"{g.GetType().Name}: spacing {g.spacing}, padding {g.padding.left}/{g.padding.right}/{g.padding.top}/{g.padding.bottom}, align {g.childAlignment}, control {g.childControlWidth}/{g.childControlHeight}, expand {g.childForceExpandWidth}/{g.childForceExpandHeight}, scale {g.childScaleWidth}/{g.childScaleHeight}";
                case GridLayoutGroup gr:
                    return $"GridLayoutGroup: cell {gr.cellSize}, spacing {gr.spacing}, constraint {gr.constraint} {gr.constraintCount}";
                case ContentSizeFitter f:
                    return $"ContentSizeFitter: {f.horizontalFit}/{f.verticalFit}";
                case LayoutElement le:
                    return $"LayoutElement: min {le.minWidth}x{le.minHeight}, pref {le.preferredWidth}x{le.preferredHeight}, flex {le.flexibleWidth}x{le.flexibleHeight}, ignore {le.ignoreLayout}";
                case TMP_Text tx:
                    return $"{tx.GetType().Name}: font {(tx.font ? tx.font.name : "-")}, size {tx.fontSize}, auto {tx.enableAutoSizing} ({tx.fontSizeMin}-{tx.fontSizeMax}), wrap {tx.enableWordWrapping}, overflow {tx.overflowMode}, align {tx.alignment}, colour {tx.color}, lines {tx.textInfo?.lineCount}, text \"{Short(tx.text)}\"";
                case Image im:
                    return $"Image: {(im.sprite ? im.sprite.name : "-")}, type {im.type}, colour {im.color}, raycast {im.raycastTarget}";
                case ScrollRect sr:
                    return $"ScrollRect: h {sr.horizontal} v {sr.vertical}";
                case Mask _:
                case RectMask2D _:
                    return c.GetType().Name;
                case Button b:
                    return $"Button: nav {b.navigation.mode}";
                case Canvas cv:
                    return $"Canvas: {cv.renderMode}, sort {cv.sortingOrder}, override {cv.overrideSorting}";
                case CanvasGroup cg:
                    return $"CanvasGroup: alpha {cg.alpha}, interactable {cg.interactable}, blocks {cg.blocksRaycasts}";
                case Animator an:
                    return $"Animator: {(an.runtimeAnimatorController ? an.runtimeAnimatorController.name : "-")}";
                case RectTransform _:
                case CanvasRenderer _:
                    return null;
                default:
                    return c ? c.GetType().Name : null;
            }
        }

        private static string Short(string s) => s == null ? "" : (s.Length > 40 ? s.Substring(0, 40) + "…" : s).Replace("\n", "\\n");
    }
}
