# Changelog

## 0.3.0

Shared building blocks for mods that need menus, settings or multiplayer. Everything below is new; the 0.1/0.2 API (`ToolkitMod`, `GameInfo`, `[TestedGameVersions]`) is unchanged, so mods built against it keep working.

- **Mods tab** on the game's Options screen, from the main menu (a new "Mods" button) and from the pause menu. `ModSettings.AddPage` builds a page from toggles, choices and sliders on your `ConfigEntry`s; `ModSettings.AddConfig` builds one from your BepInEx config. Edits are written on Apply only; Cancel and Default work as on the game's own tabs.
- **In-game mods menu**, one per local player, on the game's own Sandbox menu screen, in free-roam worlds. Opens with R3 on a controller or Tab on the keyboard (the game's SandboxMenu action, which only arcade uses), F2, or a "Mods" button in the pause menu. `ModMenu.Add` gives your mod a page of buttons, toggles, choices, steppers, text and sub-pages, built for the player who opened it.
- **Per-world settings**: `WorldConfig.For(mod).Bind(...)`, stored in the save slot's folder (`GameSaves/SaveSlot_N/Mods/<GUID>.cfg`), so each world keeps its own values.
- **Network facade**: `Net.IsAuthority`, `IsOffline`, `IsOnlineClient`, `InSession`, `LocalPlayers`, `Players`, and `ModPlayer` handles (`IsPrimary`, `CanChangeHostRules`, and `NetworkId`, which every machine in the session sees the same, so mods use it to name a player in channel messages). `[ModNetwork(NetworkSide.Host)]` declares which machines a mod must be on.
- **Mod channel**: `Net.Channel(mod)` sends byte payloads between the host and modded clients over one custom message id (227). The host says hello to each player who joins; only players whose game answered get channel traffic.
- **Debug screen** on F3: game, session and world info, and one panel per local player (position, chunk, ground height, speed, vehicle, map marker, what the camera looks at). F3+C copies a `tp x y z` line. `DebugScreen.AddSection` / `AddPlayerSection` add your own lines.
- **Console commands** on F6, in the game's own in-game console, which release builds ship but never wire up; the toolkit does. `ModConsole.Add` registers a command; arguments are parsed with the invariant culture, and `tp 10,10,10` works as well as `tp 10 10 10`. Built-in: `pos`, `mods`, `scene`, `slot`, `net`, `debug`. Typing in the console doesn't move your character.
- Each feature starts on its own. On a game build that lacks something a feature needs, that feature logs one line and stays off; the rest work.

## 0.2.0

- Separate saves for CWAN modded copies. When the game folder has `CWAN/instance.json`, saves, settings and the game's own save backups go to `LocalLow/RubberBandGames/Wobbly Life/CWAN/<copy id>/Save/`. That's outside the folder Steam Cloud syncs, and the Steam game's saves are never read or written. One Harmony postfix on `SaveGameManager.GetPersistentSavePath`, the single method every save path goes through. If the copy's saves can't be redirected, the toolkit quits the game before it loads any save.
- `GameInfo.InstanceId`: the copy's id, or null outside a CWAN copy.
- A small "Modded" label in the bottom-left corner of the main menu, with the copy's folder name in a CWAN copy. Drawn with IMGUI; the menu is found at runtime by the game type name `UIMainMenu`, so nothing game-specific is compiled in. The `Display` / `ShowModdedLabel` setting turns it off.
- The catalog entry covers every game build CWAN offers (0.9 to 1.2), so copies of older builds can install it too.
- Tested on Linux under Proton, both executables, from a copy outside the Steam library: the game read and wrote only the copy's saves, and the Steam saves' hashes didn't change.

## 0.1.0

- Initial release: `ModdingToolkitPlugin` (startup banner), `ToolkitMod`, `GameInfo`, `[TestedGameVersions]`.
- Keeps BepInEx's manager GameObject alive in Wobbly Life. The game destroys it during startup, which stopped `Start`/`Update` for every plugin (ConfigurationManager's F1 included). The toolkit hides it the way BepInEx's `HideManagerGameObject` setting does, so nobody has to edit `BepInEx.cfg`.
- Tested in game on 1.2.0.0 (build e212af2372d), "Play Crossplay" (EOS build).
