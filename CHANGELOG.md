# Changelog

## 0.1.0

- Initial release: `ModdingToolkitPlugin` (startup banner), `ToolkitMod`, `GameInfo`, `[TestedGameVersions]`.
- Keeps BepInEx's manager GameObject alive in Wobbly Life. The game destroys it during startup, which stopped `Start`/`Update` for every plugin (ConfigurationManager's F1 included). The toolkit hides it the way BepInEx's `HideManagerGameObject` setting does, so nobody has to edit `BepInEx.cfg`.
- Tested in game on 1.2.0.0 (build e212af2372d), "Play Crossplay" (EOS build).
