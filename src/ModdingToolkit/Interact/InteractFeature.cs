using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's behind <see cref="ModInteract"/>. The game's PlayerControllerInteractor (on every PlayerController, run only for
    /// local ones) scans an OverlapSphere of 1 m around the hips every 0.3 s, takes every IActionEnterExitInteract in the hit
    /// colliders' parents, keeps the nearest by transform, shows its prompt every 0.1 s and calls RequestEnter on the key.
    /// Hooks (the same on 0.9.6.5 to 1.2; the interactor differs only on 0.9.6.5, in checks this doesn't touch):
    /// <list type="bullet">
    /// <item>An <see cref="InteractComponent"/> (an ActionInteract) on the target. Its IsAvaliableToEnter is CanUse (and the
    /// priority range); its OnInteract asks CanUse again, because the game reuses a scan for 0.3 s without asking.</item>
    /// <item>Postfixes on the public ShowInteractNotification / HideInteractNotification, with the interactor itself as the
    /// handle: what the game shows the prompt for is what the key will use. That's the target for IsTargetedBy and the
    /// outline, so they never disagree with the key, and menus, free cam, death and a pending request need no rule here.</item>
    /// <item>A postfix on the private ActionInteratorUpdate, on its refresh passes only: a target with a PriorityRange that
    /// the hips are within wins over the game's pick. The game's own choice can't be steered with GetOrderID: it replaces
    /// a candidate only when both the order and the distance are no worse, so scan order decides.</item>
    /// </list>
    /// After a use the interactor's scan time is zeroed, so the next scan (0.1 s later) asks CanUse again instead of showing
    /// the prompt on a target that just said no. Private fields are read through FieldInfo: no game type in a field here.
    /// </summary>
    internal static class InteractFeature
    {
        internal static bool Ready;
        private static readonly List<ModInteractable> Live = new List<ModInteractable>();
        private static readonly Dictionary<object, ModInteractable> ByComponent = new Dictionary<object, ModInteractable>(ReferenceComparer.Instance);
        // interactor -> the handle whose prompt it shows now
        private static readonly Dictionary<object, ModInteractable> Shown = new Dictionary<object, ModInteractable>(ReferenceComparer.Instance);
        // every local interactor seen in a patch, so a removed target can be cleared from all of them (also hidden ones)
        private static readonly HashSet<object> Interactors = new HashSet<object>(ReferenceComparer.Instance);
        private static readonly List<ModInteractable> ScanBuffer = new List<ModInteractable>();
        private static bool interactorBroken, hipsBroken;
        private static FieldInfo nearbyField, scanTimeField;
        private static int scanMask;
        private static int priorityCount;
        private static bool vehicleBroken;
        // PriorityRange counts colliders from this far below to this far above the hips (an upright player's hips are about
        // 0.5 m off the floor; the game's red buttons sit 0.4 to 1.44 m up), and measures along the ground within that.
        private const float BandBelow = 0.6f, BandAbove = 1.2f;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Probe();
            Fields();
            Patch();
            scanMask = ~LayerMask.GetMask("Audio", "Ragdoll", "OnlyRagdoll", "Tunnel");
            Ready = true;
            try { InteractOutline.Init(plugin); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("[interact] no outline: " + e.Message); }
            ModdingToolkitPlugin.LogSource?.LogInfo("[interact] on: the interact key for mod objects" + (InteractOutline.Ready ? ", with the outline (mask: " + InteractOutline.MaskShader + ")" : ""));
        }

        /// <summary>Makes one component, so a changed ActionInteract fails here and not at a mod's first Add.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            var go = new GameObject("ModInteract probe") { hideFlags = HideFlags.HideAndDontSave };
            go.SetActive(false);
            try { var c = go.AddComponent<InteractComponent>(); c.onInteract += GameDelegate.Of<GameActionPlayer>((Action<PlayerController>)c.Used); }
            finally { UnityEngine.Object.Destroy(go); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Fields()
        {
            var t = typeof(PlayerControllerInteractor);
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            nearbyField = GameMembers.Field(t, "nearbyAction", F) ?? throw new MissingFieldException("PlayerControllerInteractor", "nearbyAction");
            scanTimeField = GameMembers.Field(t, "updateActionsTime", F) ?? throw new MissingFieldException("PlayerControllerInteractor", "updateActionsTime");
            if (scanTimeField.FieldType != typeof(float)) throw new MissingFieldException("PlayerControllerInteractor", "updateActionsTime (float)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch()
        {
            var t = typeof(PlayerControllerInteractor);
            var show = AccessTools.Method(t, "ShowInteractNotification", new[] { typeof(GameObj), typeof(string), typeof(string), typeof(bool) })
                       ?? throw new MissingMethodException("PlayerControllerInteractor", "ShowInteractNotification");
            var hide = AccessTools.Method(t, "HideInteractNotification", new[] { typeof(GameObj) })
                       ?? throw new MissingMethodException("PlayerControllerInteractor", "HideInteractNotification");
            var scan = AccessTools.Method(t, "ActionInteratorUpdate", Type.EmptyTypes)
                       ?? throw new MissingMethodException("PlayerControllerInteractor", "ActionInteratorUpdate");
            if (scan.ReturnType != typeof(bool)) throw new MissingMethodException("PlayerControllerInteractor", "ActionInteratorUpdate (bool)");
            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".interact");
            try
            {
                harmony.Patch(show, postfix: Hook(nameof(ShowPostfix)));
                harmony.Patch(hide, postfix: Hook(nameof(HidePostfix)));
                harmony.Patch(scan, postfix: Hook(nameof(ScanPostfix)));
            }
            catch { try { harmony.UnpatchSelf(); } catch { } throw; }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(InteractFeature), name));

        // ---- adding and removing ----

        internal static ModInteractable Add(PluginBase mod, string name, GameObject target, Action<ModPlayer> onUse, ModInteractOptions options)
        {
            var h = new ModInteractable(mod, name, target, onUse, options ?? new ModInteractOptions());
            if (!Ready) { h.Error = "ModInteract isn't available on this game version"; return h; }
            if (target == null) { h.Error = "no target given"; return h; }
            if (onUse == null) { h.Error = "no onUse given"; return h; }
            if (h.PriorityRange.HasValue && !(h.PriorityRange.Value > 0f)) { h.Error = "PriorityRange must be above 0"; return h; }
            PruneDead();
            try
            {
                h.Component = AddComponentGame(target, h);
                Gather(h);
            }
            catch (Exception e)
            {
                h.Error = "couldn't be added: " + e.Message;
                ModSafe.Report(mod, "interactable " + h.Name, e);
                if (h.Component != null) UnityEngine.Object.Destroy(h.Component);
                h.Component = null;
                return h;
            }
            h.Added = true;
            Live.Add(h);
            ByComponent[h.Component] = h;
            if (h.PriorityRange.HasValue) priorityCount++;
            if (h.Error != null) ModdingToolkitPlugin.LogSource?.LogWarning($"[interact] [{Callbacks.Name(mod)}] {h.Name}: {h.Error}");
            if (!h.PriorityRange.HasValue)
                try
                {
                    // Common (a car's own enter interactable is on the root above its buttons): once per mod and game type.
                    foreach (var type in OtherInteractablesGame(target, h.Component))
                        ModdingToolkitPlugin.LogSource?.LogOnce("interact:others:" + Callbacks.Name(mod) + ":" + type,
                            $"[interact] [{Callbacks.Name(mod)}] some targets (first: {h.Name}) sit under a game {type}; the game offers whichever transform is nearer. PriorityRange makes the mod's win up close.",
                            BepInEx.Logging.LogLevel.Info);
                }
                catch { }
            return h;
        }

        internal static void Remove(ModInteractable h)
        {
            if (!Live.Remove(h)) return;
            if (h.PriorityRange.HasValue) priorityCount--;
            if (!ReferenceEquals(h.Component, null)) ByComponent.Remove(h.Component);   // by reference: also a destroyed one
            List<object> showing = null;
            foreach (var kv in Shown) if (ReferenceEquals(kv.Value, h)) (showing = showing ?? new List<object>()).Add(kv.Key);
            if (showing != null) foreach (var it in showing) Shown.Remove(it);
            // Every interactor, not only those showing it: one hidden by a menu still holds the target, and its cached scan
            // would show the prompt again for up to 0.3 s.
            foreach (var it in Interactors)
                try { ForgetGame(it, h.Component, showing != null && showing.Contains(it)); } catch { }
            try { if (!h.ComponentGone && h.Component != null) UnityEngine.Object.Destroy(h.Component); } catch { }
        }

        /// <summary>The target's GameObject or the component went (a scene unload, a mod's Destroy): end the handle.</summary>
        internal static void ComponentDestroyed(ModInteractable h)
        {
            try { if (h != null && h.Added) { h.ComponentGone = true; h.Dispose(); } } catch (Exception e) { Warn("destroyed", "ending a destroyed target's handle: " + e.Message); }
        }

        /// <summary>
        /// Ends handles whose target is gone without OnDestroy (it never runs on an object that was never active), and drops
        /// interactors that were destroyed (a player who left).
        /// </summary>
        private static void PruneDead()
        {
            for (int i = Live.Count - 1; i >= 0; i--)
                if (i < Live.Count && (Live[i].Target == null || Live[i].Component == null)) Live[i].Dispose();
            List<object> dead = null;
            foreach (var key in Interactors) if (key is UnityEngine.Object o && o == null) (dead = dead ?? new List<object>()).Add(key);
            if (dead != null) foreach (var key in dead) { Interactors.Remove(key); Shown.Remove(key); }
        }

        private static float nextTick;

        /// <summary>
        /// Once a second, from the plugin's Update (never inside the game's scan, which may still read the target): ends
        /// handles whose target is gone, and re-reads targets still missing a collider, so a late one clears the Error even
        /// where nothing else looks at the target.
        /// </summary>
        internal static void Tick()
        {
            if (!Ready || Live.Count == 0 || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 1f;
            try
            {
                PruneDead();
                foreach (var h in Live)
                    if (h.Error != null && h.Error.StartsWith(ColliderErrorStart, StringComparison.Ordinal)) Fresh(h);
            }
            catch (Exception e) { Warn("tick", "the once-a-second check: " + e.Message); }
        }

        /// <summary>Reads the target's renderers and colliders again (a mod can add them after Add), at most once a second.</summary>
        internal static void Fresh(ModInteractable h)
        {
            if (Time.unscaledTime - h.GatheredAt < 1f) return;
            try { Gather(h); } catch (Exception e) { Warn("gather", "reading a target's parts: " + e.Message); }
        }

        private const string ColliderErrorStart = "no collider at or under ";

        private static void Gather(ModInteractable h)
        {
            h.GatheredAt = Time.unscaledTime;
            if (h.Target == null) return;
            var renderers = FindRenderers(h.Target);
            var subMeshes = new int[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) subMeshes[i] = SubMeshCount(renderers[i]);
            h.Renderers = renderers; h.SubMeshes = subMeshes;
            h.Colliders = h.Target.GetComponentsInChildren<Collider>(true);
            bool seen = HasScannedCollider(h);
            if (!seen && h.Error == null)
                h.Error = $"{ColliderErrorStart}{h.Target.name} on a layer the game's interact scan sees (it skips Audio, Ragdoll, OnlyRagdoll and Tunnel), so it's never offered";
            else if (seen && h.Error != null && h.Error.StartsWith(ColliderErrorStart, StringComparison.Ordinal))
                h.Error = null;
        }

        /// <summary>How many submeshes DrawRenderer may draw: one per material, no more than the mesh has.</summary>
        private static int SubMeshCount(Renderer r)
        {
            int n = Mathf.Max(1, r.sharedMaterials.Length);
            Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            return mesh != null ? Mathf.Clamp(mesh.subMeshCount, 1, n) : n;
        }

        private static Renderer[] FindRenderers(GameObject target)
        {
            var all = target.GetComponentsInChildren<Renderer>(true);
            var keep = new List<Renderer>(all.Length);
            foreach (var r in all) if ((r is MeshRenderer || r is SkinnedMeshRenderer) && !IsText(r)) keep.Add(r);
            return keep.ToArray();
        }

        /// <summary>A TextMeshPro label: one quad per letter, which would outline as a row of boxes. Its plate is outlined anyway.</summary>
        private static bool IsText(Renderer r)
        {
            foreach (var m in r.sharedMaterials)
                if (m != null && m.shader != null && m.shader.name.StartsWith("TextMeshPro", StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// A collider on a layer the scan sees, enabled or not: the game switches some colliders off while the player is far
        /// away (buildings' HLOD, the ferris wheel), and they come back when it matters.
        /// </summary>
        private static bool HasScannedCollider(ModInteractable h)
        {
            foreach (var c in h.Colliders)
                if (c != null && (scanMask & (1 << c.gameObject.layer)) != 0) return true;
            return false;
        }

        // ---- what the game calls (through InteractComponent) ----

        /// <summary>IsAvaliableToEnter: added, in the priority range if it has one, and CanUse.</summary>
        internal static bool Offered(ModInteractable h, object controller)
        {
            try
            {
                if (h == null || !h.Active) return false;
                var p = Players.For(controller);
                if (p == null) return false;
                if (h.PriorityRange.HasValue)
                {
                    var hips = HipsOf(controller);
                    if (hips == null || Distance(h, hips.Value) > h.PriorityRange.Value) return false;
                }
                return CanUse(h, p);
            }
            catch (Exception e) { Warn("offered", "checking a target: " + e.Message); return false; }   // inside the game's scan
        }

        private static bool CanUse(ModInteractable h, ModPlayer p)
        {
            if (h.CanUseFn == null) return true;
            try { return h.CanUseFn(p); }
            catch (Exception e) { ModSafe.Report(h.Mod, "interactable " + h.Name + ": CanUse", e); return false; }
        }

        /// <summary>
        /// OnInteract. Never throws: ActionInteract.RequestEnter calls ServerFailedRequest after it, which clears the
        /// interactor's pending request; a throw would lock the key for that player for 2 s.
        /// </summary>
        internal static void Use(ModInteractable h, object controller)
        {
            try
            {
                if (!Offered(h, controller)) return;   // again: the game may be using a scan up to 0.3 s old
                var p = Players.For(controller);
                if (p == null) return;
                try { h.OnUse(p); }
                catch (Exception e) { ModSafe.Report(h.Mod, "interactable " + h.Name + ": onUse", e); }
            }
            catch (Exception e) { Warn("use", "a use failed: " + e.Message); }
            finally
            {
                try { var it = InteractorOf(controller); if (it != null) scanTimeField.SetValue(it, 0f); } catch { }
            }
        }

        internal static string PromptFor(ModInteractable h, object controller)
        {
            if (h == null || h.PromptFn == null || !h.Active) return null;
            try
            {
                var p = Players.For(controller);
                if (p == null) return null;
                var s = h.PromptFn(p);
                return string.IsNullOrEmpty(s) ? null : s;
            }
            catch (Exception e) { ModSafe.Report(h.Mod, "interactable " + h.Name + ": Prompt", e); return null; }
        }

        // ---- the patches ----

        private static void ShowPostfix(object __instance, object __0)
        {
            if (!ReferenceEquals(__0, __instance)) return;   // another handle's notification (a vehicle's, a mission's)
            try
            {
                Interactors.Add(__instance);
                var near = GameCast.Real(nearbyField.GetValue(__instance));   // the field is typed as the game interface
                if (near != null && ByComponent.TryGetValue(near, out var h) && h.Active) { Shown[__instance] = h; Fresh(h); }
                else Shown.Remove(__instance);
            }
            catch (Exception e) { Warn("show", "reading the interact target: " + e.Message); }
        }

        private static void HidePostfix(object __instance, object __0)
        {
            if (!ReferenceEquals(__0, __instance)) return;
            Interactors.Add(__instance);
            if (Shown.Count > 0) Shown.Remove(__instance);
        }

        private static void ScanPostfix(object __instance, ref bool __result)
        {
            if (priorityCount <= 0) return;
            try
            {
                if ((float)scanTimeField.GetValue(__instance) != Time.time) return;   // a reused scan, not a fresh one
                if (!AllowedGame(__instance)) return;
                var controller = ControllerOfInteractorGame(__instance);
                var hips = controller != null ? HipsOf(controller) : null;
                if (hips == null) return;
                ModPlayer p = null;
                ModInteractable best = null;
                float bestDistance = float.MaxValue;
                ScanBuffer.Clear();
                ScanBuffer.AddRange(Live);   // a CanUse may add or dispose handles
                foreach (var h in ScanBuffer)
                {
                    if (!h.PriorityRange.HasValue || !h.Active) continue;
                    float range = h.PriorityRange.Value;
                    if ((h.Target.transform.position - hips.Value).sqrMagnitude > (range + 10f) * (range + 10f)) continue;   // cheap first cut
                    Fresh(h);
                    float d = Distance(h, hips.Value);
                    if (d > range || d >= bestDistance) continue;
                    p = p ?? Players.For(controller);
                    if (p == null || !CanUse(h, p)) continue;
                    best = h; bestDistance = d;
                }
                ScanBuffer.Clear();
                if (best == null) return;
                nearbyField.SetValue(__instance, GameCast.Iface<IActionEnterExitInteract>(best.Component));
                __result = true;
            }
            catch (Exception e) { Warn("priority", "PriorityRange: " + e.Message); }
        }

        // ---- reads ----

        internal static bool IsTargetedBy(ModInteractable h, ModPlayer p)
        {
            if (h == null || !h.Active || p == null || !p.IsLocal) return false;
            var it = InteractorOf(p.GameController);
            return it != null && Shown.TryGetValue(it, out var shown) && ReferenceEquals(shown, h);
        }

        /// <summary>The handle this controller's interactor shows the prompt for now, or null. For the outline, every frame.</summary>
        internal static ModInteractable ShownFor(object controller)
        {
            if (Shown.Count == 0 || controller == null) return null;
            var it = InteractorOf(controller);
            if (it == null || !Shown.TryGetValue(it, out var h) || !h.Active) return null;
            Fresh(h);
            return h;
        }

        /// <summary>
        /// For PriorityRange: along the ground, from the hips to the nearest enabled collider the scan sees, counting only
        /// colliders that reach into the band from BandBelow under the hips to BandAbove over them. Along the ground, so a
        /// button at shoulder height and one at the knee are "close" at the same step, and a step aside is what moves out.
        /// A non-convex mesh collider by its bounds (ClosestPoint doesn't take them).
        /// </summary>
        private static float Distance(ModInteractable h, Vector3 hips)
        {
            float best = float.MaxValue;
            foreach (var c in h.Colliders)
            {
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy || (scanMask & (1 << c.gameObject.layer)) == 0) continue;
                var b = c.bounds;
                if (b.max.y < hips.y - BandBelow || b.min.y > hips.y + BandAbove) continue;
                if (VehicleFar(c)) continue;
                var probe = new Vector3(hips.x, Mathf.Clamp(hips.y, b.min.y, b.max.y), hips.z);
                Vector3 q;
                try { q = c is MeshCollider mc && !mc.convex ? b.ClosestPoint(probe) : c.ClosestPoint(probe); }
                catch { q = b.ClosestPoint(probe); }
                float dx = q.x - hips.x, dz = q.z - hips.z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>The game's own skip (1.0.0.3 and later): a vehicle's far colliders don't count. 0.9.6.5 has no such type.</summary>
        private static bool VehicleFar(Collider c)
        {
            if (vehicleBroken) return false;
            try { return VehicleFarGame(c); }
            catch (Exception e) { vehicleBroken = true; if (!GameCall.Missing(e)) Warn("vehicle", "the vehicle collider check: " + e.Message); return false; }
        }

        private static Vector3? HipsOf(object controller)
        {
            if (hipsBroken) return null;
            try { return HipsGame(controller); }
            catch (Exception e) { if (GameCall.Missing(e)) hipsBroken = true; Warn("hips", "the player's position: " + e.Message); return null; }
        }

        private static object InteractorOf(object controller)
        {
            if (controller == null || interactorBroken) return null;
            try { return InteractorGame(controller); }
            catch (Exception e) { if (GameCall.Missing(e)) interactorBroken = true; Warn("interactor", "a player's interactor: " + e.Message); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Component AddComponentGame(GameObject target, ModInteractable h)
        {
            var c = target.AddComponent<InteractComponent>();
            c.Handle = h;
            c.onInteract += GameDelegate.Of<GameActionPlayer>((Action<PlayerController>)c.Used);
            return c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<string> OtherInteractablesGame(GameObject target, Component ours)
        {
            var types = new List<string>();
            foreach (var a in GameList.ComponentsInParent<IActionEnterExitInteract>(target, true))
                if (!ReferenceEquals(a, ours) && !(a is InteractComponent) && !types.Contains(a.GetType().Name)) types.Add(a.GetType().Name);
            return types;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ForgetGame(object interactor, Component ours, bool showing)
        {
            var it = (PlayerControllerInteractor)interactor;
            if (!it) return;
            bool held = ReferenceEquals(GameCast.Real(nearbyField.GetValue(it)), ours);
            if (held) { nearbyField.SetValue(it, null); scanTimeField.SetValue(it, 0f); }
            if (held || showing) it.HideInteractNotification(it);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AllowedGame(object interactor) => ((PlayerControllerInteractor)interactor).IsAllowedToActionInteract();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ControllerOfInteractorGame(object interactor)
        {
            var pc = ((PlayerControllerInteractor)interactor).GetComponent<PlayerController>();
            return pc ? pc : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3? HipsGame(object controller)
        {
            var pc = (PlayerController)controller;
            if (!pc) return null;
            var t = pc.GetPlayerTransform();
            return t ? t.position : (Vector3?)null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object InteractorGame(object controller)
        {
            var pc = controller as PlayerController;
            if (!pc) return null;
            var it = pc.GetPlayerControllerInteractor();
            return it ? it : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool VehicleFarGame(Collider c)
        {
            var v = c.GetComponentInParent<VehicleSceneCollidersPerformance>();
            return v && !v.IsEnabledNear();
        }

        private static void Warn(string key, string msg) => ModdingToolkitPlugin.LogSource?.LogOnce("interact:" + key, "[interact] " + msg);
    }
}
