# ModdingToolkit

Base layer for Wobbly Life mods built on BepInEx 5 (Mono). It gives mods a common base class, game version info and a startup banner that lists what is loaded. Licensed LGPL-3.0.

Package: `WobblyCWAN.ModdingToolkit` on nuget.org. Mod: `ModdingToolkit` in the CWAN catalog.

## What you get

- `ToolkitMod`: abstract base class (derives `BaseUnityPlugin`). Setup happens in the constructor, so your own `Awake` is safe. It gives you `Log`, `BindConfig`, an automatic Harmony `PatchAll` on your assembly (override `AutoPatch` or `ApplyPatches` to change that), and the hooks `OnModLoaded()` and `OnSceneLoaded(scene, mode)`.
- `GameInfo`: four-part `Version`, `BuildHash`, `Flavour` (Steam or EOS), `IsHost`, and `InstanceId` (the CWAN copy's id, or null).
- Separate saves for CWAN copies. In a modded copy made by CWAN, the game saves to `LocalLow/RubberBandGames/Wobbly Life/CWAN/<copy id>/Save/` instead of `.../Save/`, so the copy never touches the Steam game's saves, and Steam Cloud doesn't sync them. The id comes from the copy's `CWAN/instance.json`. A game folder without that file saves where it always did. If the redirect can't be applied in a copy, the toolkit quits the game before any save loads.
- A small "Modded" label in the bottom-left corner of the main menu, so a modded game is easy to tell from the Steam one. In a CWAN copy it adds the copy's folder name, e.g. "Modded · Wobbly Life (modded)". Turn it off with `ShowModdedLabel` under `Display` in `BepInEx/config/cwan.moddingtoolkit.cfg` or in ConfigurationManager (F1).
- `[TestedGameVersions("1.2.0.0")]`: one to four version parts per entry. A warning is logged when the running game matches none.
- No public or protected member exposes a game type, so you can use the toolkit without referencing the game DLLs.

## Depending on it

```xml
<PackageReference Include="WobblyCWAN.ModdingToolkit" Version="0.1.0" />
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

## Building this repo

```
dotnet build -c Release
dotnet pack -c Release
```

By default the game assemblies come from the `WobblyLife.GameLibs` package (compile-time only, never a dependency of the toolkit package). To reference a real install and publicize it at build time:

```
dotnet build -c Release -p:WobblyLifeDir="/path/to/Wobbly Life"
```

Copying the output into `BepInEx/plugins/ModdingToolkit/` of that install is a separate opt-in: add `-p:DeployToGame=true`.

`tools/make-gamelibs.sh <install> <outdir>` builds a stripped, publicized reference set from a local install if the GameLibs package is unavailable.

## Notes

- `GameInfo.IsHost` wraps `HawkNetworkManager.DefaultInstance.IsServer()`. It returns false while the network manager does not exist yet and never creates it. Check `GameInfo.NetworkingAvailable` first if the difference matters.
- Mods built against the Steam assemblies are untested on the EOS build.
