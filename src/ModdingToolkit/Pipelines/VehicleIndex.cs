// Body to ModVehicle, cached once per body.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>A vehicle the toolkit knows. The same object for the vehicle's whole life; compare by reference.</summary>
    public sealed class ModVehicle
    {
        internal PlayerVehicle Vehicle;
        internal PlayerVehicleMovement Movement;

        internal ModVehicle(ModVehicleKind kind, Rigidbody body, PlayerVehicle vehicle, PlayerVehicleMovement movement)
        {
            Kind = kind;
            Body = body;
            Vehicle = vehicle;
            Movement = movement;
        }

        /// <summary>The kind.</summary>
        public ModVehicleKind Kind { get; }
        /// <summary>The vehicle's body.</summary>
        public Rigidbody Body { get; }
        /// <summary>The vehicle's root object (the game's PlayerVehicle), which may differ from <c>Body.gameObject</c>.</summary>
        public GameObject GameObject => PipelineEngine.Safe("GameObject", this, v => v.Root(), null);
        /// <summary>The root object's name.</summary>
        public string Name => PipelineEngine.Safe("Name", this, v => v.Root()?.name, null);
        /// <summary>The game object is alive.</summary>
        public bool IsValid => PipelineEngine.Safe("IsValid", this, v => v.Body != null && v.Root() != null, false);
        /// <summary>Someone drives it.</summary>
        public bool HasDriver => PipelineEngine.Safe("HasDriver", this, v => v.Vehicle && v.Vehicle.GetDriverPlayerController() != null, false);
        /// <summary>The driver; null if none.</summary>
        public ModPlayer Driver => PipelineEngine.Safe("Driver", this, v =>
        {
            var pc = v.Vehicle ? v.Vehicle.GetDriverPlayerController() : null;
            return pc ? Players.For(pc) : null;
        }, null);
        /// <summary>The game's IsVehicleEnabled.</summary>
        public bool ControlsOn => PipelineEngine.Safe("ControlsOn", this, v => v.Vehicle && v.Vehicle.IsVehicleEnabled(), false);
        /// <summary>Claimed (<see cref="ModPhysics.Claim(PluginBase, Rigidbody, string)"/>) or its controls switched off: something else holds it.</summary>
        public bool IsHeld => PipelineEngine.Safe("IsHeld", this, v => v.Held(), false);
        /// <summary>Plane: the game's forward speed; 0 for other kinds.</summary>
        public float ForwardSpeed => PipelineEngine.Safe("ForwardSpeed", this, v => PlanePipeline.ForwardSpeed(v), 0f);
        /// <summary>The game's own value, before any mod's modifiers. NaN if the kind has none.</summary>
        public float GameValue(ModVehicleValue value) =>
            PipelineEngine.Safe("GameValue", (this, (int)value), a => PlanePipeline.GameValue(a.Item1, a.Item2), float.NaN);

        internal bool Held() => (Vehicle && !Vehicle.IsVehicleEnabled()) || ModPhysics.IsClaimed(Body);

        private GameObject Root() => Vehicle ? Vehicle.gameObject : Body ? Body.gameObject : null;

        /// <inheritdoc/>
        public override string ToString()
        {
            var root = Root();
            return root ? $"{root.name}#{root.GetInstanceID()} ({Kind})" : $"(gone) ({Kind})";
        }
    }

    internal static class VehicleIndex
    {
        private static readonly ModVehicle NotAVehicle = new ModVehicle(ModVehicleKind.Other, null, null, null);
        // The body is kept beside the answer: a sweep drops destroyed props too.
        private static readonly Dictionary<int, (Rigidbody Body, ModVehicle Vehicle)> ByBody = new Dictionary<int, (Rigidbody, ModVehicle)>();
        private static readonly List<int> Dropped = new List<int>();

        internal static ModVehicle Find(Rigidbody body)
        {
            try
            {
                if (!NetFeature.OnMain) { PipelineEngine.LogOnce("pipeline-find-thread", "ModVehiclePipeline.Find off the main thread answers null"); return null; }
                return Of(body);
            }
            catch (Exception e) { PipelineEngine.LogOnce("pipeline-api:Find", "Find failed: " + e); return null; }
        }

        internal static ModVehicle Of(Rigidbody body)
        {
            if (body == null) return null;
            int key = body.GetInstanceID();
            if (!ByBody.TryGetValue(key, out var v)) ByBody[key] = v = (body, Create(body));
            return v.Vehicle == NotAVehicle ? null : v.Vehicle;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ModVehicle Create(Rigidbody body)
        {
            var movement = body.GetComponent<PlayerVehicleMovement>();
            if (movement == null) return NotAVehicle;
            var kind = body.GetComponent(GameTypes.Of(typeof(PlayerPlaneMovement))) != null ? ModVehicleKind.Plane
                : body.GetComponent(GameTypes.Of(typeof(PlayerHelicopterMovement))) != null ? ModVehicleKind.Helicopter
                : body.GetComponent(GameTypes.Of(typeof(PlayerBoatMovement))) != null ? ModVehicleKind.Boat
                : ModVehicleKind.Other;
            return new ModVehicle(kind, body, body.GetComponentInParent<PlayerVehicle>(), movement);
        }

        internal static void Sweep()
        {
            Dropped.Clear();
            foreach (var kv in ByBody)
                if (kv.Value.Body == null) Dropped.Add(kv.Key);
            foreach (var key in Dropped) ByBody.Remove(key);
        }

        /// <summary>The world unloads: every entry, queue and residual goes, no events.</summary>
        internal static void EndAllForUnload()
        {
            ByBody.Clear();
            PlanePipeline.Clear();
            HeliPipeline.Clear();
        }
    }
}
