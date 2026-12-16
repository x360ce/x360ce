# TODO and Known issues

## Requested features

- Record controller actions over time, so a player can see their actions per minute.
- Install and update through winget.
- Publish a nightly build as a GitHub pre-release, made by a GitHub Actions workflow.
- Publish `docs/` as a website (MkDocs Material on GitHub Pages).

## Known issues

- After Repair, Remove Leftover Pads, a reorder or a virtual controller made again, a game's steady rumble stays off until the game sends it again.
- A crash inside Microsoft's XInput driver ends the program.
- The `[Issues]` tab asks everybody for Microsoft’s C++ runtime, though only games with `Library` emulation still need it.
- HID Hide 1.5.230 and older drop a controller hidden at start from Raw Input until it is plugged in again; x360ce works around it until HID Hide pull request 226 ships.
- A removed stale virtual controller record keeps its device open until the program closes, one handle per record.
- A pad whose force feedback keeps failing on one motor plays neither motor.
- The online database stores an uploaded setting under a new ID, so the next upload adds another row and a Delete finds nothing.
- Some parts x360ce carries have no confirmed licence yet, so the About page leaves them out; `Resources/Licenses/README.md` lists them.
- Some texts built in code are English in every language: issue texts put together from parts, the Wheel Telemetry and Fitness Machine pages, the lists of the Advanced and Directional Input pages, the notes the mapping menu leaves in the status bar and most messages; issue names and a plugin's page follow a change of language only after a restart.
- The Games page's four columns of x360ce 3 settings lie side by side whatever the window's width, as wide as their group captions; a longer translation is kept within the smallest window only by its words.

## Settings to finish

A setting that cannot work is greyed out or read-only, with the reason. A setting nothing reads or saves may be removed. Settings only x360ce 3 uses are kept, so its settings in the cloud database stay as they are. This version writes no `x360ce.ini`; anything it must keep goes in its own settings files.

Force feedback:

1. A pad that refuses an effect type could be retried with the matching "2" type. Needs a pad that refuses.
2. Grey out what a device cannot use: everything but `[Pass Through]` for a device without force feedback, and the right motor's strength and direction and `[Swap Motors]` for a one-motor device. The right motor's period still counts, because the two motors make one effect.
3. Grey out the Test motor sliders when nothing they send reaches a device. Where they go depends on the emulation type.

x360ce 3 settings:

4. `[Axis to D-Pad]` could work for virtual controllers. x360ce 3 turned the device's X and Y axes into the D-pad and stopped sending both thumbsticks while it was on. Its X looks reversed (`Native/x360ce/Controller.cpp`).
5. `Library` emulation makes this version do nothing for a game: it loads the library only to show states. Decide whether `[Games]` should still offer it. The architecture issue still checks `Library` games. If it is kept and made to work, the library needs a way to hear of a settings change.
6. `[Pass Through ID]`, `[Combine this controller]` and `[Combine Into]` have no column in the settings, so they are lost on reload and not kept for x360ce 3 either. Add the columns or remove them.
7. `[Games]` tab: `[Hook Mask]`, `[XInput Files]`, `[DInput File]`, fake VID and PID, `[Timeout]`, `[XInput Path]` and the DInput file name are x360ce 3 only. Grey them out with the reason. `[Other Options]` holds them beside `[Emulation]`, which works, so it needs a new layout.

Other settings:

8. Nothing reads `[Load Settings from Cloud]` or the hidden Remote controllers group. Make them work or remove them.
9. `[Auto Map]` is greyed out. Build it, so a device is mapped when a game starts (the call to `MainForm.AutoConfigure` in `DInputHelper.Step1.UpdateDevices.cs` is commented out), or remove it. `[Exclude Supplemental Devices]` and `[Exclude Virtual Devices]` are read only by Auto Map's code, so they go with it; until then, grey them out with the reason.
10. A plugin cannot say that one of its settings needs another. Add that to the plugin contract, so the Test Controller can grey out what does nothing.
