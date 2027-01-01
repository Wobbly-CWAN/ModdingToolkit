// ModWorldObjects.IsKnown and Spawn with prepare (--only spawnprepare). Spawns a bowling ball beside player 1: it has a
// PropColour, whose bHasSetColor only its Start sets, so a false there in prepare proves prepare ran before Start.
using System;
using System.Collections;
using System.Reflection;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string SpBall = "69991e08243e93f47be0016526d08882";   // Bowling_Ball

        private IEnumerator SpawnPrepareChecks()
        {
            Check("spawnprepare: IsKnown is true for the ball", ModWorldObjects.IsKnown(SpBall));
            Check("spawnprepare: IsKnown is false for an unknown id, text that isn't an id, and null",
                !ModWorldObjects.IsKnown(new string('f', 32)) && !ModWorldObjects.IsKnown("junk") && !ModWorldObjects.IsKnown(null));

            var from = LocalPc().GetPlayerTransform().position;
            var at = from + new Vector3(2f, 3f, 2f);
            if (ModWorld.AreaAt(at) == null) { Check("spawnprepare: a loaded square beside the player", false, at.ToString()); yield break; }

            // ---- prepare runs once, before Start, before done ----
            int calls = 0;
            bool answered = false, answeredFirst = false, startedInPrepare = true, startedLater = false;
            GameObject given = null;
            ModWorldObject made = null;
            ModRespawnResult? result = null;
            ModWorldObjects.Spawn(SpBall, at, Quaternion.identity,
                go => { calls++; answeredFirst = answered; given = go; startedInPrepare = SpStarted(go); },
                (r, o) => { result = r; made = o; answered = true; });
            yield return WaitFor(() => answered, 25f);
            yield return Wait(0.5f);
            if (made != null && made.IsValid) startedLater = SpStarted(made.GameObject);
            Check("spawnprepare: prepare runs once, with the object, before done",
                calls == 1 && !answeredFirst && result == ModRespawnResult.Done && made != null && made.IsValid && made.GameObject == given,
                $"calls {calls}, result {result}, done before prepare {answeredFirst}");
            Check("spawnprepare: in prepare the object hasn't started, and later it has", !startedInPrepare && startedLater,
                $"started in prepare {startedInPrepare}, later {startedLater}");
            Check("spawnprepare: the spawned ball is marked to send its position to joined players", SendsTransform(made));
            if (made != null && made.IsValid) made.Delete();
            yield return Wait(1f);

            // ---- a prepare that throws leaves nothing behind ----
            int before = ModWorldObjects.All.Count;
            calls = 0;
            answered = false;
            given = null;
            made = null;
            result = null;
            ModWorldObjects.Spawn(SpBall, at, Quaternion.identity,
                go => { calls++; given = go; throw new InvalidOperationException("the self-test's prepare throws on purpose"); },
                (r, o) => { result = r; made = o; answered = true; });
            yield return WaitFor(() => answered, 25f);
            yield return Wait(1f);
            Check("spawnprepare: a prepare that throws answers Failed and leaves nothing behind",
                calls == 1 && result == ModRespawnResult.Failed && made == null && (object)given != null && given == null && ModWorldObjects.All.Count == before,
                $"calls {calls}, result {result}, object gone {given == null}, {before} then {ModWorldObjects.All.Count} world objects");
        }

        /// <summary>
        /// The flag the game puts in the spawn message (HawkNetworkBehaviour.SetSendTransform): off, a guest's game makes the
        /// object at (0, 0, 0) until it moves on the host.
        /// </summary>
        private static bool SendsTransform(ModWorldObject o)
        {
            var nb = o != null && o.IsValid ? o.GameObject.GetComponent<HawkNetworking.HawkNetworkBehaviour>() : null;
            return nb != null && nb.GetSendTransform();
        }

        /// <summary>PropColour's private bHasSetColor: a field on Steam, a property on Game Pass.</summary>
        private static bool SpStarted(GameObject go)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var colour = go.GetComponent<PropColour>();
            var field = typeof(PropColour).GetField("bHasSetColor", all);
            if (field != null) return (bool)field.GetValue(colour);
            var property = typeof(PropColour).GetProperty("bHasSetColor", all);
            if (property != null) return (bool)property.GetValue(colour);
            // 0.9.6.5 has neither: there the property block is null until Start's SetPrimaryColour makes it.
            return typeof(PropColour).GetField("materialProperty", all).GetValue(colour) != null;
        }
    }
}
