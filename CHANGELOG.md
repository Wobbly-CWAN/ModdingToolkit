# Changelog

## 0.10.0 (2027-01-02)

- **Fixed:** the dark edge of the `ModHud` display no longer smears over the letters beside it, and the line below the clock has its edge too.
- **Bigger in split screen:** the `ModHud` display is easier to read with two to four players on one PC.
- **Fixed:** a friend's PC that stops answering is noticed also while the clock's text keeps changing. When it answers again, the clock comes back.
- **Fixed:** `ModHud.Show` answers `Failed` for a player the display can't be drawn for, and a new world gets a fresh try.
- **Fixed:** a typed `\n` or `\t` in a name stays as typed, in the display and in `ModNotify` messages. A card goes away when its mod is destroyed.
- **Bigger colour wheel:** `AddColorWheel` fills the window, with a framed disc, a light bar in the colour's own shades, large Before and Now squares and its own two buttons. Mods get the new look without a change.
- **New:** `AddColorWheel` takes `MenuColorWheelOptions`: up to 8 last colours (pad Y or Tab steps through them), a name line and the block's texts.
- **New: typed text can stay.** A text field (`MenuInputOptions.KeepOnLeave`) or a whole window (`ModWindowOptions.KeepTypedText`) keeps valid text when the player moves to another field or page, uses another row or closes the window. Esc and B still drop it.
- **New:** `ModMenu.Add` and `ModMenu.AddAction` take a `shown` callback, for a mods menu entry that only shows while it has something to offer.
- **New: the game's light columns and race ring for mods.** `ModRaceMarkers.Add` puts a column of light (green, yellow, red, chequered or hidden, for everybody or for one player) or a green ring into free roam or the empty world. Only the host can make them, at most 32 at once for all mods together. No race starts and nobody bumps into them. They don't notice who goes through, aren't saved, and are gone when the world closes. Everybody sees them, vanilla players (without mods) too.
- **ModdingToolkit.Testing:** `KitProbe.WheelClick` and `KitProbe.WheelState`. `KitProbe.HudLook` stays and does nothing: `ModHud` has one look.
- **Known limit:** in a narrow window on a 4:3 screen, the colour wheel is taller than the page, which scrolls.
- **Known limit:** the new colour wheel wasn't tried on games 1.1 and 1.0.0.3.
- **Known limit:** the race markers with joined players, vanilla players among them, were tried on Steam with game 1.2 only.

## 0.9.0 (2027-01-02)

- **New: a clock and text on screen for game modes.** `ModHud.Show` puts a display at the top of a player's view: a clock that counts down or up by itself, a text and a smaller line below. Text only, in the game's font. Friends with this version see it too, each PC counting on its own; `ModHud.CanShow` says whether a player's PC can, so a mod can tell the others another way. Friends without mods see nothing of it.
- **Changed:** a `ModNotify` headline (`UpperCenter`) moves below that display while one is up.
- **New: game modes.** `ModGameMode` says whether free roam or a game mode is in control. The mod that runs a mode takes control with `Begin` on the host, and other mods step back while it runs: `WorldConfigFile.StepBackInGameModes`, or `ModGameMode.Allows` with `Changed`. Nothing is saved. `ModGameMode.Available` says whether the switch works in this game at all. `ModWindow.KeepTyped` keeps a text being typed when a window has to close.
- **Cheats are off during a game mode:** console commands and keys that need cheats (`money` among them) are refused with the mode's name, and `ActiveHere` is false for mods that follow the cheats switch, so Cheats Menu goes quiet without an update and gets its speed and jump boosts back afterwards. The world's cheats switch stays as it is: `cheats on` and `cheats off` keep working and scripts read the same answer. Kicking, banning and other moderation stay available. The host sees what went off in the feed, in the Mods menu, in `cheats` and on the debug screen.
- **Game modes with friends:** their PCs learn about the mode from the host, and their mods step back too. With ModdingToolkit 0.8.0 or older they are told that cheats are off until the mode ends. An open gift of money from a player closes when a mode starts, and nothing is paid. Friends without mods notice nothing.
- **Known limit:** a friend with ModdingToolkit 0.8.0 or older reads "Cheats are off in this world" during a mode, which doesn't name the mode, and a gift of money already on their screen stays open and pays if they accept it.
- **New:** `ModEmptyWorld.Go` and `Leave` take everybody, friends without mods too, from the island to the game's empty sandbox scene and back, with a `ModWorldTrip` answer (`ModWorldTripStatus`) that says why not; `ModEmptyWorld.Available` says whether this game can. The sandbox's spawn menu is off there.
- **New:** the game's empty sandbox scene is a world of its own kind, `WorldKind.Empty`. It isn't free roam, so mods made for the island stay quiet there. `ModWorld.IsPlayable` is true there and in free roam.
- **Moving players in the empty world:** `ModPlayer.Teleport` (with `landOnFeet`), `Respawn`, `EnterVehicle` and `ModVehicles.MovePlayers` work there as in free roam, for friends without mods too. The refusal outside reads "Not in a world where players can be moved."
- **Start places in the empty world:** `ModEmptyWorld.OfferStart` says where players start there (arrival, joining again, death), and with `ModStartPlaces.Below` who falls off a high floor comes back at once, with a new character. Of several offers the first answer wins. Works for friends without mods.
- **`ModWorld.AreaAt` in the empty world:** the scene's name up to 1490 m from the middle, so `ModWorldObjects` can spawn, hold and bring back things there.
- **Nothing from the empty world goes into your world:** per-world settings can be read there and not changed (`WorldConfigFile.CanEdit` is false), `ModWorldStore` has the new state `NoSaveSlot`, and achievements are held back.
- **Fly camera steered by a mod** (new, may still change): `ModFlyOptions.OwnInput` leaves the camera to the mod, which moves it with `ModFlyCamera.Drive` and sets `Speed` (1 to 200 m/s). `PassThrough` flies through things and stays above the ground. `HoldBody` keeps the character where it stood, also a new one after a death or respawn, and the camera lives on. Every fly camera now has `Position`, `Yaw`, `Pitch` and `GoTo`. Without the new options it works as before.
- **New:** `WorldSetting<T>.AllowChangesInEmptyWorld()` lets a setting be changed in the empty world: everybody gets the value, it's never saved, and the island's value is back on leaving, after every mod's `Unloading` handlers. `WorldSetting<T>.CanEdit` says whether a value set now takes effect.
- **Your save slot keeps its picture:** a save made in the empty world doesn't replace the slot's picture with one of the lawn. A new slot that has no picture yet gets the game's.
- **Back to the place you left:** after `ModEmptyWorld.Leave`, players, friends without mods too, start on the island where they left it from, on foot. Where that isn't possible, and for who left from inside a house, a cave or a sewer, they start at the game's own place. `ModEmptyWorld.LeftFrom` tells a mod on the host where a player's feet were then, also on a floor built by a mod.
- **Lists:** the search field's help text is now "Type to search", and `MenuListOptions.SearchHelp` sets your own. Mods built against older versions work as before.
- **Fixed:** when everybody left a place and somebody came straight back, things a mod made there could vanish again, and friends could see them twice until they joined again. `ModWorld.AreaAt` is now null there until the place has loaded again, and `Teleport`, `Respawn` and `EnterVehicle` wait for it.
- **Console:** the refusal for aiming a command at another player also says to host from World, Custom Game.
- **Known limit:** if the game of a friend without mods saves while they are in the empty world, their own save slot shows a picture of the lawn until the next save in another world. Only the picture changes.
- **Known limit:** somebody who joined while the group was in the empty world starts at home on the island.
- **Known limit:** whoever left from inside a house comes back at home.
- **Known limit:** after several far teleports within seconds on a slow PC, a place can take over half a minute to load. The player is put there after 12 s, and the scenery follows.
- **Fixed:** `build-shaders.sh` left fog out of mods' shaders. Build your shaders again to get it.
- **Fixed:** `build-shaders.sh` left GPU instancing out of mods' shaders too. Building again brings it back.
- **Known limit:** on games 1.1, 1.0.0.3 and 0.9.6.5, game modes, the clock and text on screen and the fix for things vanishing after everybody left a place weren't tried. The empty world was tried on 1.0.0.3 and 0.9.6.5 with an earlier build, not on 1.1.

## 0.8.0 (2027-01-01)

- **Fixed:** a click or key tap shorter than one frame was lost in the fly camera.
- **New:** hints for any key: `ModHint(KeyCode, text)` shows the game's picture of the key or a square with its name, and can name a pad button.
- **New:** `ModAssets.LoadShader` and `LoadComputeShader` load shaders built into a mod's DLL, with a build script in `tools/shaders`.
- **Changed:** a banner's 200 characters no longer count colour and other text tags (with tags at most 1,000 bytes), and a cut closes the tags it left open.
- **New:** an ExtraWide window's grid can put more pictures on a line (`MenuIconGridOptions.MostColumns`), and `MenuPage.AddSide` adds rows that go with a grid: in a panel beside it, or in split screen on a page of their own.
- **New:** `ModWindowOptions.FreeBottom` leaves a strip free under an ExtraWide window.
- **Fixed:** an ExtraWide window's tabs without icons show their names (only the Q and E beside them did), and its grid opens at its first line with a row or chips pinned over it.
- "modded copy" is now "modded instance" in the log and the docs.
- **`ModPlayer.Teleport` with `landOnFeet`:** someone who is lying or knocked out stands up at the new place. New status `ModMoveStatus.StillLying`.
- **`ModPlayer.TakeMoney`:** takes the whole amount or nothing, checked by the player's own PC. New status `ModMoneyStatus.NotEnough`. A player on another PC needs this version there; `ModPlayer.CanTakeMoney` says whether it can reach them.
- **Out of a seat** with `landOnFeet`, a player's feet land on the spot instead of beside it.
- **Log files:** in the toolkit's own log lines, save paths start after the account folder, without Steam ID or Windows user name. The line that says where saves go keeps the whole path, with `...` in place of the user name.
- **ModdingToolkit.Testing:** `KitProbe.MoneyForceNoTake` and `KitProbe.IsolationRoot`.
- **Seats and vehicle changes:** `ModPlayer.EnterVehicle` puts a player into a vehicle, and `ModVehicles.MovePlayers` moves everyone from one vehicle into another; those for whom there is no seat get out. With a speed, the new vehicle goes on that fast, planes included. Friends without mods can be moved. `ModVehicles.Available`, `ModVehicleSeat`, `ModVehicleMoveResult`, `ModMoveResult.Vehicle`, and new statuses `VehicleGone`, `SeatTaken`, `SeatRefused` and `NotAVehicle`.
- **Known limits:**
  - Not tried yet: swapping vehicles with more than one joined player, over Epic (Crossplay, and friends on Game Pass), with passengers in planes, helicopters or balloons, or with a car on its roof.
  - A car loses about 2.5 m/s right after a swap.
  - A joined player who has a menu open during a swap may have to open and close a menu once after getting out before they can walk. The game does this by itself.
  - Shaders need files made with Unity 2022.3, so game 1.1 or newer, unless the mod also ships files for Unity 2020.3.
  - Game 0.9.6.5 doesn't say who is in a cutscene: `ModPlayer.InCutscene` is null, and `ModPlayer.Teleport` and `ModPlayer.Respawn` aren't refused during one.
  - On game 0.9.6.5, `ReportedPlatform` is empty.
  - On games 1.0.0.3 and 0.9.6.5, hosting was tested; joining another player's game wasn't.

## 0.7.2 (2026-12-31)

- **Fixed:** things a mod spawned or put back (`ModWorldObjects.Spawn` and `Respawn`) could be missing for players who joined: their game didn't get the position, so a thing was in the wrong place until it moved on the host, and one the mod had fixed in place stayed there. `Respawn` did this since 0.4.10, `Spawn` since 0.7.0.
- **Fixed:** `ModNotify.Input` showed no text box to a player who hadn't had any `ModNotify` text since the world loaded, while their controls stayed taken until Enter or Esc.
- Clearer wording: what `bind` says about controller buttons, and what the documentation says about the interact key and a `ModInteract` thing's name.

## 0.7.1 (2026-12-30)

- **Fixed in the game:** a crash when a host's connection to Epic drops: the game released the same lobby update several times (Crossplay and Game Pass). Can be switched off.
- **Fixed in the game:** a friends-only game is friends-only from its first moment. Can be switched off.
- The wait before a kick or ban is now counted on the real clock, and the log says so when it took over a second longer.
- A command run by nobody no longer shares its cooldown with player 0.
- **ModdingToolkit.Testing:** `PrepareOptionOnlyHost`, `HostEosAlone` and `OptionOnlyHostRefused`; `FriendsOnlyLobbies` counts the toolkit's own lobbies too.

## 0.7.0 (2026-12-27)

Additions, and two changes to `bind`: a bound key no longer runs while the keyboard's player has the mods menu or a toolkit window open, a prompt, the on-screen keyboard, the pause menu, Options or the Mods window up, or flies a `ModFlyCamera` (the game's own shop, wardrobe and map screens aren't covered); and Ctrl, Shift or Alt alone, which never worked, are refused.

- `bind` says when the game or a mod's key setting already uses the key (both happen).
- **`Net.TryPlatformIdOf`:** like `PlatformIdOf`, and says whether the ID could be read.
- **ModdingToolkit.Testing:** `JoinHostAgain`, for a client the host threw out. `KitProbe.PressBind`, `KitProbe.FeedPointer`.

- **`ModFlyCamera` buttons:** `ModFlyButton.Delete` (the right stick's click, X, Delete) and `Menu` (Y, Tab); `TurnFine`, a hint's picture of Shift and the wheel; `WheelFine`, a wheel's notch with Shift. A touchpad's small scroll amounts add up to notches; the log says what the first five swipes were made of. `Raise` and `Lower` are Ctrl and the wheel now. While a player flies, Tab and the right stick's click don't open the mods menu, and afterwards only once the button has been up. New: `ModWindowOptions.TabCloses`. ModdingToolkit.Testing: `KitProbe.FlyWheel`, `FeedMenuButton`, `MenuHotkeyAllowed`.
- **Fixed:** a fixed loose door (a thing hung on the world by a hinge) swings open and shut where it was put down, instead of being frozen; a working door picked up while open goes back shut, also one that turns as a whole (the Fire Station Door). Other fixed objects stay frozen as before.
- **Fixed:** with the mouse resting on a list item or picture, moving with keys or a pad shows the cursor's name and help, not the pointed one's. The last input wins.
- **Fixed:** a kit window's Close button no longer shows a pad's button on mouse and keyboard.
- **`ModWindowSize.ExtraWide`** has its own look: a plate nearly as high as the view, one header line with the title, the search field, its chips and an x, pictures sized to the view (up to 200 and six across for one player, 380 and four across in a half, up to 280 and as many across as fit in a wide, low half (and there the name is beside the tabs), 240 and six in a quarter; `MenuIconGridOptions.CellSize` goes to 400 there), the chosen thing's name on a line under them, and the keys of the device in use on a pill below the window. New: `MenuIconGridOptions.RestText` and `PickText`, `ModWindowOptions.TabsText`.
- **Chip lines** keep a part of the next chip in view beside the cursor's, so a mouse can get to the ones beyond.
- **Fixed:** a loose door or the moving block that was moved and then let loose stays there, instead of being pulled back to where it was first made.
- **Fixed:** a `Teleport` or `Respawn` whose player is moved clear of something put back at that place answers Done, instead of NotArrived.
- **`ModFlyCamera.Orbit`, `StopOrbit`, `Orbiting`:** the camera goes round a thing, keeping its distance. **`MoveInput`**, **`Arrow`** (D-pad on every pad, or the arrow keys) and **`ReleasedAfter`** (how long a button let go of was held).
- **`ModWorldObjects.PutBackAll`:** ends many holds at once, with everything solid again in the same call; players in the way are moved clear, and a vehicle in the way goes to the nearest free ground with its driver, passengers and trailer. A player or thing another mod has claimed (`ModPhysics.Claim`) stays where it is.
- **`ModWorldObjects.Highlight`** for many objects in one look and colour, and **`ModWorldObjects.Ground`**: the height of the world itself below a place.
- **`ModHint.Move`, `ModHint.Arrows`:** hints with the pictures of the left stick or WASD, and of the D-pad or the arrow keys.
- **ModdingToolkit.Testing:** `KitProbe.FlyArrow`.
- **`ModWorldObjects.SpawnStanding`** (`ModStandingOptions`, `ModWorldObject.IsStanding`, `IsInUse`): doors, lamp posts, houses and other things that stand still. In the hand each is a copy of its looks and solid colliders, on which no script of the game ever starts; with `Works`, putting it down makes the game's own working object. One without a solid collider that pointing can hit is pointed at (`ModWorldObjects.At`) on the box round what it shows. One that doesn't drive and whose solid colliders reach more than 0.5 m below what it shows rests on the bottom of what's shown (`ModWorldObject.LocalBox`).
- **Vehicles as standing things** (`ModStandingOptions.Drives`, `ModWorldObject.IsVehicle`): in the hand they stand on their tyres, a vehicle with a player in it can't be held or deleted, hitched trailers are unhitched first, and `Loosen` lets one that's put down settle. **`ModWorldObject.OwnTint`, `SetTint`:** the game's vehicle paint, held or put down.
- **`MenuPage.AddSwatches`** (`MenuSwatchOptions`): a grid of colour squares. **`MenuPage.AddColorWheel`:** a colour wheel with a light bar for a page of a window, held by its player's pad, keys or mouse. **`ModHints.SetSwatch`:** a colour square beside the middle of a player's view. Icon grids no longer bind their cells again when their width settles. `MenuSwatchOptions.Side` (`MenuSwatchAction`): up to three buttons with pictures in a column beside the squares.
- **Per-world settings** in a new world the game hasn't saved yet survive a change of scene (island and Space) instead of being replaced by the defaults. An abandoned world's settings file is renamed to `<name>.old-<time>` instead of being written over.
- **`ModWorldStore`:** a file left in the slot by an earlier world is set aside; in a new world the game hasn't saved yet, the first write asks the game to save it, and until then the world's own file is still read when it loads again.
- **`ModWorldStore.SaveLines`:** saves a big text given as pieces (one string per record, say) without a hitch: the file is written and read back on another thread. The mod's check isn't called on it. `Save` is unchanged. `WriteFailing` also covers a write that has taken over 10 s, and quitting waits at most about 5 s for running writes and 5 s for the last ones.
- **`ModFlyCamera`:** a camera a local player flies around their character (pad or keyboard and mouse, each split-screen player their own), with `Aim`, `Pressed`, `Tapped`, `HeldFor` and `Wheeled` for ten buttons, and a range. The character stays put; everything is put back when it ends.
- **`ModHints`:** a line of button hints at the bottom of one player's view, with the game's own pictures of the pad's buttons, or of the mouse and keys, and a dot in the middle.
- **`ModWorldObjects.Spawn`:** a new object of a prefab, which arrives held (`IsSpawned`); `ModWorld.AreaAt` names the loaded map square at a place, `ModWorld.SceneBelow` the scene of the floor under it. Outside the grid `ModWorld.AreaAt` names the island's own scene, and a spawned piece put there stays. `ModWorld.LoadedSquares`, `ModWorld.KeptSquares` and `ModWorldObject.IsGrabbed` let a mod spawn things only near players.
- **`ModWorldObjects.Spawn` with `prepare`:** runs a mod's code on the new object in the frame it's made, before its components start; a throw destroys it and answers `Failed`. **`ModWorldObjects.IsKnown`:** whether this game version has a prefab of an id.
- **`Net.HasGuests`:** true on the host from the moment someone on another PC connects, before their character is there.
- **`ModWorldObjects.Adopt`** (`ModWorldObject.IsPlain`): a mod's own solid object without physics joins the world objects, to be held, moved, put down and deleted like furniture. **`ModWorld.LoadsAtOnce`** says when the game loads scenes without its delay: a loading screen, or a teleport in the last 3 s.
- **`ModWorldObjects.ChristmasTree`:** the island's indoor Christmas trees as tracked objects. A tree is cut out of its square's mesh the first time it's needed (`Prepare`, `IsReady`, `CantPrepare`), then holds, moves and deletes like furniture; `PutBack` returns it to its own place (`IsScenery`, `CanChangeScenery`). Game 1.2 places them.
- **`ModWorldObjects.At`, `Surface`, `Highlight`** (an outline in one player's view) and, on `ModWorldObject`, `Hold`, `MoveHeld`, `PutDown`, `CancelHold`, `IsHeld`, `LocalBox` and `BlockedBy`: pick an object up, move it and put it down; `PutDown` and `CancelHold` can move players you name out of the way.
- **`ModPlayerRespawns.Offer`** (`ModPlayerRespawnOffer`, `ModPlayerRespawn`, `ModPlayerPlace`): a mod says where a local player who died comes back; **`ModWorld.WaterDepth`** says how far under deep water a place is.
- **`ModPromptOptions.BackChoice`:** Back (B on a pad, Esc) can answer a local player's prompt with one of its choices.
- **`ModFlyButton.Undo`, `Redo`:** D-pad left / Ctrl+Z and D-pad right / Ctrl+Y.
- **`ModMenu.AddAction`:** a Mods menu entry that closes the menu and then runs the mod's own action.
- **`MenuPage.AddIconGrid`:** picture cells without labels that draw only what's in view, with `OnFocus`, `OnOptions` (X, F or right click) and pictures asked as they're drawn; `ModWindow.RedrawCells` asks for them again. Several grids on one page move as one. `MenuIconGridOptions.FitLines` sizes the cells so that at least that many whole lines fill the view.
- **`ModWindowOptions.FocusLine`:** a band under a window's grid with the chosen item's name and help.
- **For a picture catalogue:** `ModWindowSize.ExtraWide` (six cells across in a whole screen, four in a tall half, about twelve in a low one, six in a quarter; icon tabs sized so that all fit where they can, with a neighbour of the chosen one in view), **`ModIconTab.Dim`**, **`MenuPage.AddChips`** and **`MenuChip`** (a line or wrapped block of small buttons), an **`AddSearch`** overload with up to four chips beside the field, **`MenuListItem.CrossMark`** (a small grey cross on a cell) and **`MenuIconGridOptions.OptionsText`**. Lines of chips above a grid stay in view with the search field.
- **Icon grids make at most 8 cells a frame**, the cursor's first, and fill the rest of the view in the next frames.
- **Icon tabs and a wide window:** `ModWindowOptions.IconTabs` (`ModIconTab`), `ModWindow.TabId` and `ModWindowSize.Wide`. A Wide window with a focus line, outside split screen, is a little taller, shows the focus line on one line ("name: help") and names the tab in its title.
- **ModdingToolkit.Testing:** every Steam lobby a self-test makes is friends-only from its creation (the game makes it public first), for a host and for a client that makes a lobby to join; an EOS run that can't do that neither hosts nor joins. A test that hosts by itself calls `PrepareFriendsOnlyHost()` first; ToolkitSelfTest's "net proxy" Steam hosts do.

## 0.6.0 (2026-12-25)

Additions only. No released member changed or was removed.

- **Added: the vehicle pipeline for planes and helicopters** (`ModVehiclePipeline`: stages Read, HostControls, ValuesBefore;
  `OwnMovement`, one owner per role with the "Plane flight" pick; `Push`, one-step and lasting; `OwnerOf`, `IsOwnerUnknown`,
  `OwnerChanged`; `ModVehicle`, `ModModifier`, `ModOrder`, `ModPipelineHook`).
- **Added: `ModPhysics.Since` and `ModMotion`, `ModPhysics.Available`.**
- How pushes behave:
  - A lasting push carries a flown plane or helicopter along and is 95 % gone after about a second.
  - On a plane the normal game flies, only the part along the nose lasts.
  - A helicopter's sideways part fades by the game's own, slower rule.
  - Lasting pushes inside one second add up with no cap.
  - On a vehicle whose controls are off, or that has no driver, a push is a plain velocity change that nothing eases.
  - Mods that patch the plane's flight themselves keep flying it, and lasting pushes are fed again after them on the axes
    they write.
  - A lasting push up on a helicopter raises where it hovers.
- The Pipelines page lists planes and helicopters; `pipeline planes`, `pipeline hooks on|off`.
- **Added: `ModPlayer.PlatformId`, `Platform` and `ReportedPlatform`,** with `ModPlatform` and `ModPlatformId`,
  `Net.PlatformIdOf(connection)` for checks before a player has a character, and `ModPlatformId.From` and `TryParseKey` for
  stored or typed IDs. The ID is what the network carries (a Steam ID in Steam lobbies, an Epic product user ID on the
  Crossplay exe and Game Pass, an IP address over direct IP): the host knows every PC's, each PC its own. Steam and Epic IDs
  are vouched for by their logins; an IP address isn't, so a ban by IP is a speed bump. IDs and their kinds never change in
  a later version, so stored IDs keep matching. `ReportedPlatform` is what the player's game says (for display: a modded
  game can say anything). `ModPlatformId.ToString()` never shows the ID.
- **Added: `ModPlayer.Teleport` and `Respawn`** (the game's respawn point, or a position and facing), with `ModMoveResult`
  and `ModMoveStatus`, and `ModPlayer.Yaw`. On the host for any player, whatever their PC runs; a seated player leaves the
  seat first without being knocked out; the destination loads first; a PC with this toolkit version loads the new area at
  once instead of bit by bit. The result says why when it can't (dead, in a cutscene, a locked seat, a job that holds the
  respawn, didn't arrive).
- **ModdingToolkit.Testing:** `KitProbe` reads and drives the vehicle pipeline, player moves and IDs.

## 0.5.0 (2026-12-24)

Additions, and one change to the game itself. No released member changed or was removed. From 0.5.0, until 1.0,
released members may change in an organized way: each change is listed here with what to use instead.

- **Fixed (the game): the vehicle camera at high frame rates.** The game decides a vehicle is standing when it moves less
  than 0.1 m in one frame, so at 144 fps a car under about 32 mph counted as standing and the camera stopped following it.
  The toolkit now decides from the speed (smoothed over 0.1 s, standing under 6 m/s, reversing as before), on Steam and
  Game Pass, for the game's camera and for mods that read its timer. Below 6 m/s (13 mph) the camera waits as when
  standing, at every frame rate. Setting: Mods > Modding Toolkit > "Fix the vehicle
  camera at high frame rates" (on). If a game update changes the camera code, the fix switches itself off and says so in
  the log and on that row.
- **Added: `ModPhysics.Claim`** (a Rigidbody or a `ModPlayer`), `IsClaimed`, and the `Claimed` and `Released` events, with
  `ModClaim` and `ModClaimEvent`: "I'm holding this", counted, so other mods can leave a held body alone. Claims are known on
  this PC only. Letting go of a vehicle: switch it back on first, then dispose the claim.
- **Added: the debug screen's Pipelines page** (hold F3, press P) and the `pipeline` console command: open claims, the push
  meter (what changed a body's motion that nobody explained), the game fixes, and other mods' Harmony patches on the methods
  the toolkit's pipelines use (one log line each). `pipeline meter on` logs the meter once a second.
- **Added:** the `fixes` console command (`fixes`, `fixes vehiclecamera on|off`).
- A menu window opens at the very top, and going back to its first row scrolls there, so the headings over that row show.
- **Fixed:** achievements stay blocked when the toolkit's check fails, while a scene loads until the world's mark is known,
  and while the game closes (the game granted the all-fish achievement while shutting down, even in marked worlds).
- **Fixed:** a player whose own world is marked earns no achievements in anyone's world, a vanilla host's included (D109).
- **ModdingToolkit.Testing:** `KitProbe` reads the game fixes, the push meter and the Pipelines page.

## 0.4.10 (2026-12-24)

Additions, and two changes noted below.

- **`ModWorldStore`:** a safe text file per world, in the save slot's `Mods/` folder. Writes go through a temp file that's read back and checked, failed writes are retried, the last backups are kept, and a damaged or missing file is recovered from the newest good one. The mod judges its own text (`ModWorldStoreVerdict`); `State` says what happened. The file name starts with the mod's GUID, and `Save` works in a `ModWorld.Unloading` handler.
- **`ModWorldObjects`:** the world's own loose objects. A mod names prefabs with `Track`; each object then has an origin (where its scene's file puts it) that's the same after every reload. `Fix`, `Loosen`, `Delete`, `Respawn`, and `Near` for what a player is facing. Works on the machine that owns the world.
- The Mods menu on a client says when the host has no ModdingToolkit.
- **ModdingToolkit.Testing:** the self-test waits for the game's save list before the main-menu checks (Steam started after the game).
- **ModdingToolkit.Testing:** several self-tests can share an offline run too: the one with `Auto` on drives and the others are its guests, whose sections run only if the driver calls them. A log line says so.
- **Added:** console commands that run on the host. `ModConsole.Add(mod, ModCommand)` with `ModCommand` (`Name`, `Help`, `NeedsCheats`, `Audience`, `Runs`, `Capability`, `Cooldown`) and `ModCommandRuns`. A client types an `OnHost` command and it runs on the host as that player, with the host's permissions; `help` on a client lists them with "(on the host)". The host's toolkit must be 0.4.10 or newer.
- **Added:** `ModConsole.AddOthers` (the form of `money` aimed at another player; HostTools owns it), `ModConsole.Execute` and `ModConsole.Ran` with `ModCommandRan` and `ModCommandResult`.
- **Added:** `ConsoleCall.Line`, `Words`, `Targets`, `From`, `Confirmed`, `ForwardToHost`, `Require` (with or without targets), `AskConfirm` and `Refuse`.
- **Added:** `ModPermissions.Declare` and `Refresh`.
- **Added:** `ModPlayer.ExchangeMoney` with `ModMoneyOutcome`, and `ModMoneyResult.Outcome`, `Estimated` and `Reason`. Gifts to another PC's player wait for her accept; taking money needs no answer.
- **Added:** `ModPlayer.Disconnect` with `ModDisconnectResult` (Mono hosts only), `ModNotify.Banner` and `BannerToAll`, and `ModRpc.NumberOf`, and `Net.Disconnecting` with `ModDisconnecting` (a mod's disconnect, for audits).
- **Added:** quoted words in console lines, and the `bind`, `unbind` and `binds` commands.
- **Changed:** `ModPlayer.Money` in Space reads the real balance while another mod changes the value shown.
- **Changed:** lines sent through `DebugLogConsole.ExecuteCommand` to the toolkit's own commands use the toolkit's parser and forwarding.
- **Note:** HostTools owns the forms of commands aimed at other players.
- A player's own money change on an online client reaches the host's save a second later.
- **Fixed (Game Pass):** the save redirect now runs before the rest of the toolkit's startup. If another startup step failed after a game update, the game could run modded on the Xbox cloud saves.

## 0.4.9 (2026-12-23)

- **Game Pass:** modded games keep their saves as local files in `LocalLow\RubberBandGames\Wobbly Life\CWAN\<id>\Save\` (installs without CWAN: `CWAN\GamePass\Save\`), apart from the Xbox cloud saves, which the modded game no longer opens, changes or deletes. The first modded start has no worlds and default options (display settings are copied once); worlds saved before, including worlds played modded on 0.4.8, are still in the unmodded game. The toolkit keeps 20 rolling backups of the modded saves. `ModSaves.SaveNow` and per-world mod settings work as on Steam there. If the toolkit can't keep the saves apart, it says so in a message box and the game closes before loading any save.
- **ModdingToolkit.Testing:** self-tests: a new world's intro pages are pressed through while waiting for the character (they hold the character back until closed).
- **Steam not running:** when the Steam client isn't running as the game starts, the game never loaded its saves and the save list waited forever. The toolkit now says so on screen, keeps trying to connect, and loads the saves once Steam is started (offline mode is fine). Steam builds only.
- **Added:** the `cheats` console command. Cheats are switched per world: `cheats` shows the state and what you may do, `cheats on`, `cheats confirm` and `cheats off` switch them (the host's player 1). In a world that still earns achievements, switching on asks first; it backs the world up and switches its achievements off for good.
- **Added:** the `money` console command: `money` shows your money, `money 500` sets it, `money +500` adds, `money -500` takes away (cheats must be on). It works for a modded player joined to a host, on their own money.
- **Added:** `WorldConfigFile.UseCheatsSwitch()`, `ModCheats.On` and `Changed`.
- **Added:** `ModPermissions.AddPolicy`, `Can` and `Changed`, with `ModPermissionAsk`, `ModVerdict`, `ModAudience`, `ModPermissionState` and `ModPermission`.
- **Added:** `ModPlayer.Money`, `AddMoney` and `SetMoney`, with `ModMoneyStatus` and `ModMoneyResult`. In this version they change this PC's own players only.
- **Note:** a Cheats Menu below 0.5.2 keeps its own `money` command on its PC. Any other mod's `money` or `cheats` command is refused.

## 0.4.8 (2026-12-20)

Builds for Game Pass as well as Steam, `ModRpc`, and `ModInterop`'s helpers for code that runs on both. Additions only: nothing a mod built on 0.4.7 uses changed.

- **Game Pass:** the toolkit ships a second build for the Xbox PC Game Pass edition (IL2CPP, BepInEx 6), from the same source. Mods build for both with WobblyCWAN.Sdk. On Game Pass a mod's plugin class derives from `ModdingToolkit.UnityPlugin`, which looks like `BaseUnityPlugin` (`Logger`, `Config`, `Info`, `gameObject`, `transform`, `enabled`, `GetComponent<T>`, `StartCoroutine`, `StopCoroutine`, `StopAllCoroutines`, and the Unity messages `Awake`, `Start`, `OnEnable`, `OnDisable`, `Update`, `LateUpdate`, `FixedUpdate`, `OnGUI`, `OnDestroy`, `OnApplicationQuit`).
- **`ModInterop`:** `ToGuid(this GameGuid)` and `ToGame(this Guid)` convert between the game's Guid and .NET's; on Steam they return their argument.
- **`ModInterop` for code that runs on both editions:**
  - `Hook(mod, owner, member, handler)`, `Hook(mod, type, member, handler)` (static) and `Hook(mod, unityEvent, handler)` subscribe a plain C# delegate to a game event, a game delegate field or a UnityEvent, and return a `ModHook` (`Active`, `Error`, `Member`, `Dispose()`). The handler's parameters can be the game's types, a base class or `object`, and `System.Guid` for the game's Guid; a handler that returns a value fits a void event. A handler that throws is logged once through `ModSafe` and the others still run. A hook that can't be made is off with the reason in `Error` and one warning; nothing throws. On Game Pass a hook on a mod-made class IL2CPP doesn't scan is refused (register the class first).
  - `AddComponent<T>(go)`, `AddComponent(go, type)` and `Register<T>(params Type[] interfaces)`: a mod's own component without an `(IntPtr)` constructor or a registration call; on Game Pass they register the class with IL2CPP once (with UI interfaces such as `ISubmitHandler` when given) and mark it as holding references, so a game delegate stored in one of its inherited fields isn't collected. The toolkit's own components get the same repair. Steam: Unity's `AddComponent`, and `Register` is always true.
  - `Method(type, name, params Type[] parameters)` finds a game method with parameter types written as on Steam (`Vector3?`, `Action<T>`, `float[]`, `Guid`), the leading ones being enough when the rest are optional. `Call(method, instance, params object[] args)` calls it, filling left-out optional arguments with their defaults and passing `null` or a value for a nullable parameter; on Game Pass it goes through IL2CPP's own argument conversion, which is how methods taking `Vector3?` or `float?` (spawning, weather) become callable there. Wrong arguments throw `ArgumentException`; the game's own exceptions come through.
  - `Keep(asset)` keeps an asset held only in C# (a prefab to copy later, a sprite, a font) loaded across scene loads: on Game Pass Unity's unused-asset sweep can't see C# references; on Steam it returns the asset. `As<T>(o)` casts by the game's class (an interface, a component read through a base type). `Items<T>(collection)` reads a game list, array or other collection into a plain list. `Components(go, type, includeInactive)` finds components by class or game interface.
- **`PatchGroup.Patch(original, prefix, postfix, finalizer)`** and **`PatchGroup.Check(original)`**: on Game Pass they refuse a method whose native code IL2CPP shares with other methods (an empty body, a one-field getter), since a patch there would run for all of them; `Patch` then turns the group off with the reason. After each group's setup the toolkit also logs an error for any such method a group patched another way. `PatchGroup.Method(type, name, args)` with argument types takes Steam-style types on Game Pass too. Steam: unchanged.
- **`BuildFlavour.GamePass`**, and **`GameInfo.UsesEosTransport`**: true on the EOS exe and on Game Pass, which plays over EOS. `IsEos` still means the EOS exe.
- **`ModRpc`:** guards on the game's RPC handlers, and sending RPCs, with no game type in the signatures.
  - `ModRpc.Guard<TBehaviour>(handler, before)` runs `before(behaviour, call)` before every RPC that arrives for a `TBehaviour` handler of that name: from a client, from the host, and the host's own calls. Returning false drops the call. Guards on one handler run in the order they were added, each reading the request from its start, and stop at the first that drops; one that throws counts as allow and is logged once. `Guard` returns false (logged once) when the hook isn't available or the handler doesn't exist with the RPC signature, so a mod can report its feature as off.
  - `ModRpc.Available`, `ModRpc.Current` (the guarded call being handled, or null; nested calls stack), `ModRpc.Send(behaviour, rpc, ModRpcTarget, args)` and `ModRpc.SendTo(behaviour, rpc, connectionId, args)`.
  - `ModRpcCall`: `Behaviour`, `Handler`, `Rpc`, `SenderId` (the same number as `ModPeer.ConnectionId` and `ModPlayer.ConnectionId`), `SenderName`, `FromHost`, `FromThisMachine`, `SenderPeer`, `GameSender`, `Payload`, `Dropped`, and `After(callback)`, which runs when the call ends (after the handler returns or throws, or once it was dropped), in reverse order.
  - `ModRpcPayload`: `ReadBoolean`, `ReadByte`, `ReadInt32`, `ReadUInt32`, `ReadPackedUInt32`, `ReadSingle`, `ReadString`, `ReadGuid`, `ReadVector3`, and `GameReader` for any other read. Valid only inside a guard.
  - `ModRpcTarget`: `All`, `Others`, `Owner`, `Server`, `AllBuffered`, `OthersBuffered`.
  - A direct C# call to a handler isn't an RPC and doesn't pass the guards; the game makes none to the handlers CWAN mods guard.
- **Direct IP from the console** (the Steam exe only): `connect <hostname or IP>[:port] [save slot]` joins a game that another PC hosts with `host [port] [save slot]`, over the game's hidden direct-IP transport (UDP, port 27015 when left out). No restart and no launch option: on the main menu the toolkit swaps the game's network transport from Steam lobbies to direct IP, carrying over what the game set up at start, and swaps back once the player is on the main menu again after that game. From a world played offline the commands leave it first (the game saves); from an online game they ask to leave it first. `transport` shows the transport; `transport directip` and `transport steam` switch it by hand on the main menu (the game's own Host button then hosts over direct IP). While direct IP is on, a Steam invite is refused with a message. Hostnames resolve to IPv4; IPv6 isn't supported. On the Crossplay exe and Game Pass the commands say they're Steam-exe-only and do nothing.
- On Steam the toolkit reads its network messages through a prefix on the game's message dispatch instead of subscribing to its event: the same messages, in the same order, with the same copy.
- Game Pass, found in the first full runs there:
  - Console commands threw when run (the game's console called a converted delegate wrongly); mods' commands, `help` and `config` work now.
  - `ModSaves.SaveNow` reported false after every save: it looked for a local file, and Game Pass saves to the Xbox cloud. It now ends at the game's own save-finished event.
  - Each world's mod settings were replaced at every load, as if the world were abandoned (no local `SlotInfo.sav` on Game Pass). They're kept now, and when the game deletes a world its mod settings are backed up and removed from the slot.
  - The Tab menu was off with a loader that refuses shared native code: its close hook now falls back to a method with its own code.
  - `ModInterop.Items` threw on the game's lists.
- Game Pass fixes that don't change Steam: UI layout, the debug screen's look-at ray and the menus read Unity's results into an IL2CPP array and copy them back (a managed array passed to `GetWorldCorners` or `RaycastNonAlloc` came back empty); `ModInteract`'s `PriorityRange` and its prompt tracking read and write the interactor's target, a game interface, through the object's real wrapper; a player's last active controller (hints, glyphs, the pad-only keys of kit fields and windows, the Mods window) is worked out per controller type, because Rewired's `Player.controllers.GetLastActiveController()` has no code in the Game Pass build.
- **`ModPostFx` on 1.0.0.3 and 0.9.6.5:** a volume set to weight 0, disabled or disposed could leave its effect on screen, and a weight below 1 drifted toward full strength. Those builds' post-processing rebuilds its effects at most once a second, and without resetting effects the game's base settings leave off, unless the camera's layer is marked dirty; the toolkit now marks it on every volume change and every frame one of its volumes blends on that camera. 1.1 and later: unchanged.

## 0.4.7 (2026-12-19)

The Tab menu overhaul (planned as 0.4.6, which wasn't released on its own), mods' own windows, and the custom multiplayer game. No signatures changed: every `ModMenu` and `MenuPage` member from 0.4.5 is still there, and mods built on 0.4.5 draw the new rows without a rebuild. These behaviours did:

- `ModMenu.Refresh` no longer rebuilds at once: it's deferred to the end of the frame (once however often it's called), and while a prompt or the pause menu is over the menu it waits until the menu is on top again.
- `Text` lines before a page's first row move to the text area at the top; later ones become notes where they stand.
- Labels no longer carry values: a toggle's, choice's or stepper's value is drawn in its own slot, so a row's label is just its label (tests that read "Name: ON" need the value instead).
- The root list always shows, even with a single entry: a mod's page is one step in.
- Esc goes back on the game's own pages too, instead of reaching the pause menu.
- `ModNotify.IsTyping` is also true while a kit input row is being typed in.
- The Mods window: A (or Enter) on a setting row now steps its value, as in the Tab menu, instead of applying and closing the window. Apply is the Apply button.

### The Tab menu

- **A root list:** the menu opens on one entry per registration, even when there's only one. `ModMenu.Add(mod, title, icon, build)` adds an entry with an icon, and a mod can add several. `ModMenu.AddGamePage(mod, title, make, icon)` adds an entry that opens one of the game's own menus. With activation off, a mod's entries aren't listed.
- **New rows, drawn like the game's Options screen:** `[icon] [label] … [value]`, the label always left-aligned, one left inset for every row, fixed font sizes. Toggles, choices and steppers are arrow rows (left/right change the value; on a toggle left is Off and right is On; A cycles). `AddHeader`, `AddNote`, `AddSeparator`, `AddTextView(text, lines)` and a text area at the top (`Info`, and `Text` lines before the first row), drawn as page info: smaller, softer italic text with no panel behind it, only as tall as its lines.
- **`MenuRow` handles:** every `MenuPage.Add…` returns one, with `Label`, `Value`, `Icon`, `Help`, `Badge`, `BadgeColor`, `Enabled`, `Confirm`, `Focus()` and `Active`. Read-only rows are greyed but still take the cursor, so their help shows. `Confirm` asks Yes / Cancel with the game's prompt first.
- **`ModIcon`:** `Game(name)`, `FromPng`, `FromResource`, `FromFile`, `FromSprite`; `Sprite` and `Error`. An icon that can't load leaves an empty slot and logs once.
- **A help line and a hints line** under the rows: the selected (or hovered) row's help, and the controls with the player's pad glyphs, or key names on small key-caps on the keyboard.
- **The keyboard:** arrows, Enter, Esc (back), Page Up/Down (scroll the text) and the Sandbox key (Tab unless rebound) or F2 (close), on kit pages and the game's own pages. The menu holds the keyboard while it's on top, so Esc can't open the pause menu under it, and lets go while a prompt, the on-screen keyboard, the pause menu, Options, the Mods window or a typing line is over it. A pad's Start closes the menu instead of pausing.
- **Refresh** is queued: the page rebuilds once at the end of the frame, reuses its rows and keeps the cursor on the same row. Back returns to the row that opened a sub page.
- **ModdingToolkit.Testing:** `KitProbe` reads and drives a player's open menu for self-tests (`Rows`, `Labels`, `OpenEntry`, `Press`, `Move`, `Back`, `Focus`, `Title`, `Help`, `Hints`, `OnTop`, `KeyboardHeld`, `Page`, `On`/`Off`, `KeyEscape`, `KeyClose`, `HintsFit`, `InfoGap`; rows carry `BadgeColor` and `LabelFits`). Tests that read the game's menu buttons must move to it: kit pages make none.
- Button rows are a little taller (76), so an icon fits with room around it; arrow rows stay compact.
- Changing a value (left/right, A, a refresh after it) keeps the page's scroll where it was; a rebuild scrolls only as far as the cursor's row needs.

### Windows and the custom multiplayer game

- **`ModHostSetup`, the "Custom Multiplayer Game" window:** `AddSection(mod, title, build, validate)` adds a section of rows to a window on the main menu's World page. A small "Custom Game" button shows under Host Online's options (drawn like Tutorial and "Friends Only?") once a section exists; the column keeps its height (the gap above Back folds while it shows), and the game's own Host button is untouched. Start opens the game's save slot picker; once a slot is picked, `BeforeHost` runs with a `ModHostContext` (`Slot`, `PlayerSlot`, `Cancel(reason)`, `Cancelled`, `CancelReason`), then the game hosts as Host does. Backing out of the window or the picker applies nothing. A section's `validate` reason shows on the window and keeps Start off. `ModHostSetup.Current` and `IsCustomSession` are set from `BeforeHost` (already while it runs) until that session ends: back on the main menu, any other play, the World page showing again before the main menu was left (the game didn't host), or this machine connected as a client. `Available` is false on a game that lacks a piece (logged once). Works the same on game 0.9.6.5 to 1.2; 0.9.6.5 hosts Wobbly Island, as its own Host does.
- **`ModUI.OpenWindow`:** a window in one local player's view, built from the same rows as the Tab menu, with tabs (`ModWindowTab`; LB/RB, Q/E or a click switch them). B or Esc goes back a page and closes at a tab's top page; a pad's Start closes it too. `ModWindowOptions`: `Placement` (centred, or docked at the right), `Size`, the first `Tab`, and `RefreshSeconds`. The `ModWindow` handle has `Mod`, `Player`, `Title`, `Active`, `How` (`ModWindowEnd`: closed by the player, the mod or the game, the player left, the world unloaded, not shown), `Error`, `Tab`, `Refresh()`, `Close()` and `Dispose()`. `done` runs exactly once. It never throws: a window that can't open comes back inactive with an `Error`. A second window stacks on top; one over the Tab menu mutes it (a docked one hides it). In split-screen each player's window sits in their own view, scaled to it. A game page row is greyed in a window. LB/RB switch tabs even on a tab with no row to select, not while a prompt is over the window. When a window closes, the cursor goes back to the window under it or the Tab menu row it came from; a Tab menu under several windows stays muted until the last one closes. A world unloading ends its windows as `WorldUnloaded`.
- **New rows** (Tab menu and windows): `AddCheckbox` (the game's checkbox), `AddSlider(label, get, set, step, min, max, format, suffix, readOnly, commitOnRelease)` (the Options slider: it writes once when let go, snapped to its step, or when its page or window goes; without `commitOnRelease` at most 10 times a second; only the keyboard owner's mouse and arrows hold it), `AddInput(label, get, set, MenuInputOptions)` (`MaxLength`, `NumbersOnly`: digits, one leading '-' and one '.', on the keys and the on-screen keyboard alike; `Placeholder`, `Validate`). The keyboard types into it: Enter keeps, Esc (or a pad's B) drops, and neither also acts on the page. A pad gets the game's on-screen keyboard (game 1.2 in a world, any game on the main menu); where there's none the field doesn't open and the help line says to type with a keyboard. On-screen keyboard text that `Validate` refuses closes the field with the reason; the next edit starts from that text, and `AddList(items, onPick, MenuListOptions)` with `MenuListItem` (`Key`, `Value`, `Columns`, `Icon`, `Badge`, `Locked`, `Owned`, `Selected`, `Checked`, `Help`, `SubPage`, `Tag`). In a narrow view (split-screen, docked) a list's columns move to the help line. `MenuPage.Window` is the window a page is in.
- **ModdingToolkit.Testing:** while a player has a window open, `KitProbe`'s calls read and drive their top window (a null player: the main menu's window). New: `Window`, `Tab`, `Depth`, `ClickTab`, `ClickClose`, `Type`, `Slide`, `Narrow`, `Frame`, `PadType`, `FeedKeys`, `FeedPad`, `FieldOpen`, `SwitchTab` (now real), and the custom game's `HostSetupButtonShown`, `PressHostSetupButton`, `HostSetupPickerOpened`, `HostSetupSlotChosenNoPlay`.
- **More rows:** `AddSearch(get, set, placeholder)` (a search field: the text is set on Enter); `AddGrid(items, onPick, columns, options)` (an icon grid of `MenuListItem`s: icon, label, price or badge, locked and owned); `AddCustom(key, height, create, update)` (a block a mod builds from its own UI objects, made once per key, page and mod). A list keeps every row real up to 60 items; above that it reuses the rows on screen, so thousands of items open and scroll fast. A list of 30 or more items gets a built-in search field (a pad's Y focuses it). A choice with more than 8 options opens a picker page with its options as a list.
- **The look in windows:** only buttons look like buttons; other rows are a label on the left and the control on the right, the focused row's label lit as on the game's Options screen. Button rows are sized to their text. An input field is the game's own on-screen-keyboard text box. The title is centred. The hints line is plain text under a thin rule. In the custom game window, Start sits in the footer next to Cancel.
- **On the main menu:** a row's `Confirm` question is a Yes / Cancel box inside the window. Main-menu windows sit under the game's save slot picker and prompts.
- The Custom Game button is made outside the game's camera animation callback, so its label no longer turns into "Tutorial".
- **ModdingToolkit.Testing:** `KitProbe` adds `List`, `Selected`, `RowRect`, `RowsTop`, `BandHeight`, `InfoGap`, `InfoHeight`, `TabStrip`, `TabKeys`, `ClickTabKey`, `StripFolded`, `CustomBlock`, `Confirm`, `ConfirmBox`, `ConfirmArt`, `ConfirmFocus`, `FocusConfirm`, `AnswerConfirm`, `ForcePad`, `HudInset`, `MoneyHud`, `Canvases`, `TitleCentre`, `CloseLabel`, `InputCapture` and `OpenWindows`.

## 0.4.5 (2026-12-17)

The message layer and typed messages. Nothing public from 0.4.4 changed.

- **Typed messages on `ModChannel`:**
  - `On(type, handler)` handles one message type, from other machines and from this one.
  - `ToHost`, `To(peer)`, `ToClients` and `ToPlayer(player)` send `[type][what your write wrote]`.
  - Each returns a `ModSendResult` (`Queued`, `RanHere`, `NoToolkit`, `NotReadyYet`, `NoChannel`, `PeerTooOld`, …) instead of failing silently. Its 0 is `Failed`, so an unset variable never reads as success.
  - `ToPlayer` marks the message for one player, so split-screen machines can tell their players apart.
- **`ModMessage`:** `Type`, `From`, `IsFromHost`, `Target`, `TargetId`, `Reader`, `ReadPlayer()`, `ReadOwnPlayer()` (the authority checks the sender owns that player) and `Reply`.
- **A message for this machine** (`ToHost` on the host, `ToPlayer` to a local player) runs its handler at once, or by the next frame when sent from inside a handler or from another thread, so two handlers that answer each other can't recurse.
- **Raw sends copy the caller's array,** so it can be reused at once.
- **`ModPlayer` state reads:** `Position` (the body, also when seated), `IsDead`, `IsKnockedOut`, `IsSeated` (any seat: vehicles, beds, swings, rides), `InWater` and `InCutscene`. `IsDead` follows the game's death and respawn events, so it stays true after the game removes the dead character. Each is nullable: null means this machine can't know (no character yet, a flag only the host keeps, a game version without it, or a read off the main thread), so a host-side gamemode never mistakes "unknown" for "no".
- **`ModWorld.Travel(player, to)` and `ModWorld.CanTravel(player, to)`:** the game's own trip between the island and Space (game 1.0 and later), as the NPC by the rocket starts it: the job prompt first if needed, the player's Yes/No, everyone's vote, the cutscene. Returns a `ModTravelResult` (`Started`, `RequirementsNotMet`, `QuitJobFirst`, `WaitForEveryone`, `PromptOpen`, `NoRoute`, `Failed`, …). It refuses while anyone has no character, since that leaves the game's vote stuck, and while the player has one of the game's prompts open, which it would replace (another player's travel vote would then count as No).
- **`ModUI.CloneButton(mod, source, label, onClick, placement)`:** a copy of one of the game's buttons with your label and click, the way the toolkit adds its Mods button: the game's look and sounds, a click event of its own, the game's translators removed. `NextToSource` places it after the source and links the arrow keys (copies of one source stay linked in order); `Manual` leaves placing to you. The `ModUIButton` handle has `Button`, `Label`, `Visible`, `Error` and `Dispose`, which puts the neighbours back.
- **`ModChannel.MaxMessageSize`:** what a channel takes from other machines, 1000 bytes to 1 MB (64 KB by default).
- **The message layer:** between 0.4.5 machines every channel send, raw ones included, goes through a paced outbox per machine, so a burst can't overrun the game's transport (on the Crossplay exe an overrun disconnects the player). Sends to older toolkits go out as before, unpaced.
  - Between 0.4.5 machines messages go as plain frames, up to 1000 bytes, and can carry the target player.
  - Ordered, recovered delivery of messages up to 1 MB is built in and passed a two-PC test over the game's direct-IP connection, but stays off by default until it's tested on the Steam and Crossplay connections: hidden option `Network/OrderedDelivery`.
  - Older toolkits get the same frames as before.
- **`ModNotify`: text on a player's screen, prompts and an input line,** in that player's own view (split-screen too), in the game's font:
  - `Show(mod, player, place, text, options)`: the **feed** (8 lines at the left above the minimap, newest at the bottom, each fading after its own time), **Center** (one message, like a countdown) or **UpperCenter** (one headline). A new message in Center or UpperCenter replaces the old. `Seconds` (0: until cleared) and `Color` options; `Clear(mod, player, place)` takes off only that mod's text.
  - `Prompt(mod, player, title, text, choices, done, options)`: the game's own prompt with 0 to 8 choices (0 shows the game's OK; from 4 they stand in two columns). One at a time per player, after any prompt already open. `done` runs exactly once with the choice or how it ended (`Closed`, `ClosedByGame`, `TimedOut`, `PlayerLeft`, `WorldUnloaded`, `NotShown`). `TimeoutSeconds`; the `ModPrompt` handle can `Close()`.
  - `Input(mod, player, label, done, options)`: a text line under the feed (`Custom Text> …`) for player 1, who has the keyboard. Enter sends, Esc cancels; the player's movement and camera are off while typing. `IsTyping` tells other mods to keep their keys off.
  - From the host, `Show`, `Clear` and `Prompt` reach other machines' players (they need toolkit 0.4.5 there, else `PeerTooOld`); a remote prompt's answer comes back to the host, and it times out after 60 s by default.
- **The console window:** the input line has the keys as soon as the window opens (it could need a click after an earlier open), the console key (F6) closes it as well as Esc, and a small X in the corner closes it.

**Fixed**
- ModMap: Space's museum icon (`SpaceMuseum`) is a Museum entry, not a Shop.
- ModMap: `GameSprite("waypoint")` and `GameSprite("player")` are read again in each world instead of keeping the first world's sprite.
- **A game exception passed on by a toolkit patch lost its stack trace** (0.4.1 to 0.4.4). The toolkit's finalizers on `GameplayCameraManager.AssignActive`/`UnassignActive` and `SaveGameManager.ApplyAllSettings` hand the game's own exception on unchanged, but Harmony's rethrow reset its trace to the patched method. So the game's NullReferenceException in `WobblyTerrain.OnApplySettings`, when a world unloads, was logged as if it came from `UnassignActive`. The trace now starts where the game threw. The exception is the same object, with the same type and message.

## 0.4.4 (2026-12-14)

The map's own icons. Nothing public from 0.4.3 changed.

- **`ModMap.Entries`** lists every icon on the current map, the game's and every mod's, as `ModMapEntry`:
  - `Kind` (`ModMapIconKind`: `Player`, `Shop`, `Atm`, `HouseForSale`, `Job`, `Mission` and more), `GameId`, `Category` and `InCategory`;
  - `Title`, `Position`, `Sprite`, `SpriteName`;
  - `Key`, stable across sessions for placed icons;
  - `ModIcon`, `Active`, `GameShows(player)` and `IsFiltered(player)`.

  Also `ModMap.EntriesAvailable`, `EntryAdded` and `EntryRemoved`.
- **`ModMap.AddFilter(mod, name, rule)`** hides icons from local players on the minimap and the full map, taps included. It returns a `ModMapFilter` (`Active`, `Error`, `Refresh`, `Dispose`).
  - Hiding wins over the game's own visibility changes and over other filters.
  - Filters last across worlds.

**Fixed**
- **The `ModInteract` outline could be drawn twice as wide and off its object** (0.4.2 and 0.4.3). It read the camera's unjittered projection, which the game's CTAA anti-aliasing stops updating when it's switched off. After split-screen, that stale matrix kept the half-width aspect. The outline now uses that matrix only when it matches the camera's live one. Seen on 1.0.0.3.

## 0.4.3 (2026-12-14)

Map icons. Nothing public from 0.4.2 changed.

- **`ModMap.Add(mod, name, position, sprite, options)`** puts an icon on the full map and the minimap, and returns a `ModMapIcon` (`Active`, `Error`, `Position`, `Category`, `Show`, `Hide`, `IsShownTo`, `Dispose`). `ModMapIconOptions`: `Title`, `Description`, `Category` (`ModMapCategory`, default `Gameplay`), `ShowTo`, `Follow`, `ClampToMinimapEdge`. Also `ModMap.Available`, `HasMap` and `GameSprite(name)` (`present`, `waypoint`, `player`).
  - Per local player: every local player by default, players who join later included. `Show` and `Hide` change it per player, and return false for remote players.
  - Icons end when their world unloads. An icon added during a loading screen appears once the new world's map is there. A following icon hides while its object is switched off and ends when it's destroyed.

## 0.4.2 (2026-12-14)

Interactable objects. Nothing public from 0.4.1 changed.

- **`ModInteract.Add(mod, name, target, onUse, options)`** makes any object usable with the game's interact key and prompt, and returns a `ModInteractable` (`Active`, `Error`, `Highlight`, `HighlightColor`, `HighlightRimColor`, `PriorityRange`, `IsTargetedBy`, `Dispose`). `ModInteractOptions`: `CanUse`, `Prompt`, `PriorityRange`, `Highlight`, `HighlightColor`, `HighlightRimColor`. Also `ModInteract.Available`, `HighlightAvailable`, `DefaultHighlightColor` and `DefaultHighlightRimColor`.
  - The game's own scan picks the object and shows its prompt, so split-screen, menus, free cam and death behave as for the game's own interactables. `CanUse` is asked again inside the use, because the game reuses a scan for 0.3 s.
  - `PriorityRange`: up close the object beats every game interactable, car seats included; a step away it isn't offered.
  - The outline is hard-edged and drawn on top, in the targeting player's view only, in the game's selected-button colours by default.
  - Destroying the target ends its handle. Colliders and renderers added after `Add` are picked up. Vertex colours on the target's mesh don't tint the outline.

## 0.4.1 (2026-12-14)

Cameras, graphics options, post-processing and time for graphics mods (the graphics overhaul, Disasters). Nothing public from 0.4.0 changed.

- **`ModCameras`**: `All`, `Count`, the `Added` / `Changed` / `Removed` events, and the per-camera, per-frame hooks `OnBeforeRender` / `OnAfterRender`, which return a `ModCameraHook` (`Active`, `Error`, `Dispose`). A hook that throws stops, together with its mod's other hooks of the same name (a save-and-restore pair). `ModCamera` has `Camera`, `LocalPlayerId`, `PlayerLayer`, `Player`, `IsValid`, `InAmbientTrigger` and `GameCamera`. The before-hook runs after the game's own per-camera fog and light writes and before the reflection probes, which a subscriber to the game's camera event can't do.
- **`ModGraphics`**: `Options` (quality level, anti-aliasing as `ModAntialiasing`, shadows, render distance, HDR, reflections), and the `QualityReset` / `Applied` events around the game's settings apply.
- **`ModPostFx.AddVolume`**: a mod's post-processing volume on every gameplay camera, returned as a `ModVolume` (`Priority`, `Weight`, `SetWeight(camera, w)`, `Enabled`, `For(camera)`, `Dispose`).
- **`ModTime`**: `TimeOfDay`, `IsDay`, `HasCycle`, `Sun`, `Moon`, `DayChanged` (not raised while a world loads).
- **`ModPlayer.ShakeCamera(seconds, strength, buildUp)`**.

- **Fix: per-world settings could go stale on clients of the Crossplay (EOS) exe.** That build's "reliable" delivery doesn't keep order, so after a lost packet a client could keep an older value until the next change, or, with a large snapshot, until the world reloaded. A new format fixes it: numbered snapshots, applied once complete and only if newer. Clients read it now; hosts send it to clients with 0.4.1 or later once it has been tested between two machines (until then hosts send the old format). Clients with 0.3.x or 0.4.0 always get the old format, and a 0.4.1 client still reads it from an older host.
  - The new format is also paced (about 2 KB per client per frame) and recovers a lost message: the host names its latest snapshot every 5 s, and a client missing it asks again. On the Steam exe a full send queue drops messages without an error.
  - Changed values reach clients up to 0.2 s after they're set, several at once. On a 0.4.1 client a change applies as one update, so a value set and set back within that time fires no Changed there.

## 0.4.0 (2026-12-13)

Shared building blocks so a game update gets fixed once, in the toolkit, instead of in every mod. Everything below is new; nothing public from 0.3 changed, so mods built against 0.3 keep working (tested with Playable Area Expansion 1.0.0 and 1.1.0).

- **Patch groups**: `ModPatches.Group(mod, name, g => ...)` returns a `PatchGroup` (`Active`, `Error`, `Harmony`, `Optional`, `Children`, and lookups that throw clear errors: `Method`, `MethodNoArgs`, `Type`, `Field`, `Property`, `Need`). A group whose setup throws removes its own patches and stays off; the rest of the mod works. Off groups are shown on the mod's settings pages, in a debug screen section and in the console's `mods` command. Each group has its own Harmony id (`<guid>.<name>`, children `<parent id>.<name>`); a second top-level group with a name the mod already used throws, a second child with the same name is off without running (its parent stays on), and a group whose Harmony id another mod already uses is off without running. Removing a failed group's patches goes method by method, so one that can't be removed doesn't keep the others in place, and any left are logged.
- **The automatic `PatchAll` is all-or-nothing**: a failing patch class no longer leaves the earlier ones applied. New `ToolkitMod.PatchesActive`. The Harmony id stays the mod's GUID.
- **`ModSafe.Run` / `ModSafe.Get` / `ModSafe.Report` / `ModSafe.FailureCount`** (`Report` is for your own catch blocks, e.g. a prefix with `ref` parameters), and `ManualLogSource.LogOnce` / `ResetOnce` (in `ModLog`).
- **`ModWorld`**: `Available`, `Kind` (`WorldKind`), `IsFreeRoam`, `IsFreemode`, `SaveSlot`, and the `Loaded` / `Unloading` events. Driven by the game's own scene-load hooks on every supported build. `Unloading` also fires when the game quits; inside its handlers `Kind`, `IsFreeRoam` and `ActiveHere` still describe the world that's ending. A handler that loads a scene from `Loaded` or `ActiveHereChanged` gets the matching `Unloading` after every handler has run. Arcade is read from the game's `ArcadeMode.Game`, so stale lobby data can't make the island read as arcade.
- **`ModScope`**: `Begin(mod, name)` or `Begin(worldConfigFile, name)`, `Add(object)`, `OnEnd(undo)`, `End()`; ends by itself on unload, or when the mod stops being active here.
- **`WorldConfigFile.ActiveHere`** and **`ActiveHereChanged`**.
- **Players and peers**: `Net.PlayerFor`, `Net.PlayerById`, `Net.HostHasMod`, `ModPlayer.Peer`, `ModPlayer.HasMod`, `ModPeer.HasMod`. `HasMod` and `HostHasMod` count ToolkitMods and ModdingToolkit itself, the same on every machine. `ModPlayer.Peer` is known on the host only: on a client every remote player's is null.
- **`Achievements.SwitchOffInMyWorld(mod, reason)`** marks the world this machine keeps its local players' characters in, and returns whether it carries the mark. On the host or offline it's the same as `SwitchOffInThisWorld`. On an online client it marks the client's own world (the slot picked before joining): it backs the slot up the first time (or reuses a backup made since the game's last save), merges the mark into that slot's toolkit file on disk, keeping every other key, and takes effect the next time the client loads that world itself. It refuses a slot without `SlotInfo.sav` (the toolkit would treat its file as an abandoned world's) and the world loaded on this machine.
- **`ModSaves.BackupMyWorld(mod, reason)`** copies this machine's save slot to `CWAN-backups/SaveSlot_N-<time>`, as the achievements mark does, and returns the folder, or null on failure.
- **`ModSaves.SaveNow(mod, done)`** asks the game to save and calls `done(true)` once a save that started after the call has rewritten this machine's slot, or `done(false)` after 30 s, when no slot is active, or when the active slot changes first. It asks again while the game skips saves: during a loading screen, while the previous save finishes (game 1.1 and later), and within 10 s of the last save (0.9 and 1.0). Requests waiting at the same time share one save. The callback runs on the main thread, never inside the call.
- **Fix**: a per-world value read from the world's file or received from the host that the setting doesn't accept (out of range, not in the list) loads as the default instead of being used as is. The host now sends clients the values it uses, so both read a bad file the same way. The acceptable values are known from the moment of `Bind`, so a setting bound while a world is loaded is checked too.
- **Fix**: on 0.9.6.5 the main menu's Mods button sat below Options, overlapping it, and partly off screen at 1920x1080. That menu has no layout row, so the button now joins Options and Quit by hand: Options moves one step left and Mods takes its place.
- **Fix**: quitting the game from a world writes the per-world values that `Unloading` handlers and scope undos changed; before, they were lost.
- The console's `scene` command prints `ModWorld`'s view.

## 0.3.1

Fixes for game 0.9.6.5. Nothing changes on 1.0 and later.

- The Mods window now works on 0.9. That game's Options screen has no controller button hints, so the window reads B itself, as the game does there; A presses the selected button.
- The mod channel can send on 0.9. 0.3.0 called a send overload that 0.9 lacks, so on 0.9 no channel message went out, from the host or from a client. Now the toolkit picks whichever overload the game has. Not tried in a 0.9 online session yet.

## 0.3.0

Shared building blocks for mods that need menus, settings or multiplayer. Everything below is new; the 0.1/0.2 API (`ToolkitMod`, `GameInfo`, `[TestedGameVersions]`) is unchanged, so mods built against it keep working.

Tested on game 1.0, 1.1 and 1.2. On 0.9 everything loads except the Mods window, which switches itself off (that game version lacks a field it needs); the save redirect for CWAN copies works there as before.

- **Mods window**, built from the game's Options screen art, with a list of mods on the left and the chosen mod's settings on the right. Two tabs:
  - **All worlds** (main menu > Mods, and pause > Mods): settings for this PC. `ModSettings.AddPage` builds a page from toggles, choices and sliders on your `ConfigEntry`s; `ModSettings.AddConfig` builds one from your BepInEx config.
  - **This world** (pause > Mods, for player 1 on the host): settings stored in the loaded world. `ModSettings.AddWorldPage` builds a page on your `WorldSetting`s.
  Edits are written on Apply only; Cancel and Default work as on the game's own Options. Characters the game's font lacks show as `?`.
  Pages can also have `Header` rows (section titles) and `Note` rows (wrapping text); the controller skips both. The main menu's Mods button joins the bottom row, whose buttons shrink evenly when they no longer fit.
- **In-game mods menu**, one per local player, on the game's own Sandbox menu screen, in free-roam worlds. Opens with R3 on a controller or Tab on the keyboard (the game's SandboxMenu action, which only arcade uses), or F2. `ModMenu.Add` gives your mod a page of buttons, toggles, choices, steppers, text and sub-pages, built for the player who opened it. A mod that uses activation is listed only in worlds where it's on.
- **Per-world settings**: `WorldConfig.For(mod).Bind(...)`, stored in the save slot's folder (`GameSaves/SaveSlot_N/Mods/<GUID>.cfg`), so each world keeps its own values. Overloads with an `AcceptableValueBase` limit what the console's `config` accepts, and clamp values set by code. `UseActivation()` adds an "Active in this world" switch, off in every world until turned on. `UseActivation(label, confirmOn)` asks before switching on: Apply shows the text with Turn on / Cancel. `ConfirmChanges(text)` does the same for any change to the mod's other world settings (Apply / Cancel), for settings costly to change by accident. The host sends its values to modded clients, where they're read-only.
- **Network facade**: `Net.IsAuthority`, `IsOffline`, `IsOnlineClient`, `InSession`, `LocalPlayers`, `Players`, and `ModPlayer` handles (`IsPrimary`, `CanChangeHostRules`, and `NetworkId`, which every machine in the session sees the same, so mods use it to name a player in channel messages). `[ModNetwork(NetworkSide.Host)]` declares which machines a mod must be on.
- **Mod channel**: `Net.Channel(mod)` sends byte payloads between the host and modded clients over one custom message id (227). The host says hello to each player who joins; only players whose game answered get channel traffic.
- **Debug screen** on F3: game, session and world info, and one panel per local player (position, chunk, ground height, speed, vehicle, map marker, what the camera looks at). F3+C copies a `tp x y z` line. `DebugScreen.AddSection` / `AddPlayerSection` add your own lines.
- **Console** on F6 (key and an on/off switch on the toolkit's settings page): a window over the top of the screen with the game's and mods' log, coloured by level, scrollable, and selectable with the mouse (Ctrl+C or right-click copies; Copy copies everything). Monospace font, input history on Up/Down, paste works. While it's open the cursor shows and typing reaches nothing in the game. It replaces the game's own F6 popup. `ModConsole.Add` registers a command; arguments are parsed with the invariant culture, and `tp 10,10,10` works as well as `tp 10 10 10`. Built-in: `help`, `pos`, `mods`, `scene`, `slot`, `net`, `debug`, and `config`, which reads and changes any mod's settings (`config`, `config <mod>`, `config <mod> <setting> [<value>]`), per-world ones for player 1 on the host.
- **Achievements switch-off**: `Achievements.SwitchOffInThisWorld(mod, reason)` turns Steam achievements off for the loaded world, for good, and backs the world's save slot up the first time. Stored in the toolkit's own per-world file, so modded clients follow the host. `OffInThisWorld`, `OffReason`, `Changed` and `Available` for UIs; one line in the F3 screen. Three Harmony prefixes (`AchievementManager.UnlockAchievement` and `LockAchievement`, `SteamAchievementManager.UpdateAchievementToken`) run on every machine. The host reads the world's mark before deciding, even mid-load; a modded client holds achievements back until the host's world values arrive (the game grants the lasting ones again on the next load). The console's `config` shows the mark but can't change it. Mods that don't call it leave achievements alone.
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
