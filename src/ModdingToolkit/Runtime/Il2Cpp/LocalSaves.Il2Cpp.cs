// Game Pass: modded saves are local files, never the Xbox cloud. Runtime/Mono/LocalSaves.Mono.cs has the same names (nothing
// to do on Steam).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Unity.IL2CPP.Hook;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// GameCoreSaveGameManager keeps its saves in Xbox cloud containers (XGameSave). Every save type it saves and loads is a
    /// class, so each of Save&lt;T&gt; and Load&lt;T&gt; has one native body shared by all of them; two native detours send
    /// those to the same class's SaveLocal&lt;T&gt; and LoadLocal&lt;T&gt;, which write plain files under GetFullSavePath() (the
    /// folder SaveIsolation redirects). DeleteDirectory deletes the local folder instead of the cloud container, and a prefix on
    /// GetOrCreateContainer, the only way to a container, refuses anything that slips through.
    /// </summary>
    internal static unsafe class LocalSaves
    {
        internal static bool Required => true;
        internal static bool Active { get; private set; }

        /// <summary>What GetUserPath() returns on Game Pass, for every account; used for the Graphics copy and the backups.</summary>
        internal const string UserFolder = "DEVELOPER";

        private const string NoteMarker = "CWAN-gp-note.txt";
        private const string Note = "Modded worlds are kept apart from your Xbox worlds. Your Xbox worlds are safe: they're there when you play without mods. Options start at their defaults here; display settings were copied.";
        private const int MaxBackups = 20;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SaveFn(IntPtr self, IntPtr file, IntPtr fileName, IntPtr path, byte bFriendly, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void LoadFn(IntPtr self, IntPtr onLoaded, IntPtr fileName, IntPtr path, byte bFriendly, byte bCreate, IntPtr method);

        // Kept for the process lifetime: native code calls these.
        private static SaveFn saveHook, saveOriginal;
        private static LoadFn loadHook, loadOriginal;
        private static INativeDetour saveDetour, loadDetour;
        private static IntPtr saveDef, loadDef, saveLocalDef, loadLocalDef;
        // The inflated MethodInfo* a call arrives with, to the local method's for the same T.
        private static readonly Dictionary<IntPtr, IntPtr> SaveRoute = new Dictionary<IntPtr, IntPtr>(), LoadRoute = new Dictionary<IntPtr, IntPtr>();
        private static readonly object Sync = new object();
        private static readonly HashSet<string> Warned = new HashSet<string>();
        private static string saveRoot;
        private static bool notePending, noteShown;
        private static int backingUp;

        private static readonly string[] KnownTypes =
        {
            "SaveOptionsData", "SaveInfoData", "SaveWobblyBlockedUsers", "SaveSlotInfoData", "SavePlayerPersistentData",
            "SavePlayerSettingsData", "SaveMissionData", "SaveStatsData", "SaveWorldData", "SaveGraphicsData",
            "SaveWobblyRewiredUserDataStore",
        };

        private static void Info(string s) => ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short("[saves] " + s));
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short("[saves] " + s));
        private static void Error(string s) => ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short("[saves] " + s));

        internal static string RefuseTarget(MethodBase m) => GameCode.Refuse(m);

        /// <summary>Installs the routing to files under <paramref name="root"/>. Null on success, else why not.</summary>
        internal static string Install(string root)
        {
            try { return InstallGame(root); }
            catch (Exception e) { return "the game's save code doesn't match: " + e.Message; }
        }

        // Every member of the game is touched from here, so one that's missing on another build fails Install cleanly.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string InstallGame(string root)
        {
            saveRoot = root;
            if (SaveGameManager.InstanceExists)
            {
                var gm = SaveGameManager.InstanceRaw.TryCast<GameCoreSaveGameManager>();
                if (gm != null && (gm.initializedSaveGames || gm.bLoaded))
                    return "the game had already opened its Xbox saves before the toolkit started";
            }

            var missing = Definition("Save", out saveDef) ?? Definition("Load", out loadDef)
                ?? Definition("SaveLocal", out saveLocalDef) ?? Definition("LoadLocal", out loadLocalDef);
            if (missing != null) return missing;

            IntPtr saveBody = IntPtr.Zero, loadBody = IntPtr.Zero;
            int resolved = 0;
            bool virtualLogged = false;
            foreach (var name in KnownTypes)
            {
                var type = GameTypes.ByName(name);
                if (type == null) { Warn("Game Pass: the save type " + name + " isn't in this game build"); continue; }
                var t = Il2CppType.From(type);
                IntPtr save = Inflate(saveDef, t), load = Inflate(loadDef, t);
                SaveRoute[save] = Inflate(saveLocalDef, t);
                LoadRoute[load] = Inflate(loadLocalDef, t);
                IntPtr sb = Marshal.ReadIntPtr(save), lb = Marshal.ReadIntPtr(load);   // Il2CppMethodInfo.methodPointer
                if (!virtualLogged && (Marshal.ReadIntPtr(save, IntPtr.Size) != sb || Marshal.ReadIntPtr(load, IntPtr.Size) != lb))
                {
                    virtualLogged = true;
                    Info($"Game Pass: {name}'s virtual method pointers differ from the method pointers (Save {Marshal.ReadIntPtr(save, IntPtr.Size):X} / {sb:X}, Load {Marshal.ReadIntPtr(load, IntPtr.Size):X} / {lb:X})");
                }
                if (resolved > 0 && (sb != saveBody || lb != loadBody)) return "Save<T>/Load<T> don't have one shared native body here";
                saveBody = sb; loadBody = lb;
                resolved++;
            }
            if (resolved == 0 || saveBody == IntPtr.Zero || loadBody == IntPtr.Zero || saveBody == loadBody)
                return "Save<T>/Load<T> don't have one shared native body here";

            foreach (var body in new[] { new KeyValuePair<string, IntPtr>("Save", saveBody), new KeyValuePair<string, IntPtr>("Load", loadBody) })
            {
                int sharers = GameCode.CodeSharers(body.Value);
                if (sharers > 1) return "Save<T>/Load<T> share native code with other methods";
                if (sharers == 0) Warn("Game Pass: " + body.Key + "<T>'s native code isn't in the address map; routing it anyway");
                else if (sharers < 0) Warn("Game Pass: the method map can't be read, so " + body.Key + "<T>'s native code wasn't checked for sharing");
            }

            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".gpsaves");
            var container = AccessTools.Method(typeof(GameCoreSaveGameManager), "GetOrCreateContainer");
            if (!Prefix(harmony, container, nameof(ContainerPrefix)))
                return "GameCoreSaveGameManager.GetOrCreateContainer can't be guarded: the game's Xbox save code has changed";
            var delete = AccessTools.Method(typeof(GameCoreSaveGameManager), "DeleteDirectory", new[] { typeof(string), typeof(Il2CppSystem.Action) });
            if (!Prefix(harmony, delete, nameof(DeletePrefix)))
                return "GameCoreSaveGameManager.DeleteDirectory can't be replaced: a world deleted in the modded game would delete the Xbox cloud world in the same slot";

            try
            {
                saveHook = SaveDetour;
                saveDetour = INativeDetour.CreateAndApply(saveBody, saveHook, out saveOriginal);
                loadHook = LoadDetour;
                loadDetour = INativeDetour.CreateAndApply(loadBody, loadHook, out loadOriginal);
            }
            catch (Exception e)
            {
                saveDetour?.Dispose();
                loadDetour?.Dispose();
                return "the native detours failed: " + e.Message;
            }

            CopyGraphics(root);
            NoteState(root);
            Active = true;
            try { SaveGameManager.onPostSave += (Action)BackupAfterSave; }
            catch (Exception e) { Warn("Game Pass: no rolling backups, the game's save event can't be followed: " + e.Message); }
            return null;
        }

        private static string Definition(string name, out IntPtr def)
        {
            def = IntPtr.Zero;
            var prefix = "NativeMethodInfoPtr_" + name + "_";
            // The interop class's own static fields, not game fields, so CWAN006 doesn't apply.
#pragma warning disable CWAN006
            var fields = typeof(GameCoreSaveGameManager).GetFields(BindingFlags.NonPublic | BindingFlags.Static)
                .Where(f => f.Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
#pragma warning restore CWAN006
            if (fields.Length == 1) def = (IntPtr)fields[0].GetValue(null);
            return def == IntPtr.Zero ? "GameCoreSaveGameManager." + name + "<T> isn't in this game build" : null;
        }

        // A generic method for one T, as the interop's MethodInfoStoreGeneric classes make it.
        private static IntPtr Inflate(IntPtr def, Il2CppSystem.Type t)
        {
            var m = new Il2CppSystem.Reflection.MethodInfo(IL2CPP.il2cpp_method_get_object(def, Il2CppClassPointerStore<GameCoreSaveGameManager>.NativeClassPtr));
            var g = m.MakeGenericMethod(new Il2CppReferenceArray<Il2CppSystem.Type>(new[] { t }));
            return IL2CPP.il2cpp_method_get_from_reflection(g.Pointer);
        }

        private static bool Prefix(Harmony harmony, MethodInfo target, string prefix)
        {
            if (target == null || GameCode.Refuse(target) != null) return false;
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(LocalSaves), prefix));
            var info = Harmony.GetPatchInfo(target);
            return info != null && info.Prefixes.Count > 0;
        }

        // ---- the guards ----

        private static bool Once(string key)
        {
            lock (Warned) return Warned.Add(key);
        }

        private static bool ContainerPrefix(string __0)
        {
            if (Once("container:" + __0))
                Error("!!! the game asked for the Xbox save container '" + __0 + "' while modded saves are local files; refused, nothing reaches the cloud");
            return false;
        }

        private static bool DeletePrefix(GameCoreSaveGameManager __instance, string __0, Il2CppSystem.Action __1)
        {
            try { Delete(__instance, __0); }
            catch (Exception e) { Error("deleting " + __0 + " failed: " + e); }
            try { __1?.Invoke(); }   // Steam calls onComplete synchronously too
            catch (Exception e) { Error("the game's callback after deleting " + __0 + " failed: " + e); }
            return false;
        }

        private static void Delete(GameCoreSaveGameManager game, string path)
        {
            var full = Path.GetFullPath(game.GetPersistentSavePath() + game.GetUserPath() + path);
            var root = Path.GetFullPath(SaveIsolation.SaveRoot);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.Length <= root.Length)
            {
                Error("the game asked to delete " + full + ", which isn't inside the modded save folder; nothing deleted");
                return;
            }
            if (!Directory.Exists(full)) return;
            var match = Regex.Match(path, "SaveSlot_(\\d+)");
            int slot = 0;
            if (match.Success && int.TryParse(match.Groups[1].Value, out slot)
                && SlotBackup.Make(slot, "saves", "the deleted world was backed up", "backing up the deleted world failed, so its folder was kept") == null)
                return;
            Directory.Delete(full, true);
            Info((slot > 0 ? "slot " + slot : path) + " deleted by the game: its local folder was removed");
        }

        // ---- the detours: inside native game code, so nothing may be thrown out, and the originals are never called ----

        private static void SaveDetour(IntPtr self, IntPtr file, IntPtr fileName, IntPtr path, byte bFriendly, IntPtr method)
        {
            try
            {
                var local = Route(SaveRoute, method, saveLocalDef);
                if (local == IntPtr.Zero) { Dropped("save", fileName); return; }   // dropped, never the cloud
                bool friendly = bFriendly != 0;
                IntPtr* args = stackalloc IntPtr[4];
                args[0] = file; args[1] = fileName; args[2] = path; args[3] = (IntPtr)(&friendly);
                IntPtr exc = IntPtr.Zero;
                IL2CPP.il2cpp_runtime_invoke(local, self, (void**)args, ref exc);
                if (exc != IntPtr.Zero) Threw("SaveLocal", fileName, exc);
            }
            catch (Exception e) { Failed("save", fileName, e); }
        }

        private static void LoadDetour(IntPtr self, IntPtr onLoaded, IntPtr fileName, IntPtr path, byte bFriendly, byte bCreate, IntPtr method)
        {
            try
            {
                var local = Route(LoadRoute, method, loadLocalDef);
                if (local == IntPtr.Zero) { Dropped("load", fileName); return; }
                bool friendly = bFriendly != 0, create = bCreate != 0;
                IntPtr* args = stackalloc IntPtr[5];
                args[0] = onLoaded; args[1] = fileName; args[2] = path; args[3] = (IntPtr)(&friendly); args[4] = (IntPtr)(&create);
                IntPtr exc = IntPtr.Zero;
                // No lock held here: LoadLocal's callbacks load again, through this detour.
                IL2CPP.il2cpp_runtime_invoke(local, self, (void**)args, ref exc);
                if (exc != IntPtr.Zero) Threw("LoadLocal", fileName, exc);
            }
            catch (Exception e) { Failed("load", fileName, e); }
        }

        private static IntPtr Route(Dictionary<IntPtr, IntPtr> route, IntPtr method, IntPtr localDef)
        {
            IntPtr local;
            lock (Sync) if (route.TryGetValue(method, out local)) return local;
            try
            {
                var a = new Il2CppSystem.Reflection.MethodInfo(IL2CPP.il2cpp_method_get_object(method, IntPtr.Zero)).GetGenericArguments();
                if (a.Length != 1) return IntPtr.Zero;
                local = Inflate(localDef, a[0]);
                lock (Sync) route[method] = local;
                if (Once("routed:" + a[0].Name)) Info("Game Pass: " + a[0].Name + " saves are routed to local files too");
                return local;
            }
            catch (Exception e)
            {
                if (Once("route:" + method)) Error("finding the local method for a save type failed: " + e.Message);
                return IntPtr.Zero;
            }
        }

        private static string Name(IntPtr fileName)
        {
            try { return IL2CPP.Il2CppStringToManaged(fileName) ?? "?"; }
            catch (Exception) { return "?"; }
        }

        private static void Dropped(string kind, IntPtr fileName)
        {
            var name = Name(fileName);
            if (Once("dropped " + kind + ":" + name))
                Error("!!! Game Pass: a " + kind + " of " + name + " couldn't be routed to the local files and was dropped (the Xbox cloud is never used)");
        }

        private static void Threw(string what, IntPtr fileName, IntPtr exc)
        {
            var name = Name(fileName);
            if (Once(what + ":" + name)) Error(what + " of " + name + " threw: " + new Il2CppSystem.Exception(exc).ToString());
        }

        private static void Failed(string kind, IntPtr fileName, Exception e)
        {
            var name = Name(fileName);
            if (Once("failed " + kind + ":" + name)) Error("the " + kind + " of " + name + " failed: " + e);
        }

        // ---- first start: the display settings and the one-time note ----

        private static void CopyGraphics(string root)
        {
            try
            {
                var src = Application.persistentDataPath + "/Save/" + UserFolder + "/Settings/Graphics.sav";
                var dst = root + UserFolder + "/Settings/Graphics.sav";
                if (!File.Exists(src) || File.Exists(dst)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst);
                Info("Game Pass: copied the unmodded game's display settings");
            }
            catch (Exception e) { Warn("Game Pass: copying the unmodded game's display settings failed: " + e.Message); }
        }

        private static void NoteState(string root)
        {
            try
            {
                saveRoot = root;
                notePending = !File.Exists(root + NoteMarker);
                if (!notePending) { Info("Game Pass: one-time note already shown in an earlier start"); return; }
                var saves = root + UserFolder + "/GameSaves";
                if (!Directory.Exists(saves) || !Directory.GetDirectories(saves, "SaveSlot_*").Any(d => File.Exists(Path.Combine(d, "SlotInfo.sav")))) return;
                notePending = false;
                WriteMarker();
                Info("Game Pass: one-time note skipped (the folder already has worlds)");
            }
            catch (Exception e) { Warn("Game Pass: checking for the one-time note failed: " + e.Message); }
        }

        private static void WriteMarker()
        {
            try { File.WriteAllText(saveRoot + NoteMarker, DateTime.Now.ToString("s")); }
            catch (Exception e) { Warn("Game Pass: the one-time note's marker couldn't be written: " + e.Message); }
        }

        /// <summary>The note for the main menu, for the whole session that first showed it; else null.</summary>
        internal static string NoteText => notePending || noteShown ? Note : null;

        /// <summary>The main menu became visible.</summary>
        internal static void MenuShown()
        {
            if (!notePending) return;
            notePending = false;
            noteShown = true;
            WriteMarker();
            Info("Game Pass: showed the one-time note about separate worlds");
        }

        // ---- rolling backups, as Steam's ComputerSaveGameManager keeps them ----

        // On the game's onPostSave. Never throws.
        private static void BackupAfterSave()
        {
            try
            {
                var src = SaveIsolation.SaveRoot + UserFolder + "/";
                if (!Directory.Exists(src) || Interlocked.CompareExchange(ref backingUp, 1, 0) != 0) return;
                var backups = SaveIsolation.SaveRoot + UserFolder + "_Backups/";
                Task.Run(() =>
                {
                    try { Backup(src, backups); }
                    catch (Exception e) { Error("the backup of the modded saves failed: " + e); }
                    finally { Interlocked.Exchange(ref backingUp, 0); }
                });
            }
            catch (Exception e)
            {
                Interlocked.Exchange(ref backingUp, 0);
                Error("the backup of the modded saves couldn't start: " + e);
            }
        }

        private static void Backup(string src, string backups)
        {
            Directory.CreateDirectory(backups);
            var now = DateTime.Now;
            var stem = backups + "Save_" + now.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture)
                + "_" + (long)now.TimeOfDay.TotalSeconds;
            if (File.Exists(stem + ".zip")) return;   // one a second at most
            try
            {
                CopyDir(src, stem);
                // Under a temporary name, so a half-written zip never looks like a backup.
                File.Delete(stem + ".partial");
                ZipFile.CreateFromDirectory(stem, stem + ".partial");
                File.Move(stem + ".partial", stem + ".zip");
            }
            finally
            {
                if (Directory.Exists(stem)) Directory.Delete(stem, true);
                File.Delete(stem + ".partial");
            }
            foreach (var old in new DirectoryInfo(backups).GetFiles("Save_*.zip").OrderByDescending(f => f.CreationTimeUtc).Skip(MaxBackups))
                old.Delete();
        }

        private static void CopyDir(string src, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dest, Path.GetFileName(d)));
        }

        // ---- the message box ----

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        // MB_OK | MB_ICONERROR | MB_SETFOREGROUND | MB_TOPMOST
        internal static void Tell(string text)
        {
            try { MessageBoxW(IntPtr.Zero, text, "Wobbly Life mods", 0x0u | 0x10u | 0x10000u | 0x40000u); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short("Could not show the message box: " + e.Message)); }
        }
    }
}
