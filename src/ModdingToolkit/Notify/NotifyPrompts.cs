using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="ModNotify.Prompt"/>: the game's own per-player prompt (UIPlayerBasedPromptBasicPrompt), one at a time per
    /// player, queued behind any prompt already showing (the game's ShowPrompt deletes the previous prompt's buttons, whose
    /// callbacks would then never run). The game's row holds 3 buttons; for 4 to 8 the row's layout group is switched off
    /// (a second LayoutGroup on it isn't allowed) and the game's buttons are placed in two columns in a taller frame. The
    /// layout goes back when the prompt has closed, and in a prefix on ShowPrompt for any call that isn't ours, so the game's
    /// own prompts always get their row. An ended prompt stays at the head of its queue until the game has hidden it, so
    /// the next doesn't show during the closing animation.
    /// </summary>
    internal static class NotifyPrompts
    {
        internal static bool Ready, LayoutReady;
        internal static int MaxChoices => LayoutReady ? 8 : 3;
        internal const int MaxTitle = 60, MaxText = 400, MaxChoiceText = 32, MaxQueued = 16;
        private const int RowHolds = 3;
        private const float ButtonW = 460f, ButtonH = 70f, GapX = 20f, GapY = 12f;

        internal sealed class Job
        {
            internal PluginBase Mod;
            internal ModPlayer Player;
            internal object Controller;          // local player's controller; null for another machine's player
            internal string Title, Text;
            internal string[] Labels;            // as shown (the game's OK when there were no choices)
            internal bool OkOnly;
            internal Action<ModPromptAnswer> Done;
            internal float Deadline = float.PositiveInfinity;
            internal ModPrompt Handle;
            internal bool Ended;
            internal ModPromptEnd How;
            internal bool Showing;
            internal Component Basic;
            internal GameObject FirstButton;
            internal int? BackChoice;            // the choice Back answers with (local prompts)
            internal int ShownFrame;
            internal int OverFrame = -2;         // the last frame something else was over it
            // A prompt the host sent this machine: the answer goes back (unless the host closed it).
            internal bool FromHost, Silent;
            internal uint RemoteId;
            // On the host, for another machine's player.
            internal bool Remote;
        }

        private sealed class Saved
        {
            internal Vector2 RowPos, RowSize, TitlePos, DescPos, BackSize;
            internal RectTransform Back;
        }

        private static readonly Dictionary<object, List<Job>> Queues = new Dictionary<object, List<Job>>(ReferenceComparer.Instance);
        private static readonly Dictionary<Component, Saved> Changed = new Dictionary<Component, Saved>();
        private static bool ourCall;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            NotifyGame.PromptFields();
            Ready = true;
            try
            {
                var h = new Harmony(ModdingToolkitPlugin.PluginGuid + ".notify");
                h.Patch(NotifyGame.BasicShowPrompt(), prefix: new HarmonyMethod(AccessTools.Method(typeof(NotifyPrompts), nameof(ShowPromptPrefix))));
                LayoutReady = true;
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("[notify] prompts take at most 3 choices: " + e.Message); }
            WorldEvents.UnloadingHandlers += _ => { EndAllLocal(ModPromptEnd.WorldUnloaded); NotifyNet.EndAllRemote(ModPromptEnd.WorldUnloaded); };
        }

        // ---- the API ----

        internal static ModPrompt Prompt(PluginBase mod, ModPlayer player, string title, string text, IList<string> choices, Action<ModPromptAnswer> done, ModPromptOptions o)
        {
            var job = new Job { Mod = mod, Player = player, Done = done };
            var handle = new ModPrompt(mod, player, job);
            job.Handle = handle;
            if (!NetFeature.OnMain)
            {
                NotifyFeature.Once("thread", "ModNotify was called from another thread; it works on the main thread only");
                return NotShown(job, ModSendResult.Failed, "called from another thread");
            }
            try
            {
                if (!Ready) return NotShown(job, ModSendResult.Failed, "prompts are off on this game version");
                if (player == null) return NotShown(job, ModSendResult.NoPeer, "no player");
                int n = choices?.Count ?? 0;
                if (n > MaxChoices) return NotShown(job, ModSendResult.Failed, $"{n} choices; a prompt takes at most {MaxChoices}");
                job.Title = NotifyFeature.Cut(mod, "prompt title", title, MaxTitle);
                job.Text = NotifyFeature.Cut(mod, "prompt text", text, MaxText);
                if (n == 0) { job.OkOnly = true; job.Labels = null; }
                else job.Labels = choices.Select(c => NotifyFeature.Cut(mod, "prompt choice", c, MaxChoiceText)).ToArray();
                float? timeout = o?.TimeoutSeconds;
                if (o?.BackChoice is int back && back >= 0 && back < Math.Max(1, n)) job.BackChoice = back;
                if (player.IsLocal)
                {
                    if (!player.IsValid) return NotShown(job, ModSendResult.NoPeer, "the player has left");
                    if (timeout.HasValue && timeout.Value > 0f) job.Deadline = Time.unscaledTime + timeout.Value;
                    job.Controller = player.GameController;
                    if (!Enqueue(job)) return NotShown(job, ModSendResult.Busy, $"this player already has {MaxQueued} prompts waiting");
                    handle.Result = ModSendResult.RanHere;
                    return handle;
                }
                job.Remote = true;
                float t = timeout ?? 60f;
                if (t > 0f) job.Deadline = Time.unscaledTime + t;
                var r = NotifyNet.SendPrompt(job, t);
                if (r != ModSendResult.Queued) return NotShown(job, r, "couldn't reach that player's machine: " + r);
                handle.Result = r;
                return handle;
            }
            catch (Exception e) { NotifyFeature.Fail("prompt", e); return NotShown(job, ModSendResult.Failed, e.Message); }
        }

        internal static void Close(ModPrompt handle)
        {
            var job = handle?.Job;
            if (job == null || job.Ended) return;
            if (!NetFeature.OnMain) { NotifyFeature.Later(() => Close(handle)); return; }
            try
            {
                if (job.Remote) { NotifyNet.ClosePrompt(job); End(job, ModPromptEnd.Closed, -1); return; }
                if (job.Showing) NotifyGame.HidePrompt(job.Controller);
                else Remove(job);
                End(job, ModPromptEnd.Closed, -1);
            }
            catch (Exception e) { NotifyFeature.Fail("closing a prompt", e); }
        }

        // ---- the queue ----

        /// <summary>Queues a prompt for a local player. False when that player's queue is full (a host can't pile them up).</summary>
        internal static bool Enqueue(Job job)
        {
            if (!Queues.TryGetValue(job.Controller, out var q)) Queues[job.Controller] = q = new List<Job>();
            if (q.Count >= MaxQueued) return false;
            q.Add(job);
            return true;
        }

        private static void Remove(Job job)
        {
            if (job.Controller != null && Queues.TryGetValue(job.Controller, out var q)) q.Remove(job);
        }

        /// <summary>A queued or showing prompt the host sent with this id, or null.</summary>
        internal static Job FromHostById(uint id)
        {
            foreach (var q in Queues.Values) foreach (var j in q) if (j.FromHost && j.RemoteId == id && !j.Ended) return j;
            return null;
        }

        /// <summary>The host closed (or timed out) a prompt it sent: it goes without an answer.</summary>
        internal static void CloseFromHost(Job job)
        {
            job.Silent = true;
            if (job.Showing) NotifyGame.HidePrompt(job.Controller); else Remove(job);
            End(job, ModPromptEnd.Closed, -1);
        }

        /// <summary>The session ended: prompts the old host sent go without an answer.</summary>
        internal static void CloseAllFromHost()
        {
            foreach (var q in Queues.Values)
                foreach (var j in q.ToList())
                    if (j.FromHost && !j.Ended) CloseFromHost(j);
        }

        internal static void Tick()
        {
            if (!Ready) return;
            try
            {
                float now = Time.unscaledTime;
                foreach (var kv in Queues.ToList())
                {
                    var controller = kv.Key;
                    var q = kv.Value;
                    if (!NotifyGame.Alive(controller))
                    {
                        Queues.Remove(controller);   // first: a done that asks again starts a new list
                        foreach (var j in q) End(j, ModPromptEnd.PlayerLeft, -1);
                        continue;
                    }
                    foreach (var j in q.ToList())
                        if (!j.Ended && now > j.Deadline)
                        {
                            if (j.Showing) NotifyGame.HidePrompt(controller); else q.Remove(j);
                            End(j, ModPromptEnd.TimedOut, -1);
                        }
                    if (q.Count == 0) continue;
                    var head = q[0];
                    var basic = NotifyGame.BasicPrompt(controller);
                    if (head.Showing)
                    {
                        bool gone = !NotifyGame.PromptShowing(basic) || !head.FirstButton;
                        if (!gone) continue;
                        // Without the ShowPrompt patch (a game update) nothing gave back the handle ours took when the game's
                        // prompt replaced it (still showing, our buttons gone); with the patch, the prefix did.
                        if (!head.Ended && !LayoutReady && NotifyGame.PromptShowing(basic)) NotifyGame.GiveBackPromptInput(basic);
                        if (!head.Ended) End(head, ModPromptEnd.ClosedByGame, -1);
                        q.RemoveAt(0);
                        if (head.Basic && !NotifyGame.PromptShowing(head.Basic)) Restore(head.Basic);
                        continue;   // the next one next frame
                    }
                    if (head.Ended) { q.RemoveAt(0); continue; }
                    if (!basic || NotifyGame.PromptShowing(basic)) continue;   // another prompt is up: wait
                    ShowNow(head, basic);
                }
                // Layouts left changed on prompts that closed some other way.
                foreach (var b in Changed.Keys.ToList())
                    if (!b || !NotifyGame.PromptShowing(b)) { if (!Queues.Values.Any(q => q.Count > 0 && q[0].Showing && q[0].Basic == b)) Restore(b); }
            }
            catch (Exception e) { NotifyFeature.Fail("prompts", e); }
        }

        // ---- Back (ModPromptOptions.BackChoice) ----

        /// <summary>
        /// Every LateUpdate. Late, so whatever reads Back or Esc in its own Update saw the prompt still up, and the fly camera
        /// has let go of the held button; the kit's windows and menu wait one more frame after a prompt (<see cref="KitStack"/>).
        /// </summary>
        internal static void LateTick()
        {
            if (!Ready || Queues.Count == 0) return;
            try
            {
                foreach (var kv in Queues.ToList())
                {
                    var head = kv.Value.Count > 0 ? kv.Value[0] : null;
                    if (head == null || !head.Showing || head.Ended || !head.BackChoice.HasValue) continue;
                    var pc = kv.Key as PlayerController;
                    if (!pc || !NotifyGame.PromptShowing(head.Basic)) continue;
                    int frame = Time.frameCount;
                    // A pause menu or the console over the prompt closes on the same Back: not ours then, nor the frame after.
                    if (KitStack.OverPrompt(pc)) { head.OverFrame = frame; continue; }
                    if (frame <= head.ShownFrame || frame - head.OverFrame <= 1 || !BackPressed(pc)) continue;
                    NotifyGame.HidePrompt(kv.Key);
                    End(head, ModPromptEnd.Chosen, head.BackChoice.Value);
                }
            }
            catch (Exception e) { NotifyFeature.Fail("Back on a prompt", e); }
        }

        // This player's Back: B (UICancel) on their pad, or Esc for the one who has the keyboard.
        private static bool BackPressed(PlayerController pc)
        {
            if (KitInput.PadFed(pc, "B")) return true;
            var rp = Rewired.ReInput.isReady ? pc.GetPlayerControllerInputManager()?.GetRewiredPlayer() : null;
            if (rp == null) return false;
            if (rp.controllers.hasKeyboard && KitInput.Down(KeyCode.Escape)) return true;
            int id = Rewired.ReInput.mapping.GetActionId("UICancel");
            return id >= 0 && rp.GetButtonDown(id) && GameInput.LastActive(rp)?.type == Rewired.ControllerType.Joystick;
        }

        /// <summary>Esc is down and answers this player's prompt, so it mustn't also pause the game.</summary>
        internal static bool TakesEscape(PlayerController pc)
        {
            if (!pc || !Input.GetKey(KeyCode.Escape)) return false;
            foreach (var kv in Queues)
                if (kv.Key as PlayerController == pc)
                    return kv.Value.Count > 0 && kv.Value[0].Showing && !kv.Value[0].Ended && kv.Value[0].BackChoice.HasValue;
            return false;
        }

        private static void ShowNow(Job job, Component basic)
        {
            var labels = job.OkOnly ? new[] { NotifyGame.OkText() } : job.Labels;
            if (Changed.ContainsKey(basic)) Restore(basic);
            bool ok;
            ourCall = true;
            try { ok = NotifyGame.ShowPrompt(job.Controller, job.Title, job.Text, labels, i => Clicked(job, i)); }
            finally { ourCall = false; }
            if (!ok) return;   // the player's UI isn't there yet: next frame
            job.Showing = true;
            job.ShownFrame = Time.frameCount;
            job.Basic = basic;
            if (NotifyGame.PromptParts(basic, out var row, out _, out _))
            {
                var first = row.transform.childCount > 0 ? row.transform.GetChild(row.transform.childCount - labels.Length) : null;
                job.FirstButton = first ? first.gameObject : null;
                if (labels.Length > RowHolds && LayoutReady) Columns(basic, labels.Length);
            }
        }

        private static void Clicked(Job job, int i)
        {
            if (job.Ended) return;
            End(job, ModPromptEnd.Chosen, job.OkOnly ? 0 : i);
        }

        // ---- ending ----

        internal static void End(Job job, ModPromptEnd how, int choice)
        {
            if (job == null || job.Ended) return;
            job.Ended = true;
            job.How = how;
            string text = how == ModPromptEnd.Chosen ? (job.OkOnly ? NotifyGame.OkText() : (job.Labels != null && choice >= 0 && choice < job.Labels.Length ? job.Labels[choice] : null)) : null;
            if (how != ModPromptEnd.Chosen) choice = -1;
            if (job.FromHost && !job.Silent) NotifyNet.SendAnswer(job, choice, how);
            if (job.Done == null) return;
            var answer = new ModPromptAnswer(job.Player, choice, text, how);
            Callbacks.Guard(job.Mod, "the prompt's done", () => job.Done(answer));
        }

        /// <summary>Never shown: it ends now (a Close finds it ended), and <c>done</c> runs on the next frame, after the caller has its handle.</summary>
        internal static ModPrompt NotShown(Job job, ModSendResult result, string error)
        {
            job.Handle.Result = result;
            job.Handle.Error = error;
            job.Ended = true;
            job.How = ModPromptEnd.NotShown;
            var done = job.Done;
            if (done != null)
            {
                var answer = new ModPromptAnswer(job.Player, -1, null, ModPromptEnd.NotShown);
                NotifyFeature.Later(() => Callbacks.Guard(job.Mod, "the prompt's done", () => done(answer)));
            }
            return job.Handle;
        }

        internal static void EndAllLocal(ModPromptEnd how)
        {
            // The lists go first: a done that asks again (Unloading handlers still see the old world) starts a new list,
            // which the player leaving with the old world then ends.
            var all = Queues.ToList();
            Queues.Clear();
            foreach (var kv in all)
                foreach (var j in kv.Value)
                {
                    if (j.Showing && !j.Ended) { try { NotifyGame.HidePrompt(kv.Key); } catch { } }
                    End(j, how, -1);
                }
            foreach (var b in Changed.Keys.ToList()) Restore(b);
        }

        // ---- two columns ----

        private static void Columns(Component basic, int n)
        {
            if (!NotifyGame.PromptParts(basic, out var row, out var title, out var desc)) return;
            var rowRt = (RectTransform)row.transform;
            var back = rowRt.parent ? rowRt.parent.Find("Background") as RectTransform : null;
            if (!Changed.ContainsKey(basic))
                Changed[basic] = new Saved
                {
                    RowPos = rowRt.anchoredPosition, RowSize = rowRt.sizeDelta,
                    TitlePos = title ? title.rectTransform.anchoredPosition : Vector2.zero,
                    DescPos = desc ? desc.rectTransform.anchoredPosition : Vector2.zero,
                    Back = back, BackSize = back ? back.sizeDelta : Vector2.zero,
                };
            var saved = Changed[basic];
            int rows = (n + 1) / 2;
            float gridH = rows * ButtonH + (rows - 1) * GapY;
            float extra = Mathf.Max(0f, gridH - saved.RowSize.y);
            row.enabled = false;
            if (back) back.sizeDelta = new Vector2(saved.BackSize.x, saved.BackSize.y + extra);
            if (title) title.rectTransform.anchoredPosition = saved.TitlePos + new Vector2(0, extra / 2f);
            if (desc) desc.rectTransform.anchoredPosition = saved.DescPos + new Vector2(0, extra / 2f);
            float top = saved.RowPos.y + saved.RowSize.y / 2f + extra / 2f;
            rowRt.sizeDelta = new Vector2(saved.RowSize.x, gridH);
            rowRt.anchoredPosition = new Vector2(saved.RowPos.x, top - gridH / 2f);

            var buttons = new List<Button>();
            int first = rowRt.childCount - n;
            for (int i = 0; i < n; i++)
            {
                var child = (RectTransform)rowRt.GetChild(first + i);
                int r = i / 2, c = i % 2;
                bool alone = c == 0 && i == n - 1;
                child.anchorMin = child.anchorMax = new Vector2(0.5f, 1f);
                child.pivot = new Vector2(0.5f, 0.5f);
                child.sizeDelta = new Vector2(ButtonW, ButtonH);
                child.anchoredPosition = new Vector2(alone ? 0f : (c == 0 ? -1 : 1) * (ButtonW + GapX) / 2f, -(ButtonH / 2f + r * (ButtonH + GapY)));
                var le = child.GetComponent<LayoutElement>();
                if (le) { le.preferredWidth = ButtonW; le.preferredHeight = ButtonH; }
                buttons.Add(child.GetComponentInChildren<Button>());
            }
            for (int i = 0; i < n; i++)
            {
                var b = buttons[i];
                if (!b) continue;
                Button At(int k) => k >= 0 && k < n ? buttons[k] : null;
                var nav = b.navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnLeft = i % 2 == 1 ? At(i - 1) : At(i + 1) ?? At(i - 1);
                nav.selectOnRight = i % 2 == 0 ? (At(i + 1) ?? At(i - 1)) : At(i - 1);
                nav.selectOnUp = At(i - 2) ?? At(i - 1);
                nav.selectOnDown = At(i + 2) ?? (i % 2 == 0 && i + 1 < n ? At(n - 1) : null);
                b.navigation = nav;
            }
        }

        private static void Restore(Component basic)
        {
            if (!Changed.TryGetValue(basic, out var s)) return;
            Changed.Remove(basic);
            if (!basic || !NotifyGame.PromptParts(basic, out var row, out var title, out var desc)) return;
            var rowRt = (RectTransform)row.transform;
            rowRt.anchoredPosition = s.RowPos; rowRt.sizeDelta = s.RowSize;
            row.enabled = true;
            if (title) title.rectTransform.anchoredPosition = s.TitlePos;
            if (desc) desc.rectTransform.anchoredPosition = s.DescPos;
            if (s.Back) s.Back.sizeDelta = s.BackSize;
        }

        /// <summary>
        /// Before every ShowPrompt: one that isn't ours gets the game's row back first; and if ours was showing there, the game
        /// has just replaced it.
        /// </summary>
        private static void ShowPromptPrefix(object __instance)
        {
            if (ourCall) return;
            try
            {
                var basic = __instance as Component;
                if (!basic) return;
                // Ours is up (not answered or closed, which ran the game's Hide) and the game's ShowPrompt is about to run Show
                // again: give back the handle ours took, or the game's second copy would keep the player's movement and camera
                // off after its prompt closes.
                var up = Queues.Values.Select(q => q.Count > 0 ? q[0] : null).FirstOrDefault(j => j != null && j.Showing && !j.Ended && j.Basic == basic);
                if (up != null)
                {
                    if (NotifyGame.PromptShowing(basic)) NotifyGame.GiveBackPromptInput(basic);
                    End(up, ModPromptEnd.ClosedByGame, -1);
                }
                Restore(basic);
            }
            catch (Exception e) { NotifyFeature.Fail("giving the game its prompt back", e); }
        }

        /// <summary>For the self-test: how many prompts wait or show for this local player.</summary>
        internal static int Waiting(object controller) => Queues.TryGetValue(controller, out var q) ? q.Count : 0;
    }
}
