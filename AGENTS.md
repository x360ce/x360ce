==== START OF INSTRUCTIONS FROM: developer.instructions.md ====

# Instructions from: developer.instructions.md

# Developer-Provided Context

Use only C# language features up to and including version 7.3; do not use any features introduced in C# 8.0 or later.

## The engine and the interface are separate, and the engine never waits

The engine — `RefreshAllThread` in `App.v4/Common/DInput/DInputHelper.cs` and its six
`DInputHelper.Step*` files — reads hardware and produces controller state at **up to 1000
cycles a second**. The interface draws at about 10. They are separate on purpose, and the
separation is only real while the engine can complete a cycle without the interface's
permission.

**Rule: nothing on the engine path may wait for the interface thread, and nothing on it may
take a lock the interface thread also takes.** One blocked cycle at 1000 Hz is not a pause,
it is the whole budget.

This has been broken repeatedly, always the same way: a crash was fixed by adding a lock or
a marshalled call, and the rate fell from about 1000 Hz to single digits. Before changing
anything reachable from `RefreshAllThread`, or anything the engine calls, check every line
against this list:

- **No `lock` taken by both the engine and the interface.** `BindingListInvoked` holds
  `OneChangeAtTheTime` on the interface thread for the whole of each delivered notification.
  An engine-side `lock` on it blocks the engine for as long as the interface is drawing.
- **No synchronous marshalling.** `Control.Invoke`, `Task.RunSynchronously(uiScheduler)`,
  `Wait()`, `Result`, or anything else that blocks until the interface answers.
- **No work moved above the guard that used to skip it.** Hoisting a lookup out of an
  `if (hasForceFeedback)` or `if (mapped)` makes every device pay it on every cycle. A call
  that was cheap once a second is not cheap a thousand times a second.
- **No allocation or copy added per cycle.** `ItemsToArraySynchronized()` locks and copies the
  whole list. Calling it once per device per cycle is a cost; calling it for devices that do
  not need the answer is waste.
- **No exception thrown per cycle**, and no cost that grows with the number of devices.

### How to check it before saying it is done

1. `dotnet` cannot build this solution — use `Tests\Run-Tests.ps1`. Run
   `EngineFrequencyTest`, which measures the engine's rate with the interface idle and busy,
   over **both** the synchronous and the asynchronous marshalling paths. `UserDevices.Items`
   uses the asynchronous one (`SettingsManager.cs` sets `AsynchronousInvoke = true`), so a
   change that only slows that path must still fail a test.
2. Then run the program and read **HW Hz** in the status bar with a controller connected. It
   must sit near the polling rate chosen on the Options page. A drop to single or double
   digits means the engine is waiting on something. `EngineRateTest` does this and is tagged
   `ui-interactive`.

A measurement is not optional for a change on this path. Two of these regressions passed the
whole test suite and were caught by a person looking at the status bar.

## No crash passes unseen

A test run fails when Windows logged a crash or hang of x360ce, the test host or a program run
from the repository while it ran (`Tests/TestInfrastructure/CrashLog.cs`, `TestRun.Cleanup`), and
writes them to `Tests/TestResults/WindowsCrashes.txt`. A test that crashes a process on purpose
calls `CrashLog.Expect` first; a test that starts a program checks its exit code with
`CrashLog.AssertExitedCleanly` (`Ui.CloseApp` does), because a crash of a program a test starts can
reach no log at all. After running the real program by hand, read the Windows Application log for
its crashes too: a crash while closing shows nothing on screen.

## The HID Hide Raw Input workaround goes when HID Hide is fixed

HID Hide 1.5.230 and older refuse Windows' own Raw Input open of a hidden controller, and Windows then
leaves the controller out of Raw Input until it is plugged in again, even after it is shown. Three parts
of x360ce work around it, and each carries the tag `HidHide-RawInput-Workaround` in its doc comment:

1. `AppHelper.ShowHiddenForRawInputStart` and `HideAgainAfterRawInputStart`, called around
   `StartLoops` in `MainForm`.
2. `UserDevice.DirectInputTwin` and the stand-ins in `DeviceRouting` (`MappedStandsIn`,
   `RowStandIns`), read in `DInputHelper.Step2` and `Step3`.
3. `App.v4/Issues/RawInputMissingIssue.cs`.

The fix proposed to HID Hide is pull request 226 (https://github.com/nefarius/HidHide/pull/226). Check
it when a release branch is made and whenever you change any tagged code:

1. `GET https://api.github.com/repos/nefarius/HidHide/pulls/226`: note `merged` and `merge_commit_sha`.
   An open pull request has a `merge_commit_sha` too, from GitHub's test merge; use it only when `merged`
   is true.
2. If merged, `GET https://api.github.com/repos/nefarius/HidHide/releases/latest`, then
   `GET https://api.github.com/repos/nefarius/HidHide/compare/{tag_name}...{merge_commit_sha}`.
   A `status` of `behind` or `identical` means that release contains the fix.
3. If it was closed without merging, read its last comments and the newer HID Hide release notes: the
   fix may have landed another way. If it has not, the workaround stays.

When a released HID Hide contains the fix, remove all three parts with their tests, in one change:
search for the tag, delete what carries it, build, and let the compiler find the remaining callers. Then
remove this section and the matching line in `docs/TODO.md`, add one changelog line, and make
`HidHideSetupClient.Outdated` report any HID Hide older than the fixed release, so users with an older
copy are told to update.

## Changelog lines are short

`App.v4/Documents/ChangeLog.txt` is read by people who are not technical. A line names what
the reader gets or what stopped hurting, and nothing else, the way the oldest entries at the
end of the file do: "Fixed: Recording.", "Added: Help tab added.", "Changed: Supports
hot-plugging USB devices."

- One short sentence, under about twelve words. "Off by default." may follow as a second.
- No cause, no mechanism, no reasoning, no reporter. Those belong in the commit message and
  the pull request.
- A feature added and reshaped in the same unreleased version gets one Added line for its
  final state, never a Changed line about an earlier shape.
- Read the end of the file before writing a line, and match it.

## Versioning

Versions are `Major.Minor.Patch.0`; the fourth number is always 0. Each application line is
versioned on its own: v4 in `App.v4/Properties/AssemblyInfo.cs`, v3 in
`App.v3/Properties/AssemblyInfo.cs`. Within a release the patch number rises by one for every
changelog line the release carries, so the changelog, the assembly version and the version line
in `README.MD` are written together.

## The AI skill in `skills/x360ce/`

`skills/x360ce/` is the skill the program installs for AI agents, kept where skill sites and installers find it in
the repository. Only `SKILL.md` is written by hand. Every v4 build runs `x360ce.exe -Skill=skills`, which writes
the program's version into `SKILL.md` and both programs' help into `references/help-v3.md` and `help-v4.md`; each
program's `x360ce.exe /ExportUi` writes its `references/ui-tree-v3.*` or `ui-tree-v4.*`. The v4 program carries all
of them (`App.v4/Mcp/McpTools.cs` points the shared `AiSkill` at them) and removes from the folder any file it does not write, so a new reference goes
into `McpTools.SkillReferences` first. Change the help in `docs/Help.v3.md` or `docs/Help.v4.md`, never in `references/`. `Tests/Common/SkillTest.cs` checks the folder against what the program
installs.

## Plans live in `docs/plans/`

Design notes, requirements and to-do lists for unshipped work live in
`docs/plans/{Letter}-{name}/`, which `docs/.gitignore` keeps out of the repository. It is the
only plan folder: a skill that writes to `docs/superpowers/` has its output moved into
`docs/plans/` straight away. A plan is deleted when its work ships. What a user needs goes into
`docs/Help.*.md`, what a maintainer needs goes into a doc-comment beside the code or into
`Tests/ReadMe.md`, and what is still open goes into `docs/TODO.md` as one line. The code and its
tests are the record of what was built.

## The documents live in `docs/`, and the wiki is made from them

`docs/` is the only place a user document is written. Both programs show its `Help.*.md` as their
help, every v4 build copies the help into `skills/x360ce/references/`, and
`.github/workflows/publish-wiki.yml` writes the GitHub wiki from the folder with
`.github/scripts/Publish-Wiki.ps1` each time `docs/` changes on `master`. Never edit the wiki: the
next publish overwrites it. Link between documents by paths relative to `docs/`, such as
`[Help.v3](Help.v3.md#what-do-hookmasks-do)` or `![...](.attachments/picture.png)`; the publish and
`MarkdownRtf.ResolveLinks` make them into addresses where there is no folder to be relative to. An
old wiki page name that links elsewhere may still use goes into `docs/.moved`, and a page's place in
the wiki's sidebar into `docs/.order`. `Tests/Common/PublishWikiScriptTest.cs` publishes the folder
and fails on a link to any page, heading or file it does not hold.

==== END OF INSTRUCTIONS FROM: developer.instructions.md ====

==== START OF INSTRUCTIONS FROM: repository-analysis.instructions.md ====

# Instructions from: repository-analysis.instructions.md

> Repository: x360ce/x360ce · generated from f0ec5a67 on 2026-08-25 by the `repository-analysis` skill. Regenerate rather than hand-edit.

# x360ce — Repository Analysis

## 1. Repository Overview

x360ce is a Windows XInput (Xbox 360 controller) emulator: it makes non-XInput game controllers appear to games as Xbox pads. The repository holds **two independent, coexisting emulation strategies** plus a shared library and a cloud site:

- **v3 line** (`3.3.10.0`) — a native **DLL wrapper**. `xinput1_3.dll` is dropped next to the game executable; the game loads it instead of the system XInput DLL. The app is only a configurator and does not need to run while playing.
- **v4 line** (`4.17.50.0`, current) — a managed app that makes virtual controllers through a driver: its own, or **ViGEmBus**. Nothing is copied into the game folder, but the app *is* the emulator and must stay running.

Both application projects set `AssemblyName` to `x360ce` and `RootNamespace` to `x360ce.App`, so they produce the same `x360ce.exe` in the same namespace — nothing can reference both.

History before the 4.18 restore (August 2026) used other folder names; the map is §9.13.

## 2. Top-Level Structure

| Path | Contents |
|---|---|
| `App.v3/` | v3 configurator (WinForms, .NET Framework), embeds the native DLLs |
| `App.v4/` | v4 emulator app (virtual controllers, DirectInput pipeline, UI) |
| `Engine/` | `x360ce.Engine.dll` — shared model, settings, cloud client, XInput shim |
| `Native/` | C++ sources: `x360ce`, `dinput8`, `InputHook`, `Common`, `ditool` for v3, and `VirtualPad`, the driver of v4 |
| `MinHook/` | git submodule (TsudaKageyu/minhook) used by `InputHook` |
| `Web/` | ASP.NET Web Forms cloud site + ASMX settings service |
| `Data/` | SQL Server database project (`x360ce.Data.sqlproj`) — schema SSOT |
| `Tests/` | the single test project (SDK-style, MSTest) |
| `Documents/` | release pipeline scripts + signing manifest |
| `Resources/` | one file: `ZipFiles.ps1` |
| `scripts/ui/` | `Invoke-AppUiCapture.ps1` — screenshot evidence tooling |
| `docs/` | end-user wiki pages and git-ignored `plans/` working notes |
| `skills/x360ce/` | the AI skill v4 installs: hand-written `SKILL.md`, and `references/` with each program's help and `ui-tree-v3.*` / `ui-tree-v4.*`, written by the programs |
| `.ai/` | two instruction files (see §8) |

## 3. Technology Stack & Key Dependencies

- **Solution:** `x360ce.slnx` (XML solution format — there is no `.sln`). Its six *platforms* are build profiles, not CPU targets: `DLL_x86_v3`, `DLL_x64_v3`, `APP_x86_v3`, `APP_x64_v3`, `APP_Any_v4`, `DRV_x64_v4`. Each project maps solution platform to project platform and disables itself outside its own profiles.
- **Managed:** `App.v3`, `App.v4`, `Engine`, `Web` are **legacy non-SDK** MSBuild projects on `<TargetFrameworkVersion>v4.6.2</TargetFrameworkVersion>`. Only `Tests/x360ce.Tests.csproj` is SDK-style (`Microsoft.NET.Sdk`, `net462`).
- **Native:** the five v3 projects among `Native/**/*.vcxproj` pin `<PlatformToolset>v141</PlatformToolset>` (VS 2017 C++ build tools) in **every** configuration, and `VirtualPad` pins `v143`, all with `<WindowsTargetPlatformVersion>10.0.26100.0</WindowsTargetPlatformVersion>`. Each project states the toolset once and nothing overrides it: `Build_All.cmd` passes no `/p:PlatformToolset` and reads no `TOOLSET` variable, and `Documents\App_0_Release.ps1` (`Assert-Toolsets`) checks the toolset the configuration asks for is installed *before* the destructive clean step runs.
- **No shared build props.** There is no `Directory.Build.props`/`.targets` and no `.props`/`.targets` of any kind, and `LangVersion` is set nowhere (see §9).
- **Dependencies:** no `packages.config` anywhere; the only `PackageReference`s in the repo are the three in `Tests/x360ce.Tests.csproj` (`Microsoft.NET.Test.Sdk`, `MSTest.TestAdapter`, `MSTest.TestFramework` — read versions there). Everything else is a GAC/framework `<Reference>` or a **checked-in DLL by `HintPath`**: SharpDX under `App.v4/Resources/SharpDX/` and `App.v3/Resources/SharpDX/`, with `Engine` reaching across into `..\App.v4\Resources\SharpDX\`. x360ce's own driver ships signed, as the three files of `App.v4/Resources/VirtualPad/`; its project gets Microsoft's driver kit from NuGet into `packages/` at its first build.
- **Project graph:** `App.v3 → Engine`, `App.v4 → Engine`, `Web → Engine`, `Tests → Engine` **and** `App.v4` (App.v3 is exercised as a launched process instead).

## 4. Projects & Responsibilities

**`Native/x360ce`** → the emulator DLL. `TargetName` renames the output to **`xinput1_3.dll`**; `x360ce.def` exports the full XInput surface, the undocumented ordinals, and a private `Reset @256` used everywhere as the "this is our DLL" probe. Links `dxguid/dinput8/psapi/wintrust/Shlwapi`, project-references `Common` and `InputHook`. Config parsing is `Native/x360ce/Config.cpp` (`x360ce.ini`, searched in the exe folder then `%ALLUSERSPROFILE%\X360CE`).

**`Native/InputHook`** (static lib) — MinHook detours so the game believes an XInput pad is attached and does not also see the physical device. Detours are a bitmask (`HOOK_LL/COM/DI/PIDVID/NAME/SA/WT/STOP` in `Native/InputHook/InputHook.h`), resolved per game from `x360ce.gdb` keyed by process file name, falling back to `[InputHook] HookMask`. One file per bit (`HookCOM.cpp` = the WMI "is this XInput" probe, `HookDI.cpp` = DirectInput8, `HookLL.cpp` = LoadLibrary, `HookSA.cpp`, `HookWT.cpp`).

**`Native/dinput8`** — thin proxy DLL for the system `dinput8.dll`; each export forwards through `DirectInputModuleManager` and first calls `LoadEmulator()` (`Native/dinput8/dllmain.cpp`), which probes the module folder for `xinput1_4/1_3/1_2/1_1/9_1_0.dll` and identifies ours by the exported `Reset`. Exists only to force the emulator to load in games that never load an XInput DLL by name.

**`Native/ditool`** — 48-line console diagnostic dumping DirectInput devices to `ditool.txt`. **`Native/Common`** — shared static lib (`IniFile`, `Logger`, `Utils`, `WindowsVersion`).

**`Native/VirtualPad`** — x360ce's own virtual controller driver: a user-mode driver (UMDF 2) on Windows' Virtual HID Framework, which `App.v4/VirtualPads/X360cePad.cs` talks to through the commands in `Protocol.h`. Only `DRV_x64_v4` builds it, never `Build_All.cmd` or a release, because v4 carries the signed files; the comment at the top of its project says how a new version is made.

**`App.v3`** — configurator only. It embeds **both bitnesses of both native DLLs** plus `x360ce.Engine.dll` as managed resources and writes the matching DLL into the game folder via `AppHelper.WriteFile` (`App.v3/Common/AppHelper.cs`), elevating if the write is denied; while testing it calls the DLL's `Reset` export to force an INI re-read.

**`App.v4`** — the v4 emulator. Makes up to four virtual controllers and feeds them reports. `App.v4/VirtualPads/` has a class for each driver (`X360ceDriver`, `ViGEmBusDriver`) and for a controller of each; `VirtualDrivers` picks the driver a tab uses. `App.v4/ViGEm/HidGuardianHelper.cs` hides the physical device so the game does not see both. Installing or removing a driver requires elevation (`VirtualDriverInstaller.ChangeElevated`). `App.v4/Service/RemoteService.cs` is an optional UDP receiver for controller state from another machine.

**`Engine`** — mapping model and settings conversion (`Engine/Maps/SettingsConverter.cs`, `Engine/Data/PadSetting.cs`), an EDMX data layer (`Engine/Data/x360ceModel.edmx`), cloud client (`Engine/Common/WebServiceClient.cs`), a scanner that reads XInput import masks out of game binaries (`Engine/Common/XInputMaskScanner.cs`), a vendored JocysCom class library, and a hand-maintained SharpDX.XInput shim. `Engine/SharpDX.XInput/Controller.x360ce.All.cs` is the runtime loader both apps use — `LoadLibrary` + `GetProcAddress` delegates, with `Reset` as the emulator-detection probe.

**`Web`** — outside the emulation path: Web Forms pages (`Web/Default.aspx`, `.ascx` controls) over the frozen SOAP surface `Web/WebServices/x360ce.asmx.cs` (partials `.v3.cs` = save/delete settings, `.v4.cs` = users, games, vendors, presets, search), an ASP.NET Membership area under `Web/Security/`, and the shipped game list `Web/Files/x360ce_Games.xml`.

## 5. Runtime Architecture

**v3 request path.** Game calls `XInputGetState` → lands in `Native/x360ce/x360ce.cpp` → `ControllerManager::DeviceInitialize` returns a controller → the controller reads a **DirectInput** device and maps it to an Xbox 360 report per `x360ce.ini`. Pads flagged `PassThrough` are forwarded to the real system XInput DLL, loaded by name from the system directory (`Native/x360ce/XInputModuleManager.h`). `InputHook` runs alongside to suppress the physical device from the game's own enumeration.

**v4 request path.** A background thread (`RefreshAllThread`), gated by a `HiResTimer` in `App.v4/Common/DInput/DInputHelper.cs`, runs six ordered steps living in sibling partial files `DInputHelper.Step1.UpdateDevices.cs` … `Step6.RetrieveXiStates.cs`: enumerate devices → poll DirectInput states → apply the per-pad map to build an XInput state → combine pads → `IVirtualPad.Send` to the virtual controller (rumble returns through `TakeForces`) → read the state back through XInput for the UI.

**Native ↔ managed link.** Native output paths are split by bitness as `bin\$(Configuration)\` (Win32) and `bin64\$(Configuration)\` (x64); the managed side hardcodes those folder names. Two MSBuild targets, **duplicated in both application projects**, do the embedding — `PopulateEmbeddedFiles` and `StageGeneratedResources` (see `App.v3/x360ce.App.v3.csproj` ~lines 490–560). `StageGeneratedResources` runs `AfterTargets="ResolveReferences"`, copies each `GeneratedResource` into `$(IntermediateOutputPath)Embedded\`, re-adds it as an `EmbeddedResource` with `LogicalName` `$(RootNamespace).Resources.<name>`, and errors with a `MissingResourceHint` when the file is absent. App.v3 embeds `dinput8.dll` as `dinput.dll`/`dinput_x86.dll`/`dinput_x64.dll`, `xinput1_3.dll` as `xinput.dll`/`xinput_x86.dll`/`xinput_x64.dll`, plus `x360ce.Engine.dll` from `@(ReferencePath)`. App.v4 routes only `x360ce.Engine.dll` through that target; its other payloads are statically listed checked-in files (SharpDX, `Resources/VirtualPad/*`, `Resources/DXTweak/DXTweak2.exe`, `Resources/*.zip`, `Resources/*.xml.gz`).

## 6. Developer Workflows

**There is no CI** — no `.github/`, `azure-pipelines.yml`, or `appveyor.yml`. Every step is manual on a Windows machine with Visual Studio.

**Build.** `Build_All.cmd` at the repo root is the supported entry point (`Build_All.cmd` = Release, `Build_All.cmd Debug`). It locates MSBuild via `vswhere` (`-latest -find MSBuild\**\Bin\MSBuild.exe`), then builds `x360ce.slnx` once per platform of the two programs in dependency order — `DLL_x86_v3 → DLL_x64_v3 → APP_x86_v3 → APP_x64_v3 → APP_Any_v4` — stopping at the first failure with exit code 1. DLL platforms come first because both native bitnesses are embedded into the apps. It deliberately passes **no** platform toolset; an in-file comment states the `.vcxproj` is the single source of truth so the script and the release script cannot diverge. Single-project builds target the solution with a platform: `msbuild x360ce.slnx -p:Platform=APP_x64_v3`. `dotnet build` is not a supported path for the non-SDK projects.

Supporting pieces: `MinHook_Update.cmd` (`git submodule update --init MinHook`); `Native/x360ce/genrev.cmd`, a `PreBuildEvent` writing `svnrev.h` from `git rev-list --count HEAD` + last commit date + dirty flag; `App.v3` has a `PreBuildEvent` copying native `*.dll`/`*.pdb` into `$(TargetDir)` for Debug; `App.v4` has a `PreBuildEvent` copying `x360ce.Engine.dll` into `App.v4/Resources/`; `Engine`'s `PostBuildEvent` is empty. `App.v4/Documents/Install_BuildTools.ps1` verifies the v141 component (`Microsoft.VisualStudio.Component.VC.v141.x86.x64`), falling back to winget `Microsoft.VisualStudio.2022.BuildTools` — but it still references `x360ce.sln` and platforms `Win32`/`x64`, none of which exist in the current tree.

**UI evidence.** `scripts/ui/Invoke-AppUiCapture.ps1` drives an already-running `x360ce.exe`: it selects tabs by posting `TCM_SETCURFOCUS` to native `SysTabControl32` children and captures with `PrintWindow(PW_RENDERFULLCONTENT)`, so it neither steals focus nor needs the window unoccluded (`-NoResize -Capture pad1.png`, `-SelectTabs 0,6 …`). Output goes to the git-ignored `scripts/ui/captures/`. Each invocation needs a fresh PowerShell process — `Add-Type` types cannot be redefined in-session.

**Release.** Numbered scripts in `Documents/`, run in order. `App_0_Release.ps1` goes from a clean tree to signed zips, reading everything project-specific from the declarative `App_1_Sign_and_Zip.json` (solution, configuration, and the ordered `Library → Engine → App` stages — files embedded into an application must be signed *before* the application embedding them is compiled, so the App stage sets `BuildProjectReferences=false` to avoid overwriting the signed engine). Flags: `-NoClean`, `-SkipSign`, `-WhatIf`; requires `SIGN_MODULE_PATH` pointing at the USB-token signing module. `App_1_Sign_and_Zip.ps1` performs Sign/Zip/Copy per file, skipping already-trusted signatures and delegating compression to `Resources/ZipFiles.ps1`. `App_2_VirusTotal.ps1` is the publish gate: SHA-256 lookup of every shipped file (`VIRUSTOTAL_API_KEY`, `-Upload`, `-ListOnly`, `-UpdateBaseline`), exiting non-zero on an unknown file or a detection outside the baseline. Output lands in `Documents/Files.v3/` and `Files.v4/`. `App_5_ReleaseTitle.ps1` (called last by `App_0_Release.ps1`) reads the version of the `x360ce.exe` inside `Files.v4/x360ce.zip`, fails when it differs from `AssemblyInfo.cs`, and prints the release title `X360CE {version}` and the zip's SHA-256. `App.v4/Common/Update/UpdateClient.cs` reads the GitHub releases list, takes the newest full release whose title carries its own major version, and downloads that release's own `x360ce.zip`, checked against the size and SHA-256 digest GitHub publishes for the asset. `Solution_Cleanup.ps1` self-elevates and removes `bin`/`obj`, IIS Express config, and user-specific solution files.

## 7. Testing

One test project covers the whole solution: `Tests/x360ce.Tests.csproj` (SDK-style, `net462`, MSTest + `Microsoft.NET.Test.Sdk`, project references to `Engine` and `App.v4`). Root `.runsettings` disables app domains. Runs deposit `Deploy_*` folders under `TestResults/`.

`.\Tests\Run-Tests.ps1` is documented in `Tests/ReadMe.md` as the **only** supported way to run the suite. It resolves `MSBuild.exe` and `vstest.console.exe` via `vswhere -latest -prerelease`, runs `msbuild Tests\x360ce.Tests.csproj -t:restore,build`, then invokes `vstest.console.exe` on `Tests\bin\<Config>\net462\x360ce.Tests.dll`, propagating vstest's exit code. It passes `/TestAdapterPath` explicitly to `%USERPROFILE%\.nuget\packages\mstest.testadapter\<version>\buildTransitive\net462` — version parsed out of the csproj — because the package does not copy the adapter into a `net462` output folder. Switches: `-Interactive` (adds tests tagged `ui-interactive`, which launch the applications and need a desktop session; without it the script appends `/TestCaseFilter:TestCategory!=ui-interactive`) and `-Configuration Debug|Release`.

Two traps: **`dotnet build` stops at the applications' image resources** — the .NET SDK's MSBuild cannot serialise the bitmaps in their `.resx` files in-process (MSB3822), so the suite is built with Visual Studio MSBuild through `Run-Tests.ps1`; and the project sets `Optimize=true` in *every* configuration, with a test asserting it, because the memory-leak checks are meaningless in an unoptimised build.

## 8. Documentation & Data

Tracked prose is small — **14 `.md` files repo-wide**, five of them the end-user pages under `docs/`. `README.MD` is the front door (download links for both lines, system requirements, troubleshooting); the pages a reader is sent on to are `docs/`. `SECURITY.md` is four lines pointing at support@x360ce.com.

`.ai/` holds exactly two files: `developer.instructions.md` (the C# ≤ 7.3 rule, the engine-thread rule, and the changelog, versioning and plans conventions) and `repository-analysis.instructions.md` (~20 KB, the nine sections you are reading). Root `CLAUDE.md` is a one-line `@AGENTS.md`; `AGENTS.md` is those two files concatenated, each wrapped in `==== START OF INSTRUCTIONS FROM: <file> ====` markers. There are no `.claude/` or `.agents/` copies to keep in step. **Open `.ai/repository-analysis.instructions.md` first** — it is the densest orientation document in the tree.

⚠ **`AGENTS.md` is generated, not authored.** It is the two `.ai/*.instructions.md` files copied in verbatim, so an edit made there is lost the next time it is written — change the `.ai/` file and regenerate. The two therefore cannot disagree with each other, but both are prose and can fall behind the code they describe: when a document and a build script disagree, the script is right (§9.14).

`docs/` holds the end-user documentation as Markdown, laid out as wiki pages: `.order` names the pages in display order (`Home` first), page assets sit in a dot-prefixed folder beside the page (`.HowToBuild/`), and image links are relative. `skills/x360ce/references/ui-tree-v3.*` and `ui-tree-v4.*` are written by each program itself — `x360ce.exe /ExportUi=<folder>` (`App.v3/Program.cs` and `App.v4/Program.cs` through the shared `Engine/JocysCom/Controls/UiTree/UiTreeExporter.cs` and `UiTreeMarkdown.cs`, projected from the Jocys.com Core library, with each program's names and purposes in its `Common/UiTree/UiCatalog.*.cs`), the v4 tree checked by `Tests/Common/UiTreeTest.cs` — so they are regenerated, never hand-edited. `docs/.gitignore` keeps `plans/*` out of the repository: it is the working-notes folder for unshipped work (`developer.instructions.md`, "Plans live in `docs/plans/`").

The help pages each application shows are those same `docs/*.md` files, embedded as links (`docs\Help.v4.md` and `docs\Help.HidGuardian.md` into v4, `docs\Help.v3.md` into v3) and turned into rich text by `Engine/Common/MarkdownRtf.cs` when the page is opened — so a document is written once and there is no converted copy to keep in step. `App.v3/Documents/` and `App.v4/Documents/` keep the rest (`ChangeLog.txt`, `License.txt`), and `Native/Support/` carries `ReadMe.RTF`, `changelog.txt`, the `x360ce.gdb` game database and `usb-detection.pdf`.

`Data/x360ce.Data.sqlproj` is the declared schema source of truth: `dbo/Tables` (25 scripts — `x360ce_*` product tables plus `aspnet_*` membership), stored procedures, functions, views, UDTs, pre/post-deployment scripts, `Permissions.sql`, and `Change Scripts/Backup/` (`Backup-Data.ps1`, `Restore-Data.ps1`, `x360ce-DataPorter.json`).

## 9. Constraints That Matter When Changing Code

1. **C# 7.3 in the applications, 8.0 in the engine.** `App.v3` and `App.v4` set `LangVersion 7.3`. `Engine` sets `8.0` on purpose: its project file documents that the vendored JocysCom files are written against C# 8 and are taken as they are so the copies do not drift. The SDK-style `Tests` project defaults to `latest`, so newer syntax compiles there and violates the convention silently.
2. **SDK-style projects with explicit item lists.** `Engine`, `App.v3` and `App.v4` are `Microsoft.NET.Sdk` projects on .NET Framework 4.6.2 with `EnableDefaultItems=false`, so a new file must still be added to the `<Compile>` list; `AppendTargetFrameworkToOutputPath=false` keeps the `bin\Release_x86`-style output folders the signing scripts read. `Web` (ASP.NET Web Forms on `System.Web`) and `Data` (SSDT; Visual Studio 2026 has no SDK-style SQL projects) stay in the legacy format. Builds go through Visual Studio MSBuild (`Build_All.cmd`, `Tests/Run-Tests.ps1`).
3. **Build order is load-bearing.** Native DLLs are embedded into the apps, so `DLL_*` platforms must build before `APP_*`. `StageGeneratedResources` hard-errors when an expected native binary is missing, and it hardcodes the `bin\`/`bin64\` output folder names.
4. **Both apps produce `x360ce.exe` in namespace `x360ce.App`** — they can never reference each other, and shared code must go through `Engine`.
5. **v141 toolset required.** All native projects of v3 pin `PlatformToolset v141`; the `.vcxproj` is the declared single source for it — do not add a toolset override to `Build_All.cmd` or the release script.
6. **`Reset @256` is a public contract.** `Native/dinput8`, `App.v3`, and `Engine/SharpDX.XInput/Controller.x360ce.All.cs` all use the exported `Reset` to detect the emulator and to force an INI re-read. Removing or renaming it breaks emulator discovery across three components.
7. **Duplicated MSBuild targets.** `PopulateEmbeddedFiles` / `StageGeneratedResources` exist in both app `.csproj` files with different item sets; a change to one does not propagate.
8. **Vendored binaries, not packages.** SharpDX and the JocysCom library are checked in and referenced by path (`Engine` reaches into `..\App.v4\Resources\SharpDX\`). `MinHook/` is a submodule and must be initialised.
9. **The data model's metadata is checked in.** `Engine` embeds `Data/x360ceModel.{csdl,ssdl,msl}` and `JocysCom/Security/Data/SecurityModel.{csdl,ssdl,msl}` under the names the connection strings in `Engine/App.Config` use, instead of running Visual Studio's `EntityDeploy` task; after editing an `.edmx`, copy its three sections out again (`BuildOutputTest` checks the names).
10. **`Optimize=true` in every test configuration** is asserted by a test; do not "fix" the Debug configuration.
11. **Signing order.** Anything embedded into an application must be signed before that application is compiled — the `Library → Engine → App` stage order in `Documents/App_1_Sign_and_Zip.json` encodes this, and `App_2_VirusTotal.ps1` gates publication.
12. **Elevation is intrinsic.** Writing the DLL into a game folder (v3), and installing or uninstalling a virtual controller driver (v4), require administrator rights; both apps re-launch themselves elevated. HID Guardian is **uninstall-only** in a release build — `AdminCommand.InstallHidGuardian` and the Install button exist only under `#if DEBUG`, because a HID filter left registered without its driver can cost the user keyboard and mouse.
13. **Folder names changed at the 4.18 restore (August 2026).** Reading older history: `x360ce.Engine/` → `Engine/`, `x360ce.App/` → `App.v3/`, `x360ce.App.Beta/` → `App.v4/`, `x360ce.Web/` → `Web/`, `x360ce.Data/` → `Data/`, `x360ce/` → `Native/x360ce/`; `x360ce.App.WPF/`, `Mobile/` and `x360ce.RemoteController/` were deleted.
14. **Trust the build scripts over this prose.** `Build_All.cmd`, `Tests/Run-Tests.ps1`, `Documents/App_0_Release.ps1` and the `.vcxproj`/`.csproj` files are the executable truth; this document — and `AGENTS.md`, which is a copy of it — only describes them. When they disagree, correct the document (see §8).
15. **Three wire formats are frozen.** The Settings XML (`Engine/Data/UserSetting.cs`, `[XmlType("Setting")]`) is read by v3.x clients in the wild; the ASMX contract in `Web/WebServices/` is consumed by deployed clients; `Data/x360ce.Data.sqlproj` is the schema source of truth, and drift against the live database is a sqlproj defect.

==== END OF INSTRUCTIONS FROM: repository-analysis.instructions.md ====
