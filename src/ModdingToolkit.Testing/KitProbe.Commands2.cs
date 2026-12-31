using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit.Testing
{
    // The 0.4.10 console engine, forwarding, gifts, binds: what tests can't reach through the public API.
    public static partial class KitProbe
    {
        private const int RanKept = 50;
        private static readonly List<ModCommandRan> Rans = new List<ModCommandRan>();
        private static readonly Dictionary<uint, float> GiftShownAt = new Dictionary<uint, float>();   // by NetworkId
        private static readonly Dictionary<uint, (Button Button, float Since, bool Said)> GiftUnready = new Dictionary<uint, (Button, float, bool)>();

        // Before any probe is used, so the log misses nothing that runs after it.
        static KitProbe()
        {
            ModConsole.Ran += e =>
            {
                Rans.Add(e);
                if (Rans.Count > RanKept) Rans.RemoveAt(0);
            };
        }

        /// <summary>Runs a line through the toolkit's engine with a sink for what it says.</summary>
        public static void RunLine(string line, Action<string, bool> sink) => ConsoleFeature.Run(line, null, sink);

        /// <summary>The parser's words (and which were quoted), or its error.</summary>
        public static (string[] texts, bool[] quoted, string error) Split(string line)
        {
            var words = new List<Word>();
            CommandLine.Split(line, words, out var error);
            return (words.Select(w => w.Text).ToArray(), words.Select(w => w.Quoted).ToArray(), error);
        }

        /// <summary>A line rebuilt from these words, as the forwarding does.</summary>
        public static string Join(string[] texts, bool[] quoted) => CommandLine.Join(texts.Select((t, i) => new Word(t, quoted[i])).ToList());

        /// <summary>The trailing options taken off a line's words: what's left, the confirm and the 0-based player (-1 without one).</summary>
        public static (string[] left, bool confirmed, int player) TakeOptions(string line)
        {
            var words = new List<Word>();
            CommandLine.Split(line, words, out _);
            ConsoleFeature.TakeOptions(words, out bool confirmed, out int player);
            return (words.Select(w => w.Text).ToArray(), confirmed, player);
        }

        /// <summary>The last Ran events, oldest first.</summary>
        public static IReadOnlyList<ModCommandRan> RanLog() => Rans.ToArray();

        public static void MoneyForceGamePath(bool on) => MoneyNet.ForceGamePath = on;
        /// <summary>The folder the toolkit sends saves to (the CWAN copy's own), or null when it doesn't redirect.</summary>
        public static string IsolationRoot() => SaveIsolation.SaveRoot;
        /// <summary>TakeMoney as if the player's PC had a toolkit without takes.</summary>
        public static void MoneyForceNoTake(bool on) => MoneyNet.ForceNoTake = on;
        public static void MoneyForceUnmarked(bool on) => MoneyNet.ForceUnmarked = on;
        public static void MoneyDropNextApply() => MoneyNet.DropNextApply = true;
        public static void MoneyPromptSeconds(float seconds) => MoneyNet.PromptSeconds = seconds;
        public static void MoneyQuietSeconds(float seconds) => MoneyNet.QuietSeconds = seconds;

        /// <summary>Money changes the host still waits for.</summary>
        public static int MoneyPending() => MoneyNet.PendingCount;

        /// <summary>How many times this PC sent a player's save to the host after a change.</summary>
        public static int UploadsSent() => PlayerMoney.UploadsSent;

        /// <summary>True when that player's gift prompt is showing (not just queued), with its title and text.</summary>
        public static bool GiftPromptOpen(ModPlayer player, out string title, out string text)
        {
            var job = MoneyNet.OpenGift(player)?.Job;
            bool open = job != null && job.Showing && !job.Ended;
            title = open ? job.Title : null;
            text = open ? job.Text : null;
            return open;
        }

        /// <summary>
        /// Call every frame until true: once the gift prompt has shown for 0.4 s and the button takes clicks, clicks
        /// its button <paramref name="choice"/> through the game's onClick. A button still off after 5 s is logged.
        /// </summary>
        public static bool AnswerGiftPrompt(ModPlayer player, int choice)
        {
            if (!GiftPromptOpen(player, out _, out _)) return false;
            uint id = player.NetworkId;
            if (!GiftShownAt.TryGetValue(id, out var since)) { GiftShownAt[id] = Time.unscaledTime; return false; }
            if (Time.unscaledTime - since < 0.4f) return false;
            var canvas = ((PlayerController)player.GameController).GetPlayerBasedUI()?.GetUIPromptCanvas();
            var prompt = canvas ? canvas.GetComponentInChildren<UIPlayerBasedPromptBasicPrompt>(true) : null;
            var buttons = prompt ? prompt.GetComponentsInChildren<Button>(false) : null;
            if (buttons == null || choice < 0 || choice >= buttons.Length) return false;
            var b = buttons[choice];
            if (!KitPrompts.Pressable(b))
            {
                if (!GiftUnready.TryGetValue(id, out var w) || w.Button != b) GiftUnready[id] = (b, Time.unscaledTime, false);
                else if (!w.Said && Time.unscaledTime - w.Since >= 5f)   // the callers give up after 8 to 10 s
                {
                    GiftUnready[id] = (b, w.Since, true);
                    SelfTestPlugin.KitInfo($"gift prompt: button {choice} isn't pressable after 5 s, not clicked");
                }
                return false;
            }
            GiftUnready.Remove(id);
            GiftShownAt.Remove(id);
            b.onClick.Invoke();
            return true;
        }

        public static string BindsPath() => BindsFeature.FilePath;
        public static void FireBind(string key) => BindsFeature.Fire(key);
        /// <summary>A bound key's press, which does nothing under a menu or window (<see cref="FireBind"/> runs the line regardless). (0.7.0)</summary>
        public static void PressBind(string key) => BindsFeature.Press(key);

        /// <summary>Forwarded lines still waiting for the host.</summary>
        public static int CommandPending() => CommandNet.Unanswered;

        /// <summary>The names in the host's catalog, on a client.</summary>
        public static string[] HostCatalog() => CommandNet.Catalog.Select(c => c.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();

        public static bool CatalogKnown() => CommandNet.CatalogKnown;
    }
}
