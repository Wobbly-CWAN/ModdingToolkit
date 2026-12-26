// 0.7.0: bind's fixes (--only binds): nothing runs under a menu, and bind says what else uses the key. A real key press
// stays untested: PressBind is what Tick does once it has detected one.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator BindChecks070b()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("binds 0.7.0: a local player", false); yield break; }
            var pc = (PlayerController)me.GameController;
            var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
            var path = KitProbe.BindsPath();
            var file0 = File.Exists(path) ? File.ReadAllBytes(path) : null;
            const string Saved = "Controller buttons aren't really supported";
            ConfigDefinition setting = null;
            Hook410();
            Commands410();
            try
            {
                var o = Cmd049("bind ctrl+K stest.echo x");
                Check("binds 0.7.0: ctrl+K is saved, with nothing else on it", BindLines410().Contains("bind ctrl+K stest.echo x") && !o.Contains("is also used by"), o);

                int n = _rans410.Count;
                KitProbe.PressBind("ctrl+K");
                Check("binds 0.7.0: with nothing open a press runs the line once", One410(n) != null, (_rans410.Count - n) + " ran");

                ModMenu.Open(me);
                yield return WaitFor(() => ModMenu.IsOpen(me), 8f);
                yield return Frames(3);
                n = _rans410.Count;
                KitProbe.PressBind("ctrl+K");
                Check("binds 0.7.0: under the mods menu a press runs nothing", ModMenu.IsOpen(me) && _rans410.Count == n, $"open {ModMenu.IsOpen(me)}, {_rans410.Count - n} ran");
                ModMenu.Close(me);
                yield return WaitFor(() => !ModMenu.IsOpen(me), 4f);
                yield return Frames(3);
                n = _rans410.Count;
                KitProbe.PressBind("ctrl+K");
                Check("binds 0.7.0: after the mods menu a press runs once", One410(n) != null, (_rans410.Count - n) + " ran");

                pm.TogglePauseMenu(pc);
                yield return WaitFor(() => pm.IsShowing(), 3f);
                yield return Frames(3);
                n = _rans410.Count;
                KitProbe.PressBind("ctrl+K");
                Check("binds 0.7.0: under the pause menu a press runs nothing", pm.IsShowing() && _rans410.Count == n, $"showing {pm.IsShowing()}, {_rans410.Count - n} ran");
                pm.TogglePauseMenu(pc);
                yield return WaitFor(() => !pm.IsShowing(), 3f);
                yield return Frames(3);
                n = _rans410.Count;
                KitProbe.PressBind("ctrl+K");
                Check("binds 0.7.0: after the pause menu a press runs once", One410(n) != null, (_rans410.Count - n) + " ran");

                var fly = ModFlyCamera.Start(this, me);
                try
                {
                    yield return Frames(3);
                    n = _rans410.Count;
                    KitProbe.PressBind("ctrl+K");
                    Check("binds 0.7.0: while flying a press runs nothing", fly.Active && _rans410.Count == n, $"flying {fly.Active} {fly.Error}, {_rans410.Count - n} ran");
                }
                finally { fly.Stop(); }
                yield return Frames(3);
                n = _rans410.Count;
                KitProbe.PressBind("ctrl+K");
                Check("binds 0.7.0: after flying a press runs once", One410(n) != null, (_rans410.Count - n) + " ran");

                o = Cmd049("bind Tab x");
                Check("binds 0.7.0: Tab is saved, and the game's use of it is said", BindLines410().Contains("bind Tab x") && o.Contains("is also used by the game"), o);

                var entry = Config.Bind("Binds test", "Key", new KeyboardShortcut(KeyCode.F14), "For the binds section; removed after it.");
                setting = entry.Definition;
                o = Cmd049("bind F14 x");
                Check("binds 0.7.0: a mod's setting on the key is named", o.Contains("is also used by Toolkit SelfTest (Binds test.Key)"), o);

                Refused049("binds 0.7.0: LeftShift alone is refused", "bind LeftShift x", "can't be bound on its own");
                Check("binds 0.7.0: LeftShift isn't in the file", !BindLines410().Any(l => l.StartsWith("bind LeftShift ", StringComparison.Ordinal)), string.Join(" / ", BindLines410()));

                o = Cmd049("bind JoystickButton5 x");
                Check("binds 0.7.0: a controller button is saved, with the note", BindLines410().Contains("bind JoystickButton5 x") && o.Contains(Saved), o);
            }
            finally
            {
                if (ModMenu.IsOpen(me)) ModMenu.Close(me);
                if (pm && pm.IsShowing()) pm.TogglePauseMenu(pc);
                foreach (var key in new[] { "ctrl+K", "Tab", "F14", "LeftShift", "JoystickButton5" })
                    if (BindLines410().Any(l => l.StartsWith("bind " + key + " ", StringComparison.Ordinal))) Cmd049("unbind " + key);
                if (setting != null) Config.Remove(setting);
                if (file0 != null) File.WriteAllBytes(path, file0);
                else if (File.Exists(path)) File.Delete(path);
            }
            yield return Frames(3);
        }
    }
}
