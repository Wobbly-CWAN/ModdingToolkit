# ModdingToolkit

Base layer for Wobbly Life mods built on BepInEx 5 (Mono). It gives mods a common base class, game version info, a startup banner that lists what is loaded, and shared menus, settings, a debug screen, console commands and multiplayer helpers. Licensed LGPL-3.0.

Package: `WobblyCWAN.ModdingToolkit` on nuget.org. Mod: `ModdingToolkit` in the CWAN catalog.

## What you get

- `ToolkitMod`: abstract base class (derives `BaseUnityPlugin`). Setup happens in the constructor, so your own `Awake` is safe. It gives you `Log`, `BindConfig`, an automatic Harmony `PatchAll` on your assembly (override `AutoPatch` or `ApplyPatches` to change that), and the hooks `OnModLoaded()` and `OnSceneLoaded(scene, mode)`.
- `GameInfo`: four-part `Version`, `BuildHash`, `Flavour` (Steam or EOS), `IsHost`, and `InstanceId` (the CWAN copy's id, or null).
- Separate saves for CWAN copies. In a modded instance made by CWAN, the game saves to `LocalLow/RubberBandGames/Wobbly Life/CWAN/<instance id>/Save/` instead of `.../Save/`, so it never touches the Steam game's saves, and Steam Cloud doesn't sync them. The id comes from the instance's `CWAN/instance.json`. A game folder without that file saves where it always did. If the redirect can't be applied in an instance, the toolkit quits the game before any save loads.
- Separate saves on Game Pass. The modded game keeps its saves as local files in `LocalLow/RubberBandGames/Wobbly Life/CWAN/<id>/Save/`, with the id from `CWAN/instance.json`; an install without CWAN uses `CWAN/GamePass/Save/`. It never opens, changes or deletes the Xbox cloud saves. It starts with no worlds, and the Xbox worlds stay in the unmodded game. The label there is just "Modded". If the toolkit can't keep the saves apart, a message box says so and the game closes before loading any save.
- A small "Modded" label in the bottom-left corner of the main menu, so a modded game is easy to tell from the Steam one. In a CWAN copy it adds the copy's folder name, e.g. "Modded · Wobbly Life (modded)". Turn it off with `ShowModdedLabel` under `Display` in `BepInEx/config/cwan.moddingtoolkit.cfg` or in ConfigurationManager (F1).
- `[TestedGameVersions("1.2.0.0")]`: one to four version parts per entry. A warning is logged when the running game matches none.
- Menus, settings and multiplayer helpers (0.3.0), described below.
- Interactable objects with the game's interact key, prompt and an outline (0.4.2), described below.
- Icons on the map and minimap (0.4.3), described below.
- No public or protected member exposes a game type, so you can use the toolkit without referencing the game DLLs. The two hooks that hand you a game object (`ModPlayer.GameController`, `MenuPage.GamePage`) type it as `object`.

## Depending on it

```xml
<PackageReference Include="WobblyCWAN.ModdingToolkit" Version="0.3.0" />
```

The package pulls in `BepInEx.Core` and `UnityEngine.Modules` for you. Both come from the BepInEx feed, so your project needs a `NuGet.Config` with it and package source mapping:

```xml
<packageSources>
  <clear />
  <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  <add key="bepinex" value="https://nuget.bepinex.dev/v3/index.json" />
</packageSources>
<packageSourceMapping>
  <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  <packageSource key="bepinex">
    <package pattern="BepInEx.*" />
    <package pattern="UnityEngine.Modules" />
  </packageSource>
</packageSourceMapping>
```

Then:

```csharp
[BepInPlugin("you.mymod", "My Mod", "1.0.0")]
[BepInDependency("cwan.moddingtoolkit")]
[TestedGameVersions("1.2.0.0")]
public class MyMod : ToolkitMod
{
    void Awake() { Log.LogInfo("hello"); }   // fine, setup already ran in the constructor
    protected override void OnModLoaded() { }
}
```

Two BepInEx constraints apply because the base class lives in another DLL:

1. The DLL file name must equal the assembly name (`ModdingToolkit.dll`).
2. `[BepInPlugin]` and `[BepInDependency]` go on your concrete class, not on a base class.

## Menus, settings and multiplayer

```csharp
[BepInPlugin("you.mymod", "My Mod", "1.0.0")]
[BepInDependency("cwan.moddingtoolkit")]
[ModNetwork(NetworkSide.Host)]          // Local | Host | Everyone: which machines need the mod
public class MyMod : ToolkitMod
{
    ConfigEntry<bool> showHint;
    WorldSetting<bool> fast;
    ModChannel channel;

    void Awake()
    {
        // Settings for this PC: Mods window, "All worlds" tab (main menu > Mods, or pause > Mods)
        showHint = BindConfig("Display", "ShowHint", true, "Show the hint");
        ModSettings.AddPage(this, "My Mod", page =>
        {
            page.Header("Display");                      // section title; the controller skips it
            page.Toggle("Show the hint", showHint);
            page.Note("Applies the next time the island loads.");   // wrapping paragraph
        });

        // Settings for this world, stored in its save slot: "This world" tab (pause > Mods, player 1 on the host)
        var world = WorldConfig.For(this);
        world.UseActivation();   // "Active in this world", off until turned on
        // or, if switching on has a lasting effect, ask first (Apply shows Turn on / Cancel; the console needs "confirm"):
        // world.UseActivation("Cheats on in this world", "Turning this on switches achievements off here for good.");
        fast = world.Bind("Rules", "Fast", false, "Fast mode in this world");
        // With limits, which the console's config command enforces:
        // height = world.Bind("Limits", "Height", 495f, "Ceiling height", new AcceptableValueRange<float>(495f, 5000f));
        ModSettings.AddWorldPage(this, "My Mod", page => page.Toggle("Fast mode", fast));

        // In-game mods menu (R3 / Tab / F2), built for the player who opened it; listed only where the mod is active
        ModMenu.Add(this, "My Mod", menu =>
        {
            menu.Toggle("Fast mode", () => fast.Value, v => fast.Value = v, readOnly: !menu.Player.CanChangeHostRules);
            menu.Button("Say hi", () => Log.LogInfo("hi from " + menu.Player.Name));
        });

        ModConsole.Add(this, "fast", "fast on|off", call => fast.Value = call.Args.Count > 0 && call.Args[0] == "on");
        DebugScreen.AddSection(this, "My Mod", () => new[] { "fast: " + fast.Value });

        channel = Net.Channel(this);
        channel.Received += (peer, data) => Log.LogInfo($"{data.Length} bytes from {peer}");
    }
}
```

- `Net.IsAuthority` is true on the host and offline. That's where game rules are decided; clients ask the host over a channel. `ModPlayer.CanChangeHostRules` is true only for the first local player on that machine.
- Channels only carry traffic to machines whose toolkit answered the host's hello. Offline, nothing is sent; handle local players directly. Payloads are at most 1000 bytes.
- Per-world values are read from the save on the host. Modded clients get the host's values from the toolkit (`IsLoaded` turns true when they arrive) and can't change them.
- Achievements: a mod that changes progress calls `Achievements.SwitchOffInThisWorld(this, "Cheats Menu was used")` on the host. That world never earns Steam achievements again, even if the mod is turned off, and its save slot is copied to `CWAN-backups/SaveSlot_N-<time>` first. Modded clients follow the host's mark. Read `Achievements.OffInThisWorld`, `OffReason` and `Changed` for your UI, and `Achievements.Available` (false when the game's code changed and achievements can't be blocked) to warn players. Mods that don't call it leave achievements alone.
- Cheats: each world has one cheats switch, `ModCheats.On` (with `Changed`), set by the console's `cheats on` and `cheats off`. A cheat mod calls `world.UseCheatsSwitch()` instead of `UseActivation`, and its activation follows the switch.
- Game modes: a mode can take control of a world. See [Game modes](#game-modes).
- Permissions: `ModPermissions.Can(player, "moddingtoolkit.money")` answers `Yes`, `No` with a reason, or `Unknown` while the host hasn't said (a `ModPermission` with a `ModPermissionState`); `ModPermissions.Changed` says when to ask again. A mod adds house rules on the host with `ModPermissions.AddPolicy(this, ask => ModVerdict.Abstain)`: it gets a `ModPermissionAsk` (player, capability, `ModAudience`, targets) and returns `Abstain`, `Allow` or `ModVerdict.Deny(reason)`.
- Money: `player.Money` reads it; `player.AddMoney(this, -500, done)` and `player.SetMoney(this, 500, done)` change it for this PC's own players, and `done` gets a `ModMoneyResult` with a `ModMoneyStatus`. The console's `money` command does the same.
- Gifts: `player.ExchangeMoney(this, set, amount, done)` changes any player's money from the host. A gift to another PC's player waits for her to accept it on her own screen (accepting switches achievements off in her own world); taking money needs no answer, and a player without a new enough toolkit can't be given money. The money doesn't come from anyone: the actor's balance and the host's don't change. It adds, takes or sets this player's balance as the host allows. `done` gets a `ModMoneyResult` with a `ModMoneyOutcome`.
- A change that lands in this machine's own save (an unlock on an online client, say) calls `Achievements.SwitchOffInMyWorld(this, reason)` instead. On the host or offline it's `SwitchOffInThisWorld`. On an online client it marks the player's own world, the save slot they picked before joining: the slot is backed up the first time, the mark is written into its files, and it takes effect the next time that machine loads the world itself (the host's mark still decides for the session). It returns false, and logs why, when it can't mark, for example in a slot that has never been saved.
- Saves: `ModSaves.SaveNow(this, ok => ...)` asks the game to save now and calls back once, on the main thread: true once the game has written this machine's world, false if it didn't within 30 s. When the game skips the save (a loading screen, the last save still finishing, or less than 10 s since the last one on game 0.9 and 1.0), the toolkit asks again. `ModSaves.BackupMyWorld(this, reason)` copies this machine's save slot to `CWAN-backups/SaveSlot_N-<time>` and returns the folder, or null. Save first if the backup should include the latest changes:

  ```csharp
  ModSaves.SaveNow(this, saved =>
  {
      if (!saved || ModSaves.BackupMyWorld(this, "before unlocking") == null) return;   // stop before changing anything
      if (Net.IsOnlineClient && !Achievements.SwitchOffInMyWorld(this, "My Mod unlocked items")) return;
      // ... change the world, then ModSaves.SaveNow(this, null) to write it
  });
  ```

  Each save adds one of the game's own save backups (it keeps 20), so don't call `SaveNow` in a loop.
- Menu and settings labels are plain text (no localization).
- Default keys: R3 / Tab and F2 for the mods menu, F3 for the debug screen, F6 for the console. Change them on the toolkit's own page under Mods, or in `BepInEx/config/cwan.moddingtoolkit.cfg`.
- The console's `config` command reads and changes every mod's settings with no code in the mod: `config` lists mods, `config <mod>` lists its settings, `config <mod> <Section.Key> [value]` reads or writes one. Per-world settings: player 1 on the host only; switching a mod on or a `ConfirmChanges` setting needs `confirm` at the end.
- Console lines: words split at spaces; put quotes around text with spaces (`config "My Mod" Rules.Name "Big Bob"`). A trailing `p2` to `p4` runs a command as that split-screen player, and `confirm` answers a command that asked first.
- Commands on the host: a `ModCommand` with `Runs = ModCommandRuns.OnHost` can be typed on a modded client. The host runs it as that player under its own permissions, and the answer comes back to the client's console. `ModConsole.Ran` on the host tells what was run, by whom and with what result.
- Binds: `bind ctrl+f5 money +100` runs a line when the key is pressed, `bind ctrl+f5` shows it, `unbind ctrl+f5` removes it and `binds` lists them. They're saved in `BepInEx/config/ModdingToolkit/binds.txt`. A key does nothing while the keyboard's player has the mods menu or a toolkit window open, a prompt, the on-screen keyboard, the pause menu, Options or the Mods window up, is typing, or flies a `ModFlyCamera` (0.7.0); the game's own shop, wardrobe and map screens aren't covered. `bind` says when the game or a mod's key setting already uses the key (both happen; a mod that reads a key without a setting isn't seen) and doesn't take Ctrl, Shift or Alt alone.
- **A copy of one of the game's buttons:** `ModUI.CloneButton(this, source, "Make this my home", OnClick)` gives the game's look and sounds with your label and a click event of its own (the game's handlers and translators aren't copied). `ModUIPlacement.NextToSource` (the default) puts it after the source in a layout group or a row, making room in a row that has no layout group (in a column with none, below the lowest button), and links the arrow keys in after the source; `Manual` leaves it where the source is for you to place. The `ModUIButton` handle has `Button`, `Label`, `Visible`, `Error` and `Dispose`, which puts the neighbours back. It goes with the game's screen. A label is in capitals if the source's was.

### Game modes

`ModGameMode` says who is in control: free roam, or a game mode. It's held in memory only, so nothing in a save or a settings file changes, and a crash leaves nothing to repair.

- **Reading it:** `Running`, `Current` (the mode's `Name`, `Pack`, `Mode`, the mod in control and what it leaves on) and `Changed`.
- **A mod with a per-world file** calls `file.StepBackInGameModes("disasters")`. Its `ActiveHere` is then false during a mode, and everything that follows `ActiveHere` stops by itself.
- **A mod without one** asks `ModGameMode.Allows("vehicle-handling")` where it acts, and listens to `Changed`. Save nothing because of the answer, and don't write your own setting. `WhyOff(feature)` is the sentence for players.
- **Feature names** used so far: `disasters`, `vehicle-handling` and `building` (Build Mode and Map Editor). Use your own name for your own feature, such as `super-jump`: 1 to 32 characters of `A-Z a-z 0-9 _ . : -`.
- **`CarriesOn(this)`** says your mod knows about modes and changes nothing in them.
- **Taking control** is for the mod that runs the game mode, on the host: `var hold = ModGameMode.Begin(this, new ModGameModeOptions { Name = "Race", LeaveOn = new[] { "disasters" } }, out var whyNot)`. `hold.Change` goes on to the next mode without free roam in between, `hold.Dispose` lets go. A world unload ends it too. Only one mod has control at a time. `ModGameMode.Available` is false when no mode can ever take control in this game, as against a `Begin` that is refused for now.
- **Cheats** are off during a mode: a capability that needs cheats is refused, and `ActiveHere` is false for files that call `UseCheatsSwitch`. `ModCheats.On` still says what the world allows (true on the host, false on joined PCs), and `player.AddMoney` from a mod still works: for something a player does, ask `ModPermissions.Can` or `ActiveHere`. So `player:has_permission("moddingtoolkit.money")` in a script answers false during a mode. A capability with `needsCheats: false`, such as moderation, is not affected.
- **Online:** the host's state goes to joined PCs, so `Running`, `Current` and `Changed` work there too and their mods step back by themselves. `OwnerName` there is the name of the installed mod, or its GUID. A joined PC with ModdingToolkit 0.8.0 or older is told that cheats are off for as long as the mode runs, and its message doesn't name the mode. Players without mods play as usual.
- **A window that closes for a mode** can keep what was being typed: `window.KeepTyped()` takes the text as Enter does.

### A clock and text on screen

`ModHud` shows one display per player at the top of their view: a clock that counts by itself, a text, and a smaller line below. It's made for game modes, where a time has to stay in sight.

```csharp
if (ModHud.CanShow(player) == ModHudReach.Yes)
    ModHud.Show(this, player, new ModHudCard { Text = "Harbour sprint", Details = "Checkpoint 3 of 8", SecondsLeft = 125 });
...
ModHud.Clear(this, player);
```

- **Card:** `Text` (up to 200 characters, needed), `Details` (up to 80) and either `SecondsLeft` or `SecondsPassed`, or neither. Calling it again with the same text and the seconds that are left (or passed) at that moment changes nothing, so a loop may call it. A fixed number of seconds starts the clock again at each call.
- **Who sees it:** the host can show it to any player, a joined PC only to its own. Each PC counts the clock itself, so nothing is sent every second.
- **`CanShow`:** `Yes`, `No` or `NotYet` (just joined, ask again in a second). No means no toolkit there, one without this display, or a PC that doesn't answer. Ask before the first `Show` and again while it's up, and tell those players another way, for example with `ModNotify.Banner`. The card comes back by itself when that PC answers again; call `Clear` if it shouldn't.
- **It goes away** with `Clear`, a world change, the end of the session or the player leaving. The clock stays at 0:00 and does nothing else by itself.
- A PC that stops answering is noticed about 10 seconds after the next change of the card, also when the card changes all the time.

### The Tab menu

The mods menu (R3 / Tab / F2) opens on a list of entries, one per `ModMenu.Add`. A mod can add several, each with its own title and icon. Pages draw rows like the game's Options screen: an optional icon at the left, the label, and a value at the right for on/off, choices and numbers.

```csharp
ModMenu.Add(this, "My Mod", ModIcon.FromResource(typeof(MyMod).Assembly, "MyMod.icon.png"), menu =>
{
    menu.Info("Rules for this world. Only the host changes them.");   // the text area above the rows
    menu.AddHeader("Travel");
    var go = menu.AddButton("Go to space", () => Travel());
    go.Help = "Starts the game's own trip, with everyone's vote.";      // shown under the rows while the row is selected
    go.Confirm = "Everyone goes. Continue?";                           // asks Yes / Cancel first
    go.Enabled = canTravel;                                            // false: greyed, still selectable, its help still shows
    menu.AddToggle("Fast mode", () => fast.Value, v => fast.Value = v);
    menu.AddChoice("Weather", new[] { "Sun", "Rain", "Snow" }, () => weather, i => weather = i);
    menu.AddStepper("Speed", () => speed, v => speed = v, 0.5f, 0.5f, 3f, "0.0", "x");
    menu.AddNote("A paragraph that wraps, between rows.");
    menu.AddSubMenu("More", sub => sub.AddButton("Reset", Reset));
});
ModMenu.AddGamePage(this, "Spawn props", player => MakeSpawnerMenu(player));   // returns one of the game's own menus (a SandboxMenuBase)
```

- Every `Add…` returns a `MenuRow` handle: `Label`, `Value`, `Icon`, `Help`, `Badge` (a small tag such as "NEW", with `BadgeColor`), `Enabled`, `Confirm` and `Focus()`. Setting one redraws that row at once. A handle belongs to one build of the page: after a rebuild, leaving the page or closing the menu, `Active` turns false and the handle does nothing.
- `Info(text)` lines and `Text` lines before the first row go to the text area at the top. When it's long, the right stick scrolls it from any row (Back included), and so do Page Up/Down and the mouse wheel over it. A `Text` line after a row is a note where it stands. `AddTextView(text, lines)` is a scrolling block of read-only text among the rows; the cursor stops on it, and with the cursor there the right stick and Page Up/Down scroll it instead of the text area.
- Toggles, choices and steppers are arrow rows. Left and right change the value (on a toggle, left is Off and right is On); A or Enter steps forward and wraps (a stepper goes back to its minimum after its maximum). `readOnly: true` rows are greyed and ignore changes, but the cursor still stops on them.
- `ModMenu.Refresh(player)` rebuilds the open page at the end of the frame, once however often it's called. Rows are reused and the cursor stays on the same row. Keep builds cheap: a build that takes over 5 ms is logged.
- Icons: `ModIcon.Game(name)` (a sprite the game has loaded, by name), `FromPng(bytes)`, `FromResource(assembly, name)`, `FromFile(assembly, relativePath)` (next to your DLL) and `FromSprite(sprite)`. One that can't load leaves its slot empty, logs once and says why in `Error`.
- Keyboard: the arrow keys move and change values, Enter selects, Esc goes back (at the root it closes), Page Up/Down scroll the text, and the Sandbox key (Tab, or whatever the player bound it to) or F2 closes. This holds on the game's own pages (`AddGamePage`) too. While the menu is on top it takes the keyboard, so Esc never opens the pause menu behind it. A prompt over the menu (a `Confirm`, a `ModNotify.Prompt`, the on-screen keyboard) gets the keys until it closes, and a `Refresh` asked meanwhile waits until the menu is on top again, so the row a `Confirm` is asking about still answers Yes. On a pad, Start closes the menu instead of pausing.
- `MenuPage.Button`, `Toggle`, `Choice`, `Stepper`, `Text`, `SubMenu` and `GamePage` from earlier versions still work and draw the same rows.
- 0.4.7 rows: `AddCheckbox`, `AddSlider` (writes once when let go, on its step), `AddInput` (with `MenuInputOptions`: `MaxLength`, `NumbersOnly`, `Placeholder`, `Validate`) and `AddList` (`MenuListItem`s with columns, badges, a checkbox, a sub-page; `onPick` runs on a press).
- A text field (`MenuInputOptions.KeepOnLeave`), or every text field of a window (`ModWindowOptions.KeepTypedText`), can keep valid typed text when the player moves to another field or page, uses another row or closes the window. Esc and B drop it, as does text `Validate` refuses. Off unless the mod asks for it.
- `ModMenu.Add` and `ModMenu.AddAction` can take `shown`: the entry is listed only while it answers true, asked per player when the menu opens, at `ModMenu.Refresh()` and about once a second while the list is on screen. An open page stays when its entry hides; Back leads to the list without it.

### Windows (0.4.7)

`ModUI.OpenWindow` opens a window in one local player's view, built from the same rows, with tabs if you give several. B or Esc goes back a page and closes at a tab's top page; LB/RB (Q/E, or a click) switch tabs.

```csharp
ModWindow panel = ModUI.OpenWindow(this, player, "Host tools", new[] {
        new ModWindowTab("Players", PlayersTab), new ModWindowTab("World", WorldTab) },
    done: w => Logger.LogInfo("closed: " + w.How),
    options: new ModWindowOptions { RefreshSeconds = 2f });          // or Placement = ModWindowPlacement.DockedRight

void WorldTab(MenuPage p)
{
    p.AddCheckbox("Lock time", () => locks.Time, v => locks.Time = v);
    p.AddSlider("Time", () => locks.Hour, v => locks.Hour = v, 0.25f, 0f, 23.75f, "0.00", " h");
    p.AddInput("Message", () => ann.Text, t => ann.Text = t, new MenuInputOptions { MaxLength = 120, Placeholder = "Your message" });
}
```

- `done` runs exactly once; `How` says why it closed. A window that can't open (no local player, not in a world) comes back with `Active` false and an `Error`; nothing throws.
- `panel.Refresh()` rebuilds at the end of the frame; `panel.Tab = 1` switches tabs; `panel.Close()` closes it.

### The custom multiplayer game (0.4.7)

`ModHostSetup.AddSection` puts your host settings in a "Custom Multiplayer Game" window on the main menu's World page, opened by a small "Custom Game" button under Host Online's options. The game's own Host button stays vanilla.

```csharp
ModHostSetup.AddSection(this, "Server rules", p =>
{
    p.AddSlider("Max players", () => maxPlayers.Value, v => maxPlayers.Value = (int)v, 1f, 2f, 16f, "0");   // a ConfigEntry
    p.AddCheckbox("Staff only in Space", () => staffSpace.Value, v => staffSpace.Value = v);
}, validate: () => maxPlayers.Value < 2 ? "At least 2 players." : null);
ModHostSetup.BeforeHost += ctx => { if (!Ready()) ctx.Cancel("Rules file missing."); };   // after the slot pick, before hosting

bool custom = ModHostSetup.IsCustomSession;   // apply your rules only then
```

Keep the settings in BepInEx `ConfigEntry`s, so the console's `config` command and an in-world window edit the same values.

### Typed messages

Sending `[type][payload]` and finding out what happened, instead of raw bytes that vanish when the other side can't take them:

```csharp
const byte Ask = 1, Answer = 2;
channel = Net.Channel(this);
channel.On(Ask, m =>
{
    var who = m.ReadOwnPlayer();          // on the host: the player, only if the sender's machine owns them
    if (who == null) return;
    m.Reply(Answer, w => w.Write(who.Name));
});
channel.On(Answer, m => Log.LogInfo("host says " + m.Reader.ReadString()));

var r = channel.ToHost(Ask, w => w.Write(player.NetworkId));
if (r == ModSendResult.NoToolkit) { /* a vanilla host: do the fallback */ }
```

- **Sends:** `ToHost`, `To(peer)`, `ToClients` (the host; returns how many machines it was queued to) and `ToPlayer(player)`, which reaches the machine that player is on and marks the message for them (`ModMessage.Target`, `TargetId`), since one machine can have two split-screen players.
- **`ModSendResult`** says what happened: `Failed` (the toolkit failed; it's logged; also an unset variable's value), `Queued` (accepted for a machine with the toolkit and the channel; not "delivered"), `RanHere` (it was for this machine), `NoSession`, `NotAuthority`, `NoToolkit` (a vanilla machine), `NotReadyYet` (their hello hasn't arrived), `NoChannel` (they don't have the mod), `PeerTooOld`, `TooLarge`, `QueueFull`, `NoPeer`, `Busy`. It may gain values.
- **A message for this machine** (the host's own `ToHost`, a local player's `ToPlayer`) runs its handler at once from the main thread, or by the next frame when sent from inside a handler or another thread, so handlers that answer each other can't recurse.
- **Sizes:** `MaxMessageSize` per channel, 1000 bytes to 1 MB (64 KB by default), checked when you send. Messages over 1000 bytes need ordered delivery on both machines (`PeerTooOld` otherwise); it ships switched off until it has been tested between two PCs.
- **Threads:** `write` runs at once on your thread (an exception from it reaches you, and nothing is sent); handlers run on the main thread. From another thread a send waits for the main thread, up to 5 s (`Busy` after that).
- `Received` still gets every message on the channel, with its own copy of the bytes. Use one style per channel.
- The format is `[type byte][BinaryWriter UTF-8 payload]`, which Cheats Menu's channel already uses.

## Game updates, worlds and players

A game update that renames what a mod patches shouldn't take the whole mod down, and mods shouldn't each read game scenes their own way. These live in the toolkit so a fix lands once.

```csharp
public class MyMod : ToolkitMod
{
    protected override bool AutoPatch => false;   // patch in named groups instead of one PatchAll
    static MyMod Instance;
    WorldConfigFile world;
    GameObject cloudPrefab;

    void Awake()
    {
        Instance = this;
        // All-or-nothing groups: if anything in one throws, its patches are removed and only that part is off.
        var teleport = ModPatches.Group(this, "Teleport", g =>
        {
            g.Harmony.Patch(g.Method("PlayerCharacter", "Teleport"), prefix: new HarmonyMethod(typeof(MyMod), nameof(Pre)));
            g.Optional("Vehicle teleport", v => v.Harmony.Patch(v.Method("PlayerVehicle", "Teleport"), postfix: /* ... */ null));
        });
        if (!teleport.Active) Log.LogWarning("no teleport here: " + teleport.Error);

        world = WorldConfig.For(this);
        world.UseActivation();
        world.ActiveHereChanged += on => { if (on) StartStorm(); };
        ModWorld.Loaded += kind => Log.LogInfo("in " + kind);
    }

    static void Pre(ref Vector3 pos)
    {
        try { /* change pos */ }
        catch (Exception e) { ModSafe.Report(Instance, "Teleport prefix", e); }   // a lambda can't capture a ref parameter
    }

    void StartStorm()
    {
        var storm = ModScope.Begin(world, "storm");   // ends on unload, or when the mod stops being active here
        storm.Add(Instantiate(cloudPrefab));
        var old = RenderSettings.fogDensity; RenderSettings.fogDensity = 0.05f;
        storm.OnEnd(() => RenderSettings.fogDensity = old);
    }
}
```

- **Patch groups.** `ModPatches.Group(mod, name, g => ...)` gives each part of a mod its own Harmony instance (`<GUID>.<name>`). Look members up with `g.Method`, `g.Type`, `g.Field`, `g.Property` or `g.Need(x, "what")`, which throw a clear error when the game no longer has them. `g.Optional` makes a child whose failure leaves the parent on. A group that's off shows on the mod's settings pages ("Teleport isn't available on this game version"), in the debug screen and in the console's `mods` command, with no code in the mod.
- **The automatic `PatchAll`** (`AutoPatch`, on by default) is now one such group: if one patch fails, all of them are removed, so a mod never runs half-patched. `PatchesActive` tells the mod. It keeps the GUID as its Harmony id.
- **`ModSafe.Run` / `ModSafe.Get`** for patch bodies and per-frame code: never throws into the game, logs the first failure of each name with the exception. **`ModSafe.Report`** does the same from your own catch block, for prefixes with `ref` parameters. `Log.LogOnce(key, message)` and `ResetOnce(key)` for any log source.
- **`ModWorld`**: `Kind` (MainMenu, Island, Space, ArcadeLobby, Arcade, Other, or None while loading), `IsFreeRoam` (island or Space, interiors and missions included), `IsFreemode` (the game's free-play gamemode), `SaveSlot`, and the events `Loaded` (the world's scenes are in; for the island that includes its extra scenes, such as Docks and City) and `Unloading` (before the old world goes, also when the game quits; its handlers still see the old world's `Kind` and `ActiveHere`). A mod that must act on one scene as it loads still uses `OnSceneLoaded`.
- **`WorldConfigFile.ActiveHere`**: this world's settings are loaded, the mod is switched on in it, and the player is in free roam. `ActiveHereChanged` fires when that changes.
- **`ModScope`**: what a mod added for one purpose, undone together, newest first, on `End()`, on unload, or (begun with a `WorldConfigFile`) when the mod stops being active here.
- **Players and peers**: `Net.PlayerFor(controller)` from a game `PlayerController` in a patch, `Net.PlayerById(networkId)`, `ModPlayer.Peer`, `ModPlayer.HasMod(guid)`, `ModPeer.HasMod(guid)` and `Net.HostHasMod(guid)`. Only the host knows which machine a remote player is on, so on a client `Peer` is null and `HasMod` false for every remote player; ask `Net.HostHasMod` about the host. They count ToolkitMods, and ModdingToolkit itself (on every machine that has it).
- **Player state:** `ModPlayer.Position` (the body, also while seated), `IsDead`, `IsKnockedOut`, `IsSeated`, `InWater` and `InCutscene`. `IsSeated` is any seat the game puts a player in: vehicles, but also beds, toilets, swings and rides. `IsDead` stays true from the death to the respawn, also after the game removes the dead character. Each is nullable, and null means this machine can't know: no character yet, a flag only the host keeps (`IsKnockedOut` on a client; `InCutscene` for another machine's player), a game version without it (`InCutscene` on 0.9.6.5), or a read off the main thread. Don't treat null as false.
- **Trips between worlds:** `ModWorld.Travel(player, WorldKind.Space)` starts the game's own trip, as the NPC by the rocket does: the job prompt first if needed, the player's Yes/No, everyone's vote, the cutscene, a save. It returns a `ModTravelResult` (`Started`, `RequirementsNotMet` with the game's own reason shown, `QuitJobFirst`, `WaitForEveryone`, `PromptOpen` when the player already has one of the game's prompts open, such as another player's travel vote, `NotNow`, `NoRoute`, `NotLocal`, `NotAvailable` before game 1.0, `Failed`). Unmet requirements are checked before the job prompt, so nobody quits a job for a trip they can't take. `ModWorld.CanTravel(player, to)` says whether such a trip exists here, with no side effects. It never loads a world directly: that would skip the vote and disconnect clients without astronaut training.
- **Per-world values the setting doesn't accept**, read from the world's file or received from the host (a hand edit, or a value written by another version of the mod), load as the default. They're never clamped, since a clamped value can mean the opposite (0 is "no limit" for some settings). The file keeps what it had. Values set by code are still clamped.

## Players: identity

`ModPlayer.PlatformId` and `Platform` name the machine a player is on, as its network connection carries it. The host knows every machine's; each machine knows its own players' (the account it signed in with). On an online client, other machines' players read null and `Unknown`. `Net.PlatformIdOf(connection)` answers before a player exists, for a check such as a ban at authentication. `Net.TryPlatformIdOf(connection, out id)` (0.7.0) also says whether the connection could be read: for a ban check, false means "couldn't check".

| Transport | `Platform` | Where the ID comes from | Can a modded client fake it? | Limits |
|---|---|---|---|---|
| Steam lobby (Steam exe) | `Steam` | Steam's lobby member list and P2P sender | Not without logging in to that account | A second account is a new ID: a ban stops an account, not a person |
| EOS (Crossplay exe, Game Pass) | `Epic` | the product user ID EOS issued at that client's login | Not without that account's login | A Steam player has one ID on the Steam exe and another on the Crossplay exe, so a ban on one doesn't carry over |
| Direct IP | `DirectIp` | the UDP source address | Yes, where the network lets forged source addresses through: nothing in the connection is secret | An address, not proof of anyone: a ban by IP is a speed bump. A household shares one, and it changes |
| any | (none) | `ReportedPlatform` | Yes, any value, any time | Display only |

The kinds' numbers and names and the ID text for a transport never change; anything learned later about the account comes as a new member. For ban lists, store `ModPlatformId.Key` and read it back with `ModPlatformId.TryParseKey`, or check typed text with `ModPlatformId.From`; compare keys without case. Keep IDs out of logs and screens (`ToString` hides them).

## Moving players

`ModPlayer.Teleport` and `Respawn` work on the host for any player, whether their PC has mods or not, and offline. An online client gets `NotAuthority`. A move asks the player out of their seat first (a vehicle exit at speed doesn't knock them out), loads the destination on the host, checks again, moves, and reports what the host then sees. A PC with this toolkit version also loads the new area at once instead of bit by bit.

It refuses, with a `Status` and a one-line `Reason`, for a player who is dead, has no character, is in a cutscene, can't leave a locked seat, or (respawns) is held by a job or mission or sleeping. The cutscene flag is reported by the player's own PC, so a modded one can hold it: one that lasts much longer than a cutscene is a reason to act, not to retry. Neither call checks `ModPermissions`, switches achievements off or tells the player; that's up to your mod.

```csharp
var spot = other.Position.Value + new Vector3(2f, 0f, 0f);
player.Teleport(this, spot, done: r =>   // name done: when you leave the rotation out
{
    if (r.Status != ModMoveStatus.Done) Log.LogInfo(r.Reason);
});
```

`ModPlayer.Yaw` is the way a body faces, on every machine, for placing one player in front of another.

## Physics claims

`ModPhysics.Claim(this, body, "tornado")` (or a `ModPlayer`) says "I'm holding this". `IsClaimed` answers for any mod, so a vehicle camera or a balance helper can leave a held body alone. Claims are counted: dispose each one. A claim also ends when the body is destroyed, the world unloads, or (player claims) the player leaves or respawns; `Claimed` and `Released` tell. Claims are known on this PC only: a claim made on the host isn't seen on a guest.

Letting go of a vehicle, in one `FixedUpdate`: switch the game's state back first (`vehicle.SetVehicleEnabled(true)`), then `claim.Dispose()`; `Released` runs inside `Dispose`, so a reader starts from the state the game has just set. Through a scope, register one undo that lets go of everything your mod holds, in that order for each body. An undo per claim doesn't suit many short claims: the list keeps growing, and a give-back you registered earlier would run after the disposes, because scope undos run newest first.

```csharp
storm.OnEnd(() =>   // once, when the storm starts
{
    foreach (var h in holding)   // your own list of what you hold now
    {
        if (h.Vehicle != null) h.Vehicle.SetVehicleEnabled(true);   // first, for a vehicle you switched off
        h.Claim.Dispose();
    }
    holding.Clear();
});
```

## Vehicle pipeline

`ModVehiclePipeline` (0.6.0) lets several mods change how planes and helicopters move without patching the game over each
other. Raise your mod's minimum toolkit to 0.6.0 to use it. (A version check with the toolkit-typed code kept behind
`[MethodImpl(MethodImplOptions.NoInlining)]`, and no toolkit-typed fields in classes that load on older toolkits, is possible
too.) `Available(kind)` says whether the kind's hooks work on this game version. Main thread only.

```csharp
ModVehiclePipeline.On(this, "lift", ModVehicleKind.Plane, ModVehicleStage.ValuesBefore,
    (ref ModVehicleContext s) => s.Modify(ModVehicleValue.LiftSpeed, ModModifier.Times(0.7f)));
```

Stages, in the order they run for a driven plane (host, except Read):

| Stage | What it does |
|---|---|
| `Read` | Reads only, for every enabled vehicle, host or guest. The only helicopter stage in 0.6.0. |
| `HostControls` | Changes `s.Input`, which the game then uses for this step only. |
| `ValuesBefore` | `s.Modify(value, modifier)` changes a value the game reads, for this step only. |
| `OwnMovement` | One owner flies the plane: `s.SetVelocity`, `s.AddTorque`, `s.Speed`. |

Inside a stage, handlers run by `ModOrder` (`Before`/`After` another mod's GUID, then `Order`, then registration). Modifiers on
one value combine as `(game + adds) * times`; a `Set` replaces that (the later handler wins), and `AtLeast`/`AtMost` limit the
result (if they cross, the later handler wins). A handler that throws is skipped for that vehicle until it's boarded or enabled
again, and its modifiers for that step are dropped.

### Who flies

One mod owns plane flight: the one that loads first, unless the player picks another mod or "The normal game" under Mods >
Modding Toolkit > "Plane flight". `wants` is asked once a step for each driven plane; false lets the game fly that step.
Nobody flies a held plane (`ModVehicle.IsHeld`: claimed, or its controls are off). A mod outside the pipeline that patches the
plane's flight (released Vehicle Handling 1.0.x) makes the owner unknown (`IsOwnerUnknown`), and pipeline owners wait.
`s.Owner` is who flies this step; whether your mod holds the role is your hook's `Active && LostTo == null`.

Handing back: an owner that declines a step leaves its speed, and the game carries on from it. Anything else (held, a thrown
step, the hook disposed, the role moving) is a cut-off: the toolkit recomputes the game's speed from the measured motion.

### Pushes

`ModVehiclePipeline.Push(this, body, value, mode, lasting)` works on any body. On planes and helicopters:

- With a mod owner, lasting pushes are handed to its step once (`s.Pushes`) and the toolkit doesn't add them again. One-step
  pushes go on after its velocity.
- A lasting push carries a flown plane or helicopter along and is 95 % gone after about a second.
- On a plane the normal game flies, only the part along the nose lasts.
- Mods that patch the plane's flight themselves keep flying it, and lasting pushes are fed again after them on the axes they
  write.
- A helicopter's sideways part fades by the game's own, slower rule. A lasting push up raises where it hovers.
- Lasting pushes inside one second add up with no cap: a limit is the caller's.
- On a vehicle whose controls are off, or that has no driver, a push is a plain velocity change that nothing eases.

`ModPhysics.Since(body)` reports what nobody explained in the body's last step. Routed pushes show there as outside motion.

## Game fixes

The toolkit fixes three things in the game itself. Each is on by default, has its own setting on the toolkit's page and the `fixes` console command (`fixes vehiclecamera|epiccrash|friendsonly on|off`), and switches itself off, saying so in the log and on that row, when it no longer fits the game.

- **Vehicle camera:** at high frame rates it stops following, because the game counts a vehicle as standing when it moves less than 0.1 m in one frame. The fix decides from the speed instead (standing under 6 m/s, reversing as before).
- **Epic hosting crash:** when the connection to Epic drops while you host an online game (Crossplay or Game Pass), the game can close by itself.
- **Friends-only from the start:** a friends-only game is open to everyone for a moment when you start hosting. It does nothing when Friends Only isn't ticked.

## Cameras, graphics and time

For graphics mods and anything that changes how the world looks per player (fog, sky, tints, shakes). Split-screen is the hard part: up to four cameras, each with its own fog, ambient light and post-processing, and the game rewrites some of that for every camera, every frame.

```csharp
ModCameraHook fog;
ModVolume tint;

void Awake()
{
    // Each camera, each frame, after the game wrote its own fog and before the reflection probes render.
    fog = ModCameras.OnBeforeRender(this, "storm fog", cam =>
    {
        if (cam.InAmbientTrigger) return;   // indoors and in caves the game uses its own ambient light
        RenderSettings.fogEndDistance = 60f;
    });
    // Keep a quality knob through every apply (load, Options, remaps, a split-screen player joining or leaving).
    ModGraphics.QualityReset += () => QualitySettings.shadowDistance = 150f;
    // One volume per camera, seen by that camera only; pick its profile per camera.
    tint = ModPostFx.AddVolume(this, "storm tint", 2000f, cam => myStormProfile);
    ModTime.DayChanged += day => Log.LogInfo(day ? "morning" : "evening");
}

void NearTornado(ModPlayer p, float closeness)
{
    var cam = ModCameras.All.FirstOrDefault(c => p.Equals(c.Player));   // ModPlayer compares by NetworkId
    if (cam != null) tint.SetWeight(cam, closeness);
    p.ShakeCamera(0.5f, 0.2f * closeness);
}
```

- **`ModCameras`**:
  - `All` lists the gameplay cameras, one per local player, by `LocalPlayerId`.
  - `Count` is the game's count, which already includes a joining player.
  - `Added`, `Changed` and `Removed` fire as cameras come and go. A joining player's camera is added once the game has given it its real id. A join fires `ModGraphics.QualityReset`, `Applied`, then `Added`; a leave fires them in that order with `Removed`.
  - `OnBeforeRender` and `OnAfterRender` give per-camera hooks: before-hooks run lowest order first, after-hooks the reverse. A hook whose handler throws stops (logged once, `Error` says why), and so do your mod's other hooks with the same name. Give a before-hook and the after-hook that restores what it set the same name, so one never runs without the other. When the before-hook throws, its after-hooks run once more for that camera and then stop, so restore only what was saved that frame. Add and dispose hooks outside rendering (in `Update` or an event handler). Dispose a hook to stop it, or tie it to a `ModScope`.
  - The game rewrites fog end, fog colour, `ambientSkyColor`, the sun and moon and `QualitySettings.shadows` per camera. Anything else you set in `OnBeforeRender` (ambient mode, LOD bias, shadow distance, the skybox), restore in `OnAfterRender`.
  - `ModCamera.InAmbientTrigger` is true inside the game's ambient areas: tunnels, caves, the museum and the like.
- **`ModGraphics`**:
  - `Options` holds the player's quality level, anti-aliasing, shadows, render distance, HDR and reflections (`Reflections` is null on 0.9.6.5).
  - `QualityReset` fires right after the game resets the quality level, before its own settings handlers; `Applied` fires after them.
- **`ModPostFx.AddVolume`**: a global post-processing volume per camera, on that camera's layer, for cameras now and later. `Weight`, `SetWeight(camera, w)` (multiplied; cheap enough for every frame), `Priority`, `Enabled`, `For(camera)`. The game's own volume is priority 0. Give each camera its own profile if their values differ.
- **`ModTime`**: `TimeOfDay` (0 morning, 90 midday, 180 evening, 270 midnight), `IsDay`, `HasCycle`, `Sun`, `Moon` and `DayChanged`. Works on online clients too. `DayChanged` isn't raised while a world loads: read `IsDay` in `ModWorld.Loaded`, then follow `DayChanged`. An online client's clock catches up with the host's for a few seconds after joining, which can raise one event after `Loaded`.
- **`ModPlayer.ShakeCamera(seconds, strength, buildUp)`**: the game's own camera shake, lasting `seconds + buildUp` (it eases in and out over `buildUp`). On this PC's players anywhere; on remote players from the host.

## Interactable objects

`ModInteract` makes any object usable with the player's own interact key (by default F, or Y on an Xbox pad), with the game's own prompt, and outlines it for the player who would use it.

```csharp
ModInteractable handle;

void AddButton(GameObject button)
{
    handle = ModInteract.Add(this, "doorbell", button, player => Ring(player), new ModInteractOptions
    {
        CanUse = player => !ringing,         // asked by the game's scan, and again when the key is pressed
        Prompt = player => "Ring",           // null shows the game's own "Interact"
        PriorityRange = 0.6f,                // optional: up close it beats a car's seats, a step away it doesn't
    });
    if (handle.Error != null) Log.LogWarning(handle.Error);   // e.g. no collider the game's scan can see
}
```

- **The game does the rest.** Its scan finds the object within about a metre of the player's hips, through any enabled collider at or under it (a trigger is fine), shows the prompt with that player's key, routes split-screen players, and stays quiet in menus, free cam, vehicles and while dead. The nearest interactable wins, measured to its transform. Not from a seat: while seated, the key leaves the seat.
- **`onUse` runs on this PC**, for the local player who pressed the key. Send what the rest of the session must see yourself.
- **`CanUse`** is asked about three times a second and again inside the use, so two quick presses never use something that said no in between. A handler that throws reads as false.
- **`PriorityRange`** (metres along the ground, from the hips to the object's colliders, counting colliders between knee and head height): within it the object beats every game interactable; beyond it, it isn't offered at all. It also sets the reach, past the game's 1 m if larger, so keep it to "standing at it" (about 0.6). Leave it null for the game's own pick.
- **The outline** shows exactly while the game shows the prompt for it, in that player's view only, on top of everything (the player's own body included). By default it looks like the game's selected buttons: a dark brown line, then a pale yellow band. `Highlight`, `HighlightColor` and `HighlightRimColor` (alpha 0 for no line) can be changed on the handle at any time. `ModInteract.HighlightAvailable` is false where it can't be drawn; interaction still works.
- **`IsTargetedBy(localPlayer)`**: the game shows the prompt for this object to that player right now.
- **`Error`** says why an object can't work, for example a target without a collider the scan sees (it skips the Audio, Ragdoll, OnlyRagdoll and Tunnel layers). The options are copied when it's added; colliders and renderers added to the object later are picked up within a second while it matters, and a collider added late clears that `Error`. Dispose the handle to remove it, or tie it to a `ModScope`; destroying the object ends it too.

## Map icons

`ModMap` puts a mod's icon on the game's full map and the minimap, for the local players you choose.

```csharp
ModMapIcon icon;

void OnWorldLoaded(WorldKind kind)                 // ModWorld.Loaded: icons end with their world
{
    if (!ModMap.HasMap) return;                    // the island and Space have a map
    icon = ModMap.Add(this, "treasure", spot, ModMap.GameSprite("present"), new ModMapIconOptions
    {
        Title = "Treasure",                        // shown when a player taps it on the full map
        Description = "Dig here",
    });
}

void PickedUp(ModPlayer player) => icon.Hide(player);   // gone for this player, still there for the others
```

- **One icon, both maps.** Only x and z place it. y only greys it on the minimap when the player is 15 m or more above or below, as the game does.
- **Who sees it:** every local player by default, split-screen players who join later included. `ShowTo` in the options starts with a list instead. `Show(player)`, `Hide(player)` and `IsShownTo(player)` change and read it per player.
- **Local only:** a remote player sees an icon only if their own machine adds it. `Show` and `Hide` return false for a remote player, and `ShowTo` ignores remote players. That stays so: if showing icons to remote players comes, it will be a separate option.
- **`Category`** follows the game's filters: `Gameplay` (the default) stays during jobs, while `Jobs`, `Shop` and `Mission` hide during a job as the game's own icons do. The tutorial hides every category.
- **Inside buildings:** while a player is inside a building, the game shows only that building's own icons. Put an icon for something indoors at the building's entrance.
- **`Follow`** keeps the icon on an object, such as a vehicle or an NPC. The icon hides while that object is switched off, and ends when it's destroyed. Setting `Position` moves the icon and stops following.
- **`ClampToMinimapEdge`** pins the icon to the minimap's edge when it's out of range, as the game does for the waypoint. It's off by default.
- **Sprites:** a mod's own `Sprite`, or `ModMap.GameSprite("present" | "waypoint" | "player")` for the game's own icons.
- **Lifetime:** icons end when the world unloads, so add them again after `ModWorld.Loaded`. An icon added during a loading screen appears once the new world's map is there. One added in a world with no map (the main menu, the arcade) never shows and ends with that world. Dispose the handle to remove it, or tie it to a `ModScope`. `Error` says why an add failed (no sprite, or an object to follow that's already destroyed).

### The map's own icons

`ModMap.Entries` lists every icon on the map: the game's own (shops, ATMs, jobs, missions, players…) and every mod's. `ModMap.AddFilter` hides icons from local players. It works on the minimap and the full map, where a hidden icon can't be tapped either.

```csharp
ModMapFilter filter;

void Awake()
{
    // hide every ATM, and houses for sale from players who switched them off
    filter = ModMap.AddFilter(this, "map clean-up", (entry, player) =>
        entry.Kind == ModMapIconKind.Atm ||
        (entry.Kind == ModMapIconKind.HouseForSale && !ShowHouses(player)));
}

void SettingChanged() => filter.Refresh();          // ask the rule again
```

- **What an entry tells:**
  - `Kind`: the toolkit's reading, such as `Shop`, `Atm`, `Job`, `Mission` or `Player`;
  - `GameId`: the game's own name, such as `Atm`, `Taxi_Job` or `HouseForSale`;
  - `Category` and `InCategory`, `Title` (in the game's language), `Position` and `Sprite`;
  - `ModIcon`: the handle, when a mod added the icon;
  - `Key`: stable across sessions for the island's placed icons on the same game version, good for saving a player's choice.
- **When the rule runs:** once per icon and local player, and again when an icon appears, changes category or sprite, a player joins, or you call `Refresh()`. Keep it quick and read-only.
- **Hiding wins:** the game re-sets icon visibility during jobs and missions, but a filtered icon stays hidden, and so does an icon any mod's filter hides. `GameShows(player)` tells what the game alone would show, and `IsFiltered(player)` whether a filter hides it.
- **Lifetime:** a filter lasts across worlds until you `Dispose` it. A rule that throws ends its filter (`Error`), and its icons come back.
- `EntryAdded` and `EntryRemoved` say when icons come and go.
- **Both maps at once:** a filter hides an icon on the minimap and the full map together; there's no minimap-only hide. The to-do list's "View on map" can still move the full map to a hidden mission's spot.

## Light columns and the race ring (`ModRaceMarkers`)

The game's own race markers, for any mod: a column of light (24 m wide, 26 m high) and a green ring (29 m across). Everybody sees them, vanilla players (without mods) too. Only the host can make them, in free roam or the empty world, at most 32 at once for all mods together. A column can be green, yellow, red, chequered or hidden, for everybody or for one player. This works for a player who joined, too.

```csharp
var column = ModRaceMarkers.Add(this, ModRaceMarkerKind.Column, place, out var why);
if (column == null) Logger.LogWarning(ModRaceMarkers.Words(why));
else
{
    column.SetLook(player, ModRaceMarkerLook.Yellow);
    scope.OnEnd(column.Remove);   // a ModScope: gone when your feature ends
}
```

No race starts and nobody bumps into them. A marker can't be moved: remove it and add another. Nothing tells you who goes through; check that yourself. Keep checkpoints at most 150 m apart with columns, 100 m with rings.

## Shaders

`ModAssets` (0.8.0) loads shaders that are built into your mod's DLL. Put the `.shader` and `.compute` files in a folder,
`Shaders/` here, and build them with the toolkit's script and the Unity 2022.3.62f2 editor (the free Personal licence is
enough):

    path/to/ModdingToolkit/tools/shaders/build-shaders.sh Shaders Shaders/Built

It writes `shaders.2022.3.bundle` and `sources.sha256`. Commit both; `--check` as a third argument tells whether the
sources changed since. Embed the bundle from your project file:

    <EmbeddedResource Include="Shaders/Built/*.bundle" LogicalName="%(Filename)%(Extension)" />

Then load by the name in the shader's first line, or a compute shader by its file name:

    var goo = ModAssets.LoadShader(this, "MyMod/Goo");
    if (goo == null) return;   // the log says why
    var material = new Material(goo);
    var flow = ModAssets.LoadComputeShader(this, "GooFlow");
    int kernel = flow != null ? flow.FindKernel("Step") : -1;

A bundle loads only on the Unity version that made it. The one above covers games 1.1 and 1.2 and Game Pass. Games
0.9.6.5 and 1.0.0.3 run Unity 2020.3: there you get null, unless you also ship `shaders.2020.3.bundle`, built with that
editor (`UNITY=<its path>`). A file named `shaders.bundle` is tried on every version, for shaders you know load anywhere.
Shaders are built for Direct3D 11, as the game's own are.

## Building this repo

```
dotnet build -c Release
dotnet pack -c Release
```

The project uses the `WobblyCWAN.Sdk` MSBuild SDK (named with its version on the csproj's first line), which brings BepInEx, Unity, the game references and `MyPluginInfo`. NuGet fetches it on the first build.

By default the game assemblies come from the `WobblyLife.GameLibs` package (compile-time only, never a dependency of the toolkit package). To reference a real install and publicize it at build time:

```
dotnet build -c Release -p:WobblyLifeDir="/path/to/Wobbly Life"
```

Copying the output into `BepInEx/plugins/ModdingToolkit/` of that install is a separate opt-in: add `-p:DeployToGame=true`.

`tools/make-gamelibs.sh <install> <outdir>` builds a stripped, publicized reference set from a local install if the GameLibs package is unavailable.

## Notes

- `GameInfo.IsHost` wraps `HawkNetworkManager.DefaultInstance.IsServer()`, the same check as `Net.IsAuthority`; new code should use `Net`. It returns false while the network manager does not exist yet and never creates it. Check `GameInfo.NetworkingAvailable` first if the difference matters.
- Mods built against the Steam assemblies are untested on the EOS build.
