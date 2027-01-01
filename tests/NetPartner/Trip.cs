// [Trip]: this PC as a guest without mods while the host takes the session to the empty world and back (TwoPcTest,
// TwoPcEmpty.cs). The host can't talk to it, so it signals through the game: putting the guest's character on the rejoin
// spot makes it leave and join again. What only this PC can tell is checked here.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using CwanTestShared;
using HawkNetworking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NetPartner
{
    public partial class NetPartnerPlugin
    {
        private const string EmptyScene = "Arcade/Sandbox/Scenes/Sandbox_Empty.unity";   // the toolkit's EmptyWorldGame.Address
        private const string Chair = "5503a82a781bf4a418e9412b2ed7b202";                 // Prop_Chair_02, as TwoPcEmpty
        private const float RejoinX = -600f, RejoinZ = 600f;                             // as TwoPcEmpty
        private const float SquareX = -1114f, SquareZ = 703f;                            // as SquareTrip090's C

        private bool _squareChairSeen, _chairTwice;

        private ConfigEntry<bool> _trip;
        private bool _islandNow;
        private string _slotDir;
        private Dictionary<string, string> _before;
        private DateTime? _written;

        private void BindTrip() =>
            _trip = Config.Bind("Trip", "Enabled", false, "Client: the host goes to the empty world and back (0.9.0): rejoin on its signal and check what was seen and this PC's save.");

        private static bool InEmpty()
        {
            try { var d = HawkSceneManager.GetActiveSceneData(); return d != null && d.GetPathRaw() == EmptyScene; }
            catch { return false; }
        }

        private Dictionary<string, string> ReadSlot() => SaveContents.Read(_slotDir, (name, why) => Check($"net partner: trip, {name} can be read", false, why));

        // The slot as it is before this PC ever joins.
        private void TripBaseline()
        {
            try
            {
                _slotDir = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/GameSaves/SaveSlot_" + _slot.Value;
                _before = ReadSlot();
                _written = SaveContents.SlotInfoWritten(_slotDir);
                Say($"trip: {_before.Count} values in the slot before joining");
            }
            catch (Exception e) { Check("net partner: trip, the slot is read before joining", false, e.ToString()); }
        }

        private IEnumerator TripRun()
        {
            int empties = 0, backs = 0, rejoins = 0;
            bool wasEmpty = false, chairSeen = false, saved = false;
            float signal = -1f, t0 = Time.realtimeSinceStartup;
            while (!_menuAgain && Connected() && Time.realtimeSinceStartup - t0 < _idle.Value)
            {
                bool empty = InEmpty();
                if (empty && !wasEmpty) { wasEmpty = true; empties++; _island = true; _islandNow = false; Say($"trip: in the empty world ({empties})"); }
                else if (!empty && wasEmpty && _islandNow) { wasEmpty = false; backs++; Say($"trip: on the island again ({backs})"); }
                var pc = empty && LocalCharacterIn() ? LocalController() : null;
                if (pc)
                {
                    var at = pc.GetPlayerCharacter().GetPlayerPosition();
                    if (new Vector2(at.x, at.z).magnitude > 800f)
                    {
                        if (!chairSeen && UnityEngine.Object.FindObjectsOfType<DynamicObject>().Any(d =>
                            (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == Chair && Vector3.Distance(d.transform.position, at) <= 10f))
                        {
                            chairSeen = true;
                            Say($"trip: a chair within 10 m at ({at.x:F0}, {at.y:F0}, {at.z:F0})");
                        }
                        // The game's own save, as its autosave would, so that there is something to compare.
                        if (chairSeen && !saved)
                        {
                            saved = true;
                            try { SaveGameManager.Instance.SaveAll(); Say("trip: asked the game to save, far out in the empty world"); }
                            catch (Exception e) { saved = false; Say("trip: saving failed: " + e.Message); }
                        }
                    }
                    bool onSpot = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(RejoinX, RejoinZ)) < 30f;
                    if (!onSpot) signal = -1f;
                    else if (signal < 0f) signal = Time.realtimeSinceStartup;
                    else if (rejoins == 0 && Time.realtimeSinceStartup - signal > 2f)
                    {
                        rejoins++;
                        var ok = new bool[1];
                        yield return Rejoin(ok);
                        Check("net partner: trip, leaves and joins the host again", ok[0]);
                        if (!ok[0]) break;
                        wasEmpty = false;
                        signal = -1f;
                    }
                }
                if (!empty && _islandNow) WatchSquare();
                yield return Wait(0.5f);
            }
            bool ended = _menuAgain || !Connected();
            Check("net partner: the host ends the session", ended, $"after {Time.realtimeSinceStartup - t0:F0} s; main menu {_menuAgain}, connected {Connected()}");
            if (ended && !_menuAgain)
            {
                try { UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu); } catch (Exception e) { Say("loading the main menu failed: " + e.Message); }
                float m = Time.realtimeSinceStartup;
                while (!_menuAgain && Time.realtimeSinceStartup - m < 60f) yield return null;
            }
            Check("net partner: trip, the empty world three times (join, rejoin, again) and the island after it twice",
                rejoins == 1 && empties >= 3 && backs >= 2, $"{empties} times there, {backs} back, {rejoins} rejoins");
            Check("net partner: trip, a chair within 10 m while far out", chairSeen);
            Check("net partner: trip, saw a chair on the island's square", _squareChairSeen);
            Check("net partner: trip, never saw a chair twice there", !_chairTwice);
            yield return Wait(10f);
            TripSave(saved);
        }

        // The host's squares test: two spawned chairs on one spot means one of them is a dead copy.
        private void WatchSquare()
        {
            var chairs = UnityEngine.Object.FindObjectsOfType<DynamicObject>()
                .Where(d => (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == Chair && d.IsSpawnedObject()
                    && Vector2.Distance(new Vector2(d.transform.position.x, d.transform.position.z), new Vector2(SquareX, SquareZ)) <= 60f)
                .Select(d => d.transform.position).ToList();
            _squareChairSeen |= chairs.Count > 0;
            for (int i = 0; i < chairs.Count && !_chairTwice; i++)
                for (int j = i + 1; j < chairs.Count; j++)
                    if (Vector3.Distance(chairs[i], chairs[j]) < 0.05f)
                    {
                        _chairTwice = true;
                        Say($"trip: two chairs on one spot at {chairs[i]}");
                        break;
                    }
        }

        private IEnumerator Rejoin(bool[] ok)
        {
            Say("trip: on the rejoin spot; leaving");
            WobblyNetworkManager.Instance?.Disconnect();
            UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
            float t0 = Time.realtimeSinceStartup;
            while (SceneManager.GetActiveScene().name != "MainMenu" && Time.realtimeSinceStartup - t0 < 120f) yield return null;
            if (SceneManager.GetActiveScene().name != "MainMenu") { Say("trip: no main menu in 120 s"); yield break; }
            yield return Wait(10f);
            _menuAgain = false;
            if (!(HawkNetworkManager.DefaultInstance is LiteNetworkManager)) { Say("trip: the direct-IP transport is gone"); yield break; }
            Join();
            t0 = Time.realtimeSinceStartup;
            while (!(Connected() && (_islandNow || InEmpty()) && LocalCharacterIn()) && Time.realtimeSinceStartup - t0 < 300f) yield return null;
            ok[0] = Connected() && (_islandNow || InEmpty()) && LocalCharacterIn();
        }

        // This PC's own slot against what it was before joining. The picture is only said: without the toolkit it shows
        // where this PC last saved.
        private void TripSave(bool saved)
        {
            if (_before == null) return;
            var now = ReadSlot();
            var written = SaveContents.SlotInfoWritten(_slotDir);
            Check("net partner: trip, the game wrote this PC's slot during the session", saved && written != null && (_written == null || written > _written),
                $"asked {saved}, SlotInfo.sav {_written:HH:mm:ss} before, {written:HH:mm:ss} now");
            var changed = SaveContents.Changed(_before, now);
            if (changed.Remove(SaveContents.PictureKey)) Say("trip: the slot's picture changed");
            else Say("trip: the slot's picture is as before");
            Check("net partner: trip, this PC's own save is as before it joined (date and picture aside)", _before.Count > 0 && changed.Count == 0,
                $"{_before.Count} values; {changed.Count} differ: {string.Join(" | ", changed.Take(20))}");
        }
    }
}
