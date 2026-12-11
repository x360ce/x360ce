using JocysCom.ClassLibrary.Configuration;
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.IO;
using JocysCom.ClassLibrary.Mail;
using JocysCom.ClassLibrary.Runtime;
using JocysCom.ClassLibrary.Win32;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;
using x360ce.App.Controls;
using x360ce.App.Issues;
using x360ce.App.Properties;
using x360ce.Engine;
using x360ce.Engine.Data;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.App
{
	public partial class MainForm : BaseFormWithHeader
	{
		/// <summary>
		/// The window draws everything on it off the screen first and shows it at once, as a WPF window does; otherwise each
		/// control appears as it draws itself.
		/// </summary>
		protected override CreateParams CreateParams
		{
			get
			{
				const int WS_EX_COMPOSITED = 0x02000000;
				var cp = base.CreateParams;
				cp.ExStyle |= WS_EX_COMPOSITED;
				return cp;
			}
		}

		public MainForm()
		{
			ControlsHelper.InitInvokeContext();
			// Disable some functionality in Visual Studio Interface design mode.
			if (!IsDesignMode)
			{
				// The released program carries no configuration file, so it has no RunMode setting:
				// without one it is a release, not a test build.
				LogHelper.DefaultRunMode = "LIVE";
				// Initialize exception handlers
				LogHelper.Current.LogExceptions = true;
				LogHelper.Current.LogToFile = true;
				LogHelper.Current.LogFirstChanceExceptions = false;
				LogHelper.Current.InitExceptionHandlers(EngineHelper.AppDataPath + "\\Errors");
				LogHelper.Current.WritingException += LogHelper_Current_WritingException;
				// Fix access rights to configuration folder.
				var di = new DirectoryInfo(EngineHelper.AppDataPath);
				// Create configuration folder if not exists.
				if (!di.Exists)
					di.Create();
				var rights = FileSystemRights.Modify;
				var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
				// Check if users in non elevated mode have rights to modify the file.
				var hasRights = JocysCom.ClassLibrary.Security.PermissionHelper.HasRights(di.FullName, rights, users, false);
				if (!hasRights && WinAPI.IsElevated())
				{
					// Allow users to modify file when in non elevated mode.
					JocysCom.ClassLibrary.Security.PermissionHelper.SetRights(di.FullName, rights, users, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
					hasRights = JocysCom.ClassLibrary.Security.PermissionHelper.HasRights(di.FullName, rights, users, false);
				}
			}
			// Initialize interface.
			Program.StartupTrace.Mark("MainForm: before InitializeComponent");
			InitializeComponent();
			Program.StartupTrace.Mark("MainForm: after InitializeComponent");
			if (IsDesignMode)
				return;
			// The designer's words, recorded in English and shown in the language chosen, before the program writes its own.
			// The window's title is the product's name and version, the same in every language.
			JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Keep(this);
			JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Register(this);
			JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Register(TrayContextMenuStrip.Items, typeof(MainForm));
			Text = EngineHelper.GetProductFullName();
			InitMinimize();
			InitiInterfaceUpdate();
			// Check if app version changed.
			var o = SettingsManager.Options;
			var appVersion = new AssemblyInfo().Version.ToString();
			AppVersionChanged = o.AppVersion != appVersion;
			o.AppVersion = appVersion;
			// Put the window back where it was left, before it is shown, so it does not appear in
			// one place and jump to another.
			o.WindowPosition?.LoadPosition(this);
		}

		/// <summary>Keeps the smallest size the window takes, the size its General tab shows whole in, within the work area of a smaller screen.</summary>
		/// <param name="window">The window, scaled to the screen.</param>
		/// <param name="workArea">The work area of the screen it opens on.</param>
		public static void KeepMinimumOnScreen(Form window, Rectangle workArea)
		{
			var min = window.MinimumSize;
			window.MinimumSize = new Size(Math.Min(min.Width, workArea.Width), Math.Min(min.Height, workArea.Height));
		}

		/// <summary>
		/// Gives the pages their settings, names and help, once the settings are read and before the window is first shown, so
		/// it appears whole.
		/// </summary>
		void LoadPages()
		{
			Main.OptionsPanel.InitOptions();
			Main.RecorderPanel.InitOptions();
			// Update settings manager with [Options] section. Binding each option applies it, the hotkey and the emulation
			// buttons among them.
			UpdateSettingsMap();
			// The controller pages are offered as ready only now: what finds them before reads their controls as settings,
			// which hold none yet.
			Main.PadControls = Main.BuiltPadControls;
			var pad = Main.PadControls[0];
			// The device list follows the page to the controller it shows, so a tick in it saves that controller alone.
			pad.GridMap = SettingsManager.AddMap(SettingsManager.MappingsSection, () => SettingName.PAD1, pad.MappedDevicesDataGridView, MapTo.Controller1);
			// Update settings manager with the [PAD1] section, which follows the page to the controller it shows.
			// Note: There must be no such sections in new config.
			pad.HoldTables();
			pad.UpdateSettingsMap();
			pad.InitPadData();
			pad.ReleaseTables();
			Program.StartupTrace.Mark("LoadPages: pad data");
			// The page is on the first Controller tab; a run that opens on another shows that tab's controller.
			Main.ShowPadOn(Main.MainTabControl.SelectedTab);
			// The AI door reads every Controller tab, shown or not.
			JocysCom.ClassLibrary.Controls.UiTree.UiTreeWalker.BeforeChildren = Main.PadForDoor;
			// Allow events after PAD control are loaded.
			Main.MainTabControl.SelectedIndexChanged += new System.EventHandler(Main.MainTabControl_SelectedIndexChanged);
			// Name and describe everything, now that every panel exists. This is what a screen
			// reader announces, what an automation tool searches by, and what the exported
			// navigation tree is built from.
			JocysCom.ClassLibrary.Controls.UiTree.UiText.Apply(this);
			JocysCom.ClassLibrary.Controls.UiTree.UiText.Apply(Main);
			// The tray menu hangs off the notification icon rather than off the window, so it is
			// not reached by walking the window.
			JocysCom.ClassLibrary.Controls.UiTree.UiText.Apply(TrayContextMenuStrip.Items, typeof(MainForm));
			// What loading built is recorded and shown in the language chosen too; what was recorded before keeps its English.
			JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Register(Main);
			// Images are drawn at the size they were made, so they are enlarged to the screen's scale
			// too, now that every panel that shows one exists.
			ControlsHelper.ScaleImages(Main);
			ControlsHelper.ScaleImages(TrayContextMenuStrip);
			// One call wires the header help for every control at once, from the same two
			// properties, so what a screen reader announces and what the header shows agree.
			UiTree.UiHelp.Attach(this);
			UiTree.UiHelp.Attach(Main);
			Program.StartupTrace.Mark("LoadPages: end");
		}

		/// <summary>Menu behind the icon in the notification area.</summary>
		/// <remarks>Named here so the interface description can include it; the designer keeps its field private.</remarks>
		internal ContextMenuStrip TrayMenu
		{
			get { return TrayContextMenuStrip; }
		}

		private void Global_UpdateControlFromStates(object sender, EventArgs e)
		{
			var currentGameFileName = SettingsManager.ActiveGame?.FileName;
			var helper = Global.DHelper;
			// Whether the states were read back from XInput on the last pass. Without that there is
			// no evidence either way, and a light which says everything is well on no evidence is
			// the thing being fixed here. Asked of the reading itself rather than of the setting
			// that requests it: the two part company whenever the XInput library is not loaded, and
			// then nothing is read while the setting still says everything is being watched.
			var checking = helper != null && helper.XiStatesRead;
			var game = SettingsManager.ActiveGame;
			var routing = x360ce.App.DInput.DeviceRouting.Current;
			var lightChanged = false;
			for (var i = 0; i < 4; i++)
			{
				// Whether this tab is to have an emulated controller, asked the way the engine asks: the master switch,
				// the game's emulation and the tab's own Enable. Off is a choice, not a fault, and the lights must not
				// say otherwise.
				var offReason = EmulationOffReason(game, i + 1);
				var enabled = offReason == null;
				// The rows the engine reads for this tab: the current game's, ticked in the tab's list and on the
				// Devices page. A device mapped here but unticked feeds nothing, so it does not light the tab.
				var rows = routing.PadRows[i];
				var unticked = rows.Length == 0 && SettingsManager.GetDevices(currentGameFileName, (MapTo)(i + 1)).Count > 0;
				// DInput instance is ON if a ticked device is online.
				var diOn = rows.Any(x => SettingsManager.GetDevice(x.InstanceGuid)?.IsOnline == true);
				// Two questions, and one variable was answering both. Whether a controller sits in this
				// tab's place is one; whether it is the one we made is the other. Asking only the
				// second left a tab with a real controller in its place showing no light at all, as
				// though the place were empty - which is the one thing it was not.
				//
				// The place a tab stands for never moves: tab one is XInput one. Ours holds it, or
				// somebody else's does, or it is empty, and the tab has something different to say in
				// each case.
				//
				// Whether anything holds it is asked of the controller Windows hands back, the same
				// answer the controller panel draws itself from. Asking the virtual bus instead says
				// yes as soon as the bus accepts a controller, which it does even when Windows never
				// finishes building one - no entry in Game Controllers, nothing for XInput to read,
				// and a green light over the top of it. The bus is asked only whose it is, which is
				// the one thing it does know and Windows does not.
				// Where this tab's own controller actually is. It is not always the place of the same number:
				// Windows gives out the place, and asking for one is not among the things it allows. So the
				// light asks about the controller this tab has, wherever that turned out to be, and falls back
				// to the tab's own place only when it has none - which is what says something else is sitting
				// there.
				var ours = helper == null ? -1 : helper.XiPlaceForPad[i];
				var xiOurs = ours >= 0;
				var xiOn = checking && helper != null && helper.LiveXiConnected[xiOurs ? ours : i];
				// What the bus said about this one, which is a fault in its own right.
				var errors = helper == null ? null : helper.VirtualErrors;
				var busError = errors == null || i >= errors.Length ? VirtualError.None : errors[i];
				var mapped = rows.Length > 0;
				// Two halves, one per question, because a tab has always answered two at once and a single
				// colour could only ever answer one of them - so which half was missing, the thing somebody
				// actually needs, was the one thing the light could not say.
				//
				// Left is your device, right is the emulated controller a game reads. The colours mean what
				// colours usually mean, so there is nothing to learn: green working, amber worth a look, orange
				// a fault that can be put right, red nothing reaches the game, grey nothing set up here, blue
				// nothing was checked.
				string left, right;
				if (!mapped && !xiOurs && !xiOn)
				{
					// Nothing is set up on this tab, which is not a fault and should not look like one.
					left = AppHelper.StatusOff;
					right = AppHelper.StatusOff;
				}
				else
				{
					// A device mapped here and not connected is worth a look; none mapped is simply nothing.
					left = diOn ? AppHelper.StatusGreen : mapped ? AppHelper.StatusAmber : AppHelper.StatusOff;
					if (!enabled)
						// Switched off on purpose, which is not a fault and must not be lit as one.
						right = AppHelper.StatusOff;
					else if (!checking)
						// Not looking is not the same as looking and finding nothing.
						right = AppHelper.StatusBlue;
					else
					{
						// Mixed from how much is wrong at once, rather than picked from a short list. A tab with
						// two faults used to look exactly like a tab with one, so the tab most in need of
						// attention did not look any different from the tab least in need of it.
						var wrong = 0;
						// Nothing of ours holds a place, so nothing mapped here reaches a game at all.
						if (!xiOurs && !xiOn)
							wrong += 3;
						// Somebody else's controller is sitting in this tab's place.
						else if (!xiOurs)
							wrong += 1;
						// Or ours is, somewhere else - which works, and is read as a different player.
						else if (ours != i)
							wrong += 2;
						if (busError != VirtualError.None)
							wrong += 1;
						right = AppHelper.StatusColor(Math.Min(1.0, wrong / 3.0));
					}
				}
				var bullet = Main.StatusImageKey(left, right);
				var page = Main.ControlPages[i];
				// A page being moved in or out of the tab control has no place in it for a moment, and
				// an image or hint set then is refused as an index of minus one. The next tick sets it.
				if (Main.MainTabControl.TabPages.IndexOf(page) < 0)
					continue;
				if (page.ImageKey != bullet)
				{
					page.ImageKey = bullet;
					lightChanged = true;
				}
				// The colour alone cannot say which half is missing, nor why. A person looking at a light
				// that is not green needs to be told what is absent and what the bus said about it.
				// What holds the place is asked only when it is not ours, from the last reading published.
				var holder = (xiOn && !xiOurs) || busError == VirtualError.PlaceTaken
					? x360ce.App.DInput.XInputPlaces.HolderOf(i)
					: null;
				// One of ours stays in another tab's place only when the driver would not remove it, and its own tab says so.
				var keptHolds = holder == x360ce.App.DInput.XInputPlaces.HolderVirtual && errors != null
					&& Array.IndexOf(errors, VirtualError.RemovalRefused) >= 0;
				var hint = ControllerStateHint(i + 1, diOn, xiOn, xiOurs, checking, ours, enabled, busError, holder, keptHolds, offReason, unticked);
				if (page.ToolTipText != hint)
					page.ToolTipText = hint;
			}
			// The strip is drawn by the theme, which is not told when a tab's picture changes.
			if (lightChanged)
				Main.MainTabControl.Invalidate();
			// A pad's place changes with no device coming or going: noted as its controller arrives, or corrected once
			// XInput reports another controller there. The lists are shown again when one does.
			if (helper != null)
				for (var i = 0; i < _placesShown.Length; i++)
					if (_placesShown[i] != helper.XiPlaceForPad[i])
					{
						Array.Copy(helper.XiPlaceForPad, _placesShown, _placesShown.Length);
						ShowPlacesAgain();
						break;
					}
		}

		static string EmulationSwitchedOff
		{
			get
			{
				return UiLanguage.T("MainForm.EmulationSwitchedOff", "Emulation is switched off, so no virtual controller is made and a game sees " +
					"only real controllers. Turn on Enable Emulation on the Options page or in the tray menu, click Emulation: OFF in the status bar, or use the hotkey.");
			}
		}

		/// <summary>
		/// Why a controller tab has no emulated controller by choice, or null when it is to have one. Asks what the engine
		/// asks (<see cref="x360ce.App.DInput.DInputHelper.WantsVirtual"/>) and names the switch that is off.
		/// </summary>
		/// <param name="game">The current game.</param>
		/// <param name="pad">Controller number, 1 to 4.</param>
		public static string EmulationOffReason(UserGame game, int pad)
		{
			if (x360ce.App.DInput.DInputHelper.WantsVirtual(game, (uint)pad))
				return null;
			if (!SettingsManager.Options.XInputEnabled)
				return EmulationSwitchedOff;
			if (game == null)
				return UiLanguage.T("MainForm.NoGameIsCurrent", "No game is current, so no virtual controller is made.");
			var type = (EmulationType)game.EmulationType;
			// Without Virtual, a game's emulation is None or Library.
			if (type == EmulationType.None)
				return string.Format(UiLanguage.T("MainForm.GameSetToNoEmulation", "The current game, {0}, is set to no emulation " +
					"on the Games tab, so no virtual controller is made. Choose Virtual there to make one."), game.FileName);
			if (!type.HasFlag(EmulationType.Virtual))
				return string.Format(UiLanguage.T("MainForm.GameSetToLibraryEmulation", "The current game, {0}, is set to Library " +
					"emulation on the Games tab, so no virtual controller is made. Choose Virtual there to make one."), game.FileName);
			return UiLanguage.T("MainForm.TabSwitchedOffForGame", "This controller tab is switched off for the current game, so no " +
				"virtual controller is made. Press Enable at the top of this tab’s page to switch it on.");
		}

		/// <summary>What the light on a controller tab means, in words.</summary>
		/// <param name="place">Controller number, 1 to 4.</param>
		/// <param name="diOn">Whether a mapped device is connected.</param>
		/// <param name="xiOn">Whether XInput hands back a controller for this place, whoever made it.</param>
		/// <param name="xiOurs">Whether that controller is the one this program made.</param>
		/// <param name="checking">Whether the states are being read back from XInput at all.</param>
		/// <remarks>
		/// A real controller holding a tab's place and our own controller holding it are one colour,
		/// because to a game they are one fact: something is there and this program is not driving it.
		/// They are not one message. What to do about them is opposite - map a device, or move a
		/// controller out of the way - and the words are where there is room to say which.
		/// </remarks>
		/// <param name="ourPlace">Which XInput place this tab's controller is in, or -1 for none.</param>
		/// <param name="enabled">Whether the emulated controllers are switched on at all.</param>
		/// <param name="busError">What the virtual bus last said about this tab's controller.</param>
		/// <param name="holder">What holds this tab's place when it is not ours, as <see cref="x360ce.App.DInput.XInputPlaces.HolderOf(int)"/> names it, or null when that is not known.</param>
		/// <param name="keptHolds">Whether one of this program's own holding the place is a controller the driver would not remove.</param>
		/// <param name="offReason">Why the tab has no emulated controller, as <see cref="EmulationOffReason"/> says it, when <paramref name="enabled"/> is false; null for the master switch.</param>
		/// <param name="unticked">Whether devices are mapped here but every one is unticked, so the engine reads none of them.</param>
		public static string ControllerStateHint(int place, bool diOn, bool xiOn, bool xiOurs, bool checking, int ourPlace = -1, bool enabled = true, VirtualError busError = VirtualError.None, string holder = null, bool keptHolds = false, string offReason = null, bool unticked = false)
		{
			string state;
			// The place a tab was given is not always the place of the same number: Windows hands them out
			// and cannot be asked. Everything works, and a game reads this controller as a different player
			// than the tab number suggests, so it is said first and plainly.
			var elsewhere = xiOurs && ourPlace >= 0 && ourPlace != place - 1
				? string.Format(UiLanguage.T("MainForm.ControllerInOtherPlace", "This controller is in XInput place {0}, not {1}, so a game reads it as "
					+ "player {0}. Windows gives out the places and cannot be asked for one; use Devices "
					+ "to put them in the order you want. "), ourPlace + 1, place)
				: string.Empty;
			// Named from the last reading of the machine. Not known is said as not known rather than as a
			// real controller, so nobody goes looking for a pad that is not there.
			// One the driver would not remove is named as its own tab names it: moving it asks the driver to remove it,
			// and a virtual controller cannot be unplugged.
			var kept = keptHolds && holder == x360ce.App.DInput.XInputPlaces.HolderVirtual;
			var heldBy = kept
				? UiLanguage.T("MainForm.HolderRemovalRefused", "a virtual controller the driver would not remove")
				: x360ce.App.DInput.XInputPlaces.HolderWords(holder);
			// Auto-Order refuses a leftover and there is nothing to unplug, so removing it is the one way
			// to free the place; Repair is the one way for a controller the driver would not remove.
			var onlyWay = holder == x360ce.App.DInput.XInputPlaces.HolderLeftover
				? UiLanguage.T("MainForm.RemoveLeftoverOnDevicesPage", "Remove it with [Remove Leftover Pads] on the Devices page.")
				: kept ? UiLanguage.T("MainForm.RepairDriverOrRestart", "Repair the driver on the Issues tab, or restart x360ce.") : null;
			// The bus's reason names what holds the place, or the controller the driver would not remove, and what
			// to do about it, so the state line says neither again.
			var taken = busError == VirtualError.PlaceTaken || busError == VirtualError.RemovalRefused;
			if (!enabled)
				// Off on purpose, so the missing controller is the thing that was asked for.
				state = offReason ?? EmulationSwitchedOff;
			else if (diOn && xiOn && xiOurs)
				state = UiLanguage.T("MainForm.DeviceAndVirtualConnected", "A mapped device is connected and Windows hands back a virtual controller.");
			else if (diOn && !checking)
				// Not the same as knowing it is missing, and it must not be said as if it were.
				state = UiLanguage.T("MainForm.DeviceConnectedNotChecked", "A mapped device is connected and the emulated controller is running. " +
					"Whether Windows hands one back has not been checked: turn on Show XInput State " +
					"to find out.");
			else if (diOn && xiOn)
				// The worst state there is, and the one that looks most like working. A game finds a
				// controller here and reads it, so nothing appears wrong, while every mapping on this
				// tab goes nowhere at all.
				state = taken
					? UiLanguage.T("MainForm.GameReadsHolderInstead", "A game reads the controller holding this place instead, and nothing mapped on " +
						"this tab reaches it.")
					: string.Format(UiLanguage.T("MainForm.PlaceHeldEmulatedNotMade", "This place is held by {0}, so the emulated one could not be " +
						"made. A game reads that controller instead, and nothing mapped on this tab " +
						"reaches it. {1}"), heldBy,
						onlyWay ?? UiLanguage.T("MainForm.UnplugOrMapOnFreeTab", "Unplug it, or map this device on a tab whose place is free."));
			else if (diOn)
				state = UiLanguage.T("MainForm.DeviceConnectedNoVirtual", "A mapped device is connected, but XInput hands back no virtual controller, " +
					"so a game receives nothing. Look for it in Windows Game Controllers: if it is " +
					"not listed there, it was never finished being built.");
			else if (xiOn && xiOurs)
				state = unticked
					? UiLanguage.T("MainForm.VirtualExistsAllUnticked", "A virtual controller exists, but every device mapped here is unticked, " +
						"in this tab’s list or on the Devices page, so it reports nothing.")
					: UiLanguage.T("MainForm.VirtualExistsNoDevice", "A virtual controller exists, but no mapped device is connected, so it reports nothing.");
			else if (xiOn)
				state = taken
					? UiLanguage.T("MainForm.GameReadsHolderDirectly", "A game already reads the controller holding this place directly, and this " +
						"program is not emulating anything here.")
					: string.Format(UiLanguage.T("MainForm.PlaceHeldNotEmulating", "This place is held by {0}. A game already reads it directly, " +
						"and this program is not emulating anything here. {1}"), heldBy,
						onlyWay ?? UiLanguage.T("MainForm.MapOnceUnplugged", "Map a device on this tab only once that controller is unplugged."));
			else if (!checking)
				state = unticked
					? UiLanguage.T("MainForm.AllUntickedNotChecked", "Nothing is read here: every device mapped here is unticked, in this tab’s list " +
						"or on the Devices page. Whether a virtual controller exists has not been checked.")
					: UiLanguage.T("MainForm.NoDeviceNotChecked", "No mapped device. Whether a virtual controller exists has not been checked.");
			else
				state = unticked
					? UiLanguage.T("MainForm.AllUntickedNoVirtual", "Nothing is read here: every device mapped here is unticked, in this tab’s list " +
						"or on the Devices page. There is no virtual controller.")
					: UiLanguage.T("MainForm.NoDeviceNoVirtual", "No mapped device and no virtual controller.");
			var text = string.Format(UiLanguage.T("MainForm.ControllerHint", "Controller {0}: {1}{2}"), place, elsewhere, state);
			// What the bus said, when it said anything. Without this the missing half is named and the
			// reason for it is not, which leaves nowhere to go. A place taken by a leftover, or by a controller the
			// driver would not remove, is PlaceTaken's reason with that one's own way out in place of Auto-Order.
			if (busError != VirtualError.None)
				text += "\r\n" + (busError == VirtualError.PlaceTaken && onlyWay != null
					? string.Format(UiLanguage.T("MainForm.PlaceHeldUntilFree", "XInput {0} is held by {1}, so Controller {0} makes no virtual " +
						"controller until it is free. {2}"), place, heldBy, onlyWay)
					: string.Format(JocysCom.ClassLibrary.Runtime.Attributes.GetDescription(busError), place, heldBy));
			return text;
		}

		private readonly bool AppVersionChanged;

		private void Options_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			Issues.OnChangeIssue.Changed();
			var o = SettingsManager.Options;
			//SettingsManager.Sync(o, e.PropertyName);
			// Update controls by specific property.
			switch (e.PropertyName)
			{
				case nameof(Options.ShowTestButton):
					Main.TestButton.Visible = o.ShowTestButton;
					break;
			}
		}

		private void AiOptions_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(AiOptions.AiAccessEnabled):
				case nameof(AiOptions.AiAccess):
					UpdateStatusAiAccessLabel();
					break;
			}
		}

		public static MainForm Current { get; set; }

		/// <summary>The Game row and the tabs; null until they are built, after the window has appeared.</summary>
		public MainControl Main;

		public System.Timers.Timer CleanStatusTimer;
		internal Forms.DebugForm DebugPanel;

		private void MainForm_Load(object sender, EventArgs e)
		{
			if (IsDesignMode)
				return;
			InitEmulationStatus();
			Program.StartupTrace.Mark("MainForm_Load: start");
			// Nothing is on the window yet for the header to name.
			SetHeaderSubject("");
			// The status bar shows its values from the start, rather than appearing later and pushing the pages up.
			_statusTimerText = null;
			StatusTimerLabel.Text = "";
			StatusSaveLabel.Visible = false;
			StatusEventsLabel.Visible = false;
			StatusDllLabel.Text = "";
			UpdateStatusAdminLabel();
			UpdateStatusAiAccessLabel();
			UpdateStatusErrorsLabel();
			LoadSteps =BuildMainControl().GetEnumerator();
			LoadTimer = new System.Windows.Forms.Timer { Interval = 1 };
			LoadTimer.Tick += LoadTimer_Tick;
			LoadTimer.Start();
			AddTask(TaskName.Loading);
		}

		/// <summary>What is left of building the main control.</summary>
		IEnumerator<object> LoadSteps;

		/// <summary>Takes the next step, with what the window has to do going first: a timer's message comes after everything else.</summary>
		/// <remarks>So the window is drawn before the first step, and can be moved between them. Null once the control is on the window.</remarks>
		System.Windows.Forms.Timer LoadTimer;

		private void LoadTimer_Tick(object sender, EventArgs e)
		{
			try
			{
				if (!Program.IsClosing && LoadSteps.MoveNext())
					return;
			}
			catch (Exception ex)
			{
				ShowLoadingFailed(ex);
				throw;
			}
			LoadTimer.Dispose();
			LoadTimer = null;
		}

		/// <summary>Says that loading stopped, as nothing else would: the next steps never run, and nothing starts behind the words.</summary>
		void ShowLoadingFailed(Exception ex)
		{
			LoadTimer?.Dispose();
			LoadTimer = null;
			TabWindowsTimer?.Dispose();
			TabWindowsTimer = null;
			RemoveTask(TaskName.Loading);
			LoadingLabel.Text = UiLanguage.T("MainForm.LoadingFailed", "Loading failed: ") + ex.Message;
			Program.StartupTrace.Mark("loading failed");
		}

		/// <summary>
		/// Builds the Game row and the tabs while the window shows that it is loading, then gives them their settings and puts them on the window.
		/// </summary>
		/// <remarks>
		/// Built apart from the window, so Windows makes none of it until it joins the window, whole and in the theme: controls
		/// made on a window already on the screen are drawn and themed one by one. Windows Forms builds on the interface thread
		/// alone, so each step holds the window for as long as it takes, and the window answers between steps.
		/// </remarks>
		IEnumerable<object> BuildMainControl()
		{
			foreach (var step in ConstructMainControl())
				yield return step;
			// Themed before Windows makes any of it, so nothing is drawn in Windows' own style first and made again after.
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(Main);
			Program.StartupTrace.Mark("MainControl: themed");
			yield return null;
			foreach (var step in LoadMainControl())
				yield return step;
		}

		/// <summary>Builds the Game row, the tabs, the controller page and the About page, with their words recorded in English and shown in the language chosen.</summary>
		IEnumerable<object> ConstructMainControl()
		{
			Program.StartupTrace.Mark("MainControl: before InitializeComponent");
			// At the size it will have on the window, as its pages keep what they were last laid out at.
			Main = new MainControl { Dock = DockStyle.Fill, Bounds = LoadingLabel.Bounds };
			JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Register(Main);
			Program.StartupTrace.Mark("MainControl: after InitializeComponent");
			yield return null;
			Main.BuildPad();
			yield return null;
			Main.BuildAbout();
			yield return null;
		}

		/// <summary>
		/// Builds what <see cref="ConstructMainControl"/> builds, without the window being shown or given settings, for the
		/// language sync, which reads the English of every text it records.
		/// </summary>
		internal void ConstructForLanguages()
		{
			foreach (var step in ConstructMainControl()) { }
			// The names and purposes, which the sync gives the translator beside each text.
			JocysCom.ClassLibrary.Controls.UiTree.UiText.Apply(this);
			JocysCom.ClassLibrary.Controls.UiTree.UiText.Apply(Main);
			JocysCom.ClassLibrary.Controls.UiTree.UiText.Apply(TrayContextMenuStrip.Items, typeof(MainForm));
		}

		/// <summary>Reads the settings, gives the control its data, puts it on the window and starts what waited for it.</summary>
		/// <remarks>
		/// Three steps, each of which held the window for about half a second, and together for up to two: the settings,
		/// the pages' data, and putting the control on the window. Between the second and the third, the work each page
		/// posted runs before its controls have windows.
		/// </remarks>
		IEnumerable<object> LoadMainControl()
		{
			if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X360CE_THROW_WHILE_LOADING")))
				throw new InvalidOperationException("Injected fault: X360CE_THROW_WHILE_LOADING.");
			Global.UpdateControlFromStates += Global_UpdateControlFromStates;
			// Map event handler.
			SettingsManager.CurrentGame_PropertyChanged += CurrentGame_PropertyChanged;
			SettingsManager.ActiveGame_PropertyChanged += ActiveGame_PropertyChanged;
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged += FormsTheme_ThemeChanged;
			Main.OptionsPanel.MinimizeToTrayCheckBox.Checked = SettingsManager.Options.MinimizeToTray;
			Main.OptionsPanel.MinimizeToTrayCheckBox.CheckedChanged += MinimizeToTrayCheckBox_CheckedChanged;
			// Attach property monitoring first.
			SettingsManager.Options.PropertyChanged += Options_PropertyChanged;
			SettingsManager.AiOptions.PropertyChanged += AiOptions_PropertyChanged;
			// Anything an earlier run switched off to put the controllers in order, and never got
			// to switch back on. A controller left off by a program that then stopped is one the
			// person has to find in a window they never opened, with nothing anywhere saying who
			// did it. Putting it back is this program's business, not theirs.
			string[] stillOff;
			var restored = DInput.XInputReorderRunner.RestoreAnythingLeftOff(out stillOff);
			if (stillOff.Length > 0)
				SetHeaderError(UiLanguage.T("MainForm.AControllerAnEarlierRunSwitched", "A controller an earlier run switched off is still off. Switch it on in Device Manager, or start this program as Administrator."));
			else if (restored.Length > 0)
				SetHeaderInfo(UiLanguage.T("MainForm.SwitchedControllerSBackOnLeft", "Switched {0} controller(s) back on, left off by an earlier run."), restored.Length);
			AppHelper.InitializeHidGuardian();
			// A controller arriving is only reported to a window which asked about that interface class.
			// Without asking, the sole word of it is the machine-wide node change, which says nothing
			// about what moved and costs a full device read to answer, so it is ignored - and a newly
			// plugged controller went unnoticed until the program was started again.
			//
			// The pads this program plugs in are controllers too, so starting emulation is heard the same
			// way and costs one device read of about a second. Measured at start-up, and left alone: they
			// cannot be told apart by name from the real controller they imitate, only by walking the
			// device tree, and a guess from timing would cost more than the second it saves.
			_DeviceNotification = DeviceDetector.RegisterDeviceInterface(Handle, DeviceDetector.HidInterfaceClass);
			System.Threading.Thread.CurrentThread.Name = "MainFormThread";
			ArmFaultInjection();
			Program.StartupTrace.WatchInterfaceWakes();
			// Initialize Debug panel.
			DebugPanel = new Forms.DebugForm();
			if (SettingsManager.Options.ShowDebugPanel)
				DebugPanel.ShowPanel();
			Global.InitDHelperHelper();
			Global.DHelper.DevicesUpdated += DHelper_DevicesUpdated;
			Global.DHelper.StatesRetrieved += DHelper_StatesRetrieved;
			Global.DHelper.XInputReloaded += DHelper_XInputReloaded;
			Main.SettingsGridPanel._ParentForm = this;
			Main.SettingsGridPanel.SettingsDataGridView.MultiSelect = true;
			// NotifySettingsChange will be called on event suspension and resume.
			SettingsManager.Current.NotifySettingsStatus = NotifySettingsStatus;
			// NotifySettingsChange will be called on setting changes.
			var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
			SettingsManager.Current.SettingChanged += Current_SettingChanged;
			Program.StartupTrace.Mark("MainForm_Load: before SettingsManager.Load");
			SettingsManager.Load(scheduler);
			Program.StartupTrace.Mark("MainForm_Load: after SettingsManager.Load");
			// After the rows are read, so its grid is bound once rather than again for each row.
			Main.SettingsGridPanel.InitPanel();
			// The devices are read while the rest of the window is built, so they are known when
			// the device thread starts rather than half a second after.
			Global.DHelper.BeginDeviceListRead();
			SettingsManager.Summaries.Items.ListChanged += Summaries_ListChanged;
			XInputMaskScanner.FileInfoCache.Load();
			// Once the games are read and before any game's page is made, each game plugin puts its games right, such as
			// mods taken out of a game's folder so that it starts clean. An export describes the pages and changes nothing.
			if (Plugins.PluginManager.Current != null && Program.ExportUiFolder == null)
				Plugins.PluginManager.Current.StartGames(SettingsManager.UserGames.ItemsToArraySynchronized().Select(x => x.FullPath));
			Main.InitGameToCustomizeComboBox();
			CleanStatusTimer = new System.Timers.Timer
			{
				AutoReset = false,
				SynchronizingObject = this,
				Interval = 3000
			};
			CleanStatusTimer.Elapsed += new System.Timers.ElapsedEventHandler(CleanStatusTimer_Elapsed);
			Main.ShowProgramsTab(SettingsManager.Options.ShowProgramsTab);
			Main.ShowSettingsTab(SettingsManager.Options.ShowSettingsTab);
			Main.ShowDevicesTab(SettingsManager.Options.ShowDevicesTab);
			yield return null;
			LoadPages();
			yield return null;
			AddMainControl();
			// The door opens as the options left it once the window holds its pages, so an assistant that reaches it reads the
			// whole window. An export describes the pages and leaves: it opens no door and writes no options file.
			if (Program.ExportUiFolder == null)
				Global.ApplyAiAccess();
			// On the screen Windows chose for the window, the one it was started from or else the main one.
			KeepMinimumOnScreen(this, Screen.FromHandle(Handle).WorkingArea);
			JocysCom.ClassLibrary.Win32.NativeMethods.CleanSystemTray();
			// If enabling first time and application version changed then...
			if (AppVersionChanged)
			{
				// Wipe all errors.
				ClearErrors(true);
			}
			MonitorErrors(true);
			// The issues are checked on their own from now on, and what they find is shown on the Issues tab.
			InitIssuesIcon();
			// After the work loading posted for each page, which selects its row and shows that row's settings: a box change
			// is saved into a row only once the page shows it.
			ControlsHelper.BeginInvoke(UpdateForm2);
			Program.StartupTrace.Mark("MainForm_Load: end");
		}

		/// <summary>Puts the control on the window, behind the words that say it is loading, which stay until its tabs are ready.</summary>
		void AddMainControl()
		{
			var shownPad = Main.PadOn(Main.MainTabControl.SelectedTab);
			shownPad?.HoldTables();
			SuspendLayout();
			Controls.Add(Main);
			// In front of the header and the status bar, so it is docked after them and takes what they leave. The words fill the
			// same place in front of it, and hide it.
			Controls.SetChildIndex(Main, 0);
			Controls.SetChildIndex(LoadingLabel, 0);
			ResumeLayout();
			shownPad?.ReleaseTables();
			Program.StartupTrace.Mark("MainControl: added");
		}

		private void DHelper_XInputReloaded(object sender, DInput.DInputEventArgs e)
		{
			ControlsHelper.BeginInvoke(() =>
			{
				var vi = e.XInputVersionInfo;
				var fi = e.XInputFileInfo;
				if (vi != null && fi != null)
				{
					var v = new Version(vi.FileMajorPart, vi.FileMinorPart, vi.FileBuildPart, vi.FilePrivatePart);
					var company = (vi.CompanyName ?? "").Replace("Microsoft Corporation", "Microsoft");
					ControlsHelper.SetText(StatusDllLabel, "{0} {1} ({2})", fi.Name, v, company);
					StatusDllLabel.Visible = true;
				}
				else
				{
					ControlsHelper.SetText(StatusDllLabel, "");
					StatusDllLabel.Visible = false;
				}
				if (Controller.IsLoaded)
				{
					if (Main?.PadControls != null)
						foreach (var pad in Main.PadControls)
							pad.UpdateForceFeedBack();
				}
				if (e.Error != null)
				{
					SetHeaderError(e.Error.Message);
				}
			});
		}

		/// <summary>Saves a change into the row selected on the controller page it belongs to, at once, on every step of a slider's drag too.</summary>
		private void Current_SettingChanged(object sender, SettingChangedEventArgs e)
		{
			Issues.OnChangeIssue.Changed();
			SettingsManager.Current.ApplySettingsToXML(Main.PadControls, e.Page);
		}

		private void DHelper_StatesRetrieved(object sender, DInput.DInputEventArgs e)
		{
			// Said, not acted on: the setting is the person's. The reads rest and resume by themselves.
			if (e.Error != null)
				ControlsHelper.BeginInvoke(() => SetHeaderError(e.Error.Message));
		}

		private void Summaries_ListChanged(object sender, ListChangedEventArgs e)
		{
			// If map to changed then re-detect devices.
			var pd = e.PropertyDescriptor;
			if (pd != null && pd.Name == "MapTo")
			{
				forceRecountDevices = true;
			}
		}

		private void AutoConfigure(Engine.Data.UserGame game)
		{
			var list = SettingsManager.UserDevices.Items.ToList();
			// Filter devices.
			if (SettingsManager.Options.ExcludeSupplementalDevices)
			{
				// Supplemental devices are specialized device with functionality unsuitable for the main control of an application,
				// such as pedals used with a wheel.The following subtypes are defined.
				var supplementals = list.Where(x => x.CapType == (int)SharpDX.DirectInput.DeviceType.Supplemental).ToArray();
				foreach (var supplemental in supplementals)
				{
					list.Remove(supplemental);
				}
			}
			if (SettingsManager.Options.ExcludeVirtualDevices)
			{
				// Exclude virtual devices so application could feed them.
				var virtualDevices = list.Where(x => x.InstanceName.Contains("vJoy")).ToArray();
				foreach (var virtualDevice in virtualDevices)
				{
					list.Remove(virtualDevice);
				}
				// The pads this program feeds are XInput devices, and XInput devices appear in
				// DirectInput enumeration as well. Reading one back makes the program take its own
				// output as an input, add it as a new device, and repeat. A device whose hardware
				// identifier carries the IG_ marker is an XInput device, which is how Microsoft
				// documents telling the two apart.
				var xInputDevices = list.Where(IsXInputDevice).ToArray();
				foreach (var xInputDevice in xInputDevices)
				{
					list.Remove(xInputDevice);
				}
			}
			// Move gaming wheels to the top index position by default.
			// Games like GTA need wheel to be first device to work properly.
			var wheels = list.Where(x =>
				x.CapType == (int)SharpDX.DirectInput.DeviceType.Driving ||
				x.CapSubtype == (int)DeviceSubType.Wheel
			).ToArray();
			foreach (var wheel in wheels)
			{
				list.Remove(wheel);
				list.Insert(0, wheel);
			}
			// Get configuration of devices for the game.
			var settings = SettingsManager.GetSettings(game.FileName);
			var knownDevices = settings.Select(x => x.InstanceGuid).ToList();
			var newSettingsToProcess = new List<Engine.Data.UserSetting>();
			var i = 0;
			while (true)
			{
				i++;
				// If there are devices which occupies current position then do nothing.
				if (settings.Any(x => x.MapTo == i))
					continue;
				// Try to select first unknown device.
				var newDevice = list.FirstOrDefault(x => !knownDevices.Contains(x.InstanceGuid));
				// If no device found then break.
				if (newDevice == null)
					break;
				// Create new setting for game/device.
				var newSetting = AppHelper.GetNewSetting(newDevice, game, i <= 4 ? (MapTo)i : MapTo.Disabled);
				newSettingsToProcess.Add(newSetting);
				// Add device to known list.
				knownDevices.Add(newDevice.InstanceGuid);
			}
			foreach (var item in newSettingsToProcess)
			{
				SettingsManager.UserSettings.Items.Add(item);
			}
		}

		/// <summary>True when a device is an XInput device, real or created by a driver.</summary>
		/// <remarks>
		/// Read from the identifiers the device already carries, so this costs nothing and needs no
		/// second enumeration of the system.
		/// </remarks>
		static bool IsXInputDevice(UserDevice device)
		{
			// The identifiers are included because a pad created moments ago has no hardware list yet.
			return DInput.VirtualDriverInstaller.CarriesInputGroup(device.HidHardwareIds)
				|| DInput.VirtualDriverInstaller.CarriesInputGroup(device.DevHardwareIds)
				|| DInput.VirtualDriverInstaller.CarriesInputGroup(device.HidDeviceId)
				|| DInput.VirtualDriverInstaller.CarriesInputGroup(device.DevDeviceId);
		}


		/// <summary>
		/// Link control with INI key. Value/Text of control will be automatically tracked and INI file updated.
		/// </summary>
		private void UpdateSettingsMap()
		{
			// INI setting keys with controls.
			SettingsManager.Current.ConfigLoaded += Current_ConfigLoaded;
			Main.OptionsPanel.UpdateSettingsMap();
			Main.OptionsPanel.InternetPanel.UpdateSettingsMap();
			Main.OptionsPanel.UpdatePanel.UpdateSettingsMap();
		}

		Func<string> _statusTimerText;
		int? _lastSaveCount;
		int? _lastSuspendCount;

		private void Current_ConfigSaved(object sender, SettingEventArgs e)
		{
			_lastSaveCount = e.Count;
			StatusSaveLabel.Text = string.Format(UiLanguage.T("MainForm.SaveCountStatus", "S {0}"), e.Count);
		}

		private void Current_ConfigLoaded(object sender, SettingEventArgs e)
		{
			var name = e.Name;
			_statusTimerText = () => string.Format(UiLanguage.T("MainForm.Loaded", "'{0}' loaded."), name);
			StatusTimerLabel.Text = _statusTimerText();
		}

		private void MainForm_KeyDown(object sender, KeyEventArgs e)
		{
			// If pad controls not initializes yet then return.
			if (Main?.PadControls == null)
				return;
			for (var i = 0; i < Main.PadControls.Length; i++)
			{
				// If Escape key was pressed while recording then...
				if (e.KeyCode == Keys.Escape)
				{
					var recordingWasStopped = Main.PadControls[i].StopRecording();
					if (recordingWasStopped)
					{
						e.Handled = true;
						e.SuppressKeyPress = true;
					};
				}
			}
			_statusTimerText = null;
			StatusTimerLabel.Text = "";
		}

		private void CleanStatusTimer_Elapsed(object sender, EventArgs e)
		{
			if (Program.IsClosing)
				return;
			_statusTimerText = null;
			StatusTimerLabel.Text = "";
		}

		#region Control Changed Events

		public void NotifySettingsStatus(int eventsSuspendCount)
		{
			_lastSuspendCount = eventsSuspendCount;
			StatusEventsLabel.Text = string.Format(UiLanguage.T("MainForm.Suspend", "Suspend: {0}"), eventsSuspendCount);
		}

		#endregion

		/// <summary>Faults this build can be told to raise, so a report can be reproduced.</summary>
		/// <remarks>
		/// A report can arrive describing the failure to report a failure: something throws on this
		/// thread, the framework tries to build its error window, and building it fails as well, so
		/// the original fault is never named. Waiting for that to happen again teaches nothing.
		/// Set X360CE_THROW_AFTER to a number of seconds to raise one while running, or
		/// X360CE_THROW_ON_CLOSE to raise one while closing, which is when the framework can no
		/// longer create a window. Nothing is armed unless the variable is set.
		/// </remarks>
		System.Windows.Forms.Timer _faultTimer;

		void ArmFaultInjection()
		{
			ArmHangInjection();
			var after = Environment.GetEnvironmentVariable("X360CE_THROW_AFTER");
			if (string.IsNullOrEmpty(after) || !int.TryParse(after, out var seconds) || seconds <= 0)
				return;
			// Held in a field. A timer that only a local variable refers to is collected before
			// it ever ticks, and its finaliser stops it, so the fault silently never happens.
			_faultTimer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
			_faultTimer.Tick += (s, e) =>
			{
				_faultTimer.Stop();
				// Raised through the form's own message loop rather than straight out of the tick.
				// A timer's window discards what its tick throws, so a fault raised there is lost
				// and reaches neither the handler nor the report - which is not how application
				// code fails.
				BeginInvoke((MethodInvoker)(() =>
				{
					throw new InvalidOperationException("Injected fault: X360CE_THROW_AFTER.");
				}));
			};
			_faultTimer.Start();
		}

		/// <summary>Holds the interface thread as a deadlock would, so what a recording says about a window that stops answering can be seen.</summary>
		/// <remarks>
		/// Set X360CE_HANG_AFTER to a number of seconds: a posted call then waits for a .NET lock another thread holds, for
		/// X360CE_HANG_FOR seconds (15 when not set), and the window answers nothing meanwhile. Nothing is armed unless the
		/// variable is set.
		/// </remarks>
		System.Windows.Forms.Timer _hangTimer;

		void ArmHangInjection()
		{
			var after = Environment.GetEnvironmentVariable("X360CE_HANG_AFTER");
			if (string.IsNullOrEmpty(after) || !int.TryParse(after, out var seconds) || seconds <= 0)
				return;
			if (!int.TryParse(Environment.GetEnvironmentVariable("X360CE_HANG_FOR"), out var holdFor) || holdFor <= 0)
				holdFor = 15;
			_hangTimer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
			_hangTimer.Tick += (s, e) =>
			{
				_hangTimer.Stop();
				ControlsHelper.BeginInvoke(() => WaitForInjectedLock(holdFor));
			};
			_hangTimer.Start();
		}

		static void WaitForInjectedLock(int seconds)
		{
			var gate = new object();
			using (var held = new System.Threading.ManualResetEventSlim())
			{
				var holder = new System.Threading.Thread(() =>
				{
					lock (gate)
					{
						held.Set();
						System.Threading.Thread.Sleep(seconds * 1000);
					}
				}) { IsBackground = true, Name = "InjectedHangHolder" };
				holder.Start();
				held.Wait();
			}
			lock (gate) { }
		}

		/// <summary>A critical issue this build can be told to report, so a report of one standing can be reproduced.</summary>
		/// <remarks>
		/// The issues that are critical need a machine without a runtime or on an old Windows, and making one costs the
		/// machine. Set X360CE_CRITICAL_ISSUE to the text it says; it is checked after every other issue. Nothing is reported
		/// unless the variable is set.
		/// </remarks>
		class ToldCriticalIssue : JocysCom.ClassLibrary.Controls.IssuesControl.IssueItem
		{
			public const string Variable = "X360CE_CRITICAL_ISSUE";

			public ToldCriticalIssue(string text)
			{
				Name = "Told";
				FixName = null;
				_text = text;
			}

			readonly string _text;

			public override void CheckTask()
			{
				SetSeverity(JocysCom.ClassLibrary.Controls.IssuesControl.IssueSeverity.Critical, 0, _text);
			}
		}

		private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
		{
			Program.StartupTrace.Mark("closing: start");
			Program.IsClosing = true;
			JocysCom.ClassLibrary.Mcp.McpListener.Program.Stop();
			Plugins.PluginMcpDoors.CloseAll();
			JocysCom.ClassLibrary.Mcp.McpTunnel.Stop();
			// Remember where the window was, so the next run opens where this one was left rather
			// than back in the middle of whatever the screen is being used for.
			SettingsManager.Options.WindowPosition?.SavePosition(this);
			if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X360CE_THROW_ON_CLOSE")))
				throw new InvalidOperationException("Injected fault: X360CE_THROW_ON_CLOSE.");
			MonitorErrors(false);
			// Wrap into try catch so that the form will always close and
			// there will be no need to kill it by using task manager if exception is thrown.
			try
			{
				OnCloseAction();
			}
			catch (Exception) { }
		}

		private void OnCloseAction()
		{
			// Disable force feedback effect before closing application.
			// The Test sliders' motors are stopped through the path that started them. Nothing here takes a lock the
			// input thread takes.
			var testMotorsRan = false;
			if (Main?.PadControls != null)
				for (var i = 0; i < Main.PadControls.Length; i++)
					testMotorsRan |= Main.PadControls[i].StopTestVibration();
			//BeginInvoke((Action)delegate()
			//{
			//	XInput.FreeLibrary();
			//});
			// The engine's next pass takes that to the motors.
			if (testMotorsRan)
				System.Threading.Tasks.Task.Delay(100).Wait();
			StopLoops();
			// An export only describes the window, so it leaves the settings, and what HID Hide hides, as it found them.
			if (Program.ExportUiFolder == null && AllowDHelperStart)
			{
				SaveAll();
				Program.StartupTrace.Mark("closing: settings saved");
				AppHelper.UnInitializeHidHide();
				Program.StartupTrace.Mark("closing: HID Hide restored");
			}
			AppHelper.UnInitializeHidGuardian();
			Program.StartupTrace.Mark("closing: HID Guardian restored");
		}

		#region Timer

		public bool forceRecountDevices = true;

		public Guid AutoSelectControllerInstance = Guid.Empty;
		public bool AllowDHelperStart;

		#region Issue Icon Timer

		/// <summary>Makes the Issues tab blink, and runs only while a critical issue stands.</summary>
		public System.Timers.Timer IssueIconTimer;

		private void InitIssuesIcon()
		{
			IssueIconTimer = new System.Timers.Timer
			{
				SynchronizingObject = this,
				AutoReset = false,
				Interval = 1000
			};
			IssueIconTimer.Elapsed += IssueIconTimer_Elapsed;
			UpdateIssuesIcon();
		}

		private void IssueIconTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
		{
			UpdateIssuesIcon();
		}

		/// <summary>Shows on the Issues tab how many issues the last round of checks found, blinking while one of them is critical.</summary>
		/// <remarks>Called as each round ends, and by the blinking; nothing else changes what it shows.</remarks>
		private void UpdateIssuesIcon()
		{
			var key = Main.IssuesTabPage.ImageKey;
			var moderateCount = Main.IssuesPanel.ModerateIssuesCount;
			var criticalCount = Main.IssuesPanel.CriticalIssuesCount ?? 0;
			var text = (moderateCount ?? 0) == 0
				? UiLanguage.T("MainForm.IssuesTab", "Issues")
				: string.Format(moderateCount == 1 ? UiLanguage.T("MainForm.OneIssue", "{0} Issue") : UiLanguage.T("MainForm.SeveralIssues", "{0} Issues"), moderateCount);
			// If unknown then...
			if (!moderateCount.HasValue)
			{
				// Show refreshing icon.
				key = "refresh_32x32.png";
			}
			// If critical issues found then...
			if (criticalCount > 0)
			{
				// Make it blink.
				key = key == "fix_32x32.png"
					? "fix_off_32x32.png"
					: "fix_32x32.png";
			}
			else if (moderateCount > 0)
				key = "fix_32x32.png";
			else
				key = "ok_off_32x32.png";
			// Set tab image.
			if (Main.IssuesTabPage.ImageKey != key)
				Main.IssuesTabPage.ImageKey = key;
			// Set tab text.
			ControlsHelper.SetText(Main.IssuesTabPage, text);
			if (Program.IsClosing || criticalCount == 0)
				return;
			IssueIconTimer.Start();
		}

		#endregion

		private void UpdateForm1()
		{
			//if (DesignMode) return;
			// Check for various issues.
			InitIssuesPanel();
			Program.StartupTrace.Mark("UpdateForm1: end");
		}

		/// <summary>Starts what waited for the pages to be given their settings: the settings' events and the engine.</summary>
		/// <remarks>
		/// Neither waits for the issue checks: an issue gates only what it protects, and the virtual bus checks for itself
		/// what it needs. So a machine with a critical issue reads its controllers, and keeps a box change, while the Issues tab
		/// says what to fix.
		/// </remarks>
		private void UpdateForm2()
		{
			if (Program.IsClosing)
				return;
			Program.StartupTrace.Mark("UpdateForm2: start");
			ScheduleUpdateProbe();
			// The program an update replaced, which could not be deleted while it ran.
			OptionsUpdateUserControl.DeleteLeftovers(Application.ExecutablePath);
			// Start capture setting change events.
			SettingsManager.Current.ResumeEvents();
			Program.StartupTrace.Mark("UpdateForm2: end");
			// Use this property to make sure that DHelper never starts unless all steps are fully initialised.
			AllowDHelperStart = true;
			// The controllers HID Hide hides are shown while the engine starts reading Raw Input, which then has them open
			// and keeps them readable once they are hidden again.
			AppHelper.ShowHiddenForRawInputStart();
			StartLoops();
			AppHelper.HideAgainAfterRawInputStart();
			TabSteps = MakeTabsReady().GetEnumerator();
			TabWindowsTimer = new System.Windows.Forms.Timer { Interval = 1 };
			TabWindowsTimer.Tick += TabWindowsTimer_Tick;
			UpdateTabWindowsTimer();
		}

		#region Tabs slowest to open, made ready before they are opened

		/// <summary>What is left of making the tabs ready.</summary>
		IEnumerator<object> TabSteps;

		/// <summary>Takes the next steps of making the tabs ready, so that a tab opens as fast the first time as later.</summary>
		/// <remarks>Null once they are ready. A timer's message comes after everything else the window has to do, so the window answers between runs of steps.</remarks>
		System.Windows.Forms.Timer TabWindowsTimer;

		/// <summary>How long one run of steps goes on.</summary>
		const int TabWindowsStepMilliseconds = 30;

		/// <summary>Makes the tabs ready only while somebody can open one: not minimised or in the tray, where a game may be running.</summary>
		void UpdateTabWindowsTimer()
		{
			if (TabWindowsTimer == null || Program.IsClosing)
				return;
			var canOpen = Visible && WindowState != FormWindowState.Minimized;
			TabWindowsTimer.Enabled = canOpen;
		}

		/// <summary>Starts what runs over and over behind the window: the issue round and the engine.</summary>
		/// <remarks>
		/// As soon as the pages have their settings, because a game may be waiting for its controller. The status bar's
		/// counters start when the main control shows: they are written by the interface timer and <see cref="ShowDevicesRead"/>.
		/// </remarks>
		void StartLoops()
		{
			UpdateForm1();
			Program.StartupTrace.Mark("device thread start");
			Global.DHelper.Start();
		}

		/// <summary>Stops what runs over and over, as soon as the program is certain to close, so the status bar's counters say what still runs.</summary>
		void StopLoops()
		{
			LoadTimer?.Dispose();
			LoadTimer = null;
			TabWindowsTimer?.Dispose();
			TabWindowsTimer = null;
			IssueIconTimer?.Stop();
			InterfaceTimer.Stop();
			ShowInterfaceRate();
			// A recording that runs keeps its file.
			Main?.RecorderPanel.StopRecording();
			Main?.IssuesPanel.TasksTimer.SleepTimerStop();
			if (Global.DHelper != null)
			{
				Global.DHelper.Stop();
				ControlsHelper.SetText(UpdateFrequencyLabel, UiLanguage.T("MainForm.HardwareRate", "HW Hz: {0}"), 0);
			}
			Program.StartupTrace.Mark("loops stopped");
		}

		private void TabWindowsTimer_Tick(object sender, EventArgs e)
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				while (watch.ElapsedMilliseconds < TabWindowsStepMilliseconds)
				{
					if (TabSteps.MoveNext())
						continue;
					TabWindowsTimer.Dispose();
					TabWindowsTimer = null;
					return;
				}
			}
			catch (Exception ex)
			{
				// Past the words the page is in use, and its next opening does what was left.
				if (!LoadingLabel.IsDisposed)
					ShowLoadingFailed(ex);
				throw;
			}
		}

		/// <summary>Does before anybody asks what opening each tab slowest to open would do.</summary>
		/// <remarks>
		/// The tabs across the top are made ready behind the words that say the window is loading, which then give way to the
		/// control. The tabs inside each controller page then have their windows made, with the window in use, and the pages
		/// that join them only for a device that needs them are shown once, unseen. Windows come
		/// one at a time, because showing a page makes all of them in one go, which held the window for up to two seconds a
		/// page. The Cloud tab is left out: its queue starts sending once it has a window.
		/// </remarks>
		IEnumerable<object> MakeTabsReady()
		{
			var tabs = Main.MainTabControl;
			foreach (var page in Main.ControlPages.Concat(new[] { Main.OptionsTabPage, Main.GamesTabPage }).Where(x => x != tabs.SelectedTab).ToArray())
			{
				Main.PadOn(page)?.HoldTables();
				foreach (var step in MakeWindows(ShownWith(page)))
					yield return step;
				// Shown once, unseen: everything on it is created and runs its Load, as on a first opening.
				if (page != tabs.SelectedTab)
				{
					page.Visible = true;
					page.Visible = false;
				}
				Main.PadOn(page)?.ReleaseTables();
				yield return null;
			}
			Program.StartupTrace.Mark("tabs ready");
			Controls.Remove(LoadingLabel);
			LoadingLabel.Dispose();
			RemoveTask(TaskName.Loading);
			// The header names the page shown from here on, as it does each one chosen after it.
			if (tabs.SelectedTab != null)
				SetHeaderSubject(tabs.SelectedTab.Text);
			Program.StartupTrace.Mark("MainControl: shown");
			InterfaceTimer.Start();
			ShowInterfaceRate();
			ShowDevicesRead();
			yield return null;
			foreach (var pad in Main.PadControls)
			{
				foreach (var page in pad.PadTabControl.TabPages.Cast<TabPage>().ToArray())
					foreach (var step in MakeWindows(ShownWith(page)))
						yield return step;
				foreach (var step in pad.MakeSparePagesReady())
					yield return step;
			}
			Program.StartupTrace.Mark("controller tabs ready");
		}

		/// <summary>Makes the windows of these controls that have none, one a step.</summary>
		/// <remarks>
		/// Each window made tells the controls on it that their binding context is new, and a bound grid rebuilds its rows
		/// every time it hears that. Holding the context itself, a grid does not hear it.
		/// </remarks>
		internal static IEnumerable<object> MakeWindows(IEnumerable<Control> controls)
		{
			var all = controls.ToArray();
			foreach (var grid in all.OfType<DataGridView>())
				grid.BindingContext = grid.BindingContext;
			foreach (var control in all)
			{
				// A control a list of inputs has let go of since is gone. Asking for the handle makes the window.
				if (!control.IsDisposed && !control.IsHandleCreated)
				{
					var handle = control.Handle;
				}
				yield return null;
			}
		}

		/// <summary>A control and what is on it as far as it shows with it: the tabs of a tab control not open are left out.</summary>
		internal static IEnumerable<Control> ShownWith(Control control)
		{
			yield return control;
			var tabs = control as TabControl;
			foreach (var child in control.Controls.Cast<Control>().ToArray())
				if (tabs == null || child == tabs.SelectedTab)
					foreach (var item in ShownWith(child))
						yield return item;
		}

		#endregion

		/// <summary>
		/// This method will run continuously if form is not minimized.
		/// </summary>
		private void UpdateForm3()
		{
			// Allow if not testing or testing with option enabled.
			var o = SettingsManager.Options;
			var allow = !o.TestEnabled || o.TestUpdateInterface;
			if (!allow)
				return;
			Global.TriggerControlUpdates();
		}

		public void UpdateStatus(string message = "")
		{
			var reloads = Program.ReloadCount;
			var errors = Program.ErrorCount;
			_statusTimerText = () => string.Format(UiLanguage.T("MainForm.ReloadAndErrorStatus", "Reloads: {0}, Errors: {1} {2}"),
				reloads, errors, message);
			ControlsHelper.SetText(StatusTimerLabel, _statusTimerText());
		}
		#endregion

		#region Check Files

		private bool IsFileSame(string fileName)
		{
			return false;
			//if (!System.IO.File.Exists(fileName)) return false;
			//var md5 = new System.Security.Cryptography.MD5CryptoServiceProvider();
			//StreamReader sr;
			//// Get MD5 of file on the disk.
			//sr = new StreamReader(fileName);
			//var dMd5 = new Guid(md5.ComputeHash(sr.BaseStream));
			//// Get MD5 of resource file.
			//if (fileName == dllFile0) fileName = dllFile;
			//if (fileName == dllFile1) fileName = dllFile;
			//if (fileName == dllFile2) fileName = dllFile;
			//if (fileName == dllFile3) fileName = dllFile;
			//var assembly = Assembly.GetExecutingAssembly();
			//sr = new StreamReader(assembly.GetManifestResourceStream(this.GetType().Namespace + ".Presets." + fileName));
			//var rMd5 = new Guid(md5.ComputeHash(sr.BaseStream));
			//// return result.
			//return rMd5.Equals(dMd5);
		}

		public bool CreateFile(string resourceName, string destinationFileName, ProcessorArchitecture oldArchitecture, ProcessorArchitecture newArchitecture)
		{
			if (destinationFileName == null)
				destinationFileName = resourceName;
			DialogResult answer;
			var form = new MessageBoxForm
			{
				StartPosition = FormStartPosition.CenterParent
			};
			var oldDesc = EngineHelper.GetProcessorArchitectureDescription(oldArchitecture);
			var newDesc = EngineHelper.GetProcessorArchitectureDescription(newArchitecture);
			var fileName = new FileInfo(destinationFileName).Name;
			answer = form.ShowForm(
				string.Format(UiLanguage.T("MainForm.ArchitectureMismatchReplace", "You are running {2} application but {0} on the disk was built for {1} architecture.\r\n\r\nDo you want to replace {0} file with {2} version?"), fileName, oldDesc, newDesc),
				UiLanguage.T("MainForm.ArchitectureMismatch", "Processor architecture mismatch."),
				MessageBoxButtons.YesNo, MessageBoxIcon.Information);
			if (answer == DialogResult.Yes)
			{
				return AppHelper.WriteFile(resourceName, destinationFileName);
			}
			return true;
		}

		public bool CreateFile(string resourceName, string destinationFileName, Version oldVersion = null, Version newVersion = null)
		{
			if (destinationFileName == null)
				destinationFileName = resourceName;
			DialogResult answer;
			var form = new MessageBoxForm
			{
				StartPosition = FormStartPosition.CenterParent
			};
			var fileName = new FileInfo(destinationFileName).FullName;
			if (newVersion == null)
			{
				answer = form.ShowForm(
					string.Format(UiLanguage.T("MainForm.FileNotFoundCreate", "'{0}' was not found.\r\nThis file is required for emulator to function properly.\r\n\r\nDo you want to create this file?"), fileName),
					string.Format(UiLanguage.T("MainForm.FileNotFound", "'{0}' was not found."), destinationFileName),
					MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
			}
			else
			{
				answer = form.ShowForm(
					string.Format(UiLanguage.T("MainForm.NewFileVersionUpdate", "New version of this file is available:\r\n{0}\r\n\r\nOld version: {1}\r\nNew version: {2}\r\n\r\nDo you want to update this file?"), fileName, oldVersion, newVersion),
					string.Format(UiLanguage.T("MainForm.NewFileVersionAvailable", "New version of '{0}' file is available."), destinationFileName),
					MessageBoxButtons.YesNo, MessageBoxIcon.Information);
			}
			if (answer == DialogResult.Yes)
			{
				return AppHelper.WriteFile(resourceName, destinationFileName);
			}
			return true;
		}

		#endregion

		#region Allow only one copy of Application at a time

		/// <summary>Stores the unique windows message id from the RegisterWindowMessage call.</summary>
		private int _WindowMessage;

		/// <summary>Used to determine if the application is already open.</summary>
		private System.Threading.Mutex _Mutex;

		public const int wParam_Restore = 1;
		public const int wParam_Close = 2;

		/// <summary>True when another copy was already running when this one registered.</summary>
		private bool _OtherCopy;

		/// <summary>
		/// Takes this copy's place among the running copies: the mutex that says one is running, and
		/// the message id the others reach it by. Every copy registers, whether or not only one copy is
		/// allowed, or the /Exit switch cannot reach the copy it is meant to close.
		/// </summary>
		/// <remarks>
		/// Copies are found by the program's name and, for a copy started with /Profile, its settings folder: /Exit and a
		/// second start reach only the copy on the same folder, and only one copy is allowed per folder. A copy started
		/// without /Profile is found by the program's name alone.
		/// </remarks>
		/// <returns>True when another copy was already running.</returns>
		public bool RegisterInstance()
		{
			if (_Mutex != null)
				return _OtherCopy;
			var ic = new System.Configuration.Install.InstallContext(null, Environment.GetCommandLineArgs());
			var uid = InstanceName(ic.Parameters.ContainsKey("Profile") ? EngineHelper.AppDataPath : null);
			_Mutex = new System.Threading.Mutex(false, uid);
			_WindowMessage = NativeMethods.RegisterWindowMessage(uid, out var error);
			_OtherCopy = !_Mutex.WaitOne(1, true);
			return _OtherCopy;
		}

		/// <summary>
		/// The name a copy is found by, for its mutex and the message the others reach it with: the program's name, and for a
		/// copy started on a settings folder of its own with /Profile, the folder's hash.
		/// </summary>
		/// <param name="profileFolder">The folder a copy was started on with /Profile, or null for one started without it.</param>
		public static string InstanceName(string profileFolder)
		{
			var uid = ((AssemblyProductAttribute)typeof(MainForm).Assembly.GetCustomAttributes(typeof(AssemblyProductAttribute), false).First()).Product;
			if (profileFolder == null)
				return uid;
			// A mutex name holds no backslash, so the folder is named by its hash.
			var folder = System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(profileFolder).TrimEnd('\\').ToLowerInvariant());
			using (var sha = System.Security.Cryptography.SHA256.Create())
				return uid + "_" + BitConverter.ToString(sha.ComputeHash(folder), 0, 16).Replace("-", "");
		}

		/// <summary>The name a copy started with these arguments is found by, as <see cref="InstanceName"/> names it.</summary>
		/// <param name="args">The copy's command line, its program first.</param>
		public static string InstanceNameOf(string[] args)
		{
			var ic = new System.Configuration.Install.InstallContext(null, args);
			return InstanceName(ic.Parameters.ContainsKey("Profile") ? EngineHelper.ResolveAppDataPath(args) : null);
		}

		/// <summary>
		/// Broadcast message to other instances of this application.
		/// </summary>
		/// <param name="wParam">Send parameter to other instances of this application.</param>
		/// <returns>True - other instances exists; False - other instances doesn't exist.</returns>
		public bool BroadcastMessage(int wParam)
		{
			var otherCopy = RegisterInstance();
			// If this is not the first instance then...
			if (otherCopy)
			{
				// Broadcast a message with parameters to another instance.
				var recipients = (int)BSM.BSM_APPLICATIONS;
				var flags = BSF.BSF_IGNORECURRENTTASK | BSF.BSF_POSTMESSAGE;
				NativeMethods.BroadcastSystemMessage((int)flags, ref recipients, _WindowMessage, wParam, 0, out var error);
			}
			return otherCopy;
		}

		/// <summary>
		/// NOTE: you must be careful with this method, because this method is responsible for all the
		/// windows messages that are coming to the form.
		/// </summary>
		/// <param name="m"></param>
		/// <remarks>This overrides the windows messaging processing</remarks>
		protected override void DefWndProc(ref Message m)
		{
			if (m.Msg == HotkeyHelper.WM_HOTKEY && m.WParam.ToInt32() == EmulationHotkeyId)
				ToggleEmulation();
			if (m.Msg == DeviceDetector.WM_DEVICECHANGE)
			{
				Recording.ReportRecorder.CountDeviceChange();
				// Reading the message is interface work; deciding whether it is worth a device read is
				// not, so the rule is asked for rather than restated here. All this does is raise a flag
				// which the device thread reads once per pass.
				var change = (JocysCom.ClassLibrary.Win32.DBT)m.WParam.ToInt32();
				if (Global.DHelper != null && DeviceDetector.IsDeviceListChange(change))
					Global.DHelper.UpdateDevicesEnabled = true;
			}
			// If message value was found then...
			else if (m.Msg == _WindowMessage)
			{
				// Show currently running instance.
				if (m.WParam.ToInt32() == wParam_Restore)
				{
					RestoreFromTray(true);
				}
				//  Close currently running instance.
				if (m.WParam.ToInt32() == wParam_Close)
				{
					Close();
				}
			}
			// Let the normal windows messaging process it.
			base.DefWndProc(ref m);
		}

		#endregion

		#region Issues Panel

		private readonly object issuesPanelLock = new object();

		private void InitIssuesPanel()
		{
			lock (issuesPanelLock)
			{
				var issues = _startupIssues = new JocysCom.ClassLibrary.Controls.IssuesControl.IssueItem[]
				{
					new ExeFileIssue(),
					new ArchitectureIssue(),
					new CppX86RuntimeInstallIssue(),
					new CppX64RuntimeInstallIssue(),
					new HotfixIssue(),
					new XboxDriversIssue(),
					new VirtualDeviceDriverIssue(),
					new VirtualDriverNotWorkingIssue(),
					new LeftoverVirtualPadsIssue(),
					new ForceFeedbackIssue(),
					new UnfinishedVirtualPadsIssue(),
					new RestartToFinishRemovalIssue(),
					new SwitchedOffControllersIssue(),
					new XboxDirectInputIssue(),
					new HidHideIssue(),
					new RawInputMissingIssue(),
					new AiAccessIssue(),
					new AiSkillIssue(),
					new PluginIssue(),
				};
				var told = Environment.GetEnvironmentVariable(ToldCriticalIssue.Variable);
				if (!string.IsNullOrEmpty(told))
					issues = _startupIssues = issues.Concat(new[] { new ToldCriticalIssue(told) }).ToArray();
				Main.IssuesPanel.AddIssues(issues);
				// Each check of the first round is marked in the start-up trace, which shows what the round costs.
				foreach (var issue in issues)
					issue.Checked += Issue_CheckedAtStartup;
				Main.IssuesPanel.IsSuspended = new Func<bool>(IssuesPanel_IsSuspended);
				// The person is looking: what they changed elsewhere, in an installer or HID Hide's own program, is read now.
				Main.IssuesPanel.VisibleChanged += (sender, e) =>
				{
					if (Main.IssuesPanel.Visible)
						Issues.OnChangeIssue.Changed();
				};
				Main.IssuesPanel.CheckCompleted += IssuesPanel_CheckCompleted;
				// Whether the checks run at all is the person's choice, kept with the settings.
				Main.IssuesPanel.ChecksButton.Checked = SettingsManager.Options.IssueChecksEnabled;
				Main.IssuesPanel.ChecksButton.CheckedChanged += (sender, e) =>
					SettingsManager.Options.IssueChecksEnabled = Main.IssuesPanel.ChecksButton.Checked;
				// This will start execution of Tasks Timer.
				Main.IssuesPanel.TasksTimer.ChangeSleepInterval(5000);
				Main.IssuesPanel.TasksTimer.DoActionNow();
			}
		}

		// When Application is started minimized then FormEventsEnabled will be set to false
		// Which means that IssuePanel will be suspended and will never run at least once.
		// This 'FirstRunIsDone' property will allow to check for issues at least once.
		private bool FirstRunIsDone = false;

		private bool IssuesPanel_IsSuspended()
		{
			var o = SettingsManager.Options;
			var allow = (FormEventsEnabled || !FirstRunIsDone) && (!o.TestEnabled || o.TestCheckIssues);
			if (allow)
				FirstRunIsDone = true;
			return !allow;
		}

		/// <summary>The checks of the first round, marked in the start-up trace until that round is done.</summary>
		private volatile JocysCom.ClassLibrary.Controls.IssuesControl.IssueItem[] _startupIssues;

		/// <summary>Whether the first round of issue checks, which runs while the window and the controllers start, is still running.</summary>
		/// <remarks>A check that is slow and that nothing needs at once waits for the next round, a few seconds later.</remarks>
		public bool CheckingAtStartup { get { return _startupIssues != null; } }

		private void Issue_CheckedAtStartup(object sender, EventArgs e)
		{
			Program.StartupTrace.Mark("issue checked: " + sender.GetType().Name);
		}

		// Remember previous has issues status.
		private int oldCriticalIssueCount;

		/// <summary>Shows what a round of checks found; runs on the checks' own thread.</summary>
		private void IssuesPanel_CheckCompleted(object sender, EventArgs e)
		{
			var startupIssues = _startupIssues;
			if (startupIssues != null)
			{
				_startupIssues = null;
				Program.StartupTrace.Mark("issues checked");
				foreach (var issue in startupIssues)
					issue.Checked -= Issue_CheckedAtStartup;
			}
			var newCriticalIssuesCount = Main.IssuesPanel.CriticalIssuesCount ?? 00;
			// A critical issue new since the last round brings the Issues tab to the front.
			var focus = oldCriticalIssueCount == 0 && newCriticalIssuesCount > 0;
			oldCriticalIssueCount = newCriticalIssuesCount;
			ControlsHelper.BeginInvoke(() =>
			{
				if (Program.IsClosing || IsDisposed)
					return;
				UpdateIssuesIcon();
				if (focus)
					Main.MainTabControl.SelectedTab = Main.IssuesTabPage;
			});
		}

		#endregion

		#region Device Form

		/// <summary>Asks which devices to map to a controller. Null when nothing was chosen.</summary>
		/// <remarks>
		/// The dialog is built here and thrown away here. It used to be built once during startup
		/// and kept for the life of the program, which left this method depending on that step
		/// having run: any startup path that did not reach it left the field empty, and the Add
		/// button then failed on a button press far away from the cause. Building a dialog when it
		/// is opened costs nothing measurable and removes the ordering entirely.
		///
		/// Cancelling now answers nothing. Sharing one dialog meant the chosen devices outlived the
		/// dialog that chose them, so cancelling returned whatever was picked the time before and
		/// mapped it again.
		/// </remarks>
		public UserDevice[] ShowDeviceForm()
		{
			using (var form = new MapDeviceToControllerForm())
			{
				form.StartPosition = FormStartPosition.CenterParent;
				ControlsHelper.CheckTopMost(form);
				return form.ShowDialog() == DialogResult.OK
					? form.SelectedDevices
					: null;
			}
		}

		#endregion

		/// <summary>
		/// Clean up any 
		/// being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				// Static events keep this window alive and call into its disposed controls, also when it
				// is disposed without being closed.
				SettingsManager.CurrentGame_PropertyChanged -= CurrentGame_PropertyChanged;
				SettingsManager.ActiveGame_PropertyChanged -= ActiveGame_PropertyChanged;
				JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged -= FormsTheme_ThemeChanged;
				Global.UpdateControlFromStates -= Global_UpdateControlFromStates;
				SettingsManager.Current.SettingChanged -= Current_SettingChanged;
				SettingsManager.Current.ConfigLoaded -= Current_ConfigLoaded;
				SettingsManager.Options.PropertyChanged -= Options_PropertyChanged;
				SettingsManager.AiOptions.PropertyChanged -= AiOptions_PropertyChanged;
				SettingsManager.Summaries.Items.ListChanged -= Summaries_ListChanged;
				if (Global.DHelper != null)
				{
					Global.DHelper.DevicesUpdated -= DHelper_DevicesUpdated;
					Global.DHelper.StatesRetrieved -= DHelper_StatesRetrieved;
					Global.DHelper.XInputReloaded -= DHelper_XInputReloaded;
				}
			}
			if (disposing && (components != null))
			{
				if (_Mutex != null)
				{
					_Mutex.Dispose();
				}
				DisposeUpdateProbe();
				DisposeInterfaceUpdate();
				EmulationButtonsTimer?.Dispose();
				LoadTimer?.Dispose();
				TabWindowsTimer?.Dispose();
				// Off the screen first, so closing shows at once whatever is left to do.
				Hide();
				Program.StartupTrace.Mark("closing: window hidden");
				// Before the controls, so the devices and the virtual controllers are let go of as soon as the window is closed.
				if (Global.DHelper != null)
					Global.DHelper.Dispose();
				Program.StartupTrace.Mark("closing: engine disposed");
				components.Dispose();
				Program.StartupTrace.Mark("closing: components disposed");
				if (Program.IsClosing)
				{
					// The window's handle only, which takes its child windows with it, without disposing each control.
					// About 3,500 windows left for Windows to destroy as the process ends could stop the mouse for most
					// of a second (Issue #1633).
					DestroyHandle();
					Program.StartupTrace.Mark("closing: windows destroyed");
					Program.EndProcess();
				}
				// Not on the window yet when the window is closed while it loads.
				Main?.Dispose();
				//lock (checkTimerLock)
				//{
				//	// If timer is disposed then return;
				//	if (checkTimer == null) return;
				//	CheckAll();
				//}
			}
			base.Dispose(disposing);
		}

		private void ExitToolStripMenuItem_Click(object sender, EventArgs e)
		{
			Close();
		}

		#region Current Game

		private void CurrentGame_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			// If pad controls not initializes yet then return.
			if (Main?.PadControls == null)
				return;
			// The event is static and can arrive while the window is going away; its controls are gone then.
			if (IsDisposed || Disposing || Main.GameToCustomizeComboBox.ComboBox == null)
				return;
			var game = SettingsManager.CurrentGame;
			if (game == null)
				return;
			// Update PAD Control. A page whose rows change selects one and shows its settings itself.
			foreach (var ps in Main.PadControls)
			{
				if (ps != null)
					ps.UpdateFromCurrentGame();
			}
			var selectedGame = (UserGame)Main.GameToCustomizeComboBox.ComboBox.SelectedItem;
			if (selectedGame != game)
			{
				Main.GameToCustomizeComboBox.SelectedIndexChanged -= Main.GameToCustomizeComboBox_SelectedIndexChanged;
				Main.GameToCustomizeComboBox.ComboBox.SelectedItem = game;
				Main.GameToCustomizeComboBox.SelectedIndexChanged += Main.GameToCustomizeComboBox_SelectedIndexChanged;
			}
			Main.UpdateGameLaunchButton(game);
		}

		/// <summary>Another game is emulated: the Game list says which.</summary>
		private void ActiveGame_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			// The event is static and can arrive while the window is going away; its controls are gone then.
			if (e != null || Main == null || IsDisposed || Disposing)
				return;
			Main.ShowActiveGame();
		}

		/// <summary>
		/// Stop listening for the current game once this window is gone.
		/// </summary>
		/// <remarks>
		/// The event is static, so nothing else lets go of this form. The window this program
		/// watches keeps changing while the process shuts down, and each change asks which game is
		/// in front; the answer arrives here and reads controls which have already been disposed.
		/// A disposed ToolStripComboBox returns null for its ComboBox, so the read fails rather
		/// than doing nothing.
		/// </remarks>
		protected override void OnFormClosed(FormClosedEventArgs e)
		{
			SettingsManager.CurrentGame_PropertyChanged -= CurrentGame_PropertyChanged;
			SettingsManager.ActiveGame_PropertyChanged -= ActiveGame_PropertyChanged;
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged -= FormsTheme_ThemeChanged;
			DeviceDetector.UnregisterDeviceInterface(_DeviceNotification);
			_DeviceNotification = IntPtr.Zero;
			base.OnFormClosed(e);
		}

		/// <summary>What Windows recorded when this window asked to hear about controllers.</summary>
		IntPtr _DeviceNotification;

		#endregion

		#region Save and Synchronize Settings

		/// <summary>
		/// This method will be called during manual saving and automatically when form is closing.
		/// </summary>
		/// <summary>Writes every settings file, and asks what to do when one cannot be written.</summary>
		public void SaveAll()
		{
			SettingsManager.SaveOrAsk(() =>
			{
				Settings.Default.Save();
				SettingsManager.OptionsData.Save();
				SettingsManager.UserSettings.Save();
				SettingsManager.Summaries.Save();
				SettingsManager.Programs.Save();
				SettingsManager.UserGames.Save();
				SettingsManager.Layouts.Save();
				SettingsManager.UserDevices.Save();
				SettingsManager.PadSettings.Save();
				SettingsManager.UserInstances.Save();
				Plugins.PluginSettings.Current.Save(SettingsManager.UserDevices.ItemsToArraySynchronized().Select(x => x.InstanceGuid));
				XInputMaskScanner.FileInfoCache.Save();
			});
		}

		public void Save()
		{
			// Disable buttons to make sure that user is not pressing it twice.
			Main.SaveAllButton.Enabled = false;
			// Update interface.
			Application.DoEvents();
			// Save application settings.
			SaveAll();
			// Use timer to enable Save buttons after 520 ms.
			var timer = new System.Timers.Timer
			{
				AutoReset = false,
				Interval = 520,
				SynchronizingObject = this
			};
			timer.Elapsed += Timer_Elapsed;
			timer.Start();
		}

		private void Timer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
		{
			Main.SaveAllButton.Enabled = true;
			// Dispose original timer.
			var timer = (System.Timers.Timer)sender;
			timer.Elapsed -= Timer_Elapsed;
			timer.Dispose();
		}

		#endregion

		#region Update from DHelper

		private readonly object LockFormEvents = new object();

		// Set to false when main form is minimized, which will minimize CPU usage.
		public bool FormEventsEnabled;

		// Will be used to check it event handlers were called during form update period.
		private bool FormEventsDevicesUpdated;

		private void EnableFormUpdates(bool enable)
		{
			var replayDevices = false;
			lock (LockFormEvents)
			{
				if (enable && !FormEventsEnabled)
				{
					FormEventsEnabled = true;
					replayDevices = FormEventsDevicesUpdated;
				}
				else if (!enable && FormEventsEnabled)
				{
					FormEventsEnabled = false;
					FormEventsDevicesUpdated = false;
				}
			}
			// Outside the lock: the device thread takes it when devices change, and must not wait while the lists
			// are drawn. The drawing and the rate resume on the interface timer by themselves.
			if (replayDevices)
				DHelper_DevicesUpdated(null, null);
		}

		/// <summary>Shows how many times the devices were read, once the window is past saying it is loading.</summary>
		void ShowDevicesRead()
		{
			if (LoadingLabel.IsDisposed && Global.DHelper != null)
				ControlsHelper.SetText(UpdateDevicesStatusLabel, UiLanguage.T("MainForm.DeviceReadCountStatus", "D: {0}"), Global.DHelper.RefreshDevicesCount);
		}

		private void DHelper_DevicesUpdated(object sender, EventArgs e)
		{
			Issues.OnChangeIssue.Changed();
			// Ahead of the check below, which skips the rest while the window is minimised, as it is while a game
			// runs. Only the device thread's call asks: the same change comes through here again on the interface thread.
			if (ControlsHelper.InvokeRequired)
				ControlsHelper.BeginInvoke(NoteMappedDeviceChanges);
			lock (LockFormEvents)
			{
				FormEventsDevicesUpdated = true;
				if (!FormEventsEnabled)
					return;
			}
			// Make sure method is executed on the interface thread. Asked of the thread, not of the form, whose own
			// InvokeRequired is false while it has no handle, which would run the rest on the device thread.
			if (ControlsHelper.InvokeRequired)
			{
				ControlsHelper.BeginInvoke(() => DHelper_DevicesUpdated(sender, e));
				return;
			}
			if (IsDisposed)
				return;
			SettingsManager.RefreshDeviceIsOnlineValueOnSettings(SettingsManager.UserSettings.Items.ToArray());
			ShowDevicesRead();
			// A controller arriving or leaving changes which XInput place everything holds, so the
			// answers kept for the lists are thrown away and the places are shown again. Without
			// this a list keeps showing where things were before somebody plugged something in.
			x360ce.App.DInput.XInputPlaces.Invalidate();
			ShowPlacesAgain();
		}

		/// <summary>The place noted for each pad when the lists last showed the places.</summary>
		readonly int[] _placesShown = new int[] { -1, -1, -1, -1 };

		/// <summary>Shows the places again in every list that shows them.</summary>
		void ShowPlacesAgain()
		{
			Main.XInputDevicesPanel.ReloadPlaces();
			Main.DevicesPanel.RefreshPlaces();
			if (Main?.PadControls != null)
				foreach (var pad in Main.PadControls)
					pad.RefreshPlaces();
		}

		/// <summary>Whether each listed device was connected at the last change of the device list, by instance.</summary>
		readonly Dictionary<Guid, bool> _deviceOnline = new Dictionary<Guid, bool>();

		/// <summary>Says over the game when a device it uses disconnects or connects again.</summary>
		/// <remarks>
		/// The window is usually minimised while a game runs, so its lights are not seen there, and a pad that drops
		/// out mid-game otherwise shows only as a game that stopped answering. Runs once per change of the device
		/// list, never per engine pass.
		/// </remarks>
		void NoteMappedDeviceChanges()
		{
			if (Program.IsClosing || IsDisposed)
				return;
			var game = SettingsManager.ActiveGame;
			var mapped = game == null ? new UserDevice[0] : SettingsManager.GetMappedDevices(game.FileName, true);
			bool anyGone;
			var note = DeviceChangeNote(_deviceOnline, SettingsManager.UserDevices.ItemsToArraySynchronized(), mapped, out anyGone);
			if (note == null || !SettingsManager.Options.DeviceChangeOverlay)
				return;
			// Amber is what the left half of a controller tab's light shows for a mapped device that is not connected.
			OverlayNote.Show(note, ColorTranslator.FromHtml(anyGone ? AppHelper.StatusAmber : AppHelper.StatusGreen),
				anyGone ? 4 : OverlayNote.DefaultSeconds);
		}

		/// <summary>The note for the mapped devices whose connection changed since the last look, or null when none did.</summary>
		/// <remarks>
		/// Every device's state is written into <paramref name="last"/>, mapped or not, so a device mapped later is
		/// judged from its real last state. A device not in it yet changes nothing, so a start says nothing.
		/// </remarks>
		/// <param name="last">Whether each device was connected at the last look, by instance; updated here.</param>
		/// <param name="devices">Every listed device.</param>
		/// <param name="mapped">The devices the current game uses.</param>
		/// <param name="anyGone">Whether a mapped device disconnected.</param>
		public static string DeviceChangeNote(IDictionary<Guid, bool> last, UserDevice[] devices, UserDevice[] mapped, out bool anyGone)
		{
			var gone = new List<string>();
			var back = new List<string>();
			foreach (var ud in devices)
			{
				bool was;
				var known = last.TryGetValue(ud.InstanceGuid, out was);
				last[ud.InstanceGuid] = ud.IsOnline;
				if (known && was != ud.IsOnline && mapped.Contains(ud))
					(ud.IsOnline ? back : gone).Add(string.IsNullOrEmpty(ud.InstanceName) ? ud.ProductName : ud.InstanceName);
			}
			anyGone = gone.Count > 0;
			var disconnected = gone.Count == 0 ? null : string.Format(
				gone.Count == 1 ? UiLanguage.T("MainForm.DeviceDisconnected", "{0} disconnected")
					: UiLanguage.T("MainForm.DevicesDisconnected", "{0} disconnected"), string.Join(", ", gone));
			var connected = back.Count == 0 ? null : string.Format(
				back.Count == 1 ? UiLanguage.T("MainForm.DeviceConnected", "{0} connected")
					: UiLanguage.T("MainForm.DevicesConnected", "{0} connected"), string.Join(", ", back));
			return disconnected == null || connected == null
				? disconnected ?? connected
				: string.Format(UiLanguage.T("MainForm.DevicesDisconnectedAndConnected", "{0}. {1}"), disconnected, connected);
		}

		#endregion

		#region Update Interface

		private bool interfaceIsForeground;

		// Allow no more than 10 frames per second in foreground. Enough to read values
		// changing, and half the interface work of the 20 it replaced.
		private readonly int interfaceUpdateForegroundFps = 10;

		// Allow no more than  5 frames per second in background (save CPU resources).
		private readonly int interfaceUpdateBackgroundFps = 5;

		/// <summary>Ticks at the interface's rate, which <see cref="ShowInterfaceRate"/> sets.</summary>
		private System.Windows.Forms.Timer InterfaceTimer;
		private int _drawnPassCount;
		private int _shownUpdateFrequency = -1;

		/// <summary>Draws the pads and shows the engine's rate, on the interface thread, at the interface's own rate.</summary>
		/// <remarks>
		/// The engine hands the window nothing: it counts its passes in <see cref="DInput.DInputHelper.PassCount"/>. The window
		/// looks for itself, and draws only when a pass has finished since the last drawing. No lock is shared with the engine
		/// and nothing is posted per pass.
		/// </remarks>
		private void InterfaceTimer_Tick(object sender, EventArgs e)
		{
			var helper = Global.DHelper;
			// A window whose handle is gone or being made again cannot take the status bar's text.
			if (!FormEventsEnabled || Program.IsClosing || helper == null || IsDisposed || !IsHandleCreated || RecreatingHandle)
				return;
			var hz = helper.CurrentUpdateFrequency;
			if (hz != _shownUpdateFrequency)
			{
				_shownUpdateFrequency = hz;
				ControlsHelper.SetText(UpdateFrequencyLabel, UiLanguage.T("MainForm.HardwareRate", "HW Hz: {0}"), hz);
			}
			// Turned off, the engine runs with nothing drawing behind it, so the rate beside the switch says what the
			// engine reaches on its own.
			if (!SettingsManager.Options.UpdateInterface)
				return;
			var passes = helper.PassCount;
			if (passes == _drawnPassCount)
				return;
			_drawnPassCount = passes;
			UpdateForm3();
		}

		private void InitiInterfaceUpdate()
		{
			ReserveRateWidths();
			UiLanguage.Changed += UiLanguage_Changed;
			Activated += MainForm_Activated;
			Deactivate += MainForm_Deactivate;
			InterfaceUpdatesButton.Checked = SettingsManager.Options.UpdateInterface;
			InterfaceUpdatesButton.CheckedChanged += InterfaceUpdatesButton_CheckedChanged;
			InterfaceTimer = new System.Windows.Forms.Timer();
			InterfaceTimer.Tick += InterfaceTimer_Tick;
			ShowInterfaceRate();
		}


		/// <summary>Keeps room on the status bar for the widest rate in the language shown, so the bar does not move as the rate changes.</summary>
		private void ReserveRateWidths()
		{
			EngineHelper.ReserveWidth(UpdateFrequencyLabel, string.Format(UiLanguage.T("MainForm.HardwareRate", "HW Hz: {0}"), 1000));
			EngineHelper.ReserveWidth(InterfaceUpdatesButton, UiLanguage.T("MainForm.InterfaceRateOff", "UI Hz: OFF"));
		}

		/// <summary>Shows the rates, status bar texts and header subject in the language chosen at once, rather than at their next change.</summary>
		private void UiLanguage_Changed(object sender, EventArgs e)
		{
			if (_statusTimerText != null)
				ControlsHelper.SetText(StatusTimerLabel, _statusTimerText());
			if (_lastSaveCount.HasValue)
				StatusSaveLabel.Text = string.Format(UiLanguage.T("MainForm.SaveCountStatus", "S {0}"), _lastSaveCount.Value);
			if (_lastSuspendCount.HasValue)
				StatusEventsLabel.Text = string.Format(UiLanguage.T("MainForm.Suspend", "Suspend: {0}"), _lastSuspendCount.Value);
			var tab = Main?.MainTabControl?.SelectedTab;
			if (tab != null)
				SetHeaderSubject(tab.Text);
			UpdateStatusAdminLabel();
			UpdateStatusAiAccessLabel();
			UpdateStatusErrorsLabel();
			UpdateTrayIconHint();
			ShowDevicesRead();
			ReserveRateWidths();
			_shownUpdateFrequency = -1;
			ShowInterfaceRate();
		}

		private void DisposeInterfaceUpdate()
		{
			UiLanguage.Changed -= UiLanguage_Changed;
			Activated -= MainForm_Activated;
			Deactivate -= MainForm_Deactivate;
			InterfaceUpdatesButton.CheckedChanged -= InterfaceUpdatesButton_CheckedChanged;
			if (InterfaceTimer != null)
			{
				InterfaceTimer.Stop();
				InterfaceTimer.Tick -= InterfaceTimer_Tick;
				InterfaceTimer.Dispose();
			}
		}

		private void MainForm_Deactivate(object sender, EventArgs e)
		{
			interfaceIsForeground = false;
			ShowInterfaceRate();
		}

		private void MainForm_Activated(object sender, EventArgs e)
		{
			interfaceIsForeground = true;
			ShowInterfaceRate();
		}

		private void InterfaceUpdatesButton_CheckedChanged(object sender, EventArgs e)
		{
			SettingsManager.Options.UpdateInterface = InterfaceUpdatesButton.Checked;
			ShowInterfaceRate();
		}

		/// <summary>Says how often the interface is drawing, and offers to stop it.</summary>
		/// <remarks>
		/// The rate and the switch are one thing, because they state one fact: drawing is
		/// either happening at some rate or it is not. Kept apart, the switch could read off
		/// while the rate beside it still read ten, and somebody who had forgotten pressing it
		/// would face a window reporting that it draws while nothing moves.
		/// </remarks>
		private void ShowInterfaceRate()
		{
			var on = SettingsManager.Options.UpdateInterface;
			// A window can be minimised without losing its activation, so being in front is not enough.
			var fps = interfaceIsForeground && WindowState != FormWindowState.Minimized ? interfaceUpdateForegroundFps : interfaceUpdateBackgroundFps;
			var rate = !on || !InterfaceTimer.Enabled ? 0 : fps;
			if (InterfaceTimer != null)
				InterfaceTimer.Interval = 1000 / fps;
			if (on)
				ControlsHelper.SetText(InterfaceUpdatesButton, UiLanguage.T("MainForm.InterfaceRate", "UI Hz: {0}"), rate);
			else
				ControlsHelper.SetText(InterfaceUpdatesButton, UiLanguage.T("MainForm.InterfaceRateOff", "UI Hz: OFF"));
		}


		#endregion

		#region Show/Hide tabs.


		#endregion


		public void ChangeCurrentGameEmulationType(EmulationType type)
		{
			var game = SettingsManager.CurrentGame;
			if (game == null)
				return;
			game.EmulationType = (int)type;
		}

		private void MainForm_Shown(object sender, EventArgs e)
		{
			Program.StartupTrace.Mark("MainForm: shown");
			// Counted at the moment the window opens, before this program has plugged anything in, so
			// that everything found is by definition somebody else's. Shown a little later, because
			// loading the settings restores the tip in the header and would wipe it.
		}

		private Forms.ErrorReportForm win;

		private void StatusErrorLabel_Click(object sender, EventArgs e)
		{
			if (!AllowDHelperStart)
				return;
			ShowErrorReport();
		}

		/// <summary>Shows the error reports the program has written, to read, send or clear.</summary>
		public void ShowErrorReport()
		{
			win = new Forms.ErrorReportForm();
			ControlsHelper.CheckTopMost(win);
			sentReport = null;
			// Suspend displaying cloud queue results, because ShowDialog locks UI upates in the back.
			Global.DHelper.Stop();
			FormEventsEnabled = false;
			Main.CloudPanel.EnableDataSource(false);
			win.ErrorReportPanel.SendMessages += ErrorReportPanel_SendMessages;
			win.ErrorReportPanel.ClearErrors += ErrorReportPanel_ClearErrors;
			Global.CloudClient.TasksTimer.Queue.ListChanged += Queue_ListChanged;
			var result = win.ShowDialog(this);
			Global.CloudClient.TasksTimer.Queue.ListChanged -= Queue_ListChanged;
			win.ErrorReportPanel.SendMessages -= ErrorReportPanel_SendMessages;
			win.ErrorReportPanel.ClearErrors -= ErrorReportPanel_ClearErrors;
			Main.CloudPanel.EnableDataSource(true);
			if (AllowDHelperStart)
			{
				FormEventsEnabled = true;
				Global.DHelper.Start();
			}
		}

		private void ErrorReportPanel_ClearErrors(object sender, EventArgs e)
		{
			ClearErrors();
		}

		/// <summary>The report last sent from the error report window.</summary>
		private CloudItem sentReport;

		private void Queue_ListChanged(object sender, ListChangedEventArgs e)
		{
			var w = win;
			var item = sentReport;
			if (w != null && item != null)
				Invoke(new Action(() =>
				{
					w.ErrorReportPanel.StatusLabel.Text = SendStatus(item);
					w.ErrorReportPanel.ShowSendError(SendError(item));
				}));
		}

		/// <summary>The whole error of a report that has not gone, or null.</summary>
		internal static string SendError(CloudItem item)
		{
			var failed = item.State == CloudState.Stopped || item.State == CloudState.Error;
			return failed ? item.Error?.ToString() : null;
		}

		/// <summary>What the error report window says about a report: on its way, delivered, or why it was not sent.</summary>
		internal static string SendStatus(CloudItem item)
		{
			if (item.State == CloudState.Done)
				return UiLanguage.T("MainForm.MessageDelivered", "Message Delivered");
			// Stopped, or waiting to be tried again: either way it has not gone, so the reason is shown.
			if (item.State == CloudState.Stopped || item.State == CloudState.Error)
			{
				// One line beside the buttons; the box under them holds all of it.
				var reason = item.Error?.Message.Split('\r', '\n')[0] ?? "";
				if (reason.Length > 80)
					reason = reason.Substring(0, 80) + "…";
				return string.Format(UiLanguage.T("MainForm.MessageNotSent", "Not sent: {0}"), reason);
			}
			return UiLanguage.T("MainForm.Sending", "Sending...");
		}

		private void ErrorReportPanel_SendMessages(object sender, JocysCom.ClassLibrary.EventArgs<List<System.Net.Mail.MailMessage>> e)
		{
			var control = (ErrorReportUserControl)sender;
			var off = CloudClient.OffReason;
			if (off != null)
			{
				control.StatusLabel.Text = off;
				return;
			}
			control.StatusLabel.Text = UiLanguage.T("MainForm.Sending", "Sending...");
			// The queue sends it on a thread of its own.
			var messages = e.Data.Select(x => new MailMessageSerializable(x)).ToArray();
			sentReport = Global.CloudClient.Add(CloudAction.SendMailMessage, messages);
		}

		private FileSystemWatcher errorsWatcher;
		private readonly object errorsWatcherLock = new object();

		private void ClearErrors(bool silent = false)
		{
			var dir = new DirectoryInfo(LogHelper.Current.LogsFolder);
			if (!dir.Exists)
				return;
			// Disable monitor while deleting files.
			MonitorErrors(false);
			var fis = dir
				.GetFiles(LogHelper.Current.FilePattern)
				.OrderByDescending(x => x.CreationTime).ToArray();
			if (fis.Count() > 0)
			{
				if (!silent)
				{
					var form = new MessageBoxForm
					{
						StartPosition = System.Windows.Forms.FormStartPosition.CenterParent
					};
					ControlsHelper.CheckTopMost(form);
					var result = form.ShowForm(UiLanguage.T("MainForm.DoYouWantToClearAll", "Do you want to clear all errors?"), UiLanguage.T("MainForm.ClearErrors", "Clear Errors?"),
						System.Windows.Forms.MessageBoxButtons.YesNo,
						System.Windows.Forms.MessageBoxIcon.Error,
						System.Windows.Forms.MessageBoxDefaultButton.Button2
					);
					if (result != System.Windows.Forms.DialogResult.Yes)
						return;
				}
				foreach (var fi in fis)
				{
					try
					{
						fi.Delete();
					}
					catch (Exception ex)
					{
						_ = ex.Message;
					}
				}
			}
			// Enable monitor and show stats.
			MonitorErrors(true);
		}

		private void MonitorErrors(bool enable)
		{
			lock (errorsWatcherLock)
			{
				if (enable && errorsWatcher == null)
				{
					var dir = new DirectoryInfo(LogHelper.Current.LogsFolder);
					if (!dir.Exists)
						dir.Create();
					errorsWatcher = new FileSystemWatcher(dir.FullName, LogHelper.Current.FilePattern);
					errorsWatcher.Deleted += ErrorsWatcher_Changed;
					errorsWatcher.Created += ErrorsWatcher_Changed;
					errorsWatcher.EnableRaisingEvents = true;
					ErrorsWatcher_Changed(null, null);
				}
				else if (!enable && errorsWatcher != null)
				{
					errorsWatcher.Deleted -= ErrorsWatcher_Changed;
					errorsWatcher.Created -= ErrorsWatcher_Changed;
					errorsWatcher.Dispose();
					errorsWatcher = null;
				}
			}
		}

		public static int ErrorFilesCount;

		private void ErrorsWatcher_Changed(object sender, FileSystemEventArgs e)
		{
			ControlsHelper.BeginInvoke(new Action(() =>
			{
				ErrorFilesCount = CountErrorFiles(LogHelper.Current.LogsFolder, LogHelper.Current.FilePattern);
				UpdateStatusErrorsLabel();
			}));
		}

		/// <summary>How many error reports the folder holds, or nought when there is no folder.</summary>
		/// <remarks>
		/// The folder can go while the program runs: removed by hand, or by Windows along with the
		/// temporary folder a program started straight from its zip is unpacked into. Listing it then
		/// threw, and counting the reports of faults became a fault of its own.
		/// </remarks>
		public static int CountErrorFiles(string folder, string pattern)
		{
			try
			{
				return new DirectoryInfo(folder).GetFiles(pattern).Length;
			}
			catch (DirectoryNotFoundException)
			{
				return 0;
			}
		}

		void UpdateStatusAdminLabel()
		{
			StatusIsAdminLabel.Text = WinAPI.IsVista
				? string.Format(UiLanguage.T("MainForm.Elevated", "Elevated: {0}"), WinAPI.IsElevated())
				: "";
		}

		/// <summary>The AI door's level in the status bar's words, in the language chosen; null for off.</summary>
		static string AiLevelText(string level)
		{
			switch (level)
			{
				case null: return UiLanguage.T("MainForm.AiOff", "off");
				case "Read": return UiLanguage.T("MainForm.AiRead", "read");
				case "Configure": return UiLanguage.T("MainForm.AiConfigure", "configure");
				case "Administer": return UiLanguage.T("MainForm.AiAdminister", "administer");
				default: return level.ToLowerInvariant();
			}
		}

		/// <summary>The level in the status bar. The name and purpose come from UiText; only what changes with the level is set here.</summary>
		void UpdateStatusAiAccessLabel()
		{
			var o = SettingsManager.AiOptions;
			var word = o.AiAccessEnabled ? o.AiAccess.ToString().ToLowerInvariant() : "off";
			StatusAiAccessLabel.Text = string.Format(UiLanguage.T("MainForm.AiStatus", "AI: {0}"), AiLevelText(o.AiAccessEnabled ? o.AiAccess.ToString() : null));
			var colour = o.AiAccessEnabled ? System.Drawing.SystemColors.ControlText : System.Drawing.SystemColors.GrayText;
			StatusAiAccessLabel.ForeColor = colour;
			StatusAiAccessLabel.LinkColor = colour;
			StatusAiAccessLabel.ActiveLinkColor = colour;
			StatusAiAccessLabel.AccessibleName = o.AiAccessEnabled
				? "AI assistant access: an assistant may " + word + " this program"
				: "AI assistant access is off";
			StatusAiAccessLabel.AccessibleRole = AccessibleRole.PushButton;
		}

		void StatusAiAccessLabel_Click(object sender, EventArgs e)
		{
			if (!AllowDHelperStart)
				return;
			Main.MainTabControl.SelectedTab = Main.OptionsTabPage;
		}

		private void UpdateStatusErrorsLabel()
		{
			StatusErrorsLabel.Text = string.Format(UiLanguage.T("MainForm.ErrorsStatus", "Errors: {0} | {1}"), ErrorFilesCount, LogHelper.Current.ExceptionsCount);
			var colour = ErrorFilesCount > 0
				? JocysCom.ClassLibrary.Controls.Themes.FormsTheme.GetColor("ForegroundWarning")
				: System.Drawing.SystemColors.GrayText;
			StatusErrorsLabel.ForeColor = colour;
			// The count is a link so that it can be clicked at all, which also means its colour
			// comes from LinkColor rather than ForeColor.
			StatusErrorsLabel.LinkColor = colour;
			StatusErrorsLabel.ActiveLinkColor = colour;
			// Said in full for anyone who cannot see the count or the icon beside it.
			StatusErrorsLabel.AccessibleName = ErrorFilesCount > 0
				? string.Format("{0} error reports waiting to be sent", ErrorFilesCount)
				: "No error reports";
			StatusErrorsLabel.AccessibleDescription = "Opens the error report window";
			StatusErrorsLabel.AccessibleRole = AccessibleRole.PushButton;
			ControlsHelper.SetImage(StatusErrorsLabel, ErrorFilesCount > 0
				? Resources.error_32x32
				: AppHelper.GetDisabledImage(Resources.error_32x32));
		}

		#region Exception Handling and Reporting

		/// <summary>
		/// The error count takes its colour from the theme, so it is coloured again when the theme changes. The
		/// open windows get the theme's icons from the resources; the tab list and the tray menu, which no window
		/// holds, are given them here. The controller tab lights are worked out again at once, as their grey is the
		/// theme's.
		/// </summary>
		void FormsTheme_ThemeChanged(object sender, EventArgs e)
		{
			if (EmulationStatusLabel != null)
				UpdateEmulationStatus();
			UpdateStatusErrorsLabel();
			Main.FillBuletImageList();
			Global_UpdateControlFromStates(this, EventArgs.Empty);
			if (Resources.ResourceManager is JocysCom.ClassLibrary.Controls.Themes.ThemeResourceManager manager)
				ControlsHelper.ReplaceImages(TrayContextMenuStrip, manager.Themed);
		}

		private void LogHelper_Current_NewException(object sender, EventArgs e)
		{
			ControlsHelper.BeginInvoke(new Action(() => UpdateStatusErrorsLabel()));
		}

		private void LogHelper_Current_WritingException(object sender, LogHelperEventArgs e)
		{
			if (Disposing)
				e.Cancel = true;
			var ex = e.Exception as SharpDX.SharpDXException;
			var d = ex?.Descriptor;
			if (d != null)
			{
				// If exception when getting Joystic properties in
				// SourceState.cs class: var o = device.GetObjectInfoByOffset((int)list[i]);
				if (d.ApiCode == "NotFound" && d.Code == -2147024894 &&
					d.Module == "SharpDX.DirectInput" &&
					d.NativeApiCode == "DIERR_NOTFOUND"
				)
				{
					// Cancel reporting error.
					e.Cancel = true;
				}
				// If another DInput errors
			}
			// Windows offers four places for a virtual controller. When all four are taken -
			// usually by controllers left behind by runs that ended badly - there is nowhere to
			// put a new one. The Issues tab already says so and offers to clear them, so this is
			// a state of the machine rather than a fault, and reporting it buries real reports.
			var vex = e.Exception as Nefarius.ViGEm.Client.ViGEmException;
			if (vex != null && vex.Code == Nefarius.ViGEm.Client.VIGEM_ERROR.VIGEM_ERROR_NO_FREE_SLOT)
				e.Cancel = true;
			var fex = e.Exception as FileNotFoundException;
			// If serializer warning then...
			if (fex != null && fex.HResult == unchecked((int)0x80070002) && fex.FileName.Contains(".XmlSerializers"))
				// Cancel reporting error.
				e.Cancel = true;
			GetActiveControl(this, out var activeControl, out var activePath);
			// Add path to current control to help with error fixing. Set rather than added, because the same
			// exception can be written more than once, and adding it again throws.
			e.Exception.Data["ActiveControlPath"] = activePath;
		}

		public static void GetActiveControl(Control control, out Control activeControl, out string activePath)
		{
			activePath = string.Format("/{0}", control.Name);
			activeControl = control;
			// If control can contains active controls.
			var container = control as ContainerControl;
			while (container != null)
			{
				control = container.ActiveControl;
				// Container without an active child ends the walk. Without this the loop
				// never reassigns the container and spins forever, which hangs the thread
				// that is writing an error report.
				if (control == null)
					break;
				activePath += string.Format("/{0}", control.Name);
				activeControl = control;
				container = control as ContainerControl;
			}
		}


		#endregion


	}
}

