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

        /// <summary>Applies some of your Harmony patches as one named group: if one fails, the group is removed and the rest of your mod keeps working.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>, once for each feature. <paramref name="apply"/> runs right away with the new <see cref="PatchGroup"/>.
        /// Look members up with <see cref="PatchGroup.Method(Type, string, Type[])"/> and friends, which throw a clear error when the member is gone,
        /// and patch with <see cref="PatchGroup.Patch"/>.
        /// </para>
        /// <para>
        /// If anything in <paramref name="apply"/> throws, the patches of the group and of its <see cref="PatchGroup.Optional"/> children are removed,
        /// <see cref="PatchGroup.Active"/> is false and <see cref="PatchGroup.Error"/> says why. The mod's settings pages and the console's <c>mods</c> command show the group as off.
        /// The group is also off, without running, if other patches already use its Harmony id, "&lt;mod GUID&gt;.&lt;name&gt;".
        /// Patches change only the PC they run on.
        /// </para>
        /// <para>
        /// <see cref="ToolkitMod"/> also applies classes marked <c>[HarmonyPatch]</c> by itself. To apply those only inside a group,
        /// return false from <c>AutoPatch</c>.
        /// </para>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="name">The feature's name, shown to players, such as "Teleport". Each group of your mod needs its own.</param>
        /// <param name="apply">Makes the group's patches. Null gives a group that is on and patches nothing.</param>
        /// <returns>The group, on or off. Never null.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="mod"/> is null.</exception>
        /// <exception cref="System.ArgumentException">The name is null or empty, or this mod already has a group with it (letter case is ignored).</exception>
        /// <example><code>
        /// // Counter.Count is a static method of yours.
        /// var interact = ModPatches.Group(this, "Interact counter", g =&gt;
        /// {
        ///     var enter = g.Method(typeof(ActionInteract), "RequestEnter");
        ///     g.Patch(enter, postfix: new HarmonyMethod(typeof(Counter), nameof(Counter.Count)));
        /// });
        /// if (!interact.Active) Logger.LogWarning(interact.Error);
        /// </code></example>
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

        /// <summary>Returns <paramref name="member"/>, or throws a clear error when it is null.</summary>
        /// <remarks>Use it in a group's setup around your own lookups, so that a member a game update removed turns the group off with a readable reason.</remarks>
        /// <param name="member">The result of your lookup.</param>
        /// <param name="what">What you looked for. It appears in the error.</param>
        /// <returns><paramref name="member"/>.</returns>
        /// <exception cref="System.MissingMemberException"><paramref name="member"/> is null.</exception>
        /// <example><code>
        /// ModPatches.Group(this, "Deaths", g =&gt;
        /// {
        ///     var kill = g.Need(AccessTools.Method(typeof(PlayerCharacter), "Kill"), "PlayerCharacter.Kill");
        ///     Logger.LogInfo(kill.Name);
        /// });
        /// </code></example>
        public T Need<T>(T member, string what) where T : class =>
            member ?? throw new MissingMemberException("not found on this game version: " + what);

        /// <summary>A loaded type by name ("Namespace.Type", or just "Type" for the game's global types), or a clear error.</summary>
        public Type Type(string typeName) => Need(GameTypes.ByName(typeName), "type " + typeName);

        /// <summary>Finds a method, public or not, on a type or its base types, and throws a clear error when it is gone.</summary>
        /// <remarks>
        /// <para>
        /// Use it in a group's setup to get the target of a patch.
        /// On Game Pass, write the parameter types as on Steam (<c>typeof(Vector3?)</c>, <c>typeof(Action&lt;T&gt;)</c>, <c>typeof(Guid)</c>,
        /// <c>typeof(T[])</c>, <c>typeof(object)</c>); they are matched to the Game Pass ones, as <see cref="ModInterop.Method"/> does.
        /// </para>
        /// </remarks>
        /// <param name="type">The type that has the method.</param>
        /// <param name="name">The method's name.</param>
        /// <param name="args">
        /// The parameter types, to pick one overload. Give none when there is only one method of that name. With none given and several methods,
        /// you get the one without parameters, and an error when there is no such one.
        /// </param>
        /// <returns>The method.</returns>
        /// <exception cref="System.MissingMemberException">No method matches.</exception>
        /// <exception cref="System.Reflection.AmbiguousMatchException">No types were given and the name fits several methods.</exception>
        /// <example><code>
        /// ModPatches.Group(this, "Interact", g =&gt;
        /// {
        ///     var enter = g.Method(typeof(ActionInteract), "RequestEnter", typeof(PlayerController));
        ///     Logger.LogInfo(enter.Name);
        /// });
        /// </code></example>
        public MethodInfo Method(Type type, string name, params Type[] args) =>
            Need(args == null || args.Length == 0 ? AccessTools.Method(type, name) : GameMethodMatch.ForPatch(type, name, args), Describe(type, name, args));

        /// <summary>Adds a prefix, postfix or finalizer to a method, as part of this group.</summary>
        /// <remarks>
        /// <para>
        /// Use it instead of <c>Harmony.Patch</c> in the group's setup. It calls <see cref="Check"/> first: on Game Pass, a method that shares its
        /// compiled code with other methods can't be patched on its own, and the group goes off with that reason instead.
        /// Steam has no such limit.
        /// </para>
        /// <para>For a transpiler use <see cref="Harmony"/>. Transpilers can't change the game's methods on Game Pass.</para>
        /// </remarks>
        /// <param name="original">The method to patch, for example from <see cref="Method(Type, string, Type[])"/>.</param>
        /// <param name="prefix">Runs before the method. Null for none.</param>
        /// <param name="postfix">Runs after the method. Null for none.</param>
        /// <param name="finalizer">Runs after the method, also when it threw. Null for none.</param>
        /// <returns>What <c>Harmony.Patch</c> returns: the new method.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="original"/> is null.</exception>
        /// <exception cref="System.NotSupportedException">Game Pass: patching it would also patch other methods.</exception>
        /// <example><code>
        /// // Counter.Count is a static method of yours.
        /// ModPatches.Group(this, "Interact counter", g =&gt; g.Patch(
        ///     g.Method(typeof(ActionInteract), "RequestEnter"),
        ///     postfix: new HarmonyMethod(typeof(Counter), nameof(Counter.Count))));
        /// </code></example>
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

        /// <summary>Like <see cref="Method(Type, string, Type[])"/>, finding the type by its name first.</summary>
        /// <remarks>Use it when your mod has no reference to the type at build time.</remarks>
        /// <param name="typeName">"Namespace.Type", or only "Type" for the game's types without a namespace.</param>
        /// <param name="name">The method's name.</param>
        /// <param name="args">The parameter types, to pick one overload, or none.</param>
        /// <returns>The method.</returns>
        /// <exception cref="System.MissingMemberException">The type or the method isn't found.</exception>
        /// <exception cref="System.Reflection.AmbiguousMatchException">No types were given and the name fits several methods.</exception>
        /// <example><code>
        /// ModPatches.Group(this, "Interact", g =&gt; Logger.LogInfo(g.Method("ActionInteract", "RequestEnter").Name));
        /// </code></example>
        public MethodInfo Method(string typeName, string name, params Type[] args) => Method(Type(typeName), name, args);

        /// <summary>Finds the method of that name that takes no parameters.</summary>
        /// <remarks>
        /// Use it when a type has overloads and you want the one without parameters: <see cref="Method(Type, string, Type[])"/> with no types
        /// also accepts a single method that does take parameters.
        /// </remarks>
        /// <param name="type">The type that has the method, or a type derived from it.</param>
        /// <param name="name">The method's name.</param>
        /// <returns>The method.</returns>
        /// <exception cref="System.MissingMemberException">There is none without parameters.</exception>
        /// <example><code>
        /// // The game has two of these; the other one takes the data to send.
        /// ModPatches.Group(this, "Saved data", g =&gt;
        ///     Logger.LogInfo(g.MethodNoArgs(typeof(PlayerController), "ClientSendPersistentData").Name));
        /// </code></example>
        public MethodInfo MethodNoArgs(Type type, string name) => Need(AccessTools.Method(type, name, System.Type.EmptyTypes), type.Name + "." + name + "()");

        /// <summary>
        /// A field declared on <paramref name="type"/> or a base type, any visibility, or a clear error. On Game Pass a game
        /// type's fields are interop properties: this returns the property of that name as a FieldInfo (GetValue, SetValue).
        /// </summary>
        public FieldInfo Field(Type type, string name) => Need(GameMembers.Field(type, name), type.Name + "." + name);

        /// <summary>Finds a property, public or not, on a type or its base types, and throws a clear error when it is gone.</summary>
        /// <remarks>
        /// To patch a property, pass <c>GetGetMethod(true)</c> or <c>GetSetMethod(true)</c> of the result to <see cref="Patch"/>.
        /// On Game Pass the fields of game types are properties too; see <see cref="Field"/>.
        /// </remarks>
        /// <param name="type">The type that has the property.</param>
        /// <param name="name">The property's name.</param>
        /// <returns>The property.</returns>
        /// <exception cref="System.MissingMemberException">The property isn't found.</exception>
        /// <example><code>
        /// ModPatches.Group(this, "Presents", g =&gt;
        /// {
        ///     var getter = g.Property(typeof(WizardPresent), "PresentAdjustedPosition").GetGetMethod(true);
        ///     Logger.LogInfo(getter.Name);
        /// });
        /// </code></example>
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
