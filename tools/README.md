# Tools

Settings for every script live in `local.env` (copy `local.env.example`, fill it in; it is gitignored). A value already in the
environment wins over the file.

## RefCheck (`refcheck/`)

Checks a mod DLL's references to game code against another game build. A .NET 8 tool built on Mono.Cecil.

    dotnet build -c Release tools/refcheck
    dotnet tools/refcheck/bin/Release/net8.0/RefCheck.dll <mod.dll> "<game copy>/Wobbly Life_Data/Managed" \
        [--reflect <mod>/compat/reflect.txt] [--allow <mod>/compat/allow.txt] [--list <out file>]

It checks:

- every type, method and field the DLL references in a game assembly (compiled references);
- string targets it can read from the IL: `[HarmonyPatch(typeof(X), "Name")]` (also with argument types, `MethodType`, and a class
  attribute plus a method attribute), `AccessTools.Method/Field/Property/...(typeof(X), "Name")`, `AccessTools.TypeByName`,
  `"Type:Member"` strings, `FieldRefAccess<T, F>("name")` and the `PatchGroup` lookups. Given argument types must match exactly;
  without them any overload passes;
- the hand list passed with `--reflect`, for reflection it can't read (a name built at runtime, a lookup through a helper).

A target whose type or name isn't a constant is printed as `NOT CHECKED` with the method it came from. That is information, not a
failure.

Exit code: 0 everything resolves (allowed misses included), 1 something doesn't, 2 bad usage or an unreadable file.

`--allow` takes the references a mod may lack on some builds because it reaches them behind a version guard: a fallback for older
games, or a feature that switches itself off. One per line, matched as text inside the `MISSING` line (`SandboxManager::GetCategories()`,
`assembly Space`, `UIOptionsButtonControllerGlypth|`), each with a comment saying why it's safe. A match prints as `ALLOWED` and doesn't
fail. Keep it short: every line is a promise that the code handles the absence. The toolkit's is `compat/allow.txt`.

`--list` writes the mod's direct game references, sorted, one per line (`Type`, `Type::Member`, `Type::Member(argtypes)`). Keep one
per release and diff them to see new dependencies on game code. It is written even when the check fails.

Hand list format (`compat/reflect.txt` in each repo), one member per line, with a comment saying where it's used:

    Assembly|Type|kind|name|params|ignored
    Game|PlayerControllerEmployment|method|UpdateMoney|System.Int32
    Game|UIPlayerBasedHouseBuyHouse|field|houseSign|

`kind` is `method`, `field`, `property` or `type`. `params` are type full names, comma-separated; empty means none and `*` means any.
Everything after the fifth field is ignored (Playable Area Expansion puts `file:line` there).

## strict-check.sh

    tools/strict-check.sh .

Builds the toolkit source against the real, non-publicized game DLLs in `GAME_REF_COPY`. Every error is a private or internal game
member that the GameLibs build compiles but that crashes at JIT time in the game. Exit 1 if there are any.

## strict-check-mod.sh

    tools/strict-check-mod.sh ../CheatsMenu CheatsMenu

The same check for a mod: `<repo dir> <project name>`. It builds a temporary copy, so the repo is untouched.

## selftest/

    tools/selftest/run.sh <guid> <test.dll> [exe]
    tools/selftest/matrix.sh <guid> <test.dll> ["<copy dir>|<exe>" ...]
    tools/selftest/test-runner.sh

`run.sh` runs one unattended in-game self-test (a `SelfTestPlugin` from `src/ModdingToolkit.Testing`) on one game copy:
- **Before changing anything, it refuses** when:
  - a game is running (the Proton prefix is shared);
  - an input is missing;
  - a toolkit DLL was built against publicized game DLLs;
  - an earlier run left parked plugins behind.
- **Before the run:**
  - it snapshots the real Steam saves, the copy's save folder and its BepInEx config;
  - it parks every plugin except ModdingToolkit, and deploys only the test, the kit and `PLUGINS`.
- **While the game runs,** it stops the game if the save redirect is missing or a plugin fails to load, so the game can't write the real saves.
- **On every exit, Ctrl+C included,** it puts plugins, toolkit, config and saves back as they were.
- **It exits 0 only when** the log has `RESULT PASS`, every `EXPECT` and no `REJECT`, and the real saves are unchanged.

The header of `run.sh` lists every setting.

`matrix.sh` runs the same test on several copies and exes (or `MATRIX` from `local.env`) and prints a summary table.

`test-runner.sh` tests `run.sh` offline, with a fake copy, prefix and game, through 15 scenarios: pass, fail, a hang, a crash, a changed real save, the refusals, and more. Run it after any change to `run.sh`. Its fake processes are named "Wobbly Fake", so it's safe while another session plays.

## launch-proton.sh

    tools/launch-proton.sh "<copy dir>" "Wobbly Life_EOS.exe" [game args...]

Starts a game copy on Linux the way CWAN does: Steam Linux Runtime and Proton Experimental, the shared prefix
`compatdata/1211020`, and the `winhttp` override for this launch only. Needs `STEAM_ROOT` and `STEAM_LIBRARY`.

## make-gamelibs.sh

    tools/make-gamelibs.sh "<game install dir>" <output dir> [version]

Builds a stripped, publicized set of the game's own assemblies plus a local `WobblyLife.GameLibs.Local.<ver>.nupkg`, for when the
GameLibs NuGet package is missing or outdated. Never publish the output. It reads the install and never writes to it.

## When the game updates

1. RefCheck the toolkit and every mod, each with its `compat/reflect.txt`, against the new `Managed` folder. Fix every `MISSING`;
   read the `NOT CHECKED` lines for anything that moved.
2. Diff the decompiles of the classes in each mod's `compat/game-refs.txt` between the old and new build
   (`ilspycmd -t <Type> <dll>`).
3. Run each self-test on the new build (`tests/run-selftest.sh` for the toolkit, and the mods' own self-test projects).
4. Fix it in the toolkit first and release; the mods depend on it.
5. Widen `game_version_max` in each netkan (`CWAN-NetKAN/NetKAN/*.netkan`) once the self-tests pass.
6. `[TestedGameVersions]` is compiled into each DLL, so every mod warns about an untested game until it is re-released with the
   new version added.

## Dev packages (`dev-pack.sh`)

    tools/dev-pack.sh 0.4.2

Packs the current tree into the local feed (`$WORK/local-feed`) for mods to build against before a release. It writes the package (`<version>-dev.<stamp>`), the same DLL as `ModdingToolkit-<commit>-game.dll` for game copies, and the Testing kit. The DLL itself stays at a plain version, because BepInEx 5 skips a plugin whose version has a suffix. Never pack with `-p:Version=<x>-dev...`.

## Pausing a matrix

`touch /tmp/wobbly-life-selftest.pause` (or the matrix's `PAUSE` file): the matrix finishes its current run, then waits before the next one until the file is removed. Never stop or kill `matrix.sh` or `run.sh` instead: on 2026-12-14 a `SIGSTOP` on the matrix made its caller end it, and the run it was waiting on was killed before it could put its game copy back (restored by hand from that run's snapshots in `$WORK/backups`).

## Runner gotchas

- **Other sessions run `run.sh` from this working tree.** Bash reads a script as it runs, so an in-place edit can change a run in progress. Replace it with a new file and a rename (`os.replace`, `mv`); a running copy keeps the old file.
- **Libraries go in under their assembly name.** BepInEx finds a referenced assembly by file name. The runner installs `KIT` as `ModdingToolkit.Testing.dll` and `TK` as `ModdingToolkit.dll`, whatever their names in the local feed. A self-test whose base class doesn't resolve is skipped without a log line; the runner catches that from the missing `Loading [<test plugin name> ` line once the chainloader is done, and stops the run.
- **BepInEx's cfg files have CRLF line endings,** so don't anchor a grep on them with `$`.
