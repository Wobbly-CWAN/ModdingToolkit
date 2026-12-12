# Changelog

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
