# GTA V Enhanced with a wheel and road feel

This guide sets up a Logitech G27, or a wheel like it, for GTA V Enhanced (`GTA5_Enhanced.exe`), and makes the
wheel feel the road from the game's telemetry. GTA V Legacy (`GTA5.exe`) works the same way. Do the steps in
order. They take about 15 minutes.

Steps 5 to 7 are optional. They give the wheel the feel of the road and the hits from the game's telemetry. Without
them, the wheel plays the game's own rumble.

To drive with telemetry, press **Install** on the GTA V page and play story mode. Before you play GTA Online, press
**Remove**: x360ce does not take the mods out by itself.

Unzip x360ce into a folder of its own, such as `C:\Program Files\Jocys.com\x360ce`, and start `x360ce.exe` from there.
The steps name the folder of the Steam copy of the game, `c:\SteamLibrary\steamapps\common\Grand Theft Auto V Enhanced`.
Yours may be elsewhere.

## 1. Add the game

1. Open the **Games** tab.
2. Press **Add...**.
3. Choose `GTA5_Enhanced.exe` in the game's folder, such as
   `c:\SteamLibrary\steamapps\common\Grand Theft Auto V Enhanced`.
4. Select the game in the list.

   ![The Games tab, marked: 1, the Games tab; 2, Add...; 4, the GTA5_Enhanced.exe row, selected, with GTA5_Enhanced.exe - Grand Theft Auto V Enhanced in the Game box at the top](.attachments/x360ce-v4-gta5-games-list.png)

The **Game** box at the top now shows `GTA5_Enhanced.exe - Grand Theft Auto V`. Every setting below is kept for
this game alone.

## 2. Map the wheel and the pedals

1. Open the **Controller 1** tab.
2. Press **Add...**, select the wheel and press **Add Selected Device**.
3. Check that the wheel's row is ticked in **Enabled**.

   ![Controller 1 with the G27 mapped, marked: 1, the Controller 1 tab; 2, Add...; 3, the wheel's Enabled box. The wheel is on Stick Axis X, the pedals on the two triggers](.attachments/x360ce-v4-gta5-general.png)

x360ce maps a G27 by itself: the wheel to the left stick, the gas pedal to the right trigger, the brake pedal to the
left trigger, and the buttons. To change a mapping, open the list beside its name on the **General** page.

### Steering

1. Open the **Left Stick** page.
2. In **X - Horizontal Axis**, open **Apply Preset** and choose `1% DeadZone, 100% Controller Anti-DeadZone`.

   ![The Left Stick page after the preset, marked: 1, the Left Stick tab; 2, Apply Preset on the X axis. Anti-Dead Zone shows 24 %](.attachments/x360ce-v4-gta5-left-stick.png)

The car now answers the smallest turn of the wheel.

### Pedals

GTA V ignores the first part of a trigger's travel. **Anti-Dead Zone** skips that part, so the car answers the
lightest press.

1. Open the **Triggers** page.
2. In **Left Trigger** (the brake), set **Anti-Dead Zone** to 24 %: move the slider, or type `61` in the box beside
   it.
3. In **Right Trigger** (the gas), set it to 24 % too.

   ![The Triggers page, marked: 1, the Triggers tab; 2 and 3, the Anti-Dead Zone box of each trigger, 61, which is 24 %](.attachments/x360ce-v4-gta5-triggers.png)

4. Later, in the game, stop the car and press the gas as lightly as you can.
   - The car does not move: raise **Anti-Dead Zone** by 2 % and try again.
   - The car jumps forward at the first touch: lower it by 2 %.
5. Do the same for the brake.
6. If the car creeps with both pedals released, raise **Dead Zone** to 1 %.

24 % is a starting value that is easy to remember. No exact figure for GTA V has been published, so check it with
step 4.

## 3. Set the wheel's range and centre

1. Open the **Wheel** page.
2. Tick **Centering spring**. The game's telemetry reaches the wheel only while it is ticked.
3. In **Car**, choose **Family car, 100 km/h (ISO 13674-1 weave test, measured)**.
4. In **Wheel range**, choose **900° - Road and sports cars**.
5. Press **Auto** with your hands off the wheel. The wheel turns to both stops and x360ce sets **Friction**.

   ![The Wheel page: Centering spring ticked, the family car, and Wheel range 900°](.attachments/x360ce-v4-gta5-wheel.png)

How the centering spring works: [How a real car centres its steering wheel](Help.WheelCentering.md).

## 4. Set force feedback

1. Open the **Force Feedback** page.
2. Tick **Enable**.
3. In **Effects Type**, choose **Constant**.

   ![The Force Feedback page, marked: 1, the Force Feedback tab; 2, Enable, ticked; 3, Effects Type, Constant](.attachments/x360ce-v4-gta5-force-feedback.png)

While telemetry arrives, the road and the hits come from telemetry, and the game's own rumble is not played. When no
telemetry arrives, the game's rumble plays. If it is too strong then, lower **Strength** under **Left Motor**.

## 5. Install the telemetry script (Optional)

1. Open the **Games** tab and select the game.
2. Under the list, open the **Wheel Telemetry Games** tab, then its **GTA V** page.
3. Read the three warnings, in yellow above the page's steps.

   ![The Wheel Telemetry Games tab's GTA V page, marked: 2, the Wheel Telemetry Games tab; 3, the three warnings. Open game folder, Download, Install, Remove, Play Story Mode (no BattlEye) and Port are at the top](.attachments/x360ce-v4-gta5-wheel-telemetry-games.png)

4. Press **Download**, at the top of the page. x360ce gets the latest Script Hook V from
   [its author's page](https://www.dev-c.com/gtav/scripthookv/) and the latest Script Hook V .NET Enhanced from
   [its releases on GitHub](https://github.com/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases), their official
   sources. Each mod's line says **Downloading…** until it is done.
5. Check that each mod's line names the release x360ce downloaded.

   ![The GTA V page after Download, marked: 4, Download; 5, each mod's line, which names the release x360ce downloaded](.attachments/x360ce-v4-gta5-download.png)

6. Leave **Port**, beside the buttons, at `37150`.
7. Press **Install**. x360ce copies the mods and Script Hook V's `args.txt` into the game's folder, and the telemetry
   script and its settings into the `scripts` folder there. `args.txt` switches BattlEye off, so the game plays story
   mode only.
8. Check that each mod's line says **Installed** and lists its files (including `xinput1_4.dll` and `args.txt` for Script Hook V).

   ![The GTA V page after Install, marked: 6, Port 37150; 7, Install; 8, each mod's line showing its installed files including xinput1_4.dll](.attachments/x360ce-v4-gta5-install.png)

x360ce does not include the mods: **Download** gets them from their authors. For GTA V Legacy, the page names
Community Script Hook V .NET 3 instead, from
[its releases on GitHub](https://github.com/scripthookvdotnet/scripthookvdotnet/releases).

**Install** copies only the files the game needs: `ScriptHookV.dll`, its loader `xinput1_4.dll` (`dinput8.dll` for
Legacy) and `args.txt` from Script Hook V, and `ScriptHookVDotNet.asi` with the DLLs and settings file it needs from
Script Hook V .NET. x360ce keeps its own copy of them in its settings folder, such as
`C:\ProgramData\X360CE\PluginData\WheelTelemetry.Games\Mods`. x360ce moves no file by itself: the mods stay in the
game's folder until you press **Remove**. Steam's **Verify integrity of game files** checks only the game's own files,
so it leaves the mods there too.

If the **Wheel Telemetry Games** tab is missing, open **Options**, then **Plugins**, and check that the
**WheelTelemetry.Games** row is ticked in **Enabled**.

![Options, Plugins, marked: the Options tab, the Plugins page, and the Enabled box of the WheelTelemetry.Games row, ticked and Loaded](.attachments/x360ce-v4-gta5-options-plugins.png)

## 6. Set the road feel (Optional)

1. Open **Controller 1**, then the **Game Telemetry** page.
2. Keep **Enable live game telemetry** ticked.
3. Keep **Listen port** at `37150`.
4. In **Road and impact feel from**, choose **Telemetry**.
5. To feel kerbs harder or softer, move **Curb bumps**.
6. Press **Save All** at the top.

## 7. Check that telemetry arrives (Optional)

1. On the **GTA V** page, check that each mod's line says **Installed**. If you pressed **Remove** since, press
   **Install** again.
2. Press **Play Story Mode (no BattlEye)** beside the **Game** list at the top of x360ce (before **Add Game...**),
   or on the **GTA V** page. It starts `PlayGTAV.exe` in the same folder with `-nobattleye`.

   ![The Game bar at the top of x360ce, marked: 2, Play Story Mode (no BattlEye) beside the Game dropdown and before Add Game...](.attachments/x360ce-v4-gta5-play-story-mode.png)

3. Load story mode and drive a car.
4. Look at **Live Telemetry** on the **Game Telemetry** page.

   ![The Game Telemetry page while a car drives, marked: 4, the Game Telemetry tab and Live Telemetry's first line, Forza Data Out - 96 km/h (50 Hz), with speed, grip, lateral G and engine RPM under it](.attachments/x360ce-v4-gta5-game-telemetry.png)

The first line names the format, the speed and the packets a second, such as `Forza Data Out - 97 km/h (50 Hz)`.
GTA V's script sends its telemetry in Forza's format. **Waiting for game telemetry...** means nothing arrives yet:
see [Troubleshooting](#troubleshooting).

The lights on the wheel show the engine's revs:

- Below half revs, they are off.
- As the revs rise, the lights come on in pairs, from green at both ends to red in the middle.
- All the lights flash at the rev limit: time to shift up.

GTA V shifts gears by itself, at about the moment every light is lit. The lights show only the revs. They do not
say whether the gear is the best one.

### Before you play GTA Online

1. Close the game.
2. On the **GTA V** page, press **Remove**. x360ce takes the mods, `args.txt` and the telemetry script out of the
   game's folder, and keeps its copy, so **Install** needs no new download. Each mod's line names its release again.

   ![The GTA V page after Remove, marked: 2, Remove. Each mod's line names the release x360ce keeps](.attachments/x360ce-v4-gta5-remove.png)

3. Start GTA Online as usual. To drive story mode with telemetry again, press **Install** first.

Rockstar can ban a player for mods, and x360ce cannot promise it will not.

## 8. Record a report

When something feels wrong, record it and attach the file to a GitHub issue:
[Record a problem with controller mapping](Help.CrashDetails.md#2-record-a-problem-with-controller-mapping).
Drive while it records, so the recording holds the telemetry and the forces.

## Troubleshooting

**The wheel turns only 270° in the game.** Logitech's software sets its own range when the game comes to the front.
x360ce sends 900° again at once. If the range stays at 270°, choose **900° - Road and sports cars** in **Wheel
range** again, or set 900° in the wheel's own software.

**Nothing arrives.**

- Check that the line under the status on the **Game Telemetry** page names port 37150, and that no other program
  holds it.
- After a game update, Script Hook V works only once its own update for that game version is out. Press **Download**
  again, then **Install**.
- Script Hook V .NET writes `ScriptHookVDotNet.log` in the game's folder. An error about `x360ce.Telemetry.3.cs` there
  says why the script did not start.

**The shift lights stay dark.** Tick **RGB strip** on the **Wheel** page. The lights follow the engine's RPM from
telemetry, so they light only while telemetry arrives. Press **Test** beside them to check the lights without the
game.

**The wheel kicks at each gear change.** The game's own rumble is playing. Choose **Telemetry** in **Road and impact
feel from**. If you choose **Both** or **Game**, set **Gear change** to 0 %.

**The car does not move until the pedal is half down.** Check that the gas and the brake are separate pedals: see
[Gas and brake pedals are combined](Help.v4.md#gas-and-brake-pedals-are-combined-how-can-i-separate-them). Then
set **Anti-Dead Zone** again, as in [Pedals](#pedals).

**To remove the mods.** Close the game and press **Remove** on the **GTA V** page. A mod file x360ce has no copy
of, such as one you unzipped there yourself, moves into x360ce's copy rather than being deleted. To remove x360ce's
copy too, delete its folder, such as `C:\ProgramData\X360CE\PluginData\WheelTelemetry.Games\Mods`.
