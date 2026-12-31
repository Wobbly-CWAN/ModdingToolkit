// No Unity or game types: the offline tests compile this file. The result class is in ModMoveResult.cs.
namespace ModdingToolkit
{
    /// <summary>What came of a Teleport or Respawn. May gain values; the numbers of these never change.</summary>
    public enum ModMoveStatus
    {
        /// <summary>The player is there (Teleport), or has a new character (Respawn).</summary>
        Done = 0,
        /// <summary>Asked on an online client: only the host moves players.</summary>
        NotAuthority = 1,
        /// <summary>No character: not spawned yet, playing an arcade machine, a free camera.</summary>
        NoCharacter = 2,
        /// <summary>Dead: the game respawns the player by itself.</summary>
        Dead = 3,
        /// <summary>
        /// In a cutscene that holds the player still. The player's own PC reports this, so a modded PC can hold it on: if it lasts
        /// much longer than a cutscene does (about 30 s), treat it as a reason to act (kick), not to retry forever.
        /// </summary>
        InCutscene = 4,
        /// <summary>Respawn only: the game doesn't allow it now (a job or mission holds it, sleeping, or this game mode).</summary>
        RespawnNotAllowed = 5,
        /// <summary>The seat didn't let the player go (a locked seat, as some jobs have).</summary>
        StillSeated = 6,
        /// <summary>A move or respawn of this player is already under way (the Reason names the mod).</summary>
        Busy = 7,
        /// <summary>The player left before it was done.</summary>
        TargetLeft = 8,
        /// <summary>Not in a free-roam world, or the world unloaded before it was done.</summary>
        NotInWorld = 9,
        /// <summary>This game version lacks a member the move needs (logged once).</summary>
        Unavailable = 10,
        /// <summary>A bad argument, off the main thread, an exception (logged), or it stalled before the move. Asking again won't help.</summary>
        Failed = 11,
        /// <summary>
        /// The move or respawn was made, but the host doesn't see the player at the spot, or with a new character, in time.
        /// May work if asked again.
        /// </summary>
        NotArrived = 12,
        /// <summary><see cref="ModPlayer.Teleport(PluginBase, UnityEngine.Vector3, UnityEngine.Quaternion?, bool, System.Action{ModMoveResult})"/>
        /// with landOnFeet only: they are at the place, but something holds them down. (0.8.0)</summary>
        StillLying = 17
    }
}
