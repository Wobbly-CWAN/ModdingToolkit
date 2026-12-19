using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;

namespace ModdingToolkit
{
    /// <summary>
    /// Named, all-or-nothing groups of Harmony patches, so a game update that breaks one part of a mod switches off only that
    /// part. A group whose setup throws (a renamed method, a missing type, a transpiler that no longer matches) removes every
    /// patch it made and stays off; the mod reads <see cref="PatchGroup.Active"/> and keeps working without it. Off groups
    /// show up on the mod's settings pages, the debug screen and the console's <c>mods</c> command with no code in the mod.
    /// </summary>
    public static class ModPatches
    {
        private static readonly Dictionary<PluginBase, List<PatchGroup>> ByMod = new Dictionary<PluginBase, List<PatchGroup>>();

        /// <summary>
        /// Runs <paramref name="apply"/> with a new group whose Harmony instance is "&lt;mod GUID&gt;.&lt;name&gt;". Patch with
        /// <see cref="PatchGroup.Harmony"/> and look members up with <see cref="PatchGroup.Method(Type, string, Type[])"/> and
        /// friends, which throw a clear error when the member is gone. If anything throws, the group's patches (and its
        /// <see cref="PatchGroup.Optional"/> children's) are removed and the group is off. If another mod's patches already use
        /// that Harmony id, the group is off without running. Throws <see cref="ArgumentException"/> only for a missing name or one
        /// this mod already used (any case); otherwise never throws.
        /// </summary>
        public static PatchGroup Group(PluginBase mod, string name, Action<PatchGroup> apply)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("a patch group needs a name", nameof(name));
            var id = mod.Info.Metadata.GUID + "." + IdPart(name);
            var clash = IdClash(mod, id, out bool sameMod);
            if (clash != null && sameMod) throw new ArgumentException($"patch group '{name}': {clash}; give each group its own name", nameof(name));
            if (clash != null) return PatchGroup.Refused(mod, name, null, id, clash);
            var g = new PatchGroup(mod, name, null, new Harmony(id));
            Register(g);
            g.Run(apply);
            return g;
        }

        /// <summary>The mod's patch groups, in the order they were made (its default group first, if it has one).</summary>
        public static IReadOnlyList<PatchGroup> Of(PluginBase mod)
        {
            lock (ByMod) return mod != null && ByMod.TryGetValue(mod, out var l) ? l.ToList() : new List<PatchGroup>();
        }

        /// <summary>The groups that are off, of every mod. For the toolkit's status displays.</summary>
        internal static List<PatchGroup> Failed()
        {
            lock (ByMod) return ByMod.Values.SelectMany(l => l).Where(g => !g.Active).ToList();
        }

        /// <summary>A group around an existing Harmony instance: ToolkitMod's default patches, which keep the GUID as their id.</summary>
        internal static PatchGroup Default(PluginBase mod, Harmony harmony, Action<Harmony> apply)
        {
            var g = new PatchGroup(mod, PatchGroup.DefaultName, null, harmony) { IsDefault = true };
            Register(g);
            g.Run(x => apply(x.Harmony));
            return g;
        }

        internal static void Register(PatchGroup g)
        {
            lock (ByMod)
            {
                if (!ByMod.TryGetValue(g.Mod, out var l)) ByMod[g.Mod] = l = new List<PatchGroup>();
                l.Add(g);
            }
        }

        /// <summary>A Harmony id part: lower case, spaces as dashes.</summary>
        internal static string IdPart(string name) => name.Trim().ToLowerInvariant().Replace(' ', '-').Replace('.', '-');

        // Two groups on one Harmony id would share patches: one failing would remove the other's while it still reads on. Checks
        // every mod's groups (default ids are GUIDs), the loaded plugins' GUIDs, and ids that already patch something. A mod
        // loaded later whose GUID equals an existing group's id isn't caught: its default group keeps the GUID (PAE needs it).
        internal static string IdClash(PluginBase mod, string id, out bool sameMod)
        {
            sameMod = false;
            lock (ByMod)
                foreach (var kv in ByMod)
                    foreach (var g in kv.Value)
                        if (string.Equals(g.Harmony.Id, id, StringComparison.OrdinalIgnoreCase))
                        {
                            sameMod = kv.Key == mod;
                            return $"its Harmony id {id} is already {(sameMod ? "" : Callbacks.Name(kv.Key) + "'s ")}'{g.FullName}''s";
                        }
            try
            {
                foreach (var guid in PluginTable.Guids)
                    if (string.Equals(guid, id, StringComparison.OrdinalIgnoreCase)) return $"its Harmony id {id} is the mod {guid}'s own";
                if (Harmony.HasAnyPatches(id)) return $"its Harmony id {id} already has patches from elsewhere";
            }
            catch { }
            return null;
        }

        /// <summary>The line a settings page shows for a group that is off.</summary>
        internal static string OffText(PatchGroup g) =>
            g.IsDefault
                ? "This mod's changes to the game don't fit this game version, so it does nothing here."
                : g.Name + " isn't available on this game version.";
    }

    /// <summary>One named group of patches. See <see cref="ModPatches.Group"/>.</summary>
    public sealed class PatchGroup
    {
        internal const string DefaultName = "patches";

        private readonly List<PatchGroup> children = new List<PatchGroup>();
        private bool running, ran;

        /// <summary>ToolkitMod's automatic patches (<see cref="ToolkitMod.PatchesActive"/>).</summary>
        internal bool IsDefault;

        internal PatchGroup(PluginBase mod, string name, PatchGroup parent, Harmony harmony)
        { Mod = mod; Name = name; Parent = parent; Harmony = harmony; }

        /// <summary>The mod that made the group.</summary>
        public PluginBase Mod { get; }

        /// <summary>The group's name, as shown to players ("Teleport").</summary>
        public string Name { get; }

        /// <summary>The group an <see cref="Optional"/> child belongs to; null for a top-level group.</summary>
        public PatchGroup Parent { get; }

        /// <summary>The group's own Harmony instance. Patch with this one, so the group can remove exactly its patches.</summary>
        public Harmony Harmony { get; }

        /// <summary>True once setup finished without throwing, and while no parent failed. Read it before using what the group patches.</summary>
        public bool Active { get; private set; }

        /// <summary>Why the group is off ("MissingMethodException: ..."), or null while it's on.</summary>
        public string Error { get; private set; }

        /// <summary>The <see cref="Optional"/> children made during setup.</summary>
        public IReadOnlyList<PatchGroup> Children => children.ToList();

        /// <summary>
        /// A child group, set up right away with its own Harmony instance ("&lt;parent id&gt;.&lt;name&gt;"). If the child throws,
        /// only the child is off; the parent carries on. If the parent fails later, the child's patches go too. A name this group
        /// already used, or a Harmony id in use elsewhere, gives an off child that never runs (logged), not an exception that
        /// would take the parent down.
        /// </summary>
        public PatchGroup Optional(string name, Action<PatchGroup> apply)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("a patch group needs a name", nameof(name));
            var id = Harmony.Id + "." + ModPatches.IdPart(name);
            var clash = ModPatches.IdClash(Mod, id, out _);
            if (clash != null) return Refused(Mod, name, this, id, clash);
            var g = new PatchGroup(Mod, name, this, new Harmony(id));
            children.Add(g);
            ModPatches.Register(g);
            if (ran && !Active) { g.Error = "its group " + Name + " is off"; return g; }   // added after the parent failed
            g.Run(apply);
            return g;
        }

        /// <summary>The member, or a clear <see cref="MissingMemberException"/> naming <paramref name="what"/> if it's null.</summary>
        public T Need<T>(T member, string what) where T : class =>
            member ?? throw new MissingMemberException("not found on this game version: " + what);

        /// <summary>A loaded type by name ("Namespace.Type", or just "Type" for the game's global types), or a clear error.</summary>
        public Type Type(string typeName) => Need(GameTypes.ByName(typeName), "type " + typeName);

        /// <summary>
        /// A method declared on <paramref name="type"/> or a base type, any visibility. With <paramref name="args"/> it must match
        /// those parameter types exactly; with none given, the name must be unique. Throws a clear error when it's gone. On Game
        /// Pass the types are written as on Steam (typeof(Vector3?), typeof(Action&lt;T&gt;), typeof(Guid), typeof(T[]),
        /// typeof(object)) and matched to the interop's, as <see cref="ModInterop.Method"/> does.
        /// </summary>
        public MethodInfo Method(Type type, string name, params Type[] args) =>
            Need(args == null || args.Length == 0 ? AccessTools.Method(type, name) : GameMethodMatch.ForPatch(type, name, args), Describe(type, name, args));

        /// <summary>
        /// Patches <paramref name="original"/> with this group's Harmony instance, after <see cref="Check"/>. Use it in place of
        /// Harmony.Patch inside the group's setup: on Game Pass a target whose native code other methods share then throws, so
        /// the group is off with a clear reason instead of patching thousands of methods. Returns what Harmony.Patch returns.
        /// </summary>
        public MethodInfo Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod finalizer = null)
        {
            Check(original);
            return Harmony.Patch(original, prefix: prefix, postfix: postfix, finalizer: finalizer);
        }

        /// <summary>
        /// Game Pass: throws <see cref="NotSupportedException"/> (so a group in setup is off) when patching
        /// <paramref name="original"/> would also patch other methods, because IL2CPP shares its native code with them: every
        /// empty method shares one `ret`, and many one-line getters and setters share theirs. Patch a caller, or a method with
        /// its own code, instead. Steam: never throws for that. Both: <see cref="ArgumentNullException"/> for null. Returns
        /// <paramref name="original"/>.
        /// </summary>
        public MethodBase Check(MethodBase original)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            var why = GameCode.Refuse(original);
            if (why != null) throw new NotSupportedException(why);
            return original;
        }

        /// <summary>As <see cref="Method(Type, string, Type[])"/>, finding the type by name first.</summary>
        public MethodInfo Method(string typeName, string name, params Type[] args) => Method(Type(typeName), name, args);

        /// <summary>A method that takes no parameters (where <see cref="Method(Type, string, Type[])"/> with none means "any").</summary>
        public MethodInfo MethodNoArgs(Type type, string name) => Need(AccessTools.Method(type, name, System.Type.EmptyTypes), type.Name + "." + name + "()");

        /// <summary>
        /// A field declared on <paramref name="type"/> or a base type, any visibility, or a clear error. On Game Pass a game
        /// type's fields are interop properties: this returns the property of that name as a FieldInfo (GetValue, SetValue).
        /// </summary>
        public FieldInfo Field(Type type, string name) => Need(GameMembers.Field(type, name), type.Name + "." + name);

        /// <summary>A property getter or setter's owner, any visibility, or a clear error.</summary>
        public PropertyInfo Property(Type type, string name) => Need(AccessTools.Property(type, name), type.Name + "." + name);

        private static string Describe(Type type, string name, Type[] args) =>
            (type == null ? "?" : type.Name) + "." + name + (args == null || args.Length == 0 ? "" : "(" + string.Join(", ", args.Select(a => a?.Name ?? "?")) + ")");

        internal void Run(Action<PatchGroup> apply)
        {
            if (running) throw new InvalidOperationException("patch group " + Name + " is already running");
            running = true;
            try
            {
                apply?.Invoke(this);
                Active = true;
                Error = null;
                GameCode.Audit(this);   // Game Pass: logs patches made outside Patch on shared native code; the group stays on
            }
            catch (Exception e)
            {
                Fail(Describe(e), e);
            }
            finally { running = false; ran = true; }
        }

        private void Fail(string reason, Exception cause = null)
        {
            Active = false;
            Error = reason;
            foreach (var c in children) { if (c.Active) c.Fail("its group " + Name + " is off"); }
            // One method at a time, with this group's id: UnpatchSelf stops at the first method whose rebuild throws (another
            // mod's transpiler, say), which would leave the rest of the group running.
            var left = new List<string>();
            List<MethodBase> patched;
            try { patched = Harmony.GetPatchedMethods().ToList(); }
            catch (Exception e) { patched = new List<MethodBase>(); left.Add("(listing them failed: " + e.Message + ")"); }
            foreach (var m in patched)
            {
                try { Harmony.Unpatch(m, HarmonyPatchType.All, Harmony.Id); }
                catch (Exception e) { left.Add((m.DeclaringType?.Name ?? "?") + "." + m.Name + " (" + e.GetType().Name + ": " + e.Message + ")"); }
            }
            var log = ModdingToolkitPlugin.LogSource;
            log?.LogError($"[{Callbacks.Name(Mod)}] {FullName} is off on this game version ({reason}); the rest of the mod keeps working.");
            if (left.Count > 0) log?.LogError($"[{Callbacks.Name(Mod)}] {FullName}: these patches couldn't be removed and still run: {string.Join("; ", left)}");
            if (cause != null) log?.LogInfo($"[{Callbacks.Name(Mod)}] {FullName}: why: {cause}");
            DebugFeature.ShowPatchStatus();
        }

        internal string FullName => Parent == null ? Name : Parent.FullName + " > " + Name;

        private static int refusedCount;

        /// <summary>A group refused before it ran: off, not listed, on a Harmony id of its own so patching with it anyway clashes with nothing.</summary>
        internal static PatchGroup Refused(PluginBase mod, string name, PatchGroup parent, string id, string clash)
        {
            var g = new PatchGroup(mod, name, parent, new Harmony(id + ".refused-" + ++refusedCount)) { ran = true, Error = clash };
            ModdingToolkitPlugin.LogSource?.LogError($"[{Callbacks.Name(mod)}] patch group {g.FullName} is off: {clash}. Give it another name.");
            return g;
        }

        private static string Describe(Exception e)
        {
            // HarmonyX wraps the real cause (a missing member, a JIT failure) in its own exceptions.
            var inner = e;
            while ((inner is TargetInvocationException || inner is HarmonyException || inner.GetType().Name == "HarmonyException") && inner.InnerException != null) inner = inner.InnerException;
            return inner.GetType().Name + ": " + inner.Message;
        }

        /// <inheritdoc/>
        public override string ToString() => FullName + (Active ? " (on)" : " (off: " + Error + ")");
    }
}
