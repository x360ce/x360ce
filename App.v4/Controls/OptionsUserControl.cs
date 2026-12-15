using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using JocysCom.ClassLibrary.Controls.UiTree;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using x360ce.App.Forms;
using x360ce.App.Mcp;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	public partial class OptionsUserControl : UserControl
	{
		public OptionsUserControl()
		{
			InitializeComponent();
			if (DesignMode)
				return;
			AppHelper.LoadHelp(HelpRichTextBox, "Documents.Help.HidGuardian.md");
			AppHelper.LoadHelp(HidHideHelpRichTextBox, AppHelper.HelpHidHideResource);
			// Each folder stands with 4 device-independent pixels of room round its name.
			FormsTheme.SetItemRoom(GameScanLocationsListBox, 4);
			// The theme that follows Windows is named the way Windows names it.
			ThemeComboBox.Format += (s, e) => e.Value = ThemeText((ThemeType)e.ListItem);
			// How the window starts with Windows, in words; the list keeps the names the command line takes.
			StartWithWindowsStateComboBox.Format += (s, e) => e.Value = WindowStateText((string)e.ListItem);
			EventHandler languageChanged = (s, e) =>
			{
				// The window-start list shows the same choice again, so Windows' record is not written.
				_LoadingWindowsStart = true;
				JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Relist(ThemeComboBox, FontComboBox, SizeComboBox, StartWithWindowsStateComboBox);
				_LoadingWindowsStart = false;
				SetCues();
				// The reason the Start with Windows box is unticked, once its hint exists.
				if (StartWithWindowsHint != null)
					LoadWindowsStart();
				if (_viGEmBusLoaded)
					ShowViGEmBusStatus(_viGEmBusInstalled, _viGEmBusDescription, _viGEmBusVersion);
				if (_hidHideStatusLoaded)
					RefreshHidHideStatus();
				if (_hidGuardianLoaded)
					ShowHidGuardianStatus(_hidGuardianInstalled, _hidGuardianDescription, _hidGuardianVersion);
			};
			JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Changed += languageChanged;
			Disposed += (s, e) => JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Changed -= languageChanged;
			// The lists hold the choices as the options keep them, and show each by what it is.
			FontComboBox.Format += (s, e) => e.Value = AppFonts.ChoiceText((string)e.ListItem);
			SizeComboBox.Format += (s, e) => e.Value = AppFonts.SizeText((float)e.ListItem);
			PollingRateComboBox.Format += (s, e) => e.Value = JocysCom.ClassLibrary.Runtime.Attributes.GetDescription((UpdateFrequency)e.ListItem);
			// The hotkey field records what is pressed, the way every other program's shortcut field
			// does, rather than being typed into.
			EmulationHotkeyTextBox.ReadOnly = true;
			EmulationHotkeyTextBox.ShortcutsEnabled = false;
			// The cue lives in the window handle, and Windows Forms makes a text box a new handle when it
			// is parented, so the cue is put back whenever a handle is made.
			EmulationHotkeyTextBox.HandleCreated += (s, e) => SetCues();
			EmulationHotkeyTextBox.KeyDown += EmulationHotkeyTextBox_KeyDown;
			EventHandler themeChanged = (s, e) => ColorEmulationHotkey();
			FormsTheme.ThemeChanged += themeChanged;
			Disposed += (s, e) => FormsTheme.ThemeChanged -= themeChanged;
			// The buttons field records the buttons held on the emulated controllers in the same way, while it has the focus.
			EmulationButtonsTextBox.ReadOnly = true;
			EmulationButtonsTextBox.ShortcutsEnabled = false;
			EmulationButtonsTextBox.HandleCreated += (s, e) => SetCues();
			EmulationButtonsTextBox.KeyDown += EmulationButtonsTextBox_KeyDown;
			// Focus, not Enter and Leave, which stay put while another program is in front.
			EmulationButtonsTextBox.GotFocus += (s, e) => RecordingButtonsChanged();
			EmulationButtonsTextBox.LostFocus += (s, e) => RecordingButtonsChanged();
			StartWithWindowsCheckBox.CheckedChanged += (s, e) => UpdateDependentControls();
			EmulationHotkeyCheckBox.CheckedChanged += (s, e) => UpdateDependentControls();
			EmulationButtonsCheckBox.CheckedChanged += (s, e) => UpdateDependentControls();
			UpdateDependentControls();
		}

		/// <summary>
		/// Read driver status when its own tab is opened.
		/// </summary>
		/// <remarks>
		/// This used to happen only when the main window switched to the options page, so the
		/// control could not tell whether it was visible without asking the main form. Watching its
		/// own tabs means the status is right whoever is hosting it, and the checks stay off the
		/// start-up path because they enumerate devices.
		/// </remarks>
		protected override void OnLoad(EventArgs e)
		{
			base.OnLoad(e);
			if (ControlsHelper.IsDesignMode(this))
				return;
			MainTabControl.SelectedIndexChanged += DriverTab_SelectedIndexChanged;
			RefreshSelectedDriverTab();
		}

		private void DriverTab_SelectedIndexChanged(object sender, EventArgs e)
		{
			RefreshSelectedDriverTab();
		}

		void RefreshSelectedDriverTab()
		{
			var tab = MainTabControl.SelectedTab;
			if (tab == VirtualDeviceTabPage)
				RefreshViGEmBusStatus();
			else if (tab == HidGuardianTabPage)
				RefreshHidGuardianStatus();
			else if (tab == HidHideTabPage)
				RefreshHidHideStatus();
		}

		/// <summary>Puts the cue of each recording field in the language chosen, on each field that has its window handle.</summary>
		void SetCues()
		{
			if (EmulationHotkeyTextBox.IsHandleCreated)
				HotkeyHelper.SetCue(EmulationHotkeyTextBox, UiLanguage.T("OptionsUserControl.ClickThenPressKeys", "Click, then press keys"));
			if (EmulationButtonsTextBox.IsHandleCreated)
				HotkeyHelper.SetCue(EmulationButtonsTextBox, UiLanguage.T("OptionsUserControl.ClickThenHoldButtons", "Click, then hold buttons"));
		}

		/// <summary>A theme as the list shows it, in the language chosen.</summary>
		static string ThemeText(ThemeType theme)
		{
			switch (theme)
			{
				case ThemeType.Auto: return JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.T("OptionsUserControl.ThemeSystem", "System");
				case ThemeType.Dark: return JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.T("OptionsUserControl.ThemeDark", "Dark");
				case ThemeType.Light: return JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.T("OptionsUserControl.ThemeLight", "Light");
				default: return theme.ToString();
			}
		}

		/// <summary>A window state as the start-with-Windows list shows it, in the language chosen.</summary>
		static string WindowStateText(string state)
		{
			switch (state)
			{
				case "Maximized": return JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.T("OptionsUserControl.WindowMaximized", "Maximized");
				case "Normal": return JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.T("OptionsUserControl.WindowNormal", "Normal");
				case "Minimized": return JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.T("OptionsUserControl.WindowMinimized", "Minimized");
				default: return state;
			}
		}

		public void InitOptions()
		{
			MainForm.Current.Main.MainTabControl.SelectedIndexChanged += MainTabControl_SelectedIndexChanged;
		}

		private void MainTabControl_SelectedIndexChanged(object sender, EventArgs e)
		{
			if (MainForm.Current.Main.MainTabControl.SelectedTab == MainForm.Current.Main.OptionsPanel.Parent)
			{
				// Task Manager or another copy may have changed it since.
				LoadWindowsStart();
				RefreshViGEmBusStatus();
				RefreshHidGuardianStatus();
				RefreshHidHideStatus();
			}
		}

		#region Operation

		/// <summary>The programs Windows starts when the current user signs in. Writable without administrator rights.</summary>
		internal static string RunKeyPath = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run";

		/// <summary>Task Manager's on/off switch for each entry in <see cref="RunKeyPath"/>, from its Startup apps page.</summary>
		internal static string StartupApprovedKeyPath = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\Run";

		/// <summary>Says why the Start with Windows box is unticked when Windows starts another copy or Task Manager switched it off.</summary>
		internal ToolTip StartWithWindowsHint;

		/// <summary>True while the boxes show what Windows has, so showing it writes nothing back.</summary>
		bool _LoadingWindowsStart;

		/// <summary>
		/// Shows Windows' own record in the boxes, then writes every change the person makes back into it.
		/// </summary>
		/// <remarks>
		/// Windows is the only record, so copies of the program in different folders, which share one settings folder,
		/// never hold different ideas of it.
		/// </remarks>
		public void InitWindowsStart()
		{
			StartWithWindowsHint = new ToolTip(components ?? (components = new System.ComponentModel.Container()));
			LoadWindowsStart();
			StartWithWindowsCheckBox.CheckedChanged += (s, e) => SaveWindowsStart();
			StartWithWindowsStateComboBox.SelectedIndexChanged += (s, e) => SaveWindowsStart();
		}

		/// <summary>
		/// Ticks the box only when Windows starts this copy, from this folder, and Task Manager leaves it on; the window
		/// state comes from the same command.
		/// </summary>
		internal void LoadWindowsStart()
		{
			var command = ReadWindowsStart(out var approved);
			var path = GetCommandPath(command);
			var thisCopy = string.Equals(path, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
			_LoadingWindowsStart = true;
			StartWithWindowsCheckBox.Checked = thisCopy && approved;
			StartWithWindowsStateComboBox.SelectedItem = (thisCopy ? GetCommandWindowState(command) : null) ?? FormWindowState.Minimized.ToString();
			_LoadingWindowsStart = false;
			string reason = null;
			if (path != null && !thisCopy)
				reason = string.Format(UiLanguage.T("OptionsUserControl.WindowsStartsAnotherCopy", "Windows starts another copy: {0}\r\nTicking this starts this copy instead."), path);
			else if (thisCopy && !approved)
				reason = UiLanguage.T("OptionsUserControl.SwitchedOffInTaskManager", "Switched off in Task Manager, on its Startup apps page. Ticking this switches it on again.");
			StartWithWindowsHint?.SetToolTip(StartWithWindowsCheckBox, reason);
		}

		void SaveWindowsStart()
		{
			if (_LoadingWindowsStart)
				return;
			var state = (FormWindowState)Enum.Parse(typeof(FormWindowState), (string)StartWithWindowsStateComboBox.SelectedItem ?? FormWindowState.Minimized.ToString());
			UpdateWindowsStartRegistry(StartWithWindowsCheckBox.Checked, state);
			LoadWindowsStart();
		}

		/// <summary>The command Windows runs at sign-in under this program's name, or null; and whether Task Manager leaves it on.</summary>
		/// <remarks>
		/// Task Manager writes 2 in the first byte of its switch when the entry is on and 3 when it is off. Microsoft does not
		/// document the value, so any odd first byte is read as off, and no value at all as on.
		/// </remarks>
		static string ReadWindowsStart(out bool approved)
		{
			string command;
			using (var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath))
				command = runKey?.GetValue(Application.ProductName) as string;
			byte[] data;
			using (var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath))
				data = approvedKey?.GetValue(Application.ProductName) as byte[];
			approved = data == null || data.Length == 0 || (data[0] & 1) == 0;
			return command;
		}

		/// <summary>The program a start-up command runs, without its quotes and arguments; null for no command.</summary>
		static string GetCommandPath(string command)
		{
			command = command?.Trim();
			if (string.IsNullOrEmpty(command))
				return null;
			if (command[0] == '"')
			{
				var end = command.IndexOf('"', 1);
				return end > 1 ? command.Substring(1, end - 1) : null;
			}
			var space = command.IndexOf(' ');
			return space < 0 ? command : command.Substring(0, space);
		}

		/// <summary>The window state a start-up command asks for, as the box lists it; null when it asks for none.</summary>
		static string GetCommandWindowState(string command)
		{
			var match = Regex.Match(command ?? "", "/" + Program.arg_WindowState + "=(\\w+)", RegexOptions.IgnoreCase);
			return match.Success && Enum.TryParse(match.Groups[1].Value, true, out FormWindowState state) ? state.ToString() : null;
		}

		/// <summary>
		/// Makes Windows start this copy at sign-in, or start no copy. Ticking also clears Task Manager's switch for the
		/// entry, which Windows reads as on; unticking clears it with the entry it belonged to.
		/// </summary>
		/// <param name="enabled">Start with Windows after sign-in.</param>
		/// <param name="startState">How the window appears.</param>
		public static void UpdateWindowsStartRegistry(bool enabled, FormWindowState startState)
		{
			using (var runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath))
			{
				if (enabled)
				{
					var command = string.Format("\"{0}\" /{1}={2}", Application.ExecutablePath, Program.arg_WindowState, startState);
					if (runKey.GetValue(Application.ProductName) as string != command)
						runKey.SetValue(Application.ProductName, command);
				}
				else
				{
					runKey.DeleteValue(Application.ProductName, false);
				}
			}
			using (var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, true))
				approvedKey?.DeleteValue(Application.ProductName, false);
		}

		#endregion

		#region Appearance

		/// <summary>The installed families the font list offers; null until they are read.</summary>
		List<string> _InstalledFonts;

		/// <summary>True while the font or size list is filled, so filling it writes nothing back.</summary>
		bool _LoadingFonts;

		/// <summary>
		/// Binds the theme, font and size lists to the options. A theme applies at once; a font and a size when x360ce starts
		/// again, as every window is made in them.
		/// </summary>
		/// <remarks>
		/// The installed fonts are read on a worker: two hundred families take about a fifth of a second, which every start
		/// would wait for. Until they are read the font list holds the default, Selawik, Windows' own fonts and the saved
		/// choice, so it shows the saved choice from the start; it is then filled again, keeping the choice, without writing it
		/// back.
		/// </remarks>
		public void UpdateAppearanceMap()
		{
			SettingsManager.LoadAndMonitor(x => x.Theme, ThemeComboBox, Enum.GetValues(typeof(ThemeType)));
			ShowFontChoices();
			FontComboBox.SelectedIndexChanged -= FontComboBox_SelectedIndexChanged;
			FontComboBox.SelectedIndexChanged += FontComboBox_SelectedIndexChanged;
			SizeComboBox.SelectedIndexChanged -= SizeComboBox_SelectedIndexChanged;
			SizeComboBox.SelectedIndexChanged += SizeComboBox_SelectedIndexChanged;
			Task.Run(() => AppFonts.InstalledFamilies()).ContinueWith(t =>
			{
				if (IsDisposed)
					return;
				_InstalledFonts = t.Result;
				ShowFontChoices();
			}, TaskScheduler.FromCurrentSynchronizationContext());
		}

		/// <summary>
		/// Lists the font choices with the saved one selected, writing nothing back, and opens the list wide enough for the
		/// longest name, however narrow the box; then the sizes.
		/// </summary>
		void ShowFontChoices()
		{
			var saved = SettingsManager.Options.InterfaceFont ?? "";
			_LoadingFonts = true;
			FontComboBox.BeginUpdate();
			FontComboBox.Items.Clear();
			FontComboBox.Items.AddRange(AppFonts.Choices(saved, _InstalledFonts).ToArray());
			FontComboBox.SelectedItem = saved;
			FontComboBox.EndUpdate();
			FontComboBox.DropDownWidth = Math.Max(FontComboBox.Width, FormsTheme.GetComboBoxWidth(FontComboBox));
			_LoadingFonts = false;
			ShowSizeChoices();
		}

		/// <summary>
		/// Lists the sizes around the default, with the saved one selected, writing nothing back; Restart shows while the font
		/// or size chosen is not the one in use.
		/// </summary>
		void ShowSizeChoices()
		{
			var o = SettingsManager.Options;
			_LoadingFonts = true;
			SizeComboBox.BeginUpdate();
			SizeComboBox.Items.Clear();
			SizeComboBox.Items.AddRange(AppFonts.Sizes(o.InterfaceFontSize).Cast<object>().ToArray());
			SizeComboBox.SelectedItem = o.InterfaceFontSize;
			SizeComboBox.EndUpdate();
			_LoadingFonts = false;
			RestartButton.Visible = FontWaiting;
		}

		/// <summary>Whether the font or size chosen is not the one this run's windows are drawn in.</summary>
		static bool FontWaiting
		{
			get
			{
				var o = SettingsManager.Options;
				return (o.InterfaceFont ?? "") != AppFonts.Applied || o.InterfaceFontSize != AppFonts.AppliedSize;
			}
		}

		/// <summary>Keeps the font chosen, and says in the header when it is used.</summary>
		void FontComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			var choice = FontComboBox.SelectedItem as string;
			if (_LoadingFonts || choice == null)
				return;
			SettingsManager.Options.InterfaceFont = choice;
			RestartButton.Visible = FontWaiting;
			SayWhenUsed();
		}

		/// <summary>Keeps the size chosen, and says in the header when it is used.</summary>
		void SizeComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			var size = SizeComboBox.SelectedItem as float?;
			if (_LoadingFonts || size == null)
				return;
			SettingsManager.Options.InterfaceFontSize = size.Value;
			RestartButton.Visible = FontWaiting;
			SayWhenUsed();
		}

		/// <summary>Says in the header what the windows are drawn in when x360ce starts again, while it is not what they are drawn in now.</summary>
		void SayWhenUsed()
		{
			if (!FontWaiting)
				return;
			var o = SettingsManager.Options;
			MainForm.Current?.SetHeaderInfo(AppFonts.RestartNote(o.InterfaceFont, o.InterfaceFontSize));
		}

		/// <summary>Starts the program again, as an update does, so its windows are made in the font and size chosen.</summary>
		/// <remarks>
		/// The window closes first, saving the settings, and the copy started takes the same command line. Posted, so a press
		/// through the AI door is answered before the door closes with the window.
		/// </remarks>
		void RestartButton_Click(object sender, EventArgs e)
		{
			BeginInvoke((Action)Application.Restart);
		}

		#endregion

		public void UpdateSettingsMap()
		{
			var o = SettingsManager.Options;
			// Applies always on top, the theme, the remote port box, the info window and the hotkey as they change. Attached
			// before the boxes are bound, because binding a box raises its option's change, so each saved option is applied
			// once as x360ce starts. Detached first so a second call cannot apply everything twice.
			SettingsManager.Options.PropertyChanged -= Options_PropertyChanged;
			SettingsManager.Options.PropertyChanged += Options_PropertyChanged;
			SettingsManager.LoadAndMonitor(x => x.GameScanLocations, GameScanLocationsListBox, o.GameScanLocations);
			SettingsManager.LoadAndMonitor(x => x.PollingRate, PollingRateComboBox, Enum.GetValues(typeof(UpdateFrequency)));
			InitWindowsStart();
			UpdateAppearanceMap();
			SettingsManager.LoadAndMonitor(x => x.AlwaysOnTop, AlwaysOnTopCheckBox);
			SettingsManager.LoadAndMonitor(x => x.AllowOnlyOneCopy, AllowOnlyOneCopyCheckBox);
			SettingsManager.LoadAndMonitor(x => x.RemoteEnabled, RemoteEnabledCheckBox);
			// The AI page reads and changes the options from now on; the main window opens the door once it holds its pages.
			AiControl.Bind(new AiAccessSettings());
			SettingsManager.LoadAndMonitor(x => x.EnableShowFormInfo, ShowFormInfoCheckBox);
			SettingsManager.LoadAndMonitor(x => x.ShowTestButton, ShowTestButtonCheckBox);
			SettingsManager.LoadAndMonitor(x => x.ReadEveryChange, ReadEveryChangeCheckBox);
			SettingsManager.LoadAndMonitor(x => x.RawInputKeyboardMouse, RawInputKeyboardMouseCheckBox);
			SettingsManager.LoadAndMonitor(x => x.HidHideConfigureAutomatically, HidHideConfigureAutomaticallyCheckBox);
			SettingsManager.LoadAndMonitor(x => x.GuideButtonAction, GuideButtonActionTextBox);
			SettingsManager.LoadAndMonitor(x => x.XInputEnabled, XInputEnableCheckBox);
			SettingsManager.LoadAndMonitor(x => x.EmulationHotkeyEnabled, EmulationHotkeyCheckBox);
			SettingsManager.LoadAndMonitor(x => x.EmulationHotkey, EmulationHotkeyTextBox);
			SettingsManager.LoadAndMonitor(x => x.EmulationButtonsEnabled, EmulationButtonsCheckBox);
			SettingsManager.LoadAndMonitor(x => x.EmulationButtons, EmulationButtonsTextBox);
			SettingsManager.LoadAndMonitor(x => x.EmulationHotkeyOverlay, EmulationOverlayCheckBox);
			SettingsManager.LoadAndMonitor(x => x.DeviceChangeOverlay, DeviceChangeOverlayCheckBox);
			SettingsManager.LoadAndMonitor(x => x.AutoDetectForegroundWindow, AutoDetectForegroundWindowCheckBox);
			// Load other settings manually.
			LoadSettings();
			// Attach event which will save form settings before Save().
			SettingsManager.OptionsData.Saving += OptionsData_Saving;
		}

		/// <summary>Greys out what does nothing until the box it belongs to is ticked.</summary>
		void UpdateDependentControls()
		{
			// Read only when the program is started with Windows.
			StartWithWindowsStateComboBox.Enabled = StartWithWindowsCheckBox.Checked;
			// Shown only when the hotkey or the emulation buttons are pressed.
			EmulationOverlayCheckBox.Enabled = EmulationHotkeyCheckBox.Checked || EmulationButtonsCheckBox.Checked;
		}

		private void Options_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			var o = SettingsManager.Options;
			// Update controls by specific property.
			switch (e.PropertyName)
			{
				case nameof(Options.AlwaysOnTop):
					MainForm.Current.TopMost = o.AlwaysOnTop;
					break;
				case nameof(Options.RemoteControllers):
					RemotePortNumericUpDown.Enabled = o.RemoteControllers == MapToMask.None;
					break;
				case nameof(Options.Theme):
					// Set before the first window, so binding the list does not theme every window again.
					if (FormsTheme.Theme != o.Theme)
						FormsTheme.SetTheme(o.Theme);
					break;
				case nameof(Options.InterfaceFont):
					// Changed by other than the list, which already shows it.
					if (!Equals(FontComboBox.SelectedItem, o.InterfaceFont ?? ""))
						ShowFontChoices();
					break;
				case nameof(Options.InterfaceFontSize):
					// Changed by other than the list, which already shows it.
					if (!Equals(SizeComboBox.SelectedItem, o.InterfaceFontSize))
						ShowSizeChoices();
					break;
				case nameof(Options.EnableShowFormInfo):
					InfoForm.MonitorEnabled = o.EnableShowFormInfo;
					break;
				case nameof(Options.EmulationHotkeyEnabled):
				case nameof(Options.EmulationHotkey):
					// Red when the box is on and Windows refused the combination, which means another program holds it.
					var held = MainForm.Current.ApplyEmulationHotkey();
					_EmulationHotkeyRefused = !held && o.EmulationHotkeyEnabled && !string.IsNullOrEmpty(o.EmulationHotkey);
					ColorEmulationHotkey();
					break;
				case nameof(Options.EmulationButtonsEnabled):
				case nameof(Options.EmulationButtons):
					MainForm.Current.ApplyEmulationButtons();
					break;
				default:
					break;
			}
		}

		/// <summary>True while the hotkey is on and Windows refused it, because another program holds it.</summary>
		bool _EmulationHotkeyRefused;

		/// <summary>Draws the hotkey in the theme's warning colour while it is refused, and in the text colour otherwise.</summary>
		void ColorEmulationHotkey()
		{
			EmulationHotkeyTextBox.ForeColor = _EmulationHotkeyRefused
				? FormsTheme.GetColor("ForegroundWarning")
				: System.Drawing.SystemColors.WindowText;
		}

		/// <summary>Records the keys pressed into the field. Backspace and Delete clear it; Escape puts back what was there.</summary>
		/// <remarks>
		/// A modifier on its own, or a key with no modifier, changes nothing: the first is not finished
		/// and the second would take a plain key from every program on the machine.
		/// </remarks>
		internal void EmulationHotkeyTextBox_KeyDown(object sender, KeyEventArgs e)
		{
			e.SuppressKeyPress = true;
			if (e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete)
				EmulationHotkeyTextBox.Text = "";
			else if (e.KeyCode == Keys.Escape)
				EmulationHotkeyTextBox.Text = SettingsManager.Options.EmulationHotkey;
			else if (HotkeyHelper.IsComplete(e.KeyData))
			{
				EmulationHotkeyTextBox.Text = HotkeyHelper.Format(e.KeyData);
				// Recording keys says the person wants the hotkey, so its box is ticked too.
				EmulationHotkeyCheckBox.Checked = true;
			}
		}

		/// <summary>Whether the buttons field has the focus, so the buttons held go into it rather than flipping emulation.</summary>
		public bool RecordingButtons { get { return EmulationButtonsTextBox.Focused; } }

		/// <summary>Every button held since the field took the focus or last recorded a combination.</summary>
		SharpDX.XInput.GamepadButtonFlags _recordedButtons;

		/// <summary>Starts a recording afresh as the field takes or loses the focus, and has the main window look at the controllers only while it is needed.</summary>
		void RecordingButtonsChanged()
		{
			_recordedButtons = SharpDX.XInput.GamepadButtonFlags.None;
			MainForm.Current?.ApplyEmulationButtons();
		}

		/// <summary>Records the buttons held: once all are let go of, two or more held together become the combination, and its box is ticked.</summary>
		/// <remarks>A button on its own changes nothing, as a key without a modifier changes nothing in the hotkey field.</remarks>
		/// <param name="held">The buttons held on the emulated controllers now.</param>
		public void RecordButtons(SharpDX.XInput.GamepadButtonFlags held)
		{
			if (held != SharpDX.XInput.GamepadButtonFlags.None)
			{
				_recordedButtons |= held;
				return;
			}
			if (HotkeyHelper.IsCompleteButtons(_recordedButtons))
			{
				EmulationButtonsTextBox.Text = HotkeyHelper.FormatButtons(_recordedButtons);
				EmulationButtonsCheckBox.Checked = true;
			}
			_recordedButtons = SharpDX.XInput.GamepadButtonFlags.None;
		}

		/// <summary>Backspace and Delete clear the buttons field; Escape puts back what was there.</summary>
		private void EmulationButtonsTextBox_KeyDown(object sender, KeyEventArgs e)
		{
			e.SuppressKeyPress = true;
			if (e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete)
				EmulationButtonsTextBox.Text = "";
			else if (e.KeyCode == Keys.Escape)
				EmulationButtonsTextBox.Text = SettingsManager.Options.EmulationButtons;
		}

		private void AddLocationButton_Click(object sender, EventArgs e)
		{
			var path = LocationFolderBrowserDialog.SelectedPath;
			if (string.IsNullOrEmpty(path))
				path = GameScanLocationsListBox.Text;
			if (string.IsNullOrEmpty(path))
				path = System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
			LocationFolderBrowserDialog.SelectedPath = path;
			LocationFolderBrowserDialog.Description = UiLanguage.T("OptionsUserControl.BrowseForScanLocation", "Browse for Scan Location");
			var result = LocationFolderBrowserDialog.ShowDialog();
			if (result == System.Windows.Forms.DialogResult.OK)
			{
				// Don't allow to add windows folder.
				var winFolder = System.Environment.GetFolderPath(Environment.SpecialFolder.Windows);
				if (LocationFolderBrowserDialog.SelectedPath.StartsWith(winFolder, StringComparison.OrdinalIgnoreCase))
				{
					MessageBoxForm.Show(UiLanguage.T("OptionsUserControl.WindowsFoldersNotAllowed", "Windows folders are not allowed."),
						UiLanguage.T("OptionsUserControl.WindowsFolder", "Windows Folder"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				}
				else
				{
					if (!Contains(LocationFolderBrowserDialog.SelectedPath))
					{
						SettingsManager.Options.GameScanLocations.Add(LocationFolderBrowserDialog.SelectedPath);
						// Change selected index for change event to fire.
						GameScanLocationsListBox.SelectedItem = LocationFolderBrowserDialog.SelectedPath;
					}
				}
			}
		}

		private void RemoveLocationButton_Click(object sender, EventArgs e)
		{
			if (GameScanLocationsListBox.SelectedIndex == -1)
				return;
			var currentIndex = GameScanLocationsListBox.SelectedIndex;
			var currentItem = GameScanLocationsListBox.SelectedItem as string;
			SettingsManager.Options.GameScanLocations.Remove(currentItem);
			// Change selected index for change event to fire.
			GameScanLocationsListBox.SelectedIndex = Math.Min(currentIndex, GameScanLocationsListBox.Items.Count - 1);
		}

		private void ProgramScanLocationsListBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			RemoveLocationButton.Enabled = GameScanLocationsListBox.SelectedIndex > -1;
		}

		bool Contains(string path)
		{
			return SettingsManager.Options.GameScanLocations
				.Any(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
		}

		private void RefreshLocationsButton_Click(object sender, EventArgs e)
		{
			var path = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
			if (!Contains(path))
				SettingsManager.Options.GameScanLocations.Add(path);
			path = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
			if (!Contains(path))
				SettingsManager.Options.GameScanLocations.Add(path);
			DriveInfo[] allDrives = DriveInfo.GetDrives();
			foreach (DriveInfo d in allDrives)
			{
				if (d.IsReady == true && d.DriveType == DriveType.Fixed)
				{
					try
					{
						var programDirs = d.RootDirectory.GetDirectories("Program Files*");
						for (int i = 0; i < programDirs.Count(); i++)
						{
							path = programDirs[i].FullName;
							if (!Contains(path))
								SettingsManager.Options.GameScanLocations.Add(path);
						}
					}
					catch (Exception) { }
				}
			}
		}

		public void LoadSettings()
		{
			// Load XML settings into control.
			var o = SettingsManager.Options;
			// Other option.
			ShowProgramsTabCheckBox.Checked = o.ShowProgramsTab;
			ShowSettingsTabCheckBox.Checked = o.ShowSettingsTab;
			ShowDevicesTabCheckBox.Checked = o.ShowDevicesTab;
			ExcludeSupplementalDevicesCheckBox.Checked = o.ExcludeSupplementalDevices;
			ExcludeVirtualDevicesCheckBox.Checked = o.ExcludeVirtualDevices;
			// Remote Options.
			AllowRemote1CheckBox.Checked = o.RemoteControllers.HasFlag(MapToMask.Controller1);
			AllowRemote2CheckBox.Checked = o.RemoteControllers.HasFlag(MapToMask.Controller2);
			AllowRemote3CheckBox.Checked = o.RemoteControllers.HasFlag(MapToMask.Controller3);
			AllowRemote4CheckBox.Checked = o.RemoteControllers.HasFlag(MapToMask.Controller4);
			RemotePasswordTextBox.Text = o.RemotePassword;
			if (o.RemotePort >= RemotePortNumericUpDown.Minimum && o.RemotePort <= RemotePortNumericUpDown.Maximum)
				RemotePortNumericUpDown.Value = o.RemotePort;
		}

		private void OptionsData_Saving(object sender, EventArgs e)
		{
			// Save XML settings into control.
			var o = SettingsManager.Options;
			// Other options.
			o.ShowProgramsTab = ShowProgramsTabCheckBox.Checked;
			o.ShowSettingsTab = ShowSettingsTabCheckBox.Checked;
			o.ShowDevicesTab = ShowDevicesTabCheckBox.Checked;
			o.ExcludeSupplementalDevices = ExcludeSupplementalDevicesCheckBox.Checked;
			o.ExcludeVirtualDevices = ExcludeVirtualDevicesCheckBox.Checked;
			// Remote Options.
			var remoteControllers = MapToMask.None;
			remoteControllers |= AllowRemote1CheckBox.Checked ? MapToMask.Controller1 : MapToMask.None;
			remoteControllers |= AllowRemote2CheckBox.Checked ? MapToMask.Controller2 : MapToMask.None;
			remoteControllers |= AllowRemote3CheckBox.Checked ? MapToMask.Controller3 : MapToMask.None;
			remoteControllers |= AllowRemote4CheckBox.Checked ? MapToMask.Controller4 : MapToMask.None;
			o.RemoteControllers = remoteControllers;
			o.RemotePassword = RemotePasswordTextBox.Text;
			o.RemotePort = (int)RemotePortNumericUpDown.Value;
		}

		private void ShowProgramsTabCheckBox_CheckedChanged(object sender, EventArgs e)
		{
			MainForm.Current.Main.ShowProgramsTab(ShowProgramsTabCheckBox.Checked);
		}

		private void ShowSettingsTabCheckBox_CheckedChanged(object sender, EventArgs e)
		{
			MainForm.Current.Main.ShowSettingsTab(ShowSettingsTabCheckBox.Checked);
		}

		private void ShowDevicesTabCheckBox_CheckedChanged(object sender, EventArgs e)
		{
			MainForm.Current.Main.ShowDevicesTab(ShowDevicesTabCheckBox.Checked);
		}

		DeveloperToolsForm _ToolsForm;

		private void DeveloperToolsButton_Click(object sender, EventArgs e)
		{
			if (_ToolsForm == null)
				_ToolsForm = new DeveloperToolsForm();
			_ToolsForm.ShowPanel();
		}

		#region ViGemBus Driver

		private void ViGEmBusInstallButton_Click(object sender, EventArgs e)
		{
			// The same button installs a driver that is missing and repairs one that is there. A bus
			// can stop working while still reporting itself healthy, and the moment somebody wants
			// that put right is the moment this button used to be greyed out.
			var installed = DInput.VirtualDriverInstaller.GetInstalledViGEmBusVersion();
			var supplied = DInput.VirtualDriverInstaller.EmbeddedViGEmBusVersion;
			// Said before anything is touched, and said in full. This changes a driver other programs
			// share, so somebody is entitled to know which version is there, which one is about to go on,
			// and that the change reaches everything else using it - rather than finding out afterwards
			// from a version number that went backwards.
			if (!AgreedToChangeViGEmBus(installed, supplied))
				return;
			var repair = installed != null;
			ViGEmBusTextBox.Text = repair
				? UiLanguage.T("OptionsUserControl.RepairingPleaseWait", "Repairing. Please Wait...")
				: UiLanguage.T("OptionsUserControl.InstallingPleaseWait", "Installing. Please Wait...");
			ViGEmBusInstallButton.Enabled = false;
			ViGEmBusUninstallButton.Enabled = false;
			// Off this thread. The Administrator copy removes and adds devices, and Windows asks this
			// window whether each may go; a window waiting here cannot answer, and both wait for ever.
			System.Threading.Tasks.Task.Run(() =>
			{
				// A repair lets go of every controller first and picks them back up afterwards.
				if (repair)
					DInput.VirtualDriverInstaller.RepairViGEmBusElevated();
				else
					DInput.DInputHelper.CheckInstallVirtualDriver();
			}).ContinueWith(done => RefreshViGEmBusStatus(), System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
		}
		/// <summary>Asks before changing a driver, and says exactly what the change is.</summary>
		/// <remarks>
		/// The driver is shared: other programs on the computer use the same one. Changing it without
		/// saying so is how somebody ends up with a version older than the one they installed themselves
		/// and nothing anywhere saying what did it.
		///
		/// A version already newer than the one supplied here is refused rather than offered. There is
		/// nothing to gain by going backwards, and other programs may need the newer one.
		/// </remarks>
		bool AgreedToChangeViGEmBus(Version installed, Version supplied)
		{
			var modern = DInput.VirtualDriverInstaller.TakesModernViGEmBus;
			if (installed != null && installed > supplied)
			{
				MessageBoxForm.Show(string.Format(UiLanguage.T("OptionsUserControl.NewerDriverNothingChanged",
					"The driver on this computer is version {0}, which is newer than the {1} supplied with "
					+ "this program." + "\r\n\r\n"
					+ "Nothing will be changed. Putting the older one on would take away whatever the newer "
					+ "one fixed, for every program on this computer that uses it, not only this one." + "\r\n\r\n"
					+ "If the driver is faulty, repair it through its own setup or Apps and Features."),
					installed, supplied),
					UiLanguage.T("OptionsUserControl.NewerDriverAlreadyInstalled", "Newer driver already installed"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				return false;
			}
			var what = installed == null
				? string.Format(UiLanguage.T("OptionsUserControl.VersionWillBeInstalled", "Version {0} will be installed."), supplied)
				: installed == supplied
					? string.Format(UiLanguage.T("OptionsUserControl.VersionWillBeRepaired", "Version {0} is already installed and will be repaired."), installed)
					: string.Format(UiLanguage.T("OptionsUserControl.VersionWillBeReplaced", "Version {0} will be replaced with {1}."), installed, supplied);
			var how = modern
				? UiLanguage.T("OptionsUserControl.DriverSetupWillOpen", "The setup published by the driver authors will open. Follow it through to the end.")
				: UiLanguage.T("OptionsUserControl.DriverInstalledDirectly", "The driver supplied with this program will be installed directly.");
			var why = modern
				? string.Empty
				: "\r\n\r\n" + UiLanguage.T("OptionsUserControl.NewerDriverNeedsWindows10", "This version of Windows cannot use the newer driver: from version 1.17 it "
				+ "is made for Windows 10 and later only.");
			var answer = MessageBoxForm.Show(
				what + "\r\n\r\n" + how + "\r\n\r\n"
				+ UiLanguage.T("OptionsUserControl.DriverIsShared", "This driver is shared. Other programs that use virtual controllers will get this "
				+ "version too.") + why + "\r\n\r\n" + UiLanguage.T("OptionsUserControl.GoAhead", "Go ahead?"),
				UiLanguage.T("OptionsUserControl.ChangeVirtualControllerDriver", "Change the virtual controller driver"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
			return answer == DialogResult.OK;
		}


		private void ViGEmBusUninstallButton_Click(object sender, EventArgs e)
		{
			var installed = DInput.VirtualDriverInstaller.GetInstalledViGEmBusVersion();
			if (installed == null)
			{
				ViGEmBusTextBox.Text = UiLanguage.T("OptionsUserControl.NotInstalledNothingToRemove", "Not installed. Nothing to remove.");
				return;
			}
			var text = string.Format(UiLanguage.T("OptionsUserControl.RemoveViGEmBusConfirm",
				"Remove the virtual gamepad bus driver (version {0})?\r\n\r\n" +
				"This driver is shared. Other applications that create virtual controllers, " +
				"for example DS4Windows, stop working until it is installed again."), installed);
			if (!Confirm(text, UiLanguage.T("OptionsUserControl.RemoveVirtualGamepadBus", "Remove Virtual Gamepad Bus")))
				return;
			ViGEmBusTextBox.Text = UiLanguage.T("OptionsUserControl.UninstallingPleaseWait", "Uninstalling. Please Wait...");
			ViGEmBusInstallButton.Enabled = false;
			ViGEmBusUninstallButton.Enabled = false;
			// Off this thread, as an install is: Windows asks this window whether each device may go.
			System.Threading.Tasks.Task.Run(() =>
			{
				var restart = DInput.VirtualDriverInstaller.UninstallViGEmBusElevated();
				// The state reached, measured here rather than trusted.
				return Tuple.Create(restart, DInput.VirtualDriverInstaller.GetInstalledViGEmBusVersion());
			}).ContinueWith(state =>
			{
				if (!state.IsFaulted)
					ReportViGEmBusRemoval(state.Result.Item1, state.Result.Item2);
				RefreshViGEmBusStatus();
			}, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
		}

		/// <summary>Says what removing the driver came to, and takes the current game off virtual controllers when they are gone.</summary>
		/// <param name="restart">Whether Windows finishes removing it at its next restart.</param>
		/// <param name="remaining">The version still there, or null when there is none.</param>
		void ReportViGEmBusRemoval(bool restart, Version remaining)
		{
			var removed = restart || remaining == null;
			// Only now, so a removal that was refused leaves the game as it was. A game on library emulation
			// needs no driver, and keeps it.
			if (removed && SettingsManager.CurrentGame?.EmulationType == (int)EmulationType.Virtual)
				MainForm.Current.ChangeCurrentGameEmulationType(EmulationType.None);
			MessageBoxForm.Show(
				restart
					? UiLanguage.T("OptionsUserControl.ViGEmBusRestartToFinish", "Restart Windows to finish removing the virtual gamepad bus.")
					: removed
						? UiLanguage.T("OptionsUserControl.ViGEmBusRemoved", "Virtual gamepad bus removed.")
						: string.Format(UiLanguage.T("OptionsUserControl.ViGEmBusStillPresent", "Virtual gamepad bus is still present (version {0})."), remaining),
				UiLanguage.T("OptionsUserControl.UninstallResult", "Uninstall result"), MessageBoxButtons.OK,
				removed ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
		}

		private void ViGEmBusRefreshButton_Click(object sender, EventArgs e)
		{
			RefreshViGEmBusStatus();
		}

		bool _viGEmBusLoaded;
		bool _viGEmBusInstalled;
		string _viGEmBusDescription;
		Version _viGEmBusVersion;

		void ShowViGEmBusStatus(bool installed, string description, Version version)
		{
			_viGEmBusLoaded = true;
			_viGEmBusInstalled = installed;
			_viGEmBusDescription = description;
			_viGEmBusVersion = version;
			// Both versions, because one on its own cannot be acted on. Somebody looking at a driver that
			// misbehaves needs to know what is there and what this program would put on instead - which is
			// exactly what was missing when a repair silently replaced a newer driver with an older one.
			var supplied = DInput.VirtualDriverInstaller.EmbeddedViGEmBusVersion;
			var busStatus = !installed
				? string.Format(UiLanguage.T("OptionsUserControl.ViGEmBusNotInstalled", "Not installed. Supplied with this program: {0}."), supplied)
				: version > supplied
					? string.Format(UiLanguage.T("OptionsUserControl.ViGEmBusInstalledNewer", "{0} {1}   (supplied with this program: {2}, older - will not be installed over this)"),
						description, version, supplied)
					: string.Format(UiLanguage.T("OptionsUserControl.ViGEmBusInstalled", "{0} {1}   (supplied with this program: {2})"),
						description, version, supplied);
			ControlsHelper.SetText(ViGEmBusTextBox, busStatus);
			// Always available, because a bus that is present is exactly the one that might
			// need putting right. The word changes so it is clear which of the two it will do.
			ViGEmBusInstallButton.Enabled = true;
			ViGEmBusInstallButton.Text = !installed
				? UiLanguage.T("OptionsUserControl.Install", "Install")
				: UiLanguage.T("OptionsUserControl.Repair", "Repair");
			ViGEmBusUninstallButton.Enabled = installed;
		}

		void RefreshViGEmBusStatus()
		{
			ControlsHelper.SetText(ViGEmBusTextBox, UiLanguage.T("OptionsUserControl.PleaseWait", "Please wait..."));
			// run in another thread, to make sure it is not freezing interface.
			var ts = new System.Threading.ThreadStart(delegate ()
			{
				// Get Virtual Bus and HID Guardian status.
				var bus = DInput.VirtualDriverInstaller.GetViGemBusDriverInfo();
				ControlsHelper.BeginInvoke(() =>
				{
					ShowViGEmBusStatus(bus.DriverVersion != 0, bus.Description, bus.GetVersion());
				});
			});
			var t = new System.Threading.Thread(ts);
			t.Start();
		}

		#endregion

		#region HID Guardian


		#region HID Hide

		/// <summary>The latest release the last press of the button found; null until GitHub has been asked.</summary>
		UpdateRelease HidHideLatest;

		/// <summary>
		/// Show whether HID Hide is installed, and offer only what makes sense from here.
		/// </summary>
		/// <remarks>
		/// HID Hide is a separate product with its own setup and its own configuration program. It is
		/// installed or updated only when the person presses the button, and what it hides changes only
		/// when the person asks: a device's Hide box on the Devices page, the HID Hide menu there, or the
		/// box here that hides a device while it is mapped. The button says what pressing it does: install,
		/// ask GitHub for a newer version, or install the newer version an earlier press found.
		/// </remarks>
		bool _hidHideStatusLoaded;

		void RefreshHidHideStatus()
		{
			_hidHideStatusLoaded = true;
			var installed = DInput.VirtualDriverInstaller.IsHidHideDevicePresent();
			HidHideConfigureAutomaticallyCheckBox.Enabled = installed;
			var version = DInput.VirtualDriverInstaller.GetHidHideVersion();
			var client = DInput.VirtualDriverInstaller.GetHidHideClientPath();
			var latest = HidHideLatest;
			var outdated = installed && latest != null && HidHideSetupClient.Outdated(version, latest.Version);
			if (installed && string.IsNullOrEmpty(version))
			{
				HidHideStatusTextBox.Text = latest == null
					? UiLanguage.T("OptionsUserControl.HidHideInstalled", "Installed.")
					: outdated
						? string.Format(UiLanguage.T("OptionsUserControl.HidHideInstalledNewerAvailable", "Installed. Version {0} is available."), latest.Version)
						: UiLanguage.T("OptionsUserControl.HidHideInstalledLatest", "Installed. It is the latest.");
			}
			else if (installed)
			{
				HidHideStatusTextBox.Text = latest == null
					? string.Format(UiLanguage.T("OptionsUserControl.HidHideInstalledVersion", "Installed. Version {0}."), version)
					: outdated
						? string.Format(UiLanguage.T("OptionsUserControl.HidHideInstalledVersionNewerAvailable", "Installed. Version {0}. Version {1} is available."), version, latest.Version)
						: string.Format(UiLanguage.T("OptionsUserControl.HidHideInstalledVersionLatest", "Installed. Version {0}. It is the latest."), version);
			}
			else
			{
				HidHideStatusTextBox.Text = Environment.Is64BitOperatingSystem
					? UiLanguage.T("OptionsUserControl.HidHideNotInstalled", "Not installed.")
					: UiLanguage.T("OptionsUserControl.HidHideNeeds64Bit", "Not installed. HID Hide requires 64-bit Windows 10 or 11.");
			}
			// Nothing to open until its own setup has put the program on disk.
			HidHideConfigureButton.Enabled = !string.IsNullOrEmpty(client);
			HidHideInstallButton.Text = !installed
				? UiLanguage.T("OptionsUserControl.InstallHidHide", "Install HID Hide")
				: outdated
					? UiLanguage.T("OptionsUserControl.UpdateHidHide", "Update HID Hide")
					: UiLanguage.T("OptionsUserControl.CheckForUpdate", "Check for Update");
		}

		private void HidHideRefreshButton_Click(object sender, EventArgs e)
		{
			RefreshHidHideStatus();
		}

		/// <summary>Installs HID Hide, asks GitHub whether a newer one exists, or installs the newer one found.</summary>
		/// <remarks>The network and the setup are waited for on a worker; the box says each step as it starts.</remarks>
		private void HidHideInstallButton_Click(object sender, EventArgs e)
		{
			HidHideInstallButton.Enabled = false;
			var installed = DInput.VirtualDriverInstaller.IsHidHideDevicePresent();
			var latest = HidHideLatest;
			if (installed && latest != null && HidHideSetupClient.Outdated(DInput.VirtualDriverInstaller.GetHidHideVersion(), latest.Version))
			{
				InstallHidHide(latest);
				return;
			}
			HidHideStatusTextBox.Text = UiLanguage.T("OptionsUserControl.AskingGitHubForHidHide", "Asking GitHub for the latest HID Hide...");
			string error = null;
			Task.Run(() => new HidHideSetupClient().Latest(HidHideSetupClient.MachineArchitecture(), out error)).ContinueWith(t =>
			{
				if (IsDisposed)
					return;
				if (t.Result == null)
				{
					HidHideStatusTextBox.Text = error;
					HidHideInstallButton.Enabled = true;
					return;
				}
				HidHideLatest = t.Result;
				// Installed, the press only asked: the box and the button now say what was found.
				if (installed)
				{
					RefreshHidHideStatus();
					HidHideInstallButton.Enabled = true;
					return;
				}
				InstallHidHide(t.Result);
			}, TaskScheduler.FromCurrentSynchronizationContext());
		}

		/// <summary>Downloads, checks and runs the release's setup on a worker, then says what is installed, or why nothing changed.</summary>
		void InstallHidHide(UpdateRelease release)
		{
			Action<string> say = text => ControlsHelper.BeginInvoke(() =>
			{
				if (!IsDisposed)
					HidHideStatusTextBox.Text = text;
			});
			Task.Run(() => new HidHideSetupClient().Install(release, say)).ContinueWith(t =>
			{
				if (IsDisposed)
					return;
				RefreshHidHideStatus();
				if (t.Result != null)
					HidHideStatusTextBox.Text = t.Result;
				HidHideInstallButton.Enabled = true;
			}, TaskScheduler.FromCurrentSynchronizationContext());
		}

		private void HidHideDownloadLinkLabel_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
		{
			ControlsHelper.OpenUrl(DInput.VirtualDriverInstaller.HidHideDownloadUrl);
		}

		private void HidHideConfigureButton_Click(object sender, EventArgs e)
		{
			var client = DInput.VirtualDriverInstaller.GetHidHideClientPath();
			if (string.IsNullOrEmpty(client))
			{
				HidHideStatusTextBox.Text = UiLanguage.T("OptionsUserControl.HidHideClientNotFound", "Configuration program not found. Install HID Hide first.");
				return;
			}
			ControlsHelper.OpenPath(client);
		}

		#endregion

		static string HidGuardianInstallConfirmText()
		{
			return UiLanguage.T("OptionsUserControl.InstallHidGuardianConfirm",
				"Install HID Guardian?\r\n\r\n" +
				"DEVELOPMENT BUILD ONLY. HID Guardian is a filter on every HID device. " +
				"If it is left registered while its driver is missing, keyboard and mouse " +
				"can stop working and recovery needs safe mode and a registry edit.\r\n\r\n" +
				"The driver is installed first and the class filter is added only after the " +
				"driver is confirmed present.");
		}

		static string HidGuardianInstallTitle()
		{
			return UiLanguage.T("OptionsUserControl.InstallHidGuardian", "Install HID Guardian");
		}

		static string HidGuardianInstallNotSupportedText()
		{
			return UiLanguage.T("OptionsUserControl.HidGuardianInstallNotSupported",
				"Install is not supported by this version. Only uninstall is available.");
		}

		private void HidGuardianInstallButton_Click(object sender, EventArgs e)
		{
#if DEBUG
			if (!Confirm(HidGuardianInstallConfirmText(), HidGuardianInstallTitle()))
				return;
			HidGuardianTextBox.Text = UiLanguage.T("OptionsUserControl.InstallingPleaseWait", "Installing. Please Wait...");
			RunHidGuardianCommand(AdminCommand.InstallHidGuardian, true);
#else
			// Install is not supported. Only uninstall is available.
			HidGuardianTextBox.Text = HidGuardianInstallNotSupportedText();
#endif
		}

		private void HidGuardianRefreshButton_Click(object sender, EventArgs e)
		{
			RefreshHidGuardianStatus();
		}

		private void HidGuardianUninstallButton_Click(object sender, EventArgs e)
		{
			var filter = DInput.VirtualDriverInstaller.IsHidGuardianClassFilterPresent();
			var device = DInput.VirtualDriverInstaller.IsHidGuardianDevicePresent();
			if (!filter && !device)
			{
				HidGuardianTextBox.Text = UiLanguage.T("OptionsUserControl.NotInstalledNothingToRemove", "Not installed. Nothing to remove.");
				return;
			}
			var text = string.Format(UiLanguage.T("OptionsUserControl.RemoveHidGuardianConfirm",
				"Remove HID Guardian?\r\n\r\n" +
				"HID class filter: {0}\r\nDriver: {1}\r\n\r\n" +
				"The class filter is removed first and checked, and the driver is removed " +
				"only after the filter is confirmed gone. Nothing else is touched. If the " +
				"filter cannot be removed the driver is left in place, because a filter that " +
				"names a missing driver can stop keyboard and mouse from working."), PresentText(filter), PresentText(device));
			if (!Confirm(text, UiLanguage.T("OptionsUserControl.RemoveHidGuardian", "Remove HID Guardian")))
				return;
			HidGuardianTextBox.Text = UiLanguage.T("OptionsUserControl.UninstallingPleaseWait", "Uninstalling. Please Wait...");
			RunHidGuardianCommand(AdminCommand.UninstallHidGuardian, false);
		}

		/// <summary>Whether a part of HID Guardian is there, as the value beside its name in a report.</summary>
		static string PresentText(bool present)
		{
			return present
				? UiLanguage.T("OptionsUserControl.Present", "present")
				: UiLanguage.T("OptionsUserControl.NotPresent", "not present");
		}

		/// <summary>
		/// Runs the Administrator copy for a HID Guardian change on a worker and reports the state it
		/// left, measured rather than trusted. Off this thread because a filter on every HID device
		/// makes Windows re-ask this window about each of them, and a window waiting here cannot answer.
		/// </summary>
		/// <param name="command">The change the Administrator copy makes.</param>
		/// <param name="install">True for an install, false for a removal: the report's title says which.</param>
		void RunHidGuardianCommand(AdminCommand command, bool install)
		{
			HidGuardianInstallButton.Enabled = false;
			HidGuardianUninstallButton.Enabled = false;
			System.Threading.Tasks.Task.Run(() =>
			{
				Program.RunElevated(command);
				return Tuple.Create(
					DInput.VirtualDriverInstaller.IsHidGuardianClassFilterPresent(),
					DInput.VirtualDriverInstaller.IsHidGuardianDevicePresent());
			}).ContinueWith(state =>
			{
				if (!state.IsFaulted)
					ReportHidGuardianState(install, state.Result.Item1, state.Result.Item2);
				RefreshHidGuardianStatus();
			}, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
		}

		/// <summary>Report the driver state reached.</summary>
		/// <param name="install">True after an install, false after a removal.</param>
		/// <param name="filter">Whether the class filter is registered.</param>
		/// <param name="device">Whether the driver is installed.</param>
		void ReportHidGuardianState(bool install, bool filter, bool device)
		{
			// The unsafe combination: filter registered while the driver is gone.
			if (filter && !device)
			{
				var script = DInput.VirtualDriverInstaller.GetHidGuardianRemoveScript();
				MessageBoxForm.Show(
					string.Format(UiLanguage.T("OptionsUserControl.HidGuardianFilterWithoutDriver",
					"HID Guardian is still registered as a HID class filter but its driver is not " +
					"installed. Devices may fail to start after a restart.\r\n\r\n" +
					"Run the recovery script from an administrative command prompt before " +
					"restarting:\r\n\r\n{0}"),
					script ?? UiLanguage.T("OptionsUserControl.HidGuardianScriptNotExtracted", "HidGuardian_Remove.ps1 could not be extracted.")),
					install
						? UiLanguage.T("OptionsUserControl.InstallIncomplete", "Install incomplete")
						: UiLanguage.T("OptionsUserControl.UninstallIncomplete", "Uninstall incomplete"),
					MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}
			MessageBoxForm.Show(
				string.Format(UiLanguage.T("OptionsUserControl.HidGuardianState", "HID class filter: {0}\r\nDriver: {1}"),
					PresentText(filter), PresentText(device)),
				install
					? UiLanguage.T("OptionsUserControl.InstallResult", "Install result")
					: UiLanguage.T("OptionsUserControl.UninstallResult", "Uninstall result"),
				MessageBoxButtons.OK, MessageBoxIcon.Information);
		}

		/// <summary>Ask before changing driver state. Cancel is the default answer.</summary>
		static bool Confirm(string text, string caption)
		{
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			ControlsHelper.CheckTopMost(form);
			var result = form.ShowForm(text, caption, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
			form.Dispose();
			return result == DialogResult.Yes;
		}

		bool _hidGuardianLoaded;
		bool _hidGuardianInstalled;
		string _hidGuardianDescription;
		Version _hidGuardianVersion;

		void ShowHidGuardianStatus(bool installed, string description, Version version)
		{
			_hidGuardianLoaded = true;
			_hidGuardianInstalled = installed;
			_hidGuardianDescription = description;
			_hidGuardianVersion = version;
			var hidStatus = !installed
				? UiLanguage.T("OptionsUserControl.HidGuardianNotInstalled", "Not installed")
				: string.Format("{0} {1}", description, version);
			ControlsHelper.SetText(HidGuardianTextBox, hidStatus);
		}

		void RefreshHidGuardianStatus()
		{
			ControlsHelper.SetText(HidGuardianTextBox, UiLanguage.T("OptionsUserControl.PleaseWait", "Please wait..."));
			// run in another thread, to make sure it is not freezing interface.
			var ts = new System.Threading.ThreadStart(delegate ()
			{
				// Get Virtual Bus and HID Guardian status.
				var hid = DInput.VirtualDriverInstaller.GetHidGuardianDriverInfo();
				ControlsHelper.BeginInvoke(() =>
				{
					ShowHidGuardianStatus(hid.DriverVersion != 0, hid.Description, hid.GetVersion());
#if DEBUG
					// Development builds can install, so that removal can be tested. The confirmation dialog states that
					// this is a development build.
					HidGuardianInstallButton.Enabled = hid.DriverVersion == 0;
#else
					// HID Guardian install is not supported: a misconfigured HID filter driver can lock the user out of
					// keyboard and mouse. Install stays on the page, greyed, and only uninstall is available.
					HidGuardianInstallButton.Enabled = false;
#endif
					// Offer removal while either the driver or the class filter is present.
					HidGuardianUninstallButton.Enabled = hid.DriverVersion != 0
						|| DInput.VirtualDriverInstaller.IsHidGuardianClassFilterPresent();
				});
			});
			var t = new System.Threading.Thread(ts);
			t.Start();
		}

		#endregion

		void AboutViGEmLinkLabel_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
		{
			ControlsHelper.OpenUrl(((Control)sender).Text);
		}

	}
}
