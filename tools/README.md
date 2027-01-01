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

## shaders/build-shaders.sh

    tools/shaders/build-shaders.sh <folder with shaders> <output folder> [--check]

Builds a mod's shaders into `shaders.<major.minor>.bundle` for `ModAssets` (README, "Shaders"), in a temporary Unity
project that is removed afterwards. `UNITY=` picks the editor. `--check` compares the sources with `sources.sha256` and
builds nothing.

The bundle keeps the fog versions (linear and exponential) of your shaders. The build fails if a shader with
`multi_compile_fog`, or a surface shader without `nofog`, ends up with none. Bundles built with the script from 0.8.0
have no fog: build them again (`--check` doesn't notice, your sources are the same). It keeps the GPU instancing versions
too, of surface shaders and of shaders with `multi_compile_instancing`. Unity still leaves out lightmap versions.

## selftest/run (one runner for every mod, both editions, both machines)

    tools/selftest/run <test.dll | test project> [--on desktop|laptop|<pc>] [--edition steam|gp|both] [options]
    tools/selftest/test-run.sh        # offline, no game: one scenario per guard
    tools/selftest/test-twopc.sh      # offline: twopc.sh's locks, with stand-in runners
    tools/selftest/test-laptop.sh     # a Windows PC's refusals, on the real slot, no game (default the laptop; or a PC's name)
    tools/selftest/test-pcs.sh        # offline: the Windows PC list, locks, and the account, Steam and save checks

`run` replaces `run.sh`, `matrix.sh` and `twopc.sh` below, the mods' own `run.sh` scripts and the laptop runners that lived
outside git. `--help` lists every option; the old variables (`TK`, `KIT`, `PLUGINS`, `CFG`, `GUEST_CFG`, `EXPECT`, `REJECT`,
`TIMEOUT`, ...) still work as defaults. It reads the test's GUID from its `[BepInPlugin]`, and builds a test project first
(Release; net472 for Steam, net6.0 for Game Pass) when given one.

    # the toolkit's self-test, a few sections, on this desktop's copy (waits up to 2 h for the shared lock)
    tools/selftest/run tests/ToolkitSelfTest --only registration --wait 7200
    # a mod's test with the mod, on the laptop's Steam copy
    tools/selftest/run MyModSelfTest.dll --on laptop --tk ModdingToolkit.dll --plugin MyMod=MyMod.dll
    # Multiple Houses: its test reads [Test] and logs [mhtest] RESULT; start from an earlier run's saves
    tools/selftest/run MHSelfTest.dll --section Test --cfg 'Mode = b' --result-tag mhtest --seed saves-after-run.tar.gz
    # every copy and exe in MATRIX, with a summary table
    tools/selftest/run tests/ToolkitSelfTest --matrix
    # a Game Pass title-screen probe on our Il2CppInterop fork's loader (no RESULT line: run 220 s, judge the log)
    tools/selftest/run GpProbe.dll --on laptop --edition gp --tk none --gp-loader fork794 --no-result --secs 220 --expect '...'
    # make a Game Pass test world once: the copy's saves stay as the run leaves them
    tools/selftest/run tests/ToolkitSelfTest --on laptop --edition gp --gp-loader fork-d96 --keep-copy-saves
    # the by-hand install's path: the Game Pass copy without CWAN/instance.json
    tools/selftest/run tests/ToolkitSelfTest --on laptop --edition gp --gp-loader fork-d96 --gp-no-instance --only 'gp local saves'
    # two machines: the desktop hosts, the laptop joins (ask the owner first)
    tools/selftest/run HostToolsNetTest.dll --partner laptop --tk ModdingToolkit.dll --plugin HostTools=HostTools.dll

Each safety guard of the old scripts is kept; `lib/desktop.sh` and `lib/laptop.sh` list them at the top:

| Guard | Desktop (Steam) | Laptop Steam | Laptop Game Pass |
|---|---|---|---|
| Lock | `/tmp/wobbly-life-selftest.lock`, refuses when held (`--wait`: waits); a caller holding it passes `LOCK=<own inner lock>`; the game never inherits it | `/tmp/wobbly-life-selftest-win.lock`, waits (two-machine runs: see below); `CWAN_WIN_LOCK_HELD=1` for callers holding it | same |
| A game running | refuses (the prefix is shared) | refuses | refuses |
| Steam client | refuses when it isn't running; `--online` also needs connection_log's `[Logged On` | refuses when it isn't running | not needed |
| Leftovers | parked plugins from an earlier run | a state file (any runner's), plugins besides ModdingToolkit | a state file, any plugins or patchers |
| `IgnoresAccessChecksTo` | refuses such a toolkit or kit | same | same |
| Snapshot and verify | real Steam saves (tar + hashes), the copy's saves and config, put back and compared on every exit | real saves (zip + hashes, counts must match; only compared, never written: on a change the run fails and keeps `kept-real-saves-<ts>.zip`, to restore by hand), copy saves, config, toolkit folder, the game's prefs key | LocalLow without `Wobbly Life\CWAN\` (verify-only; a change besides Player.log fails the run), the copy's saves (put back; `--keep-copy-saves` leaves them), the package folder (the Xbox save cache: verify-only, D93; a change under `wgs\` fails the run), config, prefs key; `CWAN\instance.json` required (`--gp-no-instance` moves it aside for the run) |
| Plugins | every plugin but the toolkit parked and put back | the deployed ones removed, the toolkit folder put back | same |
| Save redirect | ends the game without "saves go to" or when a plugin fails to load | same | the same (also on Game Pass); Game Pass also fails, and ends the game at once, on an Xbox save container line in Player.log (`Container ... obtained or created`, `Loading/Saving X. Container:` ...); a `--no-result` probe keeps going on a fail line its own `--expect` matches (run 6's message box) |
| Other | NVRM lines in the kernel log end the run | the prefs key imported back when the run changed it; the newest 10 backup sets kept | the copy's loader and interop put back after `--gp-loader`; keys only after "sign-in guard on" |

### Windows PCs

The laptop has its own variables (`WIN_HOST`, `WIN_SSH`, `WIN_KEY_ALIAS`). More Windows PCs are rows of `local.env`: a name in `WIN_PCS` and its `WIN_<NAME>_*` settings (see `local.env.example`). `run --on <name>` then works like `--on laptop` for single-player Steam runs; Game Pass and `--partner` stay with the laptop. Each PC has its own lock (`/tmp/wobbly-life-selftest-<name>.lock`). A caller that holds locks names them in `CWAN_LOCKS_HELD="laptop <name>"`; `CWAN_WIN_LOCK_HELD=1` still means the laptop only. A run never waits for a PC other than the laptop while its caller holds another PC's lock. A missing setting, or two PCs sharing a host, key alias or lock, is a usage error.

On every PC but the laptop, `win/pc-check.ps1` (read only) refuses a run unless all of this holds, before anything is staged and again right before the launch:

| Check | Refused when |
|---|---|
| account | the ssh account isn't the one at the screen, another account is signed in (even in the background), Steam isn't that account's, or any of this can't be told |
| Steam | the automatic account's `WantsOfflineMode` isn't 1, or the connection log shows a logon or connect attempt since Steam's last start, or has no start line, or Steam started under a minute ago or was restarted since the run's first look |
| saves | the ssh account has no Wobbly Life save folder there, its list isn't whole, or a file can't be read |

While the game runs, two polls in a row with another account at the screen end it. After the run our account's saves are hashed again: a difference fails the run and nothing is put back (the backup from before stays). Tests and checks use only the ssh account's own profile: no other account's profile is listed, read or compared. Steam no longer offline, or restarted, fails it too. `--tk none` is refused on these PCs. The host key must already be in `known_hosts`. The laptop only reports the account check, and checks Steam only with `WIN_STEAM=offline`.

### Two-machine runs take both locks first

`run --partner` and `twopc.sh` take the desktop's and the laptop's lock before either game starts (`lib/pairlock.sh`), so a busy PC can't waste the run halfway. A busy PC is refused at once; `run --wait <s>` or `LOCK_WAIT=<s>` (`twopc.sh`) waits up to that long for both. Neither ever waits for one lock while holding the other.
- A caller that already holds the locks passes `CWAN_WIN_LOCK_HELD=1` (the laptop) and `LOCK=<its own inner lock>` (the desktop). Its shell keeps them, so they are only held as long as it lives. A caller with just one of them gets the other or a refusal, never a wait.
- A laptop that doesn't answer on port 22 is refused before the locks (DHCP moves it: set `WIN_HOST` and `TWOPC_WIN_HOST`, or `WINHOST` for one run).
- When the client is refused or fails to start after the host is up (the laptop's own refusals: a game running there, leftovers), the host still waits out its `--wait-client` (`WAIT`) with both locks held.
- The laptop runner in `TWOPC_WIN_RUNNER` must take no lock when `CWAN_WIN_LOCK_HELD` is set; `twopc.sh` refuses one that doesn't name it.
- Only the desktop and the Omen laptop are covered. A run that adds another PC must take every lock before starting anything.

## selftest/ (the old scripts, kept until the runner above replaces them everywhere)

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

`test-runner.sh` tests `run.sh` offline, with a fake copy, prefix and game, through 18 scenarios: pass, fail, a hang, a crash, a changed real save, a run without the toolkit, the refusals, and more. Run it after any change to `run.sh`. Its fake processes are named "Wobbly Fake", so it's safe while another session plays.

### Network self-tests (two machines)

    tools/selftest/twopc.sh <tag>

A `SelfTestPlugin` also runs between two machines. With `[SelfTest] NetRole = host` (or `client`) and `Auto = true`, the kit switches the game to its hidden direct-IP transport (`LiteNetworkManager`, UDP) in the plugin's constructor, so no Steam lobby is involved and one Steam account can drive both PCs. The host hosts `SaveSlot` online on `NetPort` (27015), logs `TWOPC READY` and waits up to `NetWaitSeconds` for a client; the client joins `NetHostIp:NetPort`. `MenuChecks` and `WorldChecks` don't run in this mode. A mod adds network cases by overriding these:

```csharp
// Host: runs once a client is in. Step(name, arg) has the client run ClientStep and logs "client side of '<name>'".
protected override IEnumerator HostCases()
{
    var r = RemotePlayer;
    Check("host: the client's player is in the list", r != null);
    MyMod.SetLamp(true);
    yield return Step("lamp", "on");
}

// Client: its own checks for one step; the host gets PASS when none of them failed.
protected override IEnumerator ClientStep(string name, string arg, Action<string> detail)
{
    switch (name)
    {
        case "lamp":
            yield return WaitFor(() => MyMod.LampOn, 5f);
            Check("client lamp: the host's lamp shows here", MyMod.LampOn);
            break;
        default: yield return base.ClientStep(name, arg, detail); break;   // "leave" and unknown names
    }
}
```

`BeforeWorld` runs on both machines before the session: open the mod's channels there. When the client's checks are done the kit sends the `leave` step and checks both sides leave cleanly (override `ClientLeave` to change the client's part). A failed client step shows up in the host's log as `client side of '<name>'` FAIL with the client's failed checks, so the host's RESULT covers both machines; the client's own log has the full lines.

More for cases:
- `HostBeforeJoin()`: the host's setup before the client is let in, for late-join cases.
- `StepFor(player, name, arg)` and `ClientStep(name, arg, player, detail)`: a step for one of the client's local players (split-screen). `ClientPlayers` (after `RefreshClientPlayers()`, done once at join) maps the client's local index to the host's `ModPlayer`.
- `Step(name, new StepCall { ... })`: the full form of a step. It takes a player, an arg, the host's timeout and a time limit for the client's section (`ClientLimit`; keep it under the timeout). It also returns what the client sent with `StepData(string)` (`Data`), its `Detail`, and `Ok`/`Answered`/`Error`. With `Check = false` the caller makes the check.
- `MoveRemotePlayer(player, position, rotation, outcome)`: the host moves a character (the host simulates every character) and waits until it is there. A client with the kit first skips the game's loading pause, then confirms it sees itself there. Moves over 200 m get at least 45 s. `outcome.Detail` says what each side saw.
- `JoinHostAgain(outcome)`: for a client the host threw out, inside a `ClientStep`; it starts the same join again and logs no checks (`ClientRejoin` only covers leaving by choice). Close the game's "kicked" screen first, give the step a limit of several minutes, check `Ok` after each call, and return only once back in.
- `ClientRejoin(outcome, awaySeconds, whileAway)`: the client leaves to the menu and joins again in the same process while the host keeps hosting; `whileAway` changes host state for a late-join check. The longer form adds `whenIn` (runs on the host as soon as the client's player is back, before it settles) and `quick` (no settling on the client; with `awaySeconds` 0 the round trip is the game's own leave and join).
- `TravelAll(to, outcome)`: a trip between worlds for everyone. The host's first player starts it (`ModWorld.Travel` refuses remote players by design), and both machines answer Yes on every vote prompt. A client without a self-test must vote itself.
- `AnswerPrompts(button, seconds)` (this machine, in the background; returns a handle with `Clicks` and `Stop()`) and `ClientAnswerPrompts(button, seconds)` (the client, from the host): click a button on every basic prompt of each local player 0.4 s after it opens.
- `Once(key, body)`: runs `body` once per session whichever test asks first, for a preamble that several tests share.
- `NotifyFeed(pc)`, `NotifyText(pc, "Center")`, `NotifyView(pc)`: the ModNotify lines a local player sees.
- `ClickPrompt(pc, button, outcome)` and `ClickWhenReady(find, outcome)`: click a prompt button 0.4 s after it shows (the game ignores clicks for 0.3 s).
- `LogCapture`: collects every BepInEx log line while open, for "this line appeared on this machine" checks; `new LogCapture(true)` leaves out the `[selftest]` lines.

Several mods' tests can share one session. Install their test plugins together; the one the runner configures (`Auto` and `NetRole`) drives, and the others become its guests. The driver enters the session and quits. Each test's `HostBeforeJoin`, `HostCases` and `ClientCases` run in their own section with their own limit (`NetCaseLimit`), so one test's hang doesn't stop the next. Offline, the others are guests too, but only the driver's sections run unless it calls a guest's; the log says which test is whose guest. Steps go to the same test on the other machine, and `HasPartner` is per test. `[SelfTest] NetOrder` on the driver lists the guests' GUIDs in run order. Guests' own config goes in through `HOST_GUEST_CFG`/`CLIENT_GUEST_CFG` (run.sh's `GUEST_CFG`: `'<guid>|<lines>'` entries separated by newlines or `;;`), written as `BepInEx/config/<guid>.cfg` and put back after the run. With several tests, leave the client in the session at the end of `HostCases`; use `ClientRejoin` for leave-and-rejoin cases.

An old-release client (a test built against toolkit 0.4.4, like `tests/TwoPcOldClient`) can use the kit's network mode as it is: the kit's network calls use only API that 0.4.4 has.

The other machine doesn't have to run the test. `HasPartner` is true only when it runs the same test plugin. Without one, `Step` logs a SKIP ("the client doesn't run this test") and the test side drives alone: a host test runs `HostCases` and then leaves the session; a client test runs `ClientCases` (override it with the client's own checks) and then leaves. For a machine with the mod but no test, or with no mod or no toolkit at all, run `tests/NetPartner` there (GUID `cwan.netpartner`; it references neither the toolkit nor the kit). It switches to direct IP, hosts or joins with the same `[SelfTest] Net*` keys, waits for the session to end, logs `RESULT PASS` and quits. Without the toolkit it gives the copy its own save folder itself and logs the same "saves go to" line the runners wait for; with no `CWAN/instance.json` it refuses to start. It sends nothing of its own on the network. Two optional parts give evidence from a vanilla machine:
- `[Stage] Spots = x,y,z[,yaw]; ...` (host only): moves each remote player to the first spot once it has a character, or through the spots every `HoldSeconds`. Players are 1.5 m apart.
- `[Observe] Enabled = true`: logs `[selftest] observe: <fact> <value>` whenever the local player's money, houses, the weather, the time of day, the island border, a TouchButtonSet's state or the player's position (5 m steps) changes, and every `ButtonPressed` call. A case greps that machine's log.

`twopc.sh` runs one pairing, with both PCs' locks taken first: the host on this machine through `run.sh`, the client on the laptop through the runner in `TWOPC_WIN_RUNNER`. It waits for the host's `TWOPC READY` line, then starts the client, then waits for the host. It exits 0 only when both end on `RESULT PASS`. Each side gets its own plugin set:

| Host | Client | What |
|------|--------|------|
| `HOST_DLL`, `HOST_GUID` | `CLIENT_DLL`, `CLIENT_GUID` | the test plugin, or `NetPartner.dll` (its GUID is filled in) |
| `HOST_TK`, `HOST_KIT` | `CLIENT_TK`, `CLIENT_KIT` | toolkit and kit; `none` runs without them; `CLIENT_TK` is required (a DLL or `none`) |
| `HOST_PLUGINS` | `CLIENT_PLUGINS` | mod DLLs, `'<folder>=<dll>;...'` |
| `HOST_CFG` | `CLIENT_CFG` | more cfg lines after the `Net*` ones, e.g. `'[TwoPc]\nOrdered = on\n'` |
| `HOST_EXE` | `CLIENT_EXE` | default `Wobbly Life.exe` |

Also `PORT`, `WAIT` (how long the host waits for the client, 600 s), `TIMEOUT` (each run, 2400 s) and `LOCK_WAIT` (for the two locks, 0 s). The machine settings (`TWOPC_HOST_IP`, `TWOPC_WIN_HOST`, `TWOPC_WIN_RUNNER`) live in `local.env`. Examples:

    # the mod's test on both machines
    HOST_DLL=MyModSelfTest.dll HOST_GUID=cwan.mymodselftest HOST_PLUGINS="MyMod=MyMod.dll" \
    CLIENT_DLL=MyModSelfTest.dll CLIENT_GUID=cwan.mymodselftest CLIENT_PLUGINS="MyMod=MyMod.dll" CLIENT_TK=ModdingToolkit.dll \
      tools/selftest/twopc.sh mymod-both
    # the mod's test on the host, a client with the toolkit only
    HOST_DLL=MyModSelfTest.dll HOST_GUID=cwan.mymodselftest HOST_PLUGINS="MyMod=MyMod.dll" \
    CLIENT_DLL=tests/NetPartner/bin/Release/net472/NetPartner.dll CLIENT_TK=ModdingToolkit.dll tools/selftest/twopc.sh mymod-vanilla-client
    # the mod's test on the client, a host with no toolkit at all
    HOST_DLL=tests/NetPartner/bin/Release/net472/NetPartner.dll HOST_TK=none HOST_KIT=none \
    CLIENT_DLL=MyModSelfTest.dll CLIENT_GUID=cwan.mymodselftest CLIENT_PLUGINS="MyMod=MyMod.dll" CLIENT_TK=ModdingToolkit.dll \
      tools/selftest/twopc.sh mymod-vanilla-host
    # two mods' tests in one session: A's test drives, B's test is a guest (same on the client)
    HOST_DLL=ASelfTest.dll HOST_GUID=cwan.aselftest HOST_PLUGINS="A=A.dll;B=B.dll;BSelfTest=BSelfTest.dll" \
    CLIENT_DLL=ASelfTest.dll CLIENT_GUID=cwan.aselftest CLIENT_PLUGINS="A=A.dll;B=B.dll;BSelfTest=BSelfTest.dll" CLIENT_TK=ModdingToolkit.dll \
      tools/selftest/twopc.sh a-and-b

`tests/TwoPcTest` is the toolkit's own network test on this mode.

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

`touch /tmp/wobbly-life-selftest.pause` (or the matrix's `PAUSE` file): the matrix finishes its current run, then waits before the next one until the file is removed. `run` starts nothing while it exists: it waits holding no lock, and refuses (exit 2) when its caller holds one (`CWAN_WIN_LOCK_HELD`, `LOCK`) or when the file appeared while it waited for a lock. Never stop or kill `matrix.sh` or `run.sh` instead: on 2026-12-14 a `SIGSTOP` on the matrix made its caller end it, and the run it was waiting on was killed before it could put its game copy back (restored by hand from that run's snapshots in `$WORK/backups`).

## Runner gotchas

- **Other sessions run `run.sh` from this working tree.** Bash reads a script as it runs, so an in-place edit can change a run in progress. Replace it with a new file and a rename (`os.replace`, `mv`); a running copy keeps the old file.
- **Libraries go in under their assembly name.** BepInEx finds a referenced assembly by file name. The runner installs `KIT` as `ModdingToolkit.Testing.dll` and `TK` as `ModdingToolkit.dll`, whatever their names in the local feed. A self-test whose base class doesn't resolve is skipped without a log line; the runner catches that from the missing `Loading [<test plugin name> ` line once the chainloader is done, and stops the run.
- **BepInEx's cfg files have CRLF line endings,** so don't anchor a grep on them with `$`.
