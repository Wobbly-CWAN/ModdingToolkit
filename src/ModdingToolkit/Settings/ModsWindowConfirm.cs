using System;
using System.Collections.Generic;
using System.Text;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The confirm dialog of the Mods window: shown by Apply when a mod's activation switch goes on and the mod asked to be
    /// confirmed (WorldConfigFile.UseActivation(label, confirmOn)). Built when needed from the window's own parts: the frame
    /// art, the title text and a clone of the mod button template (the Apply button's art). A dim layer behind it blocks the
    /// window's mouse input; while it is open the window's glyph presses, LB/RB, Apply, Default and Cancel do nothing.
    /// </summary>
    internal sealed partial class ModsWindowView
    {
        private const float DialogTextSize = 26f;

        private bool dlgOpen;
        private GameObject dlgRoot;
        private Button dlgOn, dlgCancel;
        private int dlgOpenedFrame = -10, dlgClosedFrame = -10;
        private string cancelAction;
        private bool escBroken;

        /// <summary>Open, or closed this frame or the last: a press that closed it must not also reach the window.</summary>
        private bool DialogBusy => dlgOpen || Time.frameCount - dlgClosedFrame <= 1;

        [HideFromIl2Cpp]
        private void ShowConfirm(List<SettingsFeature.Confirmation> asks)
        {
            if (dlgOpen || asks == null || asks.Count == 0) return;
            try { Build(asks); }
            catch (Exception e)
            {
                // Never apply without asking: the dialog guards changes that can't be undone (cheats on marks the world for good).
                // The edits stay pending; Cancel or Discard drops them, the console's config ... confirm still works.
                ModsWindow.Once("confirm build", "Building the confirm dialog failed, so the change was NOT applied: " + e);
                HideDialog();
                return;
            }
            dlgOpen = true;
            dlgOpenedFrame = Time.frameCount;
            cancelAction = FindCancelAction();
            SetSelected(dlgCancel.gameObject);
        }

        [HideFromIl2Cpp]
        private void Build(List<SettingsFeature.Confirmation> asks)
        {
            var frameImg = frame ? frame.GetComponent<Image>() : null;
            var border = frameImg && frameImg.sprite ? frameImg.sprite.border : Vector4.zero;   // x left, y bottom, z right, w top
            float contentW = Mathf.Clamp((frame ? frame.rect.width : 900f) - border.x - border.z - 280f, 340f, 620f);
            float btnW = Mathf.Clamp(apply0.width > 1f ? apply0.width : 220f, 180f, 280f), btnH = apply0.height > 1f ? apply0.height : 70f;

            dlgRoot = GameTypes.NewObject("Confirm", typeof(RectTransform));
            var dimRT = (RectTransform)dlgRoot.transform;
            dimRT.SetParent(anchor, false);
            dimRT.anchorMin = dimRT.anchorMax = dimRT.pivot = new Vector2(0.5f, 0.5f);
            dimRT.sizeDelta = new Vector2(20000f, 20000f);
            dimRT.anchoredPosition = Vector2.zero;
            var dim = dlgRoot.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.6f);
            dim.raycastTarget = true;   // swallows the clicks meant for the window

            var panel = GameTypes.NewObject("Panel", typeof(RectTransform));
            var prt = (RectTransform)panel.transform;
            prt.SetParent(dimRT, false);
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
            prt.localPosition = frame ? frame.localPosition : Vector3.zero;   // over the window's frame (same parent, same scale)
            var pimg = panel.AddComponent<Image>();
            if (frameImg)
            {
                pimg.sprite = frameImg.sprite; pimg.color = frameImg.color; pimg.material = frameImg.material;
                pimg.type = frameImg.sprite && border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            }
            pimg.raycastTarget = true;
            var v = panel.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(Mathf.RoundToInt(border.x) + 10, Mathf.RoundToInt(border.z) + 10, Mathf.RoundToInt(border.w) + 14, Mathf.RoundToInt(border.y) + 24);
            v.spacing = 22f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            var fit = panel.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Title: the window's own title text, cloned. The mod's name, or "Turn on?" for several.
            bool allTurnOn = asks.TrueForAll(a => a.TurnsOn);
            string titleText = asks.Count == 1 ? asks[0].Name : allTurnOn ? "Turn on?" : "Apply these changes?";
            if (title)
            {
                var t = Instantiate(title.gameObject, prt, false);
                t.name = "Title";
                foreach (var f in t.GetComponents<ContentSizeFitter>()) DestroyImmediate(f);
                var tmp = t.GetComponent<TMP_Text>();
                if (tmp)
                {
                    tmp.text = GameFont.Clean(titleText);
                    tmp.enableWordWrapping = true;
                    tmp.raycastTarget = false;
                }
                var le = t.AddComponent<LayoutElement>();
                le.preferredWidth = contentW; le.minHeight = le.preferredHeight = Mathf.Max(title0.height, 60f);
            }

            var body = new StringBuilder();
            for (int i = 0; i < asks.Count; i++)
            {
                if (i > 0) body.Append("\n\n");
                string text = GameFont.Clean(asks[i].Text ?? "");
                if (asks.Count > 1) body.Append("<b>").Append(GameFont.Clean(asks[i].Name)).Append("</b>\n");
                body.Append(text);
            }
            var bodyGO = MakeText(prt, body.ToString());
            bodyGO.name = "Body";
            DestroyImmediate(bodyGO.GetComponent<ContentSizeFitter>());
            var bt = bodyGO.GetComponent<TextMeshProUGUI>();
            bt.fontSize = DialogTextSize;
            if (textStyle) bt.color = textStyle.color;
            bt.alignment = asks.Count == 1 ? TextAlignmentOptions.Top : TextAlignmentOptions.TopLeft;
            bodyGO.AddComponent<LayoutElement>().preferredWidth = contentW;

            // Buttons: clones of the window's mod button (the Apply button's art).
            var row = GameTypes.NewObject("Buttons", typeof(RectTransform));
            row.transform.SetParent(prt, false);
            var h = row.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 40f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            var rle = row.AddComponent<LayoutElement>();
            rle.preferredWidth = contentW; rle.minHeight = rle.preferredHeight = btnH;
            dlgOn = MakeButton(row.transform, allTurnOn ? "Turn on" : "Apply", btnW, btnH, GameDelegate.Ui(ConfirmClicked));
            dlgCancel = MakeButton(row.transform, "Cancel", btnW, btnH, GameDelegate.Ui(CancelClicked));
            dlgOn.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = dlgCancel };
            dlgCancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = dlgOn };

            dimRT.SetAsLastSibling();
            LayoutRebuilder.ForceRebuildLayoutImmediate(prt);
        }

        private Button MakeButton(Transform parent, string label, float w, float h, UnityEngine.Events.UnityAction onClick)
        {
            var go = Instantiate(modTemplate, parent, false);
            go.name = label + " Button";
            ButtonCloner.SetLabel(go, label);
            var b = go.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(onClick);
            b.interactable = true;
            if (b.image && modNormal) b.image.sprite = modNormal;
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            le.preferredWidth = w; le.minWidth = w; le.preferredHeight = h; le.minHeight = h;
            return b;
        }

        // A click or a submit (A, Enter) on a dialog button. Not in the frame the dialog opened: the press that opened it may still be delivered.
        private void ConfirmClicked()
        {
            if (!dlgOpen || Time.frameCount - dlgOpenedFrame <= 1) return;
            HideDialog();
            SettingsFeature.CommitAll();
            Close();
        }

        private void CancelClicked()
        {
            if (!dlgOpen || Time.frameCount - dlgOpenedFrame <= 1) return;
            CancelDialog();
        }

        /// <summary>Cancel: nothing is applied and the pending edits stay, so the page can be changed and applied again.</summary>
        private void CancelDialog()
        {
            if (!dlgOpen) return;
            HideDialog();
            if (open && apply && apply.gameObject.activeInHierarchy) SetSelected(apply.gameObject);
        }

        private void HideDialog()
        {
            if (dlgRoot) Drop(dlgRoot);
            if (dlgOpen) dlgClosedFrame = Time.frameCount;
            dlgOpen = false;
            dlgRoot = null; dlgOn = dlgCancel = null;
        }

        /// <summary>Per frame while open: the selection stays on the dialog's buttons, B (controller) and Esc (keyboard) cancel.</summary>
        private void UpdateDialog()
        {
            var sel = GetSelected();
            if (dlgCancel && (!sel || (sel != dlgCancel.gameObject && sel != dlgOn.gameObject))) SetSelected(dlgCancel.gameObject);
            if (Time.frameCount - dlgOpenedFrame <= 1) return;
            if (cancelAction != null && PadActive())
            {
                if (activePlayer != null) { if (activePlayer.GetButtonDown(cancelAction)) { CancelDialog(); return; } }
                else if (ReInput.isReady)
                    foreach (var p in GameList.Items(ReInput.players.Players))
                        if (p != null && p.GetButtonDown(cancelAction)) { CancelDialog(); return; }
            }
            if (!escBroken)
            {
                try { if (Input.GetKeyDown(KeyCode.Escape)) CancelDialog(); }
                catch { escBroken = true; }   // the legacy Input class is off: the pause hook still reports Esc
            }
        }

        /// <summary>The Rewired action the window's Cancel glyph reads (B), taken from the glyph whose button is Cancel.</summary>
        private string FindCancelAction()
        {
            try
            {
                if (glyphs == null) return ModsWindow.PlainCancelAction;
                if (ModsWindow.GlyphActionName == null) return null;
                foreach (var g in glyphs)
                    if (g != null && ReferenceEquals(ModsWindow.GlyphClickButton.GetValue(g), cancel))
                        return ModsWindow.GlyphActionName.GetValue(g) as string;
            }
            catch (Exception e) { ModsWindow.Once("confirm action", "The confirm dialog could not find the B action: " + e.Message); }
            return null;
        }
    }
}
