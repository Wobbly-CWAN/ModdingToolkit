using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The world's own loose objects (furniture): find them again after a reload, hold them in place, delete them, point at
    /// them. A mod names the prefabs it cares about with <see cref="Track"/>. All of it works on the machine that owns the
    /// world. Main thread.
    /// </summary>
    public static class ModWorldObjects
    {
        /// <summary>
        /// Puts held objects back where <see cref="ModWorldObject.Hold"/> found them, all in this call, whatever stands there.
        /// Characters on this machine are moved clear; vehicles are left to the physics. One that was never put down stays held.
        /// A player or thing another mod has claimed (<see cref="ModPhysics.Claim(PluginBase, Rigidbody, string)"/>) is left where it
        /// is, even inside what comes back. On a host with guests, their characters and vehicles aren't moved from here: their
        /// own game pushes them out, at its usual speed.
        /// </summary>
        public static void PutBackAll(IReadOnlyList<ModWorldObject> held) =>
            WorldObjectsFeature.Safe("ModWorldObjects.PutBackAll", () => { WorldObjectsFeature.PutBackAll(held); return true; }, false);

        /// <summary>
        /// False when this game version lacks what the toolkit patches. Changes also need the machine that owns the world:
        /// see <see cref="Net.IsAuthority"/>.
        /// </summary>
        public static bool Available => WorldObjectsFeature.Active;

        /// <summary>
        /// Tracks the objects of these prefabs (32 hex digit asset ids). Call it once at startup: a scene that loaded earlier
        /// has no origins recorded.
        /// </summary>
        public static void Track(PluginBase mod, IEnumerable<string> prefabIds) => WorldObjectsFeature.Track(mod, prefabIds);

        /// <summary>
        /// Tracks the island's Christmas trees, when given to <see cref="Track"/> beside the asset ids. It's also the
        /// <see cref="ModWorldOrigin.PrefabId"/> of a tree's origin.
        /// </summary>
        public const string ChristmasTree = "christmas-tree";

        /// <summary>
        /// Trees can be moved and deleted now: this machine owns the world and every player is on it. A guest's game would
        /// still draw a moved tree in its old place, so while one is there every tree stands where the game put it.
        /// </summary>
        public static bool CanChangeScenery => WorldObjectsFeature.Safe("ModWorldObjects.CanChangeScenery", () => WorldObjectsFeature.CanChangeScenery, false);

        /// <summary>The tracked objects that exist now. Includes what other mods track: check <see cref="ModWorldOrigin.PrefabId"/>.</summary>
        public static IReadOnlyList<ModWorldObject> All => WorldObjectsFeature.All();

        /// <summary>
        /// Every tracked object the scene's file has, where the file puts it. Empty when the scene isn't loaded. Includes what
        /// other mods track: check <see cref="ModWorldOrigin.PrefabId"/>.
        /// </summary>
        public static IReadOnlyList<ModWorldOrigin> Origins(string scene) => WorldObjectsFeature.Origins(scene);

        /// <summary>A new number each time the scene loads; 0 when it isn't loaded.</summary>
        public static int SceneLoad(string scene) => WorldObjectsFeature.SceneLoad(scene);

        /// <summary>
        /// A tracked object appeared: one frame after it registered, or after the game replaced it with a new one. Includes
        /// what other mods track: check <see cref="ModWorldOrigin.PrefabId"/>.
        /// </summary>
        public static event Action<ModWorldObject> Appeared
        {
            add { WorldObjectsFeature.AppearedHandlers += value; }
            remove { WorldObjectsFeature.AppearedHandlers -= value; }
        }

        /// <summary>
        /// The tracked object this player is facing, within <paramref name="range"/> metres along the ground of their
        /// character, or null. Pass what it returned last as <paramref name="current"/> so the choice doesn't flicker.
        /// <paramref name="accept"/> limits it to the objects it returns true for (null: every tracked object, other mods' too).
        /// Null on a guest: only the machine that owns the world tracks objects.
        /// </summary>
        public static ModWorldObject Near(ModPlayer player, float range, ModWorldObject current = null, Func<ModWorldObject, bool> accept = null) =>
            WorldObjectsFeature.Safe("ModWorldObjects.Near", () => WorldObjectsFeature.Near(player, range, current, accept), (ModWorldObject)null);

        /// <summary>
        /// The tracked object the ray hits first, within <paramref name="range"/> metres, or null: something else in front of
        /// it hides it. Player characters are looked through, and a held object has no colliders, so it's never returned.
        /// A standing thing that's put down with no solid collider the ray can hit is hit on the box round what it shows.
        /// <paramref name="accept"/> limits it to the objects it returns true for. Null on a guest.
        /// </summary>
        public static ModWorldObject At(Ray ray, float range, Func<ModWorldObject, bool> accept = null) =>
            WorldObjectsFeature.Safe("ModWorldObjects.At", () => WorldObjectsFeature.At(ray, range, accept), (ModWorldObject)null);

        /// <summary>
        /// Outlines the object in this player's view, as <see cref="ModInteractable"/> targets are while their prompt shows,
        /// and instead of them. Null ends it, and so does the object going away or the world unloading.
        /// </summary>
        public static void Highlight(ModPlayer player, ModWorldObject o)
        {
            One[0] = o;
            Highlight(player, One, null);
            One[0] = null;
        }

        private static readonly ModWorldObject[] One = new ModWorldObject[1];

        /// <summary>
        /// Outlines all of them together in this player's view, the outer band in <paramref name="band"/> (null: the usual
        /// colour). It replaces what this player had, and stays until another call gives other objects or another colour (cheap
        /// to call every frame). An empty or null list ends it. (0.7.0)
        /// </summary>
        public static void Highlight(ModPlayer player, IReadOnlyList<ModWorldObject> objects, Color? band) =>
            WorldObjectsFeature.Safe("ModWorldObjects.Highlight", () => { InteractOutline.Highlight(player, objects, band); return true; }, false);

        /// <summary>
        /// The height of the ground below <paramref name="from"/>, at most <paramref name="down"/> metres under it: the world
        /// itself, so loose things, characters, triggers and the objects in <see cref="All"/> (pieces, mod's own objects,
        /// standing things, trees) are looked through. False, with 0, when there's none. (0.7.0)
        /// </summary>
        public static bool Ground(Vector3 from, float down, out float height)
        {
            float at = 0f;
            bool hit = WorldObjectsFeature.Safe("ModWorldObjects.Ground", () => WorldObjectsFeature.Ground(from, down, out at), false);
            height = at;
            return hit;
        }

        /// <summary>
        /// Where the ray first hits anything solid within <paramref name="range"/> metres (tracked or not), player characters
        /// aside, and which way that surface faces. False when it hits nothing.
        /// </summary>
        public static bool Surface(Ray ray, float range, out Vector3 point, out Vector3 normal)
        {
            var at = Vector3.zero;
            var up = Vector3.zero;
            bool hit = WorldObjectsFeature.Safe("ModWorldObjects.Surface", () => WorldObjectsFeature.Surface(ray, range, out at, out up), false);
            point = at;
            normal = up;
            return hit;
        }

        /// <summary>
        /// Spawns the origin's prefab at its place. <paramref name="done"/> is always called exactly once, never before Respawn
        /// returns and at the latest when the world unloads, with what happened
        /// and, only for <see cref="ModRespawnResult.Done"/>, the new object (after its <see cref="Appeared"/>).
        /// <see cref="ModRespawnResult.Blocked"/>: a player, a vehicle or a fixed piece is in the way, or there's no room
        /// above. Nothing has moved, and trying again later can work. <see cref="ModRespawnResult.Failed"/>: everything else
        /// (the spawn failed, no answer in 20 s, the scene unloaded, this machine doesn't own the world, the feature isn't
        /// available). More values may be added later, so treat unknown ones as Failed. Loose things in its place are lifted
        /// on top of it. It doesn't check whether the original is still there: call it only after a
        /// <see cref="ModWorldObject.Delete"/> in the same <see cref="SceneLoad"/>.
        /// </summary>
        public static void Respawn(ModWorldOrigin origin, Action<ModRespawnResult, ModWorldObject> done) => WorldObjectsFeature.Respawn(origin, done);

        /// <summary>
        /// Spawns a new object of this prefab. It arrives held (see <see cref="ModWorldObject.Hold"/>), so put it down with
        /// <see cref="ModWorldObject.PutDown"/> or <see cref="ModWorldObject.Delete"/> it: <see cref="ModWorldObject.CancelHold"/>
        /// does nothing before it was put down once. <paramref name="done"/> is as in <see cref="Respawn"/>, with the object for
        /// <see cref="ModRespawnResult.Done"/>; <see cref="Appeared"/> isn't raised for it. <see cref="ModRespawnResult.Failed"/>
        /// when no loaded square is at <paramref name="position"/>. The game destroys it when its square unloads. Its
        /// <see cref="ModWorldOrigin.Scene"/> is empty, and its <see cref="ModWorldObject.InHomeArea"/> is true wherever a
        /// square is loaded.
        /// </summary>
        public static void Spawn(string prefabId, Vector3 position, Quaternion rotation, Action<ModRespawnResult, ModWorldObject> done) =>
            WorldObjectsFeature.Spawn(prefabId, position, rotation, done);

        /// <summary>
        /// As <see cref="Spawn(string,Vector3,Quaternion,Action{ModRespawnResult,ModWorldObject})"/>, but
        /// <paramref name="prepare"/> is called with the object in the frame it's made, before its components' <c>Start</c>
        /// and before the toolkit takes it over, so it can change or remove components first. If it throws, the object is
        /// destroyed and <paramref name="done"/> gets <see cref="ModRespawnResult.Failed"/>. It isn't called for an object
        /// that arrives late or is thrown away. Null does nothing.
        /// </summary>
        public static void Spawn(string prefabId, Vector3 position, Quaternion rotation, Action<GameObject> prepare,
            Action<ModRespawnResult, ModWorldObject> done) =>
            WorldObjectsFeature.Spawn(prefabId, position, rotation, done, prepare);

        /// <summary>
        /// Spawns a standing thing: a door, a lamp post, a house, anything that stays where it's put and has no physics. It
        /// arrives held, as from <see cref="Spawn(string,Vector3,Quaternion,Action{ModRespawnResult,ModWorldObject})"/>, and
        /// <paramref name="done"/> is as there. <see cref="ModWorldObject.IsStanding"/> and <see cref="ModWorldObject.IsSpawned"/>
        /// are true, <see cref="ModWorldObject.IsPlain"/> is false. What's in the hand is always a copy that only has the
        /// prefab's meshes, up to 4 lights without shadows and its solid colliders: none of the game's scripts is on it, so
        /// none of them ever runs. With <see cref="ModStandingOptions.Works"/> false (the default) that copy is also what's put
        /// down; it isn't a network object, so only this machine has it. Where the prefab's pivot is over 20 m from all of it, the
        /// copy's position is the middle of its underside instead. With Works true, putting it down makes the game's own
        /// object at that place, which works (a door opens), and picking it up removes that one again; the
        /// <see cref="ModWorldObject"/> stays the same throughout. Its <see cref="ModWorldObject.Hold"/> is false while
        /// <see cref="ModWorldObject.IsInUse"/>. <see cref="ModWorldObject.Delete"/> puts out whoever sits in it first; a
        /// vehicle (<see cref="ModStandingOptions.Drives"/>) it leaves alone and returns false.
        /// <see cref="ModWorldObject.Loosen"/> is false except on a vehicle, and <see cref="ModWorldObject.Fix"/> is true only without a place. It
        /// isn't in <see cref="All"/> and <see cref="Near"/> doesn't find it; <see cref="At"/> does. A copy is never removed by
        /// the game, so the mod deletes what's far away; a working one can go with its square or by being broken, and is then
        /// invalid. <paramref name="options"/> is read in this call. Null is Works false.
        /// </summary>
        public static void SpawnStanding(string prefabId, Vector3 position, Quaternion rotation, ModStandingOptions options,
            Action<ModRespawnResult, ModWorldObject> done) =>
            WorldObjectsFeature.SpawnStanding(prefabId, position, rotation, options, done);

        /// <summary>
        /// Whether this game version has a prefab of this id to spawn (32 hex digits, dashes allowed). False for anything else,
        /// and before the game's network has started.
        /// </summary>
        public static bool IsKnown(string prefabId) =>
            WorldObjectsFeature.Safe("ModWorldObjects.IsKnown", () => WorldObjectsFeature.IsKnown(prefabId), false);

        /// <summary>
        /// A mod's own solid object joins the world objects: a root with its colliders and no Rigidbody, which moves to the
        /// island's own scene and stays there, whatever square it's put in. <paramref name="id"/> is its
        /// <see cref="ModWorldOrigin.PrefabId"/>, as given. <paramref name="localBox"/> is its
        /// <see cref="ModWorldObject.LocalBox"/>; it's never measured. It can be held, moved, put down, fixed and deleted
        /// (deleting destroys the object), and <see cref="ModWorldObject.IsSpawned"/> is true: test
        /// <see cref="ModWorldObject.IsPlain"/> first. It isn't in <see cref="All"/> and <see cref="Near"/> doesn't find it,
        /// except while held; <see cref="At"/> does. No loaded square is needed. Null when this machine doesn't own the world,
        /// or the object isn't fit.
        /// </summary>
        public static ModWorldObject Adopt(PluginBase mod, string id, GameObject go, Bounds localBox) =>
            WorldObjectsFeature.Safe("ModWorldObjects.Adopt", () => WorldObjectsFeature.Adopt(mod, id, go, localBox), (ModWorldObject)null);

        /// <summary>
        /// The name of the loaded map square at this place, or null. Outside the map's grid (more than 1500 m out) there are no
        /// squares: on the island it's the active scene's name there, and nothing the game unloads takes what's put there.
        /// </summary>
        public static string AreaAt(Vector3 position) =>
            WorldObjectsFeature.Safe("ModWorldObjects.AreaAt", () => WorldObjectsFeature.AreaAt(position), (string)null);

        /// <summary>
        /// Adds the grid's loaded squares to <paramref name="into"/>. Square (x, y) spans x * 100 to (x + 1) * 100 metres along
        /// X, and y the same along Z.
        /// </summary>
        public static void LoadedSquares(ICollection<Vector2Int> into) =>
            WorldObjectsFeature.Safe("ModWorldObjects.LoadedSquares", () => { WorldObjectsFeature.LoadedSquares(into); return true; }, false);

        /// <summary>Adds the squares the game is told to keep loaded (a teleport's target, say). Numbered as in <see cref="LoadedSquares"/>.</summary>
        public static void KeptSquares(ICollection<Vector2Int> into) =>
            WorldObjectsFeature.Safe("ModWorldObjects.KeptSquares", () => { WorldObjectsFeature.KeptSquares(into); return true; }, false);

        /// <summary>
        /// The scene of the first solid thing within 20 m below this place, or null. Loose objects, vehicles and players don't
        /// count: they may belong to another scene than the floor they're on.
        /// </summary>
        public static string SceneBelow(Vector3 position) =>
            WorldObjectsFeature.Safe("ModWorldObjects.SceneBelow", () => WorldObjectsFeature.SceneBelow(position), (string)null);
    }

    /// <summary>How <see cref="ModWorldObjects.SpawnStanding"/> makes its thing.</summary>
    public sealed class ModStandingOptions
    {
        /// <summary>
        /// Put down, it's the game's own object with its scripts, so it does what it does in the game. False: only a copy of
        /// its looks and solid colliders, on which no script of the game ever starts.
        /// </summary>
        public bool Works { get; set; }

        /// <summary>
        /// Only with <see cref="Works"/>: called with the game's object in the frame it's made (each time it's made), before its
        /// components' <c>Start</c>, so it can change or remove components first. If it throws, the object is destroyed, it
        /// stays in the hand, and <see cref="ModWorldObject.PutDown"/> answers <see cref="ModRespawnResult.Failed"/>.
        /// </summary>
        public Action<GameObject> Prepare { get; set; }

        /// <summary>
        /// Only with <see cref="Works"/>: it's one of the game's vehicles (<see cref="ModWorldObject.IsVehicle"/>). Its copy in
        /// the hand has a box at each wheel, so it stands on its tyres; while a player sits in it, it can't be held or deleted;
        /// a hitched trailer is unhitched before the game's object is removed; and once it's put down
        /// <see cref="ModWorldObject.Loosen"/> lets it settle. A car that takes a random colour in the game keeps its own.
        /// </summary>
        public bool Drives { get; set; }
    }

    /// <summary>What <see cref="ModWorldObjects.Respawn"/> did. This enum may gain values: treat unknown ones as <see cref="Failed"/>.</summary>
    public enum ModRespawnResult
    {
        /// <summary>It didn't work, for a reason other than <see cref="Blocked"/>. Also what a variable holds before it's set.</summary>
        Failed = 0,

        /// <summary>The object is back.</summary>
        Done = 1,

        /// <summary>Something that can't be moved is in the way, or there's no room above. Nothing has moved.</summary>
        Blocked = 2,
    }

    /// <summary>
    /// Where a scene's file puts a tracked object. A new object each time the scene loads. Its Scene, PrefabId and Position
    /// are the same every time: compare those.
    /// </summary>
    public sealed class ModWorldOrigin
    {
        /// <summary>The scene's name.</summary>
        public string Scene { get; internal set; }

        /// <summary>The prefab's asset id, 32 hex digits, lower case.</summary>
        public string PrefabId { get; internal set; }

        /// <summary>The game's scene code, once the object has registered. For bug reports: it isn't a stable name.</summary>
        public int Code { get; internal set; }

        /// <summary>The position in the scene's file.</summary>
        public Vector3 Position { get; internal set; }

        /// <summary>The rotation in the scene's file.</summary>
        public Quaternion Rotation { get; internal set; }

        internal ModWorldOrigin() { }
    }

    /// <summary>
    /// One tracked object that's in the world now. Its state isn't per mod: the last call wins, and any mod's
    /// <see cref="Loosen"/> lets go of a <see cref="Fix"/>.
    /// </summary>
    public sealed class ModWorldObject
    {
        internal readonly WorldObjectsFeature.Handle H;

        internal ModWorldObject(WorldObjectsFeature.Handle h) { H = h; }

        /// <summary>Where its scene's file puts it. An object the game replaced keeps the same origin.</summary>
        public ModWorldOrigin Origin => H.Origin;

        /// <summary>The object, or null once it's gone.</summary>
        public GameObject GameObject => IsValid ? H.GameObject() : null;

        /// <summary>It still exists. A replaced or deleted object stays invalid.</summary>
        public bool IsValid => !H.Gone && H.Alive();

        /// <summary><see cref="Fix"/> holds it and <see cref="Loosen"/> hasn't let it go.</summary>
        public bool IsFixed => H.Fixed && IsValid;

        /// <summary>A tree: part of the island's scenery, not a loose object. It has no physics.</summary>
        public bool IsScenery => H.Tree != null;

        /// <summary>A character has hold of it with its hands. Not the same as <see cref="IsHeld"/>.</summary>
        public bool IsGrabbed => WorldObjectsFeature.Safe("ModWorldObject.IsGrabbed", () => WorldObjectsFeature.IsGrabbed(this), false);

        /// <summary>It came from <see cref="ModWorldObjects.Spawn"/>.</summary>
        public bool IsSpawned => H.Spawned;

        /// <summary>It came from <see cref="ModWorldObjects.Adopt"/>: a mod's own solid object, without physics.</summary>
        public bool IsPlain => H.IsPlain;

        /// <summary>It came from <see cref="ModWorldObjects.SpawnStanding"/>.</summary>
        public bool IsStanding => H.Stand != null;

        /// <summary>A standing thing that was spawned with <see cref="ModStandingOptions.Drives"/>.</summary>
        public bool IsVehicle => H.Stand != null && H.Stand.Drives;

        /// <summary>
        /// The vehicle paint it comes with, or null when it can't be painted: only standing things with the game's vehicle
        /// colour can.
        /// </summary>
        public Color? OwnTint => H.Stand?.OwnTint;

        /// <summary>
        /// Paints it with the game's vehicle paint, held or put down; null gives it its own colour back. The colour stays with
        /// it through being picked up and put down. False when <see cref="OwnTint"/> is null, or when this machine doesn't own
        /// the world.
        /// </summary>
        public bool SetTint(Color? tint) => WorldObjectsFeature.Safe("ModWorldObject.SetTint", () => WorldObjectsFeature.SetTint(this, tint), false);

        /// <summary>A player's character sits, lies or rides in one of its seats, or holds the lever of a hot-air balloon or is in its basket.</summary>
        public bool IsInUse => WorldObjectsFeature.Safe("ModWorldObject.IsInUse", () => WorldObjectsFeature.IsInUse(this), false);

        /// <summary>It can be held, fixed and deleted. Always true unless it's scenery that <see cref="Prepare"/> hasn't cut loose yet.</summary>
        public bool IsReady => H.Tree == null || H.Tree.Visual != null;

        /// <summary><see cref="Prepare"/> failed: this scenery stays as it is.</summary>
        public bool CantPrepare => H.Tree != null && H.Tree.Cant;

        /// <summary>
        /// Cuts scenery loose, with the rest of its square's, over a few frames: <see cref="IsReady"/> or
        /// <see cref="CantPrepare"/> says when it's over. Does nothing for other objects.
        /// </summary>
        public void Prepare() => WorldObjectsFeature.Safe("ModWorldObject.Prepare", () => { WorldObjectsFeature.Prepare(this); return true; }, false);

        /// <summary>
        /// Puts scenery back in its own place, which ends <see cref="IsFixed"/>. Blocked: a player or vehicle is in the way, and
        /// nothing has moved. Failed for held or other objects. <paramref name="mayStepAside"/> is as in <see cref="PutDown"/>.
        /// </summary>
        public ModRespawnResult PutBack(Func<ModPlayer, bool> mayStepAside = null) =>
            WorldObjectsFeature.Safe("ModWorldObject.PutBack", () => WorldObjectsFeature.PutBack(this, mayStepAside), ModRespawnResult.Failed);

        /// <summary>It's in the same 100 m map square as its origin.</summary>
        public bool InHomeArea => IsValid && WorldObjectsFeature.InHomeArea(this, GameObject.transform.position);

        /// <summary>
        /// Holds it where it is, or at the place given: it can't be pushed, grabbed loose, or removed by water. False outside
        /// its home area (both where it is and where it should go), or when this machine doesn't own the world.
        /// </summary>
        public bool Fix(Vector3? position = null, Quaternion? rotation = null) =>
            WorldObjectsFeature.Safe("ModWorldObject.Fix", () => WorldObjectsFeature.Fix(this, position, rotation), false);

        /// <summary>
        /// Lets a fixed object loose again. False when it isn't fixed. On a vehicle that's put down (<see cref="IsVehicle"/>)
        /// it lets it settle: it can move until it has been still for a second, 8 seconds at most, and
        /// <see cref="IsFixed"/> stays true. Each time the game's object is made it needs a new call.
        /// </summary>
        public bool Loosen() => WorldObjectsFeature.Safe("ModWorldObject.Loosen", () => WorldObjectsFeature.Loosen(this), false);

        /// <summary>
        /// Something holds it: from <see cref="Hold"/> until <see cref="PutDown"/> or <see cref="CancelHold"/>, and after a
        /// cancel for as long as someone stands where it goes back to. Meanwhile <see cref="Fix"/> and <see cref="Loosen"/>
        /// return false and <see cref="IsFixed"/> keeps the value from before.
        /// </summary>
        public bool IsHeld => H.Held && IsValid;

        /// <summary>
        /// The box of its solid colliders with the rotation taken out, relative to its position. Measured by
        /// <see cref="Hold"/> (a held object's colliders are off); empty before the first one. For a standing thing that doesn't drive and whose
        /// colliders reach more than 0.5 m below what it shows, the box's bottom is that of what it shows.
        /// </summary>
        public Bounds LocalBox => H.LocalBox;

        /// <summary>
        /// Picks it up, to be moved with <see cref="MoveHeld"/>: it has no physics and no solid colliders until it's put down.
        /// False when it's held already, the game is replacing it, in the frame it appeared, or when this machine doesn't own
        /// the world.
        /// </summary>
        public bool Hold() => WorldObjectsFeature.Safe("ModWorldObject.Hold", () => WorldObjectsFeature.Hold(this), false);

        /// <summary>
        /// Moves a held object. False, leaving it where it was, when the place is outside its home area (see
        /// <see cref="InHomeArea"/>), when it isn't held, or after <see cref="CancelHold"/>.
        /// </summary>
        public bool MoveHeld(Vector3 position, Quaternion rotation) =>
            WorldObjectsFeature.Safe("ModWorldObject.MoveHeld", () => WorldObjectsFeature.MoveHeld(this, position, rotation), false);

        /// <summary>
        /// Puts a held object down there, fixed (see <see cref="Fix"/>); loose things in the way are lifted on top of it, and
        /// fixed objects may touch it. <paramref name="done"/> is called exactly once, possibly before PutDown returns:
        /// <see cref="ModRespawnResult.Done"/>; <see cref="ModRespawnResult.Blocked"/> (a player or vehicle is in the way, or
        /// the place is outside its home area); or <see cref="ModRespawnResult.Failed"/> (anything else). Unless it's Done, the
        /// object stays held. <paramref name="mayStepAside"/> says which players on this machine may be moved out of the way
        /// (one whose character stands idle, say): up to 4 m, on the same floor, in the same room. Null: nobody. A player or
        /// thing another mod has claimed (ModPhysics) is never moved: it's in the way.
        /// </summary>
        public void PutDown(Vector3 position, Quaternion rotation, Action<ModRespawnResult> done, Func<ModPlayer, bool> mayStepAside = null)
        {
            var result = WorldObjectsFeature.Safe("ModWorldObject.PutDown", () => WorldObjectsFeature.PutDown(this, position, rotation, mayStepAside), ModRespawnResult.Failed);
            WorldObjectsFeature.Tell(done, result);
        }

        /// <summary>The player who was in the way when <see cref="PutDown"/> last answered Blocked; null when it wasn't a player.</summary>
        public ModPlayer BlockedBy => H.BlockedBy;

        /// <summary>
        /// Puts a held object back where <see cref="Hold"/> found it, loose or fixed as it was. While a player or vehicle is
        /// there it waits without colliders, still held, and settles once the place is clear.
        /// <paramref name="mayStepAside"/> is as in <see cref="PutDown"/>, and asked in this call only.
        /// </summary>
        public void CancelHold(Func<ModPlayer, bool> mayStepAside = null) =>
            WorldObjectsFeature.Safe("ModWorldObject.CancelHold", () => { WorldObjectsFeature.CancelHold(this, mayStepAside); return true; }, false);

        /// <summary>Removes it until its area loads again. False in the frame it appeared, or when this machine doesn't own the world.</summary>
        public bool Delete() => WorldObjectsFeature.Safe("ModWorldObject.Delete", () => WorldObjectsFeature.Delete(this), false);
    }
}
