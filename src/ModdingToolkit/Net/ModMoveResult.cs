using System.Globalization;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>The result of <see cref="ModPlayer.Teleport"/> or <see cref="ModPlayer.Respawn(PluginBase, System.Action{ModMoveResult})"/>.</summary>
    public sealed class ModMoveResult
    {
        internal ModMoveResult(ModPlayer player, ModMoveStatus status, UnityEngine.Vector3? position, string reason, UnityEngine.GameObject vehicle = null)
        { Player = player; Status = status; Position = position; Reason = reason; Vehicle = vehicle; }

        /// <summary>Who was to be moved.</summary>
        public ModPlayer Player { get; }
        /// <summary>What came of it.</summary>
        public ModMoveStatus Status { get; }
        /// <summary>Where the host saw the player's body at the end; null when unknown.</summary>
        public UnityEngine.Vector3? Position { get; }
        /// <summary>One line for the person who asked, for every status but Done; else null.</summary>
        public string Reason { get; }
        /// <summary>
        /// From <see cref="ModPlayer.EnterVehicle"/>: the vehicle they sit in, which may be the game's copy of the one asked for;
        /// else null. (0.8.0)
        /// </summary>
        public UnityEngine.GameObject Vehicle { get; }
        /// <summary>The status, the position and the reason.</summary>
        public override string ToString() => Status + (Position.HasValue ? " at " + F(Position.Value) : "") + (Reason != null ? ": " + Reason : "");

        internal static string F(UnityEngine.Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:0.0}, {1:0.0}, {2:0.0})", v.x, v.y, v.z);
    }
}
