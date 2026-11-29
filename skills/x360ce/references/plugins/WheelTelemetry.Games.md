# WheelTelemetry.Games

An x360ce plugin. How plugins work, and how to write one: ../plugins.md.

- Source: embedded in x360ce.exe
- Signed by: part of x360ce
- State: loaded

## Wheel Telemetry Games

- Kind: game plugin (`IPluginGame`), a tab named Wheel Telemetry Games on the Games tab while a game it is for is selected.
- Its page: WheelTelemetryGamesPage, then Help with the text below.
- Custom launch: implements `IPluginGameLaunch`, showing a launch button beside the Game list at the top while a game that needs it is selected.

Helps a game send its telemetry to x360ce's Wheel Telemetry plugin, so your wheel feels the road. Its games: GTA V (Legacy and Enhanced), Forza Horizon 6 and F1 25. Each game's own steps are on its page; these are the steps for every game.

**Read the warnings first.** A game's page shows them in yellow, above its steps. GTA V needs mods, and GTA Online does not allow them. While the mods are installed, Script Hook V's args.txt switches BattlEye off, so the game plays story mode only. Press Remove before you play GTA Online: x360ce does not take the mods out by itself. Rockstar can ban a player for mods, and x360ce cannot promise it will not.

1. On the Options tab's Plugins page, keep Enabled ticked on the WheelTelemetry.Games row. It is so at first.
2. On the Games tab, press Add... and choose the game's program file, or press Scan.
3. Select the game in the list.
4. Under the list, open the Wheel Telemetry Games tab. Its first page is named after the game.
5. Read the warnings, in yellow above the page's steps.
6. Do the page's steps in order. For a game with mods, press Download at the top of the page: x360ce gets each mod from its official source and keeps the files the game needs in its own folder. Each mod's line then names the release it downloaded. x360ce does not include mods.
7. Where the page has Install, beside Open game folder, press it. It copies into the game's folder only the telemetry script and, for a game with mods, x360ce's copy of each mod. Remove deletes them from the game's folder and keeps x360ce's copy, so Install needs no new download. x360ce moves no file by itself.
8. Leave Port, beside the buttons, at 37150, where x360ce's Wheel Telemetry plugin listens. A game set in its own menus is given the port in its steps.
9. Open the controller tab your wheel is mapped to, such as Controller 1. Its device list shows the wheel, ticked.
10. On its Wheel tab, tick Centering spring. x360ce uses a game's telemetry only while the centering spring is on, for a wheel with force feedback.
11. On its Game Telemetry tab, on the Telemetry page, keep Enable live game telemetry ticked and Listen port at 37150, the port the game sends to. Both are so at first.
12. Start the game and drive. For a game that needs a custom launch (such as GTA V starting PlayGTAV.exe with -nobattleye), press Play Story Mode (no BattlEye) beside the Game list at the top of x360ce, or on the game's page. A game with mods plays story mode only while they are installed.
13. On the Game Telemetry tab, Live Telemetry shows the format, the speed and the packets a second, such as Forza Data Out - 72 km/h (60 Hz). It says Waiting for game telemetry... until packets arrive.

**When nothing arrives**

- The game and Listen port must name the same port. The line under the status says whether another program holds it.
- The game sends to 127.0.0.1, this computer, so no firewall rule is needed.
- Forza Horizon 6 from the Microsoft Store or the Xbox app needs the one command its page shows.
- F1 25 sends what x360ce reads with UDP Format 2025.
- GTA V: after the game is updated, Script Hook V works again only once its own update for that game version is out. Press Download again, then Install. Script Hook V .NET writes ScriptHookVDotNet.log in the game's folder; an error about x360ce.Telemetry.3.cs there says why the script did not start.

**To remove everything**

1. Close the game and press Remove on the game's page. A mod file x360ce has no copy of, such as one you unzipped there yourself, moves into x360ce's copy rather than being deleted.
2. To remove x360ce's copy of the mods too, delete its Mods folder, such as C:\ProgramData\X360CE\PluginData\WheelTelemetry.Games\Mods.
3. In a game set in its own menus, switch its telemetry off there.
4. On the Options tab's Plugins page, untick Enabled on the WheelTelemetry.Games row.
