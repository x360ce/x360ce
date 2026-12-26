using x360ce.App.DInput;
using JocysCom.ClassLibrary;
using JocysCom.ClassLibrary.ComponentModel;
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Runtime;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using x360ce.App.Forms;
using x360ce.Engine;
using x360ce.Engine.Data;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.App.Controls
{
	public partial class PadControl : UserControl, IPadControl
	{

		public PadControl(MapTo controllerIndex)
		{
			// Scaled from the size it is made at only once the numbers under the General page's names are on it, so Windows
			// Forms scales their room with the page's other sizes.
			SuspendLayout();
			InitializeComponent();
			AppHelper.AlignCheckBoxColumnsLeft(MappedDevicesDataGridView);
			AddActivityColumn();
			var designMode = ControlsHelper.IsDesignMode(this);
			if (!designMode)
				AddValueLabels();
			ResumeLayout(false);
			if (designMode)
				return;
			AttachSliderValues();
			// The room round the controls on the pages that scale themselves, given once the page is scaled: Windows Forms
			// scales such a control's own margin again each time a table round it resumes, so the designer's would be scaled
			// several times over.
			foreach (var axis in new[] { LeftTriggerUserControl, RightTriggerUserControl, LeftThumbXUserControl, LeftThumbYUserControl,
				RightThumbXUserControl, RightThumbYUserControl })
			{
				axis.Margin = AppHelper.ItemMargin;
				foreach (var box in new[] { axis.AntiDeadZoneNumericUpDown, axis.DeadZoneNumericUpDown, axis.SensitivityNumericUpDown })
					box.Margin = AppHelper.ItemMargin;
			}
			LeftMouseStickPanel.Margin = AppHelper.ItemMargin;
			RightMouseStickPanel.Margin = AppHelper.ItemMargin;
			// The demo shows the stick group last worked on, the left one at first, and plays a style as it is chosen.
			MouseDemoPanel.Source = LeftMouseStickPanel;
			foreach (var group in new[] { LeftMouseStickPanel, RightMouseStickPanel })
			{
				var stick = group;
				stick.Enter += (s, e) => MouseDemoPanel.Source = stick;
				stick.StyleChosen += (s, e) =>
				{
					MouseDemoPanel.Source = stick;
					MouseDemoPanel.PlayChosenStyle();
				};
			}
			// The SDL page, after Direct Input: what SDL's controller database says about the selected device.
			SdlPanel = new SdlUserControl { Dock = DockStyle.Fill };
			SdlPanel.ApplyClicked += SdlPanel_ApplyClicked;
			SdlPanel.CopyClicked += SdlPanel_CopyClicked;
			SdlTabPage = new TabPage { Name = nameof(SdlTabPage), Text = "SDL", UseVisualStyleBackColor = true, Padding = AppHelper.PagePadding };
			SdlTabPage.Controls.Add(SdlPanel);
			// Added, with the pages after Direct Input added again behind it: Insert does nothing while the tab control
			// has no window yet, as here, so the page was in the list and never shown.
			var after = PadTabControl.TabPages.Cast<TabPage>().Skip(PadTabControl.TabPages.IndexOf(DirectInputTabPage) + 1).ToArray();
			foreach (var page in after)
				PadTabControl.TabPages.Remove(page);
			PadTabControl.TabPages.Add(SdlTabPage);
			PadTabControl.TabPages.AddRange(after);
			Global.UpdateControlFromStates += Global_UpdateControlFromStates;
			PadTabControl.Selected += (s, e) =>
			{
				if (e.TabPage == GeneralTabPage)
					HoldTables();
			};
			PadTabControl.SelectedIndexChanged += (s, e) =>
			{
				ReleaseTables();
				UpdateSdlPage();
				if (PadTabControl.SelectedTab == WheelTabPage || (WheelTelemetryTabPage != null && PadTabControl.SelectedTab == WheelTelemetryTabPage))
				{
					if (Global.DHelper != null)
						Global.DHelper.MarkWheelTelemetryMonitored();
					RefreshWheelTelemetryPluginStatus();
				}
			};
			PadTableLayoutPanel.Layout += (s, e) => KeepRoomForTabRows();
			// The tab strip tells the room its pages have only once Windows has made it, and again each time it puts the page
			// shown lower or higher (TabPage_LocationChanged).
			PadTabControl.HandleCreated += (s, e) => PadTableLayoutPanel.PerformLayout();
			foreach (TabPage tab in PadTabControl.TabPages)
				tab.LocationChanged += TabPage_LocationChanged;
			PadTabControl.ControlAdded += (s, e) => e.Control.LocationChanged += TabPage_LocationChanged;
			PadTabControl.ControlRemoved += (s, e) => e.Control.LocationChanged -= TabPage_LocationChanged;
			InputPanel.ChipClicked += InputPanel_ChipClicked;
			InputPanel.DraggingChanged += InputPanel_DraggingChanged;
			InputPanel.TakesAt = MappingBoxTakesAt;
			// Read only by the XInput library of x360ce 3, from the x360ce.ini file this version does not write. Shown and
			// greyed out, and kept with the settings, so what x360ce 3 keeps in the cloud stays as it is.
			AdvancedOptionsPanel.Enabled = false;
			DeviceGroupBox.Text = "Device - x360ce 3 only";
			CombineGroupBox.Text = "Combining - x360ce 3 only";
			AxisToDPadEnabledCheckBox.CheckedChanged += (s, e) => AxisToDPadChart.Enabled = AxisToDPadEnabledCheckBox.Checked;
			AxisToDPadChart.Enabled = AxisToDPadEnabledCheckBox.Checked;
			_AxisCharts = new[] { LeftTriggerUserControl, RightTriggerUserControl, LeftThumbXUserControl, LeftThumbYUserControl, RightThumbXUserControl, RightThumbYUserControl };
			_ChartReadings = _AxisCharts.Select(x => new ChartReading()).ToArray();

			RemapName = RemapAllButton.Text;
			// Remap All reads STOP while it runs, and stays as wide as the longer text so the list beside it stays put, in
			// the language shown.
			RemapAllButton.Texts = RemapTexts();
			// The record dot, and the stop square while it reads STOP.
			RemapAllButton.TextChanged += (s, e) => RemapAllButton.Image = RemapAllButton.Text == RemapStopText
				? Properties.Resources.stop_32x32 : Properties.Resources.bullet_ball_glass_red_32x32;
			EventHandler languageChanged = (s, e) =>
			{
				RemapAllButton.Texts = RemapTexts();
				UiLanguage.Relist(ForceTypeComboBox, LeftMotorDirectionComboBox, RightMotorDirectionComboBox, WheelRangeComboBox, ForceSpringCarComboBox);
				// The texts written once, or only when what they say changes, are written again in the new words. The mapping
				// menu is made again with the next update, and the Force Source box is worked out again.
				if (_enableButtonUpdated)
					UpdateEnableButtonText();
				UpdateWheelTooltips();
				UpdateForceFeedbackTitle();
				UpdateEffectDescription();
				UpdateDirectInputTabPage(GetSelectedDevice());
				MappedDevicesDataGridView.Invalidate();
				XboxImage.Invalidate();
				_InstanceGuid = Guid.Empty;
				forceSourceRouting = null;
				UpdateForceSource();
				MappedDevicesDataGridView.Invalidate();
				// The pages and the buttons below them ask for other heights in other words: the device list takes what is left again.
				PadTableLayoutPanel.PerformLayout();
				UpdateGetXInputStatesWithNoEvents();
			};
			UiLanguage.Changed += languageChanged;
			Disposed += (s, e) => UiLanguage.Changed -= languageChanged;
			MappedTo = controllerIndex;
			_Imager = new PadControlImager();
			_Imager.ImageControl = XboxImage;
			_Imager.Infos = imageInfos;
			XboxImage.InitializeImages(imageInfos, _Imager, controllerIndex);
			// The pointer on a box lights the box and its mark on the picture, as the pointer on the mark does.
			foreach (var ii in imageInfos)
			{
				var code = ii.Code;
				var control = ii.Control;
				control.MouseEnter += (sender, e) => PointBox(code);
				control.MouseLeave += (sender, e) =>
				{
					if (_Imager.PointedBox == code)
						PointBox(null);
				};
			}
			XboxImage.StartRecording = StartRecording;
			XboxImage.StopRecording = StopRecording;
			FitValueLabels();
			JocysCom.ClassLibrary.Controls.ControlsHelper.ApplyBorderStyle(MappedDevicesDataGridView);
			InitDeviceDetails();
			InitWheelTelemetryPluginUi();
			// The icon columns show a short heading or none, as on the Devices page. A screen reader still hears the full name,
			// and the mouse finds it on the heading.
			IconColumnHeaderCell.Apply(IsOnlineColumn, "Online");
			IconColumnHeaderCell.Apply(ConnectionClassColumn, "Connection");
			IconColumnHeaderCell.Apply(IsEnabledColumn, "Enabled");
			AppHelper.AlignCheckBoxColumnsLeft(MappedDevicesDataGridView);
			UpdateScriptColumn();
			// Axis to Button DeadZones
			AxisToButtonADeadZonePanel.MonitorComboBox = ButtonAComboBox;
			AxisToButtonBDeadZonePanel.MonitorComboBox = ButtonBComboBox;
			AxisToButtonXDeadZonePanel.MonitorComboBox = ButtonXComboBox;
			AxisToButtonYDeadZonePanel.MonitorComboBox = ButtonYComboBox;
			AxisToButtonStartDeadZonePanel.MonitorComboBox = ButtonStartComboBox;
			AxisToButtonBackDeadZonePanel.MonitorComboBox = ButtonBackComboBox;
			AxisToLeftShoulderDeadZonePanel.MonitorComboBox = LeftShoulderComboBox;
			AxisToLeftThumbButtonDeadZonePanel.MonitorComboBox = LeftThumbButtonComboBox;
			AxisToRightShoulderDeadZonePanel.MonitorComboBox = RightShoulderComboBox;
			AxisToRightThumbButtonDeadZonePanel.MonitorComboBox = RightThumbButtonComboBox;
			AxisToDPadDownDeadZonePanel.MonitorComboBox = DPadDownComboBox;
			AxisToDPadLeftDeadZonePanel.MonitorComboBox = DPadLeftComboBox;
			AxisToDPadRightDeadZonePanel.MonitorComboBox = DPadRightComboBox;
			AxisToDPadUpDeadZonePanel.MonitorComboBox = DPadUpComboBox;
			// Load Settings and enable events.
			UpdateGetXInputStatesWithNoEvents();
			// Monitor option changes.
			SettingsManager.OptionsData.Items.ListChanged += Items_ListChanged;
			// Monitor setting changes.
			SettingsManager.Current.SettingChanged += Current_SettingChanged;
			// A page comes up to date as it is shown, once the engine has states to show, rather than at the next update.
			VisibleChanged += (sender, e) =>
			{
				if (Visible && Global.DHelper?.PassCount > 0)
					Global_UpdateControlFromStates(this, EventArgs.Empty);
			};
		}

		/// <summary>How many updates a page that is not shown lets pass before it shows the states again.</summary>
		const int HiddenUpdateEvery = 10;
		int _HiddenUpdates;

		private void Global_UpdateControlFromStates(object sender, EventArgs e)
		{
			// Nobody sees a page that is not shown, so it keeps up at a tenth of the rate: what reads it without showing it,
			// an AI assistant among them, still gets values a second old at most.
			if (!Visible && ++_HiddenUpdates % HiddenUpdateEvery != 0)
				return;
			UpdateControlFromDInput();
			UpdateControlFromXInput();
			if (Visible)
				UpdateDeviceDetails();
			_Imager.UpdateLights();
			UpdateSpringNote();
			UpdateForceSource();
			UpdateWheelChart();
		}

		/// <summary>Whether the page's two largest tables hold their layout.</summary>
		bool _TablesHeld;

		/// <summary>Holds the layout of the page's two largest tables until <see cref="ReleaseTables"/>, which lays them out once.</summary>
		/// <remarks>
		/// Each auto-sized panel on them lays itself out as it comes into view and then asks its parent to, so one opening of
		/// the page laid these two out 67 times with nothing changing size, and building the page hundreds of times.
		/// </remarks>
		internal void HoldTables()
		{
			if (_TablesHeld)
				return;
			_TablesHeld = true;
			tableLayoutPanel1.SuspendLayout();
			GeneralTableLayoutPanel.SuspendLayout();
		}

		/// <summary>Lays out once what <see cref="HoldTables"/> held.</summary>
		internal void ReleaseTables()
		{
			if (!_TablesHeld)
				return;
			_TablesHeld = false;
			GeneralTableLayoutPanel.ResumeLayout();
			tableLayoutPanel1.ResumeLayout();
		}

		/// <summary>The window's smallest height before the tab strip's extra rows were added to it.</summary>
		int _WindowMinimumHeight;

		/// <summary>How much of the window's smallest height is the tab strip's extra rows.</summary>
		int _TabRowsHeight;

		/// <summary>Whether the change of the window's smallest height is posted already.</summary>
		bool _TabRowsPosted;

		/// <summary>How much taller the tab strip is than a strip of one row of tabs.</summary>
		int ExtraTabRowsHeight()
		{
			var tabs = PadTabControl;
			return tabs.IsHandleCreated && tabs.TabCount > 0 ? (tabs.RowCount - 1) * tabs.GetTabRect(0).Height : 0;
		}

		/// <summary>Makes the window's smallest height as tall as the pages need when the tab strip shows its tabs in more than one row.</summary>
		/// <remarks>
		/// The window's smallest height is that of a strip of one row, in which the pages show all they hold. A device's tabs, a
		/// long device name or the longer words of another language take the strip to a second row, which takes the pages a
		/// row's height, and the last of what they held was cut off at the window's smallest size. Posted, so the window is not
		/// resized in the middle of a layout. A minimized window has no room at all, which folds the strip into one row for
		/// every tab; its rows say nothing about the room the window has when it is shown again, so they are left alone. A page
		/// without a window of its own yet cannot post; the layout that follows its window asks again.
		/// </remarks>
		void KeepRoomForTabRows()
		{
			if (_TabRowsPosted || !IsHandleCreated || ExtraTabRowsHeight() == _TabRowsHeight || FindForm() == null)
				return;
			_TabRowsPosted = true;
			BeginInvoke((Action)(() =>
			{
				_TabRowsPosted = false;
				var form = FindForm();
				var extra = ExtraTabRowsHeight();
				if (IsDisposed || form == null || form.WindowState == FormWindowState.Minimized || extra == _TabRowsHeight)
					return;
				var smallest = form.MinimumSize;
				if (_TabRowsHeight == 0)
					_WindowMinimumHeight = smallest.Height;
				_TabRowsHeight = extra;
				form.MinimumSize = new Size(smallest.Width, Math.Min(_WindowMinimumHeight + extra, Screen.FromControl(form).WorkingArea.Height));
			}));
		}

		/// <summary>Whether the table's layout for the room the strip now leaves its pages is posted already.</summary>
		bool _TabsLayoutPosted;

		/// <summary>Lays the table out again when the strip puts the page shown lower or higher.</summary>
		/// <remarks>
		/// The strip shows its tabs in as many rows as they need, so a tab the selected device brings or takes away, or one
		/// renamed, as the Direct Input tab is for each device and as the device comes online, can take it to another row or
		/// back. The strip then puts its page a row lower or higher, and lays out nothing round it: without this the device
		/// list keeps the height it had for the rows before, and the General page stands a row lower, cut off at the bottom,
		/// until the window is resized. Posted, so the strip has finished with its pages, and once for the tabs one device
		/// change brings, takes away and renames together.
		/// </remarks>
		void TabPage_LocationChanged(object sender, EventArgs e)
		{
			if (sender != PadTabControl.SelectedTab || _TabsLayoutPosted || !PadTabControl.IsHandleCreated)
				return;
			_TabsLayoutPosted = true;
			PadTabControl.BeginInvoke((Action)(() =>
			{
				_TabsLayoutPosted = false;
				if (!IsDisposed)
					PadTableLayoutPanel.PerformLayout();
			}));
		}

		/// <summary>Enables what needs a device, when the selected row has one.</summary>
		/// <remarks>What needs one stays on its page, disabled, so the page looks the same with a device or without.</remarks>
		internal void UpdateEnabledFromDevice(UserDevice ud)
		{
			var enable = ud != null;
			ControlsHelper.SetEnabled(LoadPresetButton, enable);
			ControlsHelper.SetEnabled(SavePresetButton, enable);
			ControlsHelper.SetEnabled(AutoPresetButton, enable);
			ControlsHelper.SetEnabled(ClearPresetButton, enable);
			ControlsHelper.SetEnabled(ResetPresetButton, enable);
			ControlsHelper.SetEnabled(RemapAllButton, enable && ud.SourceState != null);
			var pages = PadTabControl.TabPages;
			for (int p = 0; p < pages.Count; p++)
			{
				// Get first control to disable which must be Panel.
				var controls = pages[p].Controls;
				for (int c = 0; c < controls.Count; c++)
					ControlsHelper.SetEnabled(controls[c], enable);
			}
		}

		/// <summary>The last, narrow column of the device list: green while any control of its device is pressed or moved.</summary>
		DataGridViewTextBoxColumn ActivityColumn;

		void AddActivityColumn()
		{
			ActivityColumn = new DataGridViewTextBoxColumn
			{
				Name = nameof(ActivityColumn),
				HeaderText = "",
				AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
				Resizable = DataGridViewTriState.False,
				SortMode = DataGridViewColumnSortMode.NotSortable,
				ReadOnly = true,
				MinimumWidth = 4,
				Width = 8,
			};
			ActivityColumn.HeaderCell.ToolTipText = "";
			MappedDevicesDataGridView.Columns.Add(ActivityColumn);
		}

		/// <summary>What the activity column needs of one device: the chips that say whether any of its controls is in use.</summary>
		sealed class DeviceActivity
		{
			public List<InputChip> Chips;
			public int Buttons, Axes, Sliders, Povs;
			public bool Active;
		}

		readonly Dictionary<Guid, DeviceActivity> _Activity = new Dictionary<Guid, DeviceActivity>();

		/// <summary>Reads every listed device for a pressed button, a moved axis or slider or a pushed hat, and shows it in the activity column.</summary>
		/// <remarks>
		/// The chips are the ones the Source Input panel lights, one set for each listed device, so a control counts as in use
		/// here exactly when it lights there. It tells a person moving a control of a device which is not the one selected.
		/// </remarks>
		void UpdateDeviceActivity()
		{
			var grid = MappedDevicesDataGridView;
			var changed = false;
			for (var r = 0; r < grid.Rows.Count; r++)
			{
				var item = AppHelper.BoundItem<Engine.Data.UserSetting>(grid, r);
				var ud = item == null ? null : SettingsManager.GetDevice(item.InstanceGuid);
				if (ud == null)
					continue;
				DeviceActivity activity;
				if (!_Activity.TryGetValue(ud.InstanceGuid, out activity))
					_Activity[ud.InstanceGuid] = activity = new DeviceActivity();
				if (activity.Chips == null || activity.Buttons != ud.CapButtonCount || activity.Axes != ud.DiAxeMask
					|| activity.Sliders != ud.DiSliderMask || activity.Povs != ud.CapPovCount)
				{
					activity.Buttons = ud.CapButtonCount;
					activity.Axes = ud.DiAxeMask;
					activity.Sliders = ud.DiSliderMask;
					activity.Povs = ud.CapPovCount;
					activity.Chips = InputChips.Create(activity.Buttons, activity.Axes, activity.Sliders, activity.Povs);
				}
				InputChips.Update(activity.Chips, ud.SourceState, InputChips.Now, ud.ButtonPresses);
				var active = activity.Chips.Any(x => x.Lit);
				if (active != activity.Active)
				{
					activity.Active = active;
					changed = true;
				}
			}
			if (changed)
				grid.InvalidateColumn(ActivityColumn.Index);
		}

		private void UpdateControlFromDInput()
		{
			lock (updateFromDirectInputLock)
			{
				UpdateDeviceActivity();
				var ud = GetSelectedDevice();
				var instanceGuid = Guid.Empty;
				var enable = ud != null;
				if (enable)
					instanceGuid = ud.InstanceGuid;
				UpdateEnabledFromDevice(ud);
				// If device instance changed then...
				if (!Equals(instanceGuid, _InstanceGuid))
				{
					_InstanceGuid = instanceGuid;
					ResetDiMenuStrip(enable ? ud : null);
				}
				// Update direct input form and return actions (pressed Buttons/DPads, turned Axis/Sliders).
				UpdateDirectInputTabPage(ud);
				UpdateWheelTabs(ud);
				UpdatePluginTab(ud);
				DirectInputPanel.UpdateFrom(ud);
				// Drawn while it is shown, and again only when the device, its settings or the database changed.
				if (Visible && PadTabControl.SelectedTab == SdlTabPage)
					SdlPanel.UpdateFrom(ud, GetSelectedPadSetting());
				InputPanel.UpdateFrom(ud);
				if (enable && _Imager.Recorder.Recording)
				{
					// Stop recording if DInput value captured.
					var stopped = _Imager.Recorder.StopRecording(ud.SourceState);
					// If value was found and recording stopped then...
					if (stopped)
					{
						// Device not initialized yet.
						if (ud.SourceState == null)
							RecordAllMaps.Clear();
						if (RecordAllMaps.Count == 0)
						{
							if (ud.SourceState != null)
								XboxImage.SetHelpText(mappingDone: true);
							else
								XboxImage.SetHelpText("");
							UiLanguage.SetText(RemapAllButton, "Text", RemapName);
							return;
						}
						// The next control from the list after a pause, so the person sees what was recorded and which control is
						// next; it then waits for the device to come to rest before it compares. Stop meanwhile empties the list.
						ControlsHelper.BeginInvoke(() => StartRecording(), (int)RemapAllPause.TotalMilliseconds);
					}
				}
			}
		}

		/// <summary>Shows the controller's output on the General tab, and the row shown on its charts, from one engine pass.</summary>
		/// <remarks>
		/// The General tab shows what the controller is given, combined from all its rows, or Windows' readback of it while Show
		/// XInput State is on. Each trigger and stick chart shows the selected row's own pair: the reading the engine converted
		/// for the row and what the row made of it, so its dot stands on its curve. When no copy of one pass's states can be
		/// taken, everything shows what it showed.
		/// </remarks>
		internal void UpdateControlFromXInput()
		{
			var helper = Global.DHelper;
			// What the charts read, found before the engine's states are copied: the row shown, its place in the routing the
			// engine converts it by, and where each chart's reading comes from.
			var setting = GetSelectedSetting();
			var routing = DeviceRouting.Current;
			var row = setting == null ? -1 : Array.IndexOf(routing.Rows, setting);
			var ps = setting == null ? null : GetSelectedPadSetting();
			var maps = ps == null ? null : ps.Maps;
			for (var c = 0; c < _AxisCharts.Length; c++)
				_ChartReadings[c].Find(maps, _AxisCharts[c].TargetType, routing, row);
			if (!CopyOnePass(helper, (int)MappedTo - 1, SettingsManager.Options.GetXInputStates, routing, row, setting))
				return;
			newState = _Copied.State;
			newConnected = _Copied.Connected;
			// A box filled or emptied since colours its number again, connected or not.
			foreach (var ii in imageInfos)
				ii.ShowValueColor();
			if (newConnected || oldConnected)
			{
				// If device disconnected then show disabled images.
				if (!newConnected && oldConnected)
				{
					_Imager.SetImages(false);
					RemapAllButton.Enabled = false;
					// Every part rests, so no box or mark stays lit.
					foreach (var ii in imageInfos)
						_Imager.DrawState(ii, default(State).Gamepad);
				}
				// If device connected then show enabled images.
				if (newConnected && !oldConnected)
				{
					_Imager.SetImages(true);
					RemapAllButton.Enabled = true;
				}
				// Return if controller is not connected.
				if (newConnected)
				{
					// Process all buttons and axis.
					foreach (var ii in imageInfos)
						_Imager.DrawState(ii, newState.Gamepad);
				}
				// The numbers under the names, from the state the picture is drawn from.
				foreach (var ii in imageInfos)
					ii.ShowValue(newState.Gamepad);
				// Update Axis to Button Images.
				var AxisToButtonControls = AxisToButtonTableLayoutPanel.Controls.OfType<AxisToButtonUserControl>();
				foreach (var atbPanel in AxisToButtonControls)
					atbPanel.Refresh(newState);
				// Store old state.
				oldState = newState;
				oldConnected = newConnected;
			}
			if (setting == null)
			{
				foreach (var axisChart in _AxisCharts)
					axisChart.SetNothingToShow(true);
				AxisToDPadChart.ClearReading();
				return;
			}
			for (var c = 0; c < _AxisCharts.Length; c++)
				DrawChart(_AxisCharts[c], _ChartReadings[c], _Copied.Output);
			// Axis to D-Pad reads the X and Y axes the row was converted from, and lights what the engine pressed from them.
			if (_Copied.HasXY)
				AxisToDPadChart.SetReading(_Copied.X, _Copied.Y, _Copied.AxisButtons);
			else
				AxisToDPadChart.ClearReading();
		}

		/// <summary>Puts a row's pair on its chart, whichever way the row is driven: the reading the engine converted and what the row made of it.</summary>
		/// <remarks>
		/// A row driven by a formula names no single control, so it has no source number, and the
		/// chart used to be skipped entirely for one: the picture froze at whatever it last showed
		/// while the controller picture beside it kept moving. The formula is asked which control it
		/// reads, and that control's travel is the across of the chart, exactly as a plain mapping's
		/// own control is. A row with no travel of its own, a button, a POV's direction or a formula of buttons alone, and a
		/// stick a direction moved after its own control, show what the row made where the straight line gives it. A row
		/// whose mappings send nothing is faded. A row the pass did not convert keeps the point it shows.
		/// </remarks>
		/// <param name="chart">Chart for this row.</param>
		/// <param name="reading">Where the chart's reading comes from, and what the pass copied.</param>
		/// <param name="output">What the row made, as the same pass converted it.</param>
		static void DrawChart(AxisMapUserControl chart, ChartReading reading, Gamepad output)
		{
			var map = reading.Map;
			chart.SetExpression(map == null ? null : map.Expression);
			chart.SetNothingToShow(reading.Nothing);
			chart.SetTuningEnabled(map != null && map.Expression == null && (map.IsAxis || map.IsSlider));
			if (reading.Nothing)
			{
				// Nothing read and nothing made: the numbers a tab with no device shows.
				chart.DrawPoint(0, 0, false, false);
				return;
			}
			if (!reading.HasInput)
				return;
			int produced;
			var trigger = false;
			switch (chart.TargetType)
			{
				case TargetType.LeftTrigger:
					produced = output.LeftTrigger;
					trigger = true;
					break;
				case TargetType.RightTrigger:
					produced = output.RightTrigger;
					trigger = true;
					break;
				case TargetType.LeftThumbX:
					produced = output.LeftThumbX;
					break;
				case TargetType.LeftThumbY:
					produced = output.LeftThumbY;
					break;
				case TargetType.RightThumbX:
					produced = output.RightThumbX;
					break;
				case TargetType.RightThumbY:
					produced = output.RightThumbY;
					break;
				default:
					return;
			}
			// The line follows the field's own axis or slider, inverted as it is.
			var invert = map.IsInverted && (map.IsAxis || map.IsSlider);
			var input = reading.Input;
			if (!reading.Travel)
			{
				// What the row made, where the straight line gives it, on the chart's own scale.
				input = trigger ? produced * (ushort.MaxValue / byte.MaxValue) : produced - short.MinValue;
				if (invert)
					input = ushort.MaxValue - input;
			}
			// A trigger on a control that reports movement reads the half past its middle, as the engine reads it.
			chart.DrawPoint(input, produced, invert, map.IsHalf || trigger && reading.Moving);
		}

		/// <summary>The trigger and stick charts, each drawn for the target its <see cref="AxisMapUserControl.TargetType"/> names.</summary>
		AxisMapUserControl[] _AxisCharts;

		/// <summary>For each of <see cref="_AxisCharts"/>, where its reading comes from and what the last pass copied gave it.</summary>
		ChartReading[] _ChartReadings;

		/// <summary>Where a trigger or stick chart's reading comes from, worked out from the row's mappings, and the reading one pass gave it.</summary>
		sealed class ChartReading
		{
			/// <summary>The row's mapping in the chart's own field, or null when the row has no mappings.</summary>
			public Map Map;

			/// <summary>The row's other mappings that move the chart's target, a stick's directions, in the order Step 3 applies them after <see cref="Map"/>.</summary>
			readonly List<Map> _Directions = new List<Map>();

			/// <summary>True when none of the row's mappings for the chart's target sends anything: each is empty, or a whole POV, which Step 3 sends nothing for.</summary>
			public bool Nothing;

			/// <summary>The axis or slider read, counted from one, or 0 when the field has no travel to read: no mapping, a button, a POV, or a formula of buttons alone.</summary>
			public int Index;

			/// <summary>True when a slider is read, false for an axis.</summary>
			public bool Slider;

			/// <summary>True when a formula reads its control from another device, <c>c1.d2</c>, rather than the row's own.</summary>
			public bool Other;

			/// <summary>The device a formula names, or null when the routing reads none there.</summary>
			public UserDevice Named;

			/// <summary>The row's Mouse page stick, whose state this stick's mappings read, or null.</summary>
			public MouseStick Stick;

			/// <summary>True when the pass copied converted the row and gave the chart a reading.</summary>
			public bool HasInput;

			/// <summary>
			/// True when <see cref="Input"/> is the travel of the field's own control, which the engine sent; false when the row
			/// has no travel of its own, or a direction moved the stick after it, so what the row made is shown instead.
			/// </summary>
			public bool Travel;

			/// <summary>The reading the engine converted, 0 to 65535, while <see cref="Travel"/> is true.</summary>
			public int Input;

			/// <summary>True when the control reports movement rather than where it is.</summary>
			public bool Moving;

			/// <summary>Works out where the chart's reading comes from, as Step 3 reads it.</summary>
			/// <param name="maps">The row's mappings, in the order Step 3 applies them, or null when it has none.</param>
			/// <param name="target">The chart's target.</param>
			/// <param name="routing">The routing the engine converts by.</param>
			/// <param name="row">The row's place in its <see cref="DeviceRouting.Rows"/>, or -1 when it is not routed.</param>
			public void Find(List<Map> maps, TargetType target, DeviceRouting routing, int row)
			{
				Map = null;
				_Directions.Clear();
				Nothing = true;
				Index = 0;
				Slider = false;
				Other = false;
				Named = null;
				Stick = null;
				if (maps == null)
					return;
				// The target's own field comes first, then a stick's directions.
				foreach (var map in maps)
				{
					if (map.Target != target)
						continue;
					var sends = map.Expression != null
						|| map.Index != 0 && (map.IsButton || map.IsAxis || map.IsSlider || map.Type == MapType.DPOVButton);
					if (sends)
						Nothing = false;
					if (Map == null)
						Map = map;
					else if (sends)
						_Directions.Add(map);
				}
				var field = Map;
				if (field == null)
					return;
				if (field.Expression != null)
				{
					var swept = MapExpressionUnits.GetSweptSource(field.Expression);
					// A formula of buttons alone has no travel to read.
					if (!swept.HasValue)
						return;
					var source = swept.Value;
					Index = source.Index;
					Slider = source.Type == 's' || source.Type == 'h';
					Other = source.Pad != 0;
					Named = Other ? routing.GetDevice(source.Pad, source.Device) : null;
				}
				else
				{
					if (!field.IsAxis && !field.IsSlider)
						return;
					Index = field.Index;
					Slider = field.IsSlider;
				}
				// A stick the Mouse page sets is read from the stick's state, plain and formula alike, as Step 3 reads it.
				var left = target == TargetType.LeftThumbX || target == TargetType.LeftThumbY;
				var right = target == TargetType.RightThumbX || target == TargetType.RightThumbY;
				var mouse = row < 0 ? null : routing.RowMouse[row];
				if (mouse != null && !Other && (left || right))
					Stick = mouse[left ? 0 : 1];
			}

			/// <summary>Copies the chart's reading from the state the row was converted from. Run while a pass's states are copied.</summary>
			/// <param name="input">The state the row was converted from, or null when the pass did not convert it.</param>
			/// <param name="device">The device that state was read from.</param>
			public void Copy(SourceState input, UserDevice device)
			{
				HasInput = false;
				if (input == null || Nothing)
					return;
				// No travel of its own, or a direction Step 3 applies after it moved the stick: what the row made is shown.
				if (Index <= 0 || Moved(input))
				{
					Travel = false;
					Moving = false;
					HasInput = true;
					return;
				}
				// Read as Step 3 reads it: on a stick the Mouse page sets, the stick's state.
				var state = Other ? DInputHelper.GetDeviceState(Named) : Stick?.State ?? input;
				if (state == null)
					return;
				var values = Slider ? state.Sliders : state.Axis;
				if (Index > values.Length)
					return;
				var value = values[Index - 1];
				var moving = !Other && Map.Expression == null && ((Slider ? device.DiRelativeSliderMask : device.DiRelativeAxisMask) & (1 << (Index - 1))) != 0;
				Input = value;
				Moving = moving;
				Travel = true;
				HasInput = true;
			}

			/// <summary>
			/// True when one of the stick's directions moves it this pass: a button or a POV's direction held, read from the
			/// device's state as Step 3 reads it, an inverted button while it is released, or a control or formula read every pass.
			/// </summary>
			bool Moved(SourceState input)
			{
				foreach (var map in _Directions)
				{
					if (map.Expression != null || map.IsAxis || map.IsSlider)
						return true;
					var pov = (map.Index - 1) / 4;
					if (map.IsButton
						? ConvertHelper.IsButtonPressed(input.Buttons, map.Index, map.IsInverted)
						: pov < input.Povs.Length && ConvertHelper.IsPovDirectionPressed(input.Povs[pov], (map.Index - 1) % 4))
						return true;
				}
				return false;
			}
		}

		/// <summary>What the page shows of one engine pass, as <see cref="CopyOnePass"/> copied it last.</summary>
		sealed class PassCopy
		{
			/// <summary>The controller's output as the General tab shows it, and whether the controller is there.</summary>
			public State State;
			public bool Connected;

			/// <summary>What the row shown made, <see cref="UserSetting.XiState"/>, while it is routed.</summary>
			public Gamepad Output;

			/// <summary>The buttons the row's axes held down, <see cref="UserSetting.AxisButtons"/>, while it is routed.</summary>
			public GamepadButtonFlags AxisButtons;

			/// <summary>True when the row was converted from a state with an X and a Y, which Axis to D-Pad reads: <see cref="X"/> and <see cref="Y"/>.</summary>
			public bool HasXY;
			public int X;
			public int Y;
		}

		readonly PassCopy _Copied = new PassCopy();

		/// <summary>How many copies one update takes, at most, before the page keeps what it shows.</summary>
		const int PassCopyAttempts = 3;

		/// <summary>How long one update waits, at most, for passes under way to end, in <see cref="System.Diagnostics.Stopwatch"/> ticks: a millisecond, far longer than a pass takes.</summary>
		static readonly long PassWaitTicks = System.Diagnostics.Stopwatch.Frequency / 1000;

		/// <summary>Copies what the page shows from the states of one engine pass, never of two.</summary>
		/// <remarks>
		/// <para>
		/// The engine writes them on its own thread up to a thousand times a second, and refills a device's reading in place,
		/// while the page draws ten times a second. Read at two moments, a chart put one pass's reading beside another's
		/// output, or Windows' readback of the controller from up to a tenth of a second before, and its dot left its curve
		/// whenever the stick moved fast. A copy taken while <see cref="DInputHelper.PassStarted"/> equals
		/// <see cref="DInputHelper.PassCount"/>, and still does once it is taken, is all one pass's.
		/// </para>
		/// <para>
		/// The engine never waits: a pass that starts meanwhile spoils the copy, and it is taken again. The page waits for a
		/// pass under way to end, giving the processor up meanwhile, and copies as it ends, so an update that comes during a
		/// pass still shows something new. While passes run back to back, as they do when each takes longer than the polling
		/// interval, a copy seldom fits between two, and the page goes on showing the last pass it copied.
		/// </para>
		/// </remarks>
		/// <param name="helper">The engine.</param>
		/// <param name="pad">The controller's index, from 0.</param>
		/// <param name="readBack">True to copy Windows' readback of the controller, false for its combined output.</param>
		/// <param name="routing">The routing the engine converts by.</param>
		/// <param name="row">The place in it of the row shown, or -1 when the row is not routed or none is shown.</param>
		/// <param name="setting">The row shown, or null.</param>
		/// <returns>False when no copy was all one pass's.</returns>
		bool CopyOnePass(DInputHelper helper, int pad, bool readBack, DeviceRouting routing, int row, UserSetting setting)
		{
			var copy = _Copied;
			var copies = 0;
			long due = 0;
			while (true)
			{
				var started = helper.PassStarted;
				// A pass is under way, writing what would be copied: its end is waited for, the processor given up meanwhile.
				if (started != helper.PassCount)
				{
					var now = System.Diagnostics.Stopwatch.GetTimestamp();
					if (due == 0)
						due = now + PassWaitTicks;
					else if (now > due)
						return false;
					System.Threading.Thread.Yield();
					continue;
				}
				if (readBack)
				{
					// Windows decides which of the four places a new controller goes into and does not say,
					// so the place is looked up rather than assumed to match the controller number. On a
					// computer with all four places empty this program's first controller was put in the
					// third; reading the first place showed a controller that was never there.
					var place = helper.XiPlaceForPad[pad];
					// No place, or one not known: nothing XInput reads back is this tab's controller. Read by the tab's
					// number, a real controller holding that place was drawn as this tab's, idle while its device moved.
					copy.State = place < 0 ? new State() : helper.LiveXiStates[place];
					copy.Connected = place >= 0 && helper.LiveXiConnected[place];
				}
				else
				{
					copy.State = helper.CombinedXiStates[pad];
					copy.Connected = helper.CombinedXiConencted[pad];
				}
				// The state the row was converted from, from the device it was read through, as Step 3 chose them.
				SourceState input = null;
				var device = row < 0 ? null : routing.RowDevices[row];
				if (device != null)
					input = DInputHelper.GetConvertedState(ref device, routing, row);
				if (row >= 0)
				{
					copy.Output = setting.XiState;
					copy.AxisButtons = setting.AxisButtons;
				}
				for (var c = 0; c < _ChartReadings.Length; c++)
					_ChartReadings[c].Copy(input, device);
				copy.HasXY = input != null && input.Axis.Length >= 2;
				if (copy.HasXY)
				{
					copy.X = input.Axis[0];
					copy.Y = input.Axis[1];
				}
				// What was copied is read before the mark is read again.
				System.Threading.Interlocked.MemoryBarrier();
				if (helper.PassStarted == started)
					return true;
				if (++copies == PassCopyAttempts)
					return false;
			}
		}


		/// <summary>An effect type as its list shows it, in the language chosen.</summary>
		static string EffectText(ForceEffectType type)
		{
			switch (type)
			{
				case ForceEffectType.Constant: return UiLanguage.T("PadControl.EffectConstant", "Constant");
				case ForceEffectType.PeriodicSine: return UiLanguage.T("PadControl.EffectPeriodicSine", "PeriodicSine");
				case ForceEffectType.PeriodicSawtooth: return UiLanguage.T("PadControl.EffectPeriodicSawtooth", "PeriodicSawtooth");
				case ForceEffectType.Constant2: return UiLanguage.T("PadControl.EffectConstant2", "Constant2");
				case ForceEffectType.PeriodicSine2: return UiLanguage.T("PadControl.EffectPeriodicSine2", "PeriodicSine2");
				case ForceEffectType.PeriodicSawtooth2: return UiLanguage.T("PadControl.EffectPeriodicSawtooth2", "PeriodicSawtooth2");
				default: return type.ToString();
			}
		}

		/// <summary>A motor's direction as its list shows it, in the language chosen.</summary>
		static string DirectionText(ForceEffectDirection direction)
		{
			switch (direction)
			{
				case ForceEffectDirection.NoDirection: return UiLanguage.T("PadControl.DirectionNone", "NoDirection");
				case ForceEffectDirection.Positive: return UiLanguage.T("PadControl.DirectionPositive", "Positive");
				case ForceEffectDirection.Negative: return UiLanguage.T("PadControl.DirectionNegative", "Negative");
				default: return direction.ToString();
			}
		}

		/// <summary>A range on the Wheel range list as the list shows it, in the language chosen: the degrees and the cars they suit.</summary>
		/// <param name="range">The range lock to lock, or nought to leave the wheel as it is.</param>
		static string WheelRangeText(int range)
		{
			switch (range)
			{
				case RoadCarRange: return UiLanguage.T("PadControl.WheelRange900", "900° - Road and sports cars");
				case 720: return UiLanguage.T("PadControl.WheelRange720", "720° - Drift and rally cars");
				case 540: return UiLanguage.T("PadControl.WheelRange540", "540° - GT and WRC cars");
				case 360: return UiLanguage.T("PadControl.WheelRange360", "360° - Formula cars");
				case 270: return UiLanguage.T("PadControl.WheelRange270", "270° - Arcade");
				case 200: return UiLanguage.T("PadControl.WheelRange200", "200° - As powered up");
				default: return UiLanguage.T("PadControl.WheelRangeLeave", "Leave as it is (spring off)");
			}
		}

		public bool StopRecording()
		{
			RecordAllMaps.Clear();
			UiLanguage.SetText(RemapAllButton, "Text", RemapName);
			return _Imager.Recorder.StopRecording();
		}

		/// <summary>Keeps a key pressed while recording from pressing a button on this page.</summary>
		/// <remarks>
		/// The buttons answer to their underlined letters on their own, without Alt, whenever
		/// nothing else takes the key. Recording takes keys from the keyboard as a device and
		/// nothing else, so L, pressed to map it, opened Load Preset over the recording instead.
		/// R, C and A would have reset, cleared or replaced the preset the same way.
		/// </remarks>
		protected override bool ProcessMnemonic(char charCode)
		{
			if (_Imager != null && _Imager.Recorder.Recording)
				return true;
			return base.ProcessMnemonic(charCode);
		}

		void StartRecording(SettingsMapItem map = null)
		{
			// A control of Remap All is compared once the device is back as it was when Remap All began.
			SourceState rest = null;
			if (map == null)
			{
				map = RecordAllMaps.FirstOrDefault();
				if (map == null)
					return;
				RecordAllMaps.Remove(map);
				rest = RemapRest;
			}
			var cbx = (ComboBox)map.Control;
			if (_CurrentCbx != cbx)
				_CurrentCbx = cbx;
			_Imager.Recorder.StartRecording(map, rest);
			var helpText =
				SettingsConverter.ThumbDirections.Contains(map.Code) ||
				SettingsConverter.TriggerButtonCodes.Contains(map.Code)
					? UiLanguage.T("PadControl.MoveAxis", "Move Axis")
					: UiLanguage.T("PadControl.PressButton", "Press Button");
			XboxImage.SetHelpText(helpText);
			RemapAllButton.Text = RemapStopText;
		}

		private void Current_SettingChanged(object sender, SettingChangedEventArgs e)
		{
			if (e.Item == null)
				return;
			// If control is linked to another controller then return.
			if (e.Item.MapTo != MappedTo)
				return;
			// If control is not specified then return.
			if (e.Item.Control == null)
				return;
			if (e.Item.Control == ForceSpringEnableCheckBox || e.Item.Control == WheelRangeComboBox)
				KeepRangeForSpring();
			// By default send vibration if force enabled/disabled changed.
			var send = e.Item.Control == ForceEnableCheckBox;
			// If force is enabled then...
			if (ForceEnableCheckBox.Checked)
			{
				// List controls which will affect force feedback test.
				var controls = new Control[]
				{
					ForceTypeComboBox,
					ForceOverallTrackBar,
					ForceSpringEnableCheckBox,
					ForceSpringStrengthTrackBar,
					ForceSpringCentreTrackBar,
					ForceSpringPeakTrackBar,
					ForceSpringLighteningTrackBar,
					ForceSpringDampingTrackBar,
					ForceSpringSpeedTrackBar,
					ForceSwapMotorCheckBox,
					LeftMotorDirectionComboBox,
					LeftMotorPeriodTrackBar,
					LeftMotorStrengthTrackBar,
					RightMotorDirectionComboBox,
					RightMotorPeriodTrackBar,
					RightMotorStrengthTrackBar,
				};
				if (controls.Contains(e.Item.Control))
					send = true;
			}
			if (send)
				SendVibration(MappedTo, LeftMotorTestTrackBar.Value, RightMotorTestTrackBar.Value);
		}

		private void Items_ListChanged(object sender, ListChangedEventArgs e)
		{
			var pd = e.PropertyDescriptor;
			if (pd != null)
			{
				var o = SettingsManager.Options;
				// Update values only if different.
				if (e.PropertyDescriptor.Name == nameof(Options.GetXInputStates))
				{
					UpdateGetXInputStatesWithNoEvents();
				}
				else if (e.PropertyDescriptor.Name == nameof(Options.AllowAutoHotkeyScripts))
				{
					UpdateScriptColumn();
				}
			}
		}

		/// <summary>Shows the AHK name among the device's details while AutoHotkey scripts are allowed, the only time a script can use the names in it.</summary>
		void UpdateScriptColumn()
		{
			ShowDetailRows();
			UpdateDeviceDetails();
		}

		/// <summary>A column heading that shows a short word or none, over a column of icons, and still names the column.</summary>
		/// <remarks>
		/// A grid gives a screen reader the heading's text as the column's name, so a blank heading left the column, and every
		/// cell under it, without one. This heading gives the full name instead, and shows it as the heading's tooltip.
		/// </remarks>
		sealed class IconColumnHeaderCell : DataGridViewColumnHeaderCell
		{
			/// <summary>The column's name as a screen reader says it.</summary>
			public string FullName { get; set; }

			/// <summary>Gives the column this heading, keeping the text the designer gave it.</summary>
			public static void Apply(DataGridViewColumn column, string fullName)
			{
				var text = column.HeaderText;
				column.HeaderCell = new IconColumnHeaderCell { FullName = fullName };
				column.HeaderText = text;
				column.ToolTipText = fullName;
			}

			public override object Clone()
			{
				var clone = (IconColumnHeaderCell)base.Clone();
				clone.FullName = FullName;
				return clone;
			}

			protected override AccessibleObject CreateAccessibilityInstance()
			{
				return new NamedAccessibleObject(this);
			}

			sealed class NamedAccessibleObject : DataGridViewColumnHeaderCellAccessibleObject
			{
				public NamedAccessibleObject(IconColumnHeaderCell owner) : base(owner) { }

				public override string Name
				{
					get { return ((IconColumnHeaderCell)Owner).FullName; }
				}
			}
		}

		object ShowStateComboBoxLock = new object();

		public void UpdateGetXInputStatesWithNoEvents()
		{
			lock (ShowStateComboBoxLock)
			{
				// Disable events.
				ShowStateComboBox.SelectedIndexChanged -= ShowStateComboBox_SelectedIndexChanged;
				{
					ShowStateComboBox.Items.Clear();
					ShowStateComboBox.Items.Add(UiLanguage.T("PadControl.ShowStateXInput", "Show: XInput Controller State"));
					ShowStateComboBox.Items.Add(UiLanguage.T("PadControl.ShowStateCombined", "Show: Combined Calculated State"));
				}
				var o = SettingsManager.Options;
				ShowStateComboBox.SelectedIndex = o.GetXInputStates ? 0 : 1;
				// Enable events.
				ShowStateComboBox.SelectedIndexChanged += ShowStateComboBox_SelectedIndexChanged;
			}
		}

		// Must trigger only by the user input.
		private void ShowStateComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			var index = ShowStateComboBox.SelectedIndex;
			if (index < 0)
				return;
			SettingsManager.Options.GetXInputStates = index == 0;
		}

		public void InitPadData()
		{
			// The main window builds its pages before it reads the settings and chooses the game, and a change of game
			// reaches a page only once it is given its settings, so the page takes the game's switches here.
			UpdateFromCurrentGame();
			// WORKAROUND: Remove SelectionChanged event.
			MappedDevicesDataGridView.SelectionChanged -= MappedDevicesDataGridView_SelectionChanged;
			MappedDevicesDataGridView.DataSource = mappedItems;
			// WORKAROUND: Use BeginInvoke to prevent SelectionChanged firing multiple times.
			ControlsHelper.BeginInvoke(() =>
			{
				MapNameComboBox.DataSource = SettingsManager.Layouts.Items;
				MapNameComboBox.DisplayMember = nameof(x360ce.Engine.Data.Layout.Name);
				// A list selects its first row by itself only once its tab has been shown. Selected here, the
				// page holds its device's settings from the start, so whatever reads a tab nobody has opened,
				// an AI assistant among them, gets the real values rather than blank defaults.
				ControlsHelper.RestoreSelection(MappedDevicesDataGridView, nameof(UserSetting.InstanceGuid), new List<Guid>());
				MappedDevicesDataGridView.SelectionChanged += MappedDevicesDataGridView_SelectionChanged;
				MappedDevicesDataGridView_SelectionChanged(MappedDevicesDataGridView, new EventArgs());
				ShowDefaultsWithoutDevice();
				// Before the page shows, and before its controls have windows, rather than on the first update after it has appeared.
				UpdateEnabledFromDevice(GetSelectedDevice());
			});
			UserSettings_Items_ListChanged(null, null);
			SettingsManager.UserSettings.Items.ListChanged += UserSettings_Items_ListChanged;
		}

		public void InitPadControl()
		{
			var dv = new System.Data.DataView();
			var grid = MappedDevicesDataGridView;
			grid.AutoGenerateColumns = false;
			// Without a context of its own, each window made above the list would rebuild its rows and load the selection again.
			grid.BindingContext = BindingContext;
			// Show disabled images by default.
			_Imager.SetImages(false);
			// Add GamePad typed to ComboBox.
			var types = (SharpDX.XInput.DeviceSubType[])Enum.GetValues(typeof(SharpDX.XInput.DeviceSubType));
			foreach (var item in types)
				DeviceSubTypeComboBox.Items.Add(item);
			// Add force feedback typed to ComboBox.
			var effectsTypes = Enum.GetValues(typeof(ForceEffectType)).Cast<ForceEffectType>().Distinct().ToArray();
			foreach (var item in effectsTypes)
				ForceTypeComboBox.Items.Add(item);
			// Each effect and direction in words in the language chosen; the lists keep the names the settings hold.
			ForceTypeComboBox.Format += (s, e) => e.Value = EffectText((ForceEffectType)e.ListItem);
			LeftMotorDirectionComboBox.Format += (s, e) => e.Value = DirectionText((ForceEffectDirection)e.ListItem);
			RightMotorDirectionComboBox.Format += (s, e) => e.Value = DirectionText((ForceEffectDirection)e.ListItem);
			InitMotorPeriodPresets();

			var effectDirections = (ForceEffectDirection[])Enum.GetValues(typeof(ForceEffectDirection));
			foreach (var item in effectDirections)
				LeftMotorDirectionComboBox.Items.Add(item);
			foreach (var item in effectDirections)
				RightMotorDirectionComboBox.Items.Add(item);

			// Add player index to combo boxes
			var playerOptions = new List<KeyValuePair>();
			var playerTypes = (UserIndex[])Enum.GetValues(typeof(UserIndex));
			foreach (var item in playerTypes)
				playerOptions.Add(new KeyValuePair(item.ToString(), ((int)item).ToString()));
			PassThroughIndexComboBox.DataSource = new BindingSource(playerOptions, null); // Otherwise changing one changes the other
			// Where force feedback is sent when it is passed through. Nothing but the four places and
			// working it out, so it is written here rather than taken from the list of players beside
			// it - that one is built from an enum whose "any" member is 255, and this holds one digit.
			var forcePlaces = new List<KeyValuePair>();
			forcePlaces.Add(new KeyValuePair("Auto (Real)", "0"));
			for (var place = 1; place <= 4; place++)
				forcePlaces.Add(new KeyValuePair(string.Format("XInput {0}", place), place.ToString()));
			ForcePassThroughIndexComboBox.DataSource = new BindingSource(forcePlaces, null);
			ForcePassThroughIndexComboBox.DisplayMember = nameof(KeyValuePair.Key);
			ForcePassThroughIndexComboBox.ValueMember = nameof(KeyValuePair.Value);
			// The ranges a Logitech wheel takes, named by the cars each one suits. The wheel powers
			// up at 200 and stays there until told otherwise, which is what the first choice leaves.
			// The centering spring needs a range, so the first choice is for a wheel without it.
			WheelRangeComboBox.DisplayMember = nameof(KeyValuePair.Key);
			WheelRangeComboBox.ValueMember = nameof(KeyValuePair.Value);
			// Each item keeps its English, and the list words it in the language chosen.
			foreach (var range in new[] { 0, RoadCarRange, 720, 540, 360, 270, 200 })
				WheelRangeComboBox.Items.Add(new KeyValuePair(UiLanguage.InSource(() => WheelRangeText(range)), range.ToString()));
			WheelRangeComboBox.Format += (s, e) => e.Value = WheelRangeText(int.Parse(((KeyValuePair)e.ListItem).Value));
			// The cars the Car list offers, then Custom for values that match none of them.
			ForceSpringCarComboBox.Items.AddRange(SpringCars);
			ForceSpringCarComboBox.Items.Add(CustomSpringCar);
			ShowSpringCar();
			UpdateSpringChart();
			SettingsManager.LoadAndMonitor(x => x.WheelSoftLockEnabled, WheelSoftLockCheckBox);
			SettingsManager.LoadAndMonitor(x => x.WheelRgbStripEnabled, WheelRgbStripCheckBox);
			UpdateWheelTooltips();
			UpdateWheelTelemetryPluginUi();
			PassThroughIndexComboBox.DisplayMember = nameof(KeyValuePair.Key);
			PassThroughIndexComboBox.ValueMember = nameof(KeyValuePair.Value);
			CombinedIndexComboBox.DataSource = new BindingSource(playerOptions, null);  // Otherwise changing one changes the other
			CombinedIndexComboBox.DisplayMember = nameof(KeyValuePair.Key);
			CombinedIndexComboBox.ValueMember = nameof(KeyValuePair.Value);
			// Attach drop down menu with record and map choices.
			var comboBoxes = new List<ComboBox>();
			GetAllControls(GeneralTabPage, ref comboBoxes);
			// Exclude map name combobox
			comboBoxes.Remove(MapNameComboBox);
			// Attach context strip with button names to every ComboBox on general tab, and let the
			// input panel's chips land in it, by click on the box last focused or by drop.
			foreach (var cb in comboBoxes)
			{
				cb.DropDown += ComboBox_DropDown;
				cb.Enter += MappingBox_Enter;
				cb.AllowDrop = true;
				cb.DragEnter += MappingBox_DragEnter;
				cb.DragLeave += MappingBox_DragLeave;
				cb.DragDrop += MappingBox_DragDrop;
			}
		}

		/// <summary>The mapping box a clicked chip goes into: the one last focused on the General tab.</summary>
		ComboBox _ChipTargetCbx;

		/// <summary>Lights the boxes and marks that take a chip while it is in the air, and puts them back when it lands or is let go.</summary>
		void InputPanel_DraggingChanged(object sender, EventArgs<string> e)
		{
			_Imager.Dropping = e.Data;
			if (e.Data == null)
				_Imager.DropTarget = null;
			_Imager.UpdateLights();
		}

		/// <summary>
		/// Whether the mapping box or the mark on the picture at a point of the screen takes a chip: false for a box that is off
		/// or takes another kind of control (<see cref="PadControlImager.Takes"/>) and for a mark of such a mapping, null where
		/// there is neither.
		/// </summary>
		bool? MappingBoxTakesAt(Point screen, string payload)
		{
			foreach (var ii in imageInfos)
			{
				var box = ii.Control as ComboBox;
				if (box == null || !box.Visible || !box.RectangleToScreen(box.ClientRectangle).Contains(screen))
					continue;
				return box.Enabled && PadControlImager.Takes(ii.Code, payload);
			}
			return XboxImage.TakesAt(screen, payload);
		}

		/// <summary>The mapping a box on the General tab is for, or null for a box that is not a mapping's.</summary>
		MapCode? MappingOf(object box)
		{
			var ii = imageInfos.FirstOrDefault(x => x.Control == box);
			return ii == null ? (MapCode?)null : ii.Code;
		}

		void MappingBox_Enter(object sender, EventArgs e)
		{
			_ChipTargetCbx = (ComboBox)sender;
		}

		/// <summary>
		/// A chip clicked while a mapping box has focus fills that box, the way choosing the same
		/// item from its list does. While a mapping is being recorded the device itself is being
		/// listened to, so a click is ignored rather than raced against it.
		/// </summary>
		void InputPanel_ChipClicked(object sender, EventArgs<InputChip> e)
		{
			if (_Imager.Recorder.Recording)
				return;
			var target = _ChipTargetCbx;
			if (target == null || target.IsDisposed)
				return;
			SettingsManager.Current.SetComboBoxValue(target, e.Data.Payload);
		}

		/// <summary>A dragged chip over a box that takes it: the box and its mark are lit yellow while the chip is over it.</summary>
		void MappingBox_DragEnter(object sender, DragEventArgs e)
		{
			var accepted = _Imager.DragOver(MappingOf(sender), PadControlImager.DroppedText(e.Data));
			e.Effect = accepted ? DragDropEffects.Copy : DragDropEffects.None;
		}

		/// <summary>The chip leaves the box: it and its mark are blue again, as every place the chip may land is.</summary>
		void MappingBox_DragLeave(object sender, EventArgs e)
		{
			if (_Imager.DropTarget.HasValue && _Imager.DropTarget == MappingOf(sender))
				_Imager.DragOver(null, null);
		}

		void MappingBox_DragDrop(object sender, DragEventArgs e)
		{
			_Imager.Drop(MappingOf(sender), PadControlImager.DroppedText(e.Data));
		}

		/// <summary>Shows the game's switch and rows for the controller on the page.</summary>
		/// <param name="select">The device row to select; null to keep the selection the list has.</param>
		public void UpdateFromCurrentGame(Guid? select = null)
		{
			var game = SettingsManager.CurrentGame;
			var flag = AppHelper.GetMapFlag(MappedTo);
			// Update Virtual.
			var virt = game != null && ((MapToMask)game.EnableMask).HasFlag(flag);
			EnableButton.Checked = virt;
			// The theme's window colour: the designer records plain white, which a dark theme does not change.
			MappedDevicesDataGridView.BackgroundColor = SystemColors.Window;
			MappedDevicesDataGridView.DefaultCellStyle.BackColor = SystemColors.Window;
			ShowHideAndSelectGridRows(select);
			UpdateGridButtons();
			UpdateForceSource();
		}

		private void UserSettings_Items_ListChanged(object sender, ListChangedEventArgs e)
		{
			// Make sure there is no crash when function gets called from another thread.
			ControlsHelper.Invoke(() =>
			{
				ShowHideAndSelectGridRows(null);
			});
		}

		object DevicesToMapDataGridViewLock = new object();

		SortableBindingList<Engine.Data.UserSetting> mappedItems = new SortableBindingList<Engine.Data.UserSetting>();

		/// <summary>Each row's device number on its controller, which the AHK column shows.</summary>
		Dictionary<Engine.Data.UserSetting, int> _deviceNumbers = new Dictionary<Engine.Data.UserSetting, int>();

		/// <summary>True while the rows are being rebuilt.</summary>
		bool _RowsUpdating;

		/// <summary>A rebuild was asked for during a rebuild; it runs when the current one ends.</summary>
		bool _RowsUpdatePending;

		/// <summary>
		/// Brings the mapped-devices list in line with the settings, one pass at a time.
		/// </summary>
		/// <remarks>
		/// The grid selects a row while it inserts it, selecting loads that device's settings into
		/// the form, the load writes to the setting, and the settings list reports that as a change
		/// back here. Re-entered from inside the grid's own insert, this added a row twice and left
		/// the grid measuring a row it had not finished building, which closed the program. A call
		/// that arrives during a pass is remembered and applied after it, and the selection is
		/// announced once the rows are in place rather than while they move.
		/// </remarks>
		void ShowHideAndSelectGridRows(Guid? instanceGuid = null)
		{
			lock (DevicesToMapDataGridViewLock)
			{
				if (_RowsUpdating)
				{
					_RowsUpdatePending = true;
					return;
				}
				_RowsUpdating = true;
				try
				{
					do
					{
						_RowsUpdatePending = false;
						UpdateGridRows(instanceGuid);
						instanceGuid = null;
					}
					while (_RowsUpdatePending);
				}
				finally
				{
					_RowsUpdating = false;
				}
			}
		}

		void UpdateGridRows(Guid? instanceGuid)
		{
			var grid = MappedDevicesDataGridView;
			var game = SettingsManager.CurrentGame;
			var settings = SettingsManager.UserSettings.ItemsToArraySynchronized();
			// The number a script names each device by, counted as the engine counts it.
			_deviceNumbers = DInput.DeviceRouting.GetDeviceNumbers(game, settings);
			// Get rows which must be displayed on the list.
			var itemsToShow = settings
				// Filter devices by controller.
				.Where(x => x.MapTo == (int)MappedTo)
				// Filter devices by selected game (no items will be shown if game is not selected).
				.Where(x => game != null && x.FileName == game.FileName && x.FileProductName == game.FileProductName)
				.ToList();
			var itemsToRemove = mappedItems.Except(itemsToShow).ToArray();
			var itemsToInsert = itemsToShow.Except(mappedItems).ToArray();

			// If rows come or go, or a device is asked to be selected, then... The rows of a device just
			// mapped are usually in place already, put there by the settings list's own change.
			if (itemsToRemove.Length > 0 || itemsToInsert.Length > 0 || instanceGuid.HasValue)
			{
				var selection = instanceGuid.HasValue
					? new List<Guid>() { instanceGuid.Value }
					: JocysCom.ClassLibrary.Controls.ControlsHelper.GetSelection<Guid>(grid, nameof(UserSetting.InstanceGuid));
				grid.CurrentCell = null;
				// Suspend Layout.
				grid.SuspendLayout();
				// BindingContext is null until the control belongs to a form, and the manager
				// is absent when the grid is not bound.
				var cm = grid.DataSource == null ? null : BindingContext?[grid.DataSource] as CurrencyManager;
				cm?.SuspendBinding();
				try
				{
					// Do removal.
					foreach (var item in itemsToRemove)
						mappedItems.Remove(item);
					// Do adding.
					foreach (var item in itemsToInsert)
						mappedItems.Add(item);
				}
				finally
				{
					// Resume CurrencyManager and Layout. This must run even when the update
					// above failed: a grid left suspended throws on every later operation, so
					// one error would turn into a permanently broken control.
					cm?.ResumeBinding();
					grid.ResumeLayout();
				}
				// Restore selection. Losing the selected row is cosmetic, so a failure here
				// must not reach the caller. The grid reports a reentrant call when selection
				// is set while it is still settling after rows were added or removed.
				try
				{
					JocysCom.ClassLibrary.Controls.ControlsHelper.RestoreSelection(grid, nameof(UserSetting.InstanceGuid), selection);
					// A grid left without a current cell puts it on the first row without selecting that row, so the selected
					// row and the current cell stand on different rows; moving to the first row is then moving to the cell the
					// grid is on already, which selects nothing, and the pages stay those of the device before.
					var selected = grid.SelectedRows.Cast<DataGridViewRow>().FirstOrDefault();
					var column = grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
					if (selected != null && column != null && (grid.CurrentCell == null || grid.CurrentCell.RowIndex != selected.Index))
						grid.CurrentCell = selected.Cells[column.Index];
				}
				catch (InvalidOperationException)
				{
				}
				// The rows are in place, so the selection can be acted on. A list not bound yet does so once it is.
				if (grid.DataSource != null)
					AnnounceSelection();
			}
			_enableButtonUpdated = true;
			UpdateEnableButtonText();
			// Another tab's list can change without this one's rows moving.
			UpdateForceFeedbackTitle();
		}

		bool _enableButtonUpdated;

		/// <summary>Updates the Enable button's caption with the mapped device count in the active language.</summary>
		void UpdateEnableButtonText()
		{
			var visibleCount = mappedItems.Count();
			var title = string.Format(visibleCount == 1
				? UiLanguage.T("PadControl.EnableOneMappedDevice", "Enable {0} Mapped Device")
				: UiLanguage.T("PadControl.EnableMappedDevices", "Enable {0} Mapped Devices"), visibleCount);
			if (mappedItems.Count(x => x.IsEnabled) > 1)
			{
				title += UiLanguage.T("PadControl.Combine", " (Combine)");
			}
			ControlsHelper.SetText(EnableButton, title);
		}

		public void GetAllControls<T>(Control c, ref List<T> l) where T : Control
		{
			T[] boxes = c.Controls.OfType<T>().ToArray();
			Control[] bases = c.Controls.Cast<Control>().ToArray();
			l.AddRange(boxes);
			Control[] c2 = c.Controls.Cast<Control>().Except(boxes).ToArray();
			for (int i = 0; i <= c2.Length - 1; i++)
			{
				GetAllControls(c2[i], ref l);
			}
		}

		#region Control ComboBox'es

		ComboBox CurrentCbx
		{
			get { return _CurrentCbx; }
			set
			{
				// If changed then...
				if (_CurrentCbx != value)
				{
					// If current exist then remove context menu.
					if (_CurrentCbx != null)
						_CurrentCbx.ContextMenuStrip = null;
					// if new exist then add context menu.
					if (value != null)
						value.ContextMenuStrip = DiMenuStrip;
				}
				_CurrentCbx = value;
			}
		}
		ComboBox _CurrentCbx;

		/// <summary>Box the mapping menu was last opened for.</summary>
		/// <remarks>
		/// One menu serves every box on the pad, and a click on one of its items is handled after
		/// the menu has closed - so after anything else that happened in between. CurrentCbx is
		/// cleared by opening the same list a second time, by recording, and by the previous click,
		/// any of which can happen first, leaving the click with nothing to write into. Keeping the
		/// target here means the menu and the box it belongs to cannot disagree.
		/// </remarks>
		internal ComboBox MenuTargetCbx;

		void ComboBox_DropDown(object sender, EventArgs e)
		{
			var cbx = (ComboBox)sender;
			// Move default DropDown away from the screen.
			var oldLeft = cbx.Left;
			cbx.Left = -10000;
			// If same dropwon clicked then contract.
			if (CurrentCbx == cbx)
			{
				CurrentCbx = null;
			}
			else
			{
				CurrentCbx = cbx;
			}
			ControlsHelper.BeginInvoke(() =>
			{
				ComboBoxDropDown(cbx, oldLeft);
			});
		}

		void ComboBoxDropDown(ComboBox cbx, int oldLeft)
		{
			// Move default DropDown back to the screen.
			cbx.IntegralHeight = !cbx.IntegralHeight;
			cbx.IntegralHeight = !cbx.IntegralHeight;
			cbx.Left = oldLeft;
			var menu = cbx.ContextMenuStrip;
			if (menu != null)
			{
				if (cbx == DPadComboBox)
					EnableDPadMenu(true);
				else
					ShowAdjustFor(cbx);
				MenuTargetCbx = cbx;
				menu.Show(cbx, new Point(0, cbx.Height), ToolStripDropDownDirection.Default);
			}
			if (cbx.Items.Count > 0)
				cbx.SelectedIndex = 0;
		}

		/// <summary>Offers the [Adjust] items in the mapping menu only where they can do something for the box.</summary>
		/// <remarks>
		/// [Invert] shows while the box holds a control that has another way round: a button, an axis and a slider each
		/// have one, a D-Pad, a formula and an empty box do not. [Round Dead Zone] shows on a stick's X and Y boxes.
		/// </remarks>
		/// <param name="cbx">The box the menu is about to open for.</param>
		public void ShowAdjustFor(ComboBox cbx)
		{
			var invertible = cbx != null && SettingsConverter.InvertTextValue(cbx.Text) != null;
			var stick = cbx != null && StickOf(cbx) != null;
			foreach (var adjust in DiMenuStrip.Items.OfType<ToolStripMenuItem>().Where(x => x.Text == cAdjust))
			{
				foreach (ToolStripItem item in adjust.DropDownItems)
				{
					if (item.Text == cInvert)
						item.Visible = invertible;
					else if (item.Text == cRoundDeadZone)
						item.Visible = stick;
				}
			}
		}

		#endregion

		#region Images

		public PadControlImager _Imager;

		internal ImageInfos imageInfos
		{
			get
			{
				if (_imageInfos == null)
				{
					_imageInfos = new ImageInfos();
					// Triggers and shoulders.
					_imageInfos.Add(MapCode.LeftTrigger, LeftTriggerLabel, LeftTriggerComboBox);
					_imageInfos.Add(MapCode.RightTrigger, RightTriggerLabel, RightTriggerComboBox);
					_imageInfos.Add(MapCode.LeftShoulder, LeftShoulderLabel, LeftShoulderComboBox, GamepadButtonFlags.LeftShoulder);
					_imageInfos.Add(MapCode.RightShoulder, RightShoulderLabel, RightShoulderComboBox, GamepadButtonFlags.RightShoulder);
					// Face and menu buttons.
					_imageInfos.Add(MapCode.ButtonY, ButtonYLabel, ButtonYComboBox, GamepadButtonFlags.Y);
					_imageInfos.Add(MapCode.ButtonX, ButtonXLabel, ButtonXComboBox, GamepadButtonFlags.X);
					_imageInfos.Add(MapCode.ButtonB, ButtonBLabel, ButtonBComboBox, GamepadButtonFlags.B);
					_imageInfos.Add(MapCode.ButtonA, ButtonALabel, ButtonAComboBox, GamepadButtonFlags.A);
					_imageInfos.Add(MapCode.ButtonGuide, ButtonGuideLabel, ButtonGuideComboBox, GamepadButtonFlags.Guide);
					_imageInfos.Add(MapCode.ButtonBack, ButtonBackLabel, ButtonBackComboBox, GamepadButtonFlags.Back);
					_imageInfos.Add(MapCode.ButtonStart, ButtonStartLabel, ButtonStartComboBox, GamepadButtonFlags.Start);
					// D-Pad
					_imageInfos.Add(MapCode.DPadUp, DPadUpLabel, DPadUpComboBox, GamepadButtonFlags.DPadUp);
					_imageInfos.Add(MapCode.DPadLeft, DPadLeftLabel, DPadLeftComboBox, GamepadButtonFlags.DPadLeft);
					_imageInfos.Add(MapCode.DPadRight, DPadRightLabel, DPadRightComboBox, GamepadButtonFlags.DPadRight);
					_imageInfos.Add(MapCode.DPadDown, DPadDownLabel, DPadDownComboBox, GamepadButtonFlags.DPadDown);
					// D-Pad (Extra Map)
					_imageInfos.Add(MapCode.DPad, DPadLabel, DPadComboBox);
					// Left Thumb.
					_imageInfos.Add(MapCode.LeftThumbButton, LeftThumbButtonLabel, LeftThumbButtonComboBox, GamepadButtonFlags.LeftThumb);
					_imageInfos.Add(MapCode.LeftThumbAxisX, LeftThumbAxisXLabel, LeftThumbAxisXComboBox);
					_imageInfos.Add(MapCode.LeftThumbAxisY, LeftThumbAxisYLabel, LeftThumbAxisYComboBox);
					// Left Thumb (Extra Map).
					_imageInfos.Add(MapCode.LeftThumbUp, LeftThumbUpLabel, LeftThumbUpComboBox);
					_imageInfos.Add(MapCode.LeftThumbLeft, LeftThumbLeftLabel, LeftThumbLeftComboBox);
					_imageInfos.Add(MapCode.LeftThumbRight, LeftThumbRightLabel, LeftThumbRightComboBox);
					_imageInfos.Add(MapCode.LeftThumbDown, LeftThumbDownLabel, LeftThumbDownComboBox);
					// Right Thumb.
					_imageInfos.Add(MapCode.RightThumbButton, RightThumbButtonLabel, RightThumbButtonComboBox, GamepadButtonFlags.RightThumb);
					_imageInfos.Add(MapCode.RightThumbAxisX, RightThumbAxisXLabel, RightThumbAxisXComboBox);
					_imageInfos.Add(MapCode.RightThumbAxisY, RightThumbAxisYLabel, RightThumbAxisYComboBox);
					// Right Thumb (Extra Map).
					_imageInfos.Add(MapCode.RightThumbUp, RightThumbUpLabel, RightThumbUpComboBox);
					_imageInfos.Add(MapCode.RightThumbLeft, RightThumbLeftLabel, RightThumbLeftComboBox);
					_imageInfos.Add(MapCode.RightThumbRight, RightThumbRightLabel, RightThumbRightComboBox);
					_imageInfos.Add(MapCode.RightThumbDown, RightThumbDownLabel, RightThumbDownComboBox);
				}
				return _imageInfos;
			}
		}
		ImageInfos _imageInfos;

		/// <summary>
		/// Puts a small green number under each control's name on the General page: the emulated controller's value for that
		/// part, the value the controller picture is drawn from, as x360ce 5 shows it.
		/// </summary>
		/// <remarks>
		/// One is made for each name in <see cref="imageInfos"/>, under it in the name's panel, which holds the pair in one cell
		/// of the General page's table, in the middle of its box's row. No second list is kept in step with that one. Each is
		/// named after its part, as LeftTriggerValueLabel, which is how the interface catalog and the AI door find it.
		/// <para>
		/// A number is drawn at the edge its name is drawn at, the edge next to the name's box (the right one on the right of
		/// the page), so the two line up there.
		/// </para>
		/// <para>
		/// The number lies under its name in the z-order, its line <see cref="ValueOverlap"/> up into the name's: the empty
		/// top of the number's line lies under the name's last rows, so its digits stand <see cref="ValueGap"/> clear rows under
		/// the name's letters. The panel is as tall as the box (<see cref="FitPair(Label, Label, int, int)"/>).
		/// </para>
		/// <para>
		/// The numbers are made before Windows Forms scales the page from the size it is made at to the screen's, and fitted
		/// to their fonts once it has been (<see cref="FitValueLabels"/>).
		/// </para>
		/// </remarks>
		void AddValueLabels()
		{
			foreach (var ii in imageInfos)
			{
				var name = (Label)ii.Label;
				var value = new Label
				{
					Name = ii.Code + "ValueLabel",
					AutoSize = false,
					TextAlign = name.TextAlign,
					UseMnemonic = false,
					// Measured as it is drawn, with GDI, as the program draws all its text.
					UseCompatibleTextRendering = false,
					Text = "0",
				};
				ii.ValueLabel = value;
				// Added after its name, so the name is drawn over the number where the two meet.
				name.Parent.Controls.Add(value);
			}
		}

		/// <summary>
		/// Sizes each name and its number to their fonts, and again whenever the name's text or font changes, and colours the
		/// numbers in the theme's colour, in each theme.
		/// </summary>
		void FitValueLabels()
		{
			// Laid out once, as the page is shown: a panel that grows would lay out the table it is in, for every number.
			GeneralTableLayoutPanel.SuspendLayout();
			foreach (var ii in imageInfos)
			{
				var name = (Label)ii.Label;
				name.Parent.SuspendLayout();
				name.AutoSize = false;
				SetValueFont(ii);
				name.TextChanged += (sender, e) => FitPair(ii);
				name.FontChanged += (sender, e) => SetValueFont(ii);
				// The theme gives the box its height after the page is made, and again with a new font.
				ii.Control.SizeChanged += (sender, e) => FitPair(ii);
				name.Parent.ResumeLayout(true);
			}
			GeneralTableLayoutPanel.ResumeLayout(false);
			SetValueColors();
			// The theme draws the names, numbers and captions once the page is on a themed window, which is before Windows makes it.
			HandleCreated += (sender, e) =>
			{
				FitPairs();
				ShareAdvancedCaptions();
			};
			ShareAdvancedCaptions();
			EventHandler themeChanged = (sender, e) =>
			{
				ShowDetailColors();
				// The theme recolours the page's controls after it announces the change, so the numbers are coloured once it is done.
				if (IsHandleCreated)
					BeginInvoke(new Action(SetValueColors));
				else
					SetValueColors();
			};
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged += themeChanged;
			Disposed += (sender, e) => JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged -= themeChanged;
		}

		/// <summary>
		/// The Advanced page's groups share one caption column, as the AI page's sections do, so every box on the page starts
		/// at one place.
		/// </summary>
		void ShareAdvancedCaptions()
		{
			var tables = new[] { DeviceTableLayoutPanel, CombineTableLayoutPanel };
			foreach (var table in tables)
				table.SuspendLayout();
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ShareLabelWidth(tables.SelectMany(table => table.Controls.OfType<Label>()
				.Where(label => table.GetColumn(label) == 0 && table.GetColumnSpan(label) == 1)));
			foreach (var table in tables)
				table.ResumeLayout();
		}

		/// <summary>Sizes every name, its number and their panel again, as their labels are drawn now.</summary>
		void FitPairs()
		{
			GeneralTableLayoutPanel.SuspendLayout();
			foreach (var ii in imageInfos)
				FitPair(ii);
			GeneralTableLayoutPanel.ResumeLayout(true);
		}

		/// <summary>Sizes a number from its name's font: four fifths of it, the size the Input column's readings use.</summary>
		static void SetValueFont(ImageInfo ii)
		{
			var font = ii.Label.Font;
			ii.ValueLabel.Font = new Font(font.FontFamily, font.Size * 0.8f, font.Style, font.Unit);
			FitPair(ii);
		}

		/// <summary>How tall a label is: one line of its font.</summary>
		/// <remarks>
		/// A label left to size itself is about a third taller than its line, room under the text that holds nothing. A name
		/// and its number at that height would be taller than a row of boxes, and would push the rows apart.
		/// </remarks>
		static int LineHeight(Label label)
		{
			return TextRenderer.MeasureText(" ", label.Font, Size.Empty, TextFormatFlags.NoPadding).Height;
		}

		/// <summary>The clear rows between a name's baseline and the digits of the number under it, at the screen's scale.</summary>
		static int ValueGap
		{
			get { return GapAt(ControlsHelper.DpiScale); }
		}

		/// <summary>
		/// The clear rows between a name's baseline and the digits of the number under it at a scale: the owner's 4 px at
		/// 100 %, so 5 at 125 %, 6 at 150 %, 7 at 175 % and 8 at 200 %.
		/// </summary>
		internal static int GapAt(float scale)
		{
			return (int)Math.Round(4 * scale, MidpointRounding.AwayFromZero);
		}

		/// <summary>
		/// The rows at the top of a number's line that lie under its name: as many as leave <paramref name="gap"/> clear rows
		/// from the name's baseline to the digits, counted from where each font draws its ink, and never a row the digits are
		/// drawn on, in a font that leaves fewer empty above them. Less than none puts room between the two.
		/// </summary>
		static int ValueOverlap(Label name, Font valueFont, int gap)
		{
			var baseline = InkRows(name.Font, BaselineCharacters)[1];
			var digitsTop = InkRows(valueFont, ValueCharacters)[0];
			return Math.Min(name.Height - 1 - baseline + digitsTop - gap, digitsTop);
		}

		/// <summary>Every character a number draws.</summary>
		const string ValueCharacters = "-0123456789";

		/// <summary>A capital, which stands on a name's baseline and draws nothing under it.</summary>
		const string BaselineCharacters = "H";

		/// <summary>What <see cref="InkRows"/> found, by font and text. The names share one font and the numbers another.</summary>
		static readonly Dictionary<Tuple<Font, string>, int[]> _InkRows = new Dictionary<Tuple<Font, string>, int[]>();

		/// <summary>The first and last rows of its line a text draws ink on, drawn as a label draws it, with GDI.</summary>
		static int[] InkRows(Font font, string text)
		{
			var key = Tuple.Create(font, text);
			int[] rows;
			if (_InkRows.TryGetValue(key, out rows))
				return rows;
			var size = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding);
			rows = new[] { size.Height, -1 };
			using (var bitmap = new Bitmap(size.Width, size.Height))
			{
				using (var g = Graphics.FromImage(bitmap))
				{
					g.Clear(Color.White);
					TextRenderer.DrawText(g, text, font, Point.Empty, Color.Black, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
				}
				var white = Color.White.ToArgb();
				for (var y = 0; y < size.Height; y++)
					for (var x = 0; x < size.Width; x++)
						if (bitmap.GetPixel(x, y).ToArgb() != white)
						{
							rows[0] = Math.Min(rows[0], y);
							rows[1] = y;
							break;
						}
			}
			_InkRows[key] = rows;
			return rows;
		}

		/// <summary>The widest number a part shows: a stick's axis at its lowest.</summary>
		const string WidestValue = "-32768";

		/// <summary>
		/// Sizes a name and its number one line of their fonts tall and as wide as the name's text or the widest number,
		/// whichever is wider, and their panel as tall as the name's box, so the row is as tall as a row of boxes.
		/// </summary>
		/// <remarks>
		/// The numbers change ten times a second on four controller pages. One that sized itself to each value would lay the
		/// page out each time its width changed; at one width, a new value is only drawn. A label that does not size itself
		/// keeps its size as its text changes, so a new value lays out nothing.
		/// </remarks>
		static void FitPair(ImageInfo ii)
		{
			FitPair((Label)ii.Label, ii.ValueLabel, ValueGap, ii.Control.Height);
		}

		/// <summary>
		/// Sizes a name, the number under it and their panel, with <paramref name="gap"/> clear rows from the name's baseline
		/// to the digits.
		/// </summary>
		/// <remarks>
		/// The two lines stand in the middle of the panel, the number's <see cref="ValueOverlap"/> up into the name's. Their
		/// lines are taller than their ink: the name's empty top rows and the number's empty bottom rows may reach past the
		/// panel's edges, where nothing is drawn, so the pair is no taller than the box it names. A pair whose ink is taller
		/// than the box makes the panel as tall as its ink.
		/// </remarks>
		/// <param name="height">The height of the name's box, which the panel takes; 0 for a panel as tall as the two lines.</param>
		internal static void FitPair(Label name, Label value, int gap, int height)
		{
			var width = Math.Max(JocysCom.ClassLibrary.Controls.Themes.FormsTheme.GetLabelWidth(name),
				JocysCom.ClassLibrary.Controls.Themes.FormsTheme.GetLabelWidth(value, WidestValue));
			// Placed here, so neither is docked.
			name.Dock = DockStyle.None;
			value.Dock = DockStyle.None;
			name.Size = new Size(width, LineHeight(name));
			value.Size = new Size(width, LineHeight(value));
			// Where the number's line starts, from the top of the name's.
			var below = name.Height - ValueOverlap(name, value.Font, gap);
			var lines = below + value.Height;
			var panel = lines;
			var top = 0;
			if (height > 0)
			{
				var inkTop = Math.Max(0, InkRows(name.Font, name.Text.Length > 0 ? name.Text : BaselineCharacters)[0]);
				var inkBottom = below + InkRows(value.Font, ValueCharacters)[1];
				panel = Math.Max(height, inkBottom - inkTop + 1);
				// In the middle, and never so high that the name's letters are cut, or so low that the digits are.
				top = Math.Min(Math.Max((panel - lines) / 2, -inkTop), panel - 1 - inkBottom);
			}
			name.Location = new Point(0, top);
			value.Location = new Point(0, top + below);
			var size = new Size(width, panel);
			if (name.Parent.Size != size)
				name.Parent.Size = size;
		}

		/// <summary>The numbers are DirectInput's green, which the other readings are drawn in.</summary>
		void SetValueColors()
		{
			foreach (var ii in imageInfos)
				ii.ShowValueColor(true);
		}

		#endregion

		#region Settings Map

		public MapTo MappedTo;

		/// <summary>The page's boxes as the settings know them, which follow the page to the controller it shows.</summary>
		readonly List<SettingsMapItem> _MapItems = new List<SettingsMapItem>();

		/// <summary>The device list as the Mappings section knows it, which follows the page as well; null on a page without one.</summary>
		internal SettingsMapItem GridMap;

		/// <summary>
		/// Link control with INI key. Value/Text of control will be automatically tracked and INI file updated.
		/// </summary>
		public void UpdateSettingsMap()
		{
			// FakeAPI
			AddMap(() => SettingName.ProductName, DirectInputPanel.DeviceProductNameTextBox);
			AddMap(() => SettingName.ProductGuid, DirectInputPanel.DeviceProductGuidTextBox);
			AddMap(() => SettingName.InstanceGuid, DirectInputPanel.DeviceInstanceGuidTextBox);
			AddMap(() => SettingName.GamePadType, DeviceSubTypeComboBox);
			AddMap(() => SettingName.PassThrough, PassThroughCheckBox);
			AddMap(() => SettingName.ForcePassThrough, ForcePassThroughCheckBox);
			AddMap(() => SettingName.ForcePassThroughIndex, ForcePassThroughIndexComboBox);
			AddMap(() => SettingName.PassThroughIndex, PassThroughIndexComboBox);
			// Mapping
			// Left Trigger
			AddMap(() => SettingName.LeftTrigger, LeftTriggerComboBox, MapCode.LeftTrigger);
			AddMap(() => SettingName.LeftTriggerDeadZone, LeftTriggerUserControl.DeadZoneTrackBar);
			AddMap(() => SettingName.LeftTriggerAntiDeadZone, LeftTriggerUserControl.AntiDeadZoneNumericUpDown);
			AddMap(() => SettingName.LeftTriggerLinear, LeftTriggerUserControl.SensitivityNumericUpDown);
			// Right Trigger
			AddMap(() => SettingName.RightTrigger, RightTriggerComboBox, MapCode.RightTrigger);
			AddMap(() => SettingName.RightTriggerDeadZone, RightTriggerUserControl.DeadZoneTrackBar);
			AddMap(() => SettingName.RightTriggerAntiDeadZone, RightTriggerUserControl.AntiDeadZoneNumericUpDown);
			AddMap(() => SettingName.RightTriggerLinear, RightTriggerUserControl.SensitivityNumericUpDown);
			// Combining
			AddMap(() => SettingName.Combined, CombinedCheckBox);
			AddMap(() => SettingName.CombinedIndex, CombinedIndexComboBox);
			// D-Pad
			AddMap(() => SettingName.DPad, DPadComboBox, MapCode.DPad);
			AddMap(() => SettingName.DPadUp, DPadUpComboBox, MapCode.DPadUp);
			AddMap(() => SettingName.DPadDown, DPadDownComboBox, MapCode.DPadDown);
			AddMap(() => SettingName.DPadLeft, DPadLeftComboBox, MapCode.DPadLeft);
			AddMap(() => SettingName.DPadRight, DPadRightComboBox, MapCode.DPadRight);
			// Axis To Button
			AddMap(() => SettingName.ButtonADeadZone, AxisToButtonADeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.ButtonBDeadZone, AxisToButtonBDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.ButtonXDeadZone, AxisToButtonXDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.ButtonYDeadZone, AxisToButtonYDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.ButtonStartDeadZone, AxisToButtonStartDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.ButtonBackDeadZone, AxisToButtonBackDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.LeftShoulderDeadZone, AxisToLeftShoulderDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.LeftThumbButtonDeadZone, AxisToLeftThumbButtonDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.RightShoulderDeadZone, AxisToRightShoulderDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.RightThumbButtonDeadZone, AxisToRightThumbButtonDeadZonePanel.DeadZoneNumericUpDown);
			// Axis To D-Pad (separate directions).
			AddMap(() => SettingName.DPadDownDeadZone, AxisToDPadDownDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.DPadLeftDeadZone, AxisToDPadLeftDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.DPadRightDeadZone, AxisToDPadRightDeadZonePanel.DeadZoneNumericUpDown);
			AddMap(() => SettingName.DPadUpDeadZone, AxisToDPadUpDeadZonePanel.DeadZoneNumericUpDown);
			// Axis To D-Pad.
			AddMap(() => SettingName.AxisToDPadEnabled, AxisToDPadEnabledCheckBox);
			AddMap(() => SettingName.AxisToDPadDeadZone, AxisToDPadDeadZoneTrackBar);
			AddMap(() => SettingName.AxisToDPadOffset, AxisToDPadOffsetTrackBar);
			// Buttons
			AddMap(() => SettingName.ButtonGuide, ButtonGuideComboBox, MapCode.ButtonGuide);
			AddMap(() => SettingName.ButtonBack, ButtonBackComboBox, MapCode.ButtonBack);
			AddMap(() => SettingName.ButtonStart, ButtonStartComboBox, MapCode.ButtonStart);
			AddMap(() => SettingName.ButtonA, ButtonAComboBox, MapCode.ButtonA);
			AddMap(() => SettingName.ButtonB, ButtonBComboBox, MapCode.ButtonB);
			AddMap(() => SettingName.ButtonX, ButtonXComboBox, MapCode.ButtonX);
			AddMap(() => SettingName.ButtonY, ButtonYComboBox, MapCode.ButtonY);
			// Shoulders.
			AddMap(() => SettingName.LeftShoulder, LeftShoulderComboBox, MapCode.LeftShoulder);
			AddMap(() => SettingName.RightShoulder, RightShoulderComboBox, MapCode.RightShoulder);
			// Left Thumb
			AddMap(() => SettingName.LeftThumbAxisX, LeftThumbAxisXComboBox, MapCode.LeftThumbAxisX);
			AddMap(() => SettingName.LeftThumbAxisY, LeftThumbAxisYComboBox, MapCode.LeftThumbAxisY);
			AddMap(() => SettingName.LeftThumbRight, LeftThumbRightComboBox, MapCode.LeftThumbRight);
			AddMap(() => SettingName.LeftThumbLeft, LeftThumbLeftComboBox, MapCode.LeftThumbLeft);
			AddMap(() => SettingName.LeftThumbUp, LeftThumbUpComboBox, MapCode.LeftThumbUp);
			AddMap(() => SettingName.LeftThumbDown, LeftThumbDownComboBox, MapCode.LeftThumbDown);
			AddMap(() => SettingName.LeftThumbButton, LeftThumbButtonComboBox, MapCode.LeftThumbButton);
			AddMap(() => SettingName.LeftThumbDeadZoneX, LeftThumbXUserControl.DeadZoneTrackBar);
			AddMap(() => SettingName.LeftThumbDeadZoneY, LeftThumbYUserControl.DeadZoneTrackBar);
			AddMap(() => SettingName.LeftThumbAntiDeadZoneX, LeftThumbXUserControl.AntiDeadZoneNumericUpDown);
			AddMap(() => SettingName.LeftThumbAntiDeadZoneY, LeftThumbYUserControl.AntiDeadZoneNumericUpDown);
			AddMap(() => SettingName.LeftThumbLinearX, LeftThumbXUserControl.SensitivityNumericUpDown);
			AddMap(() => SettingName.LeftThumbLinearY, LeftThumbYUserControl.SensitivityNumericUpDown);
			// Right Thumb
			AddMap(() => SettingName.RightThumbAxisX, RightThumbAxisXComboBox, MapCode.RightThumbAxisX);
			AddMap(() => SettingName.RightThumbAxisY, RightThumbAxisYComboBox, MapCode.RightThumbAxisY);
			AddMap(() => SettingName.RightThumbRight, RightThumbRightComboBox, MapCode.RightThumbRight);
			AddMap(() => SettingName.RightThumbLeft, RightThumbLeftComboBox, MapCode.RightThumbLeft);
			AddMap(() => SettingName.RightThumbUp, RightThumbUpComboBox, MapCode.RightThumbUp);
			AddMap(() => SettingName.RightThumbDown, RightThumbDownComboBox, MapCode.RightThumbDown);
			AddMap(() => SettingName.RightThumbButton, RightThumbButtonComboBox, MapCode.RightThumbButton);
			AddMap(() => SettingName.RightThumbDeadZoneX, RightThumbXUserControl.DeadZoneTrackBar);
			AddMap(() => SettingName.RightThumbDeadZoneY, RightThumbYUserControl.DeadZoneTrackBar);
			AddMap(() => SettingName.RightThumbAntiDeadZoneX, RightThumbXUserControl.AntiDeadZoneNumericUpDown);
			AddMap(() => SettingName.RightThumbAntiDeadZoneY, RightThumbYUserControl.AntiDeadZoneNumericUpDown);
			AddMap(() => SettingName.RightThumbLinearX, RightThumbXUserControl.SensitivityNumericUpDown);
			AddMap(() => SettingName.RightThumbLinearY, RightThumbYUserControl.SensitivityNumericUpDown);
			// Force Feedback
			AddMap(() => SettingName.ForceEnable, ForceEnableCheckBox);
			AddMap(() => SettingName.ForceType, ForceTypeComboBox);
			AddMap(() => SettingName.ForceSwapMotor, ForceSwapMotorCheckBox);
			AddMap(() => SettingName.ForceOverall, ForceOverallTrackBar);
			AddMap(() => SettingName.ForceSpringEnable, ForceSpringEnableCheckBox);
			AddMap(() => SettingName.ForceSpringStrength, ForceSpringStrengthTrackBar);
			AddMap(() => SettingName.ForceSpringCentre, ForceSpringCentreTrackBar);
			AddMap(() => SettingName.ForceSpringPeak, ForceSpringPeakTrackBar);
			AddMap(() => SettingName.ForceSpringLightening, ForceSpringLighteningTrackBar);
			AddMap(() => SettingName.ForceSpringDamping, ForceSpringDampingTrackBar);
			AddMap(() => SettingName.ForceSpringSpeed, ForceSpringSpeedTrackBar);
			AddMap(() => SettingName.WheelRange, WheelRangeComboBox);
			// Mouse to stick.
			AddMap(() => SettingName.MouseLeftThumbStyle, LeftMouseStickPanel.StyleComboBox);
			AddMap(() => SettingName.MouseLeftThumbSensitivityX, LeftMouseStickPanel.SensitivityXTrackBar);
			AddMap(() => SettingName.MouseLeftThumbSensitivityY, LeftMouseStickPanel.SensitivityYTrackBar);
			AddMap(() => SettingName.MouseLeftThumbSmoothing, LeftMouseStickPanel.SmoothingTrackBar);
			AddMap(() => SettingName.MouseLeftThumbReturn, LeftMouseStickPanel.ReturnTrackBar);
			AddMap(() => SettingName.MouseLeftThumbActive, LeftMouseStickPanel.ActiveComboBox);
			AddMap(() => SettingName.MouseLeftThumbButton, LeftMouseStickPanel.ButtonComboBox);
			AddMap(() => SettingName.MouseRightThumbStyle, RightMouseStickPanel.StyleComboBox);
			AddMap(() => SettingName.MouseRightThumbSensitivityX, RightMouseStickPanel.SensitivityXTrackBar);
			AddMap(() => SettingName.MouseRightThumbSensitivityY, RightMouseStickPanel.SensitivityYTrackBar);
			AddMap(() => SettingName.MouseRightThumbSmoothing, RightMouseStickPanel.SmoothingTrackBar);
			AddMap(() => SettingName.MouseRightThumbReturn, RightMouseStickPanel.ReturnTrackBar);
			AddMap(() => SettingName.MouseRightThumbActive, RightMouseStickPanel.ActiveComboBox);
			AddMap(() => SettingName.MouseRightThumbButton, RightMouseStickPanel.ButtonComboBox);
			AddMap(() => SettingName.LeftMotorDirection, LeftMotorDirectionComboBox);
			AddMap(() => SettingName.LeftMotorStrength, LeftMotorStrengthTrackBar);
			AddMap(() => SettingName.LeftMotorPeriod, LeftMotorPeriodTrackBar);
			AddMap(() => SettingName.RightMotorDirection, RightMotorDirectionComboBox);
			AddMap(() => SettingName.RightMotorStrength, RightMotorStrengthTrackBar);
			AddMap(() => SettingName.RightMotorPeriod, RightMotorPeriodTrackBar);
		}

		void AddMap<T>(Expression<Func<T>> setting, Control control, MapCode code = default)
		{
			var section = string.Format(@"PAD{0}", (int)MappedTo);
			var item = SettingsManager.AddMap(section, setting, control, MappedTo, code);
			item.Code = code;
			_MapItems.Add(item);
			// A box that names a control can hold an expression instead, so it gets the switch that
			// turns one into the other. Every mapping box carries a code and nothing else does, so
			// this needs no list of its own to fall out of step.
			if (control is ComboBox && code != default(MapCode))
				MapExpressionToggle.AttachTo((ComboBox)control);
		}

		#endregion

		#region Shared page

		/// <summary>What one controller's tab showed on the page, kept while the page shows another controller.</summary>
		class PadView
		{
			/// <summary>The page's selected tab, by name.</summary>
			public string Page;
			/// <summary>The Direct Input page's selected tab, by name.</summary>
			public string DetailsPage;
			/// <summary>The selected device row, by device instance; null when none was.</summary>
			public Guid? Row;
			/// <summary>How far the page was scrolled.</summary>
			public Point Scroll;
			/// <summary>The Test sliders, 0 to 100.</summary>
			public int LeftMotor;
			public int RightMotor;
		}

		readonly Dictionary<MapTo, PadView> _Views = new Dictionary<MapTo, PadView>();

		PadView ViewOf(MapTo mapTo)
		{
			PadView view;
			if (!_Views.TryGetValue(mapTo, out view))
				_Views[mapTo] = view = new PadView();
			return view;
		}

		void SaveView()
		{
			var view = ViewOf(MappedTo);
			view.Page = PadTabControl.SelectedTab?.Name;
			view.DetailsPage = DirectInputPanel.DeviceDetailsTabControl.SelectedTab?.Name;
			view.Row = GetSelectedSetting()?.InstanceGuid;
			view.Scroll = new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y);
			view.LeftMotor = LeftMotorTestTrackBar.Value;
			view.RightMotor = RightMotorTestTrackBar.Value;
		}

		/// <summary>Selects a tab by name, or the first tab for a controller whose tab has not been shown, as a page of its own opened.</summary>
		static void SelectPage(TabControl tabs, string name)
		{
			var pages = tabs.TabPages.Cast<TabPage>().ToArray();
			var page = string.IsNullOrEmpty(name) ? pages.FirstOrDefault() : pages.FirstOrDefault(x => x.Name == name);
			if (page != null && tabs.SelectedTab != page)
				tabs.SelectedTab = page;
		}

		/// <summary>Shows another controller on the page, as that controller's own tab would show it.</summary>
		/// <remarks>
		/// One page serves the four Controller tabs, which made and kept about 3,000 windows when each had its own. The
		/// boxes keep their place in the settings and move to the controller shown: while they move and take its values,
		/// settings events are held, so the values shown for one controller are never saved as another's. Each controller's
		/// tab keeps what it showed: the page and the Direct Input page selected, the device row, the scroll position and the
		/// Test sliders, whose motors run on while another controller is shown. A mapping being recorded stops, as it does on
		/// Escape: its boxes are about to show another controller.
		/// </remarks>
		internal void SwitchTo(MapTo mapTo)
		{
			if (mapTo == MappedTo)
				return;
			var watch = System.Diagnostics.Stopwatch.StartNew();
			SaveView();
			StopRecording();
			var view = ViewOf(mapTo);
			SettingsManager.Current.SuspendEvents();
			try
			{
				MappedTo = mapTo;
				Name = string.Format("ControlPad{0}", (int)mapTo);
				var section = string.Format(@"PAD{0}", (int)mapTo);
				foreach (var item in _MapItems)
				{
					item.MapTo = mapTo;
					item.IniSection = section;
				}
				if (GridMap != null)
				{
					var key = string.Format(@"PAD{0}", (int)mapTo);
					GridMap.MapTo = mapTo;
					GridMap.PropertyName = key;
					GridMap.IniKey = key;
				}
				XboxImage.InitializeImages(imageInfos, _Imager, mapTo);
				// What the page knew of the controller shown before.
				_Announced = false;
				_AnnouncedSetting = null;
				_InstanceGuid = Guid.Empty;
				oldState = default(State);
				oldConnected = false;
				_Imager.SetImages(false);
				newState = default(State);
				newConnected = false;
				ClearReadings();
				springNoteShown = false;
				springNoteHid = null;
				forceSourceRouting = null;
				forceSourceSetting = null;
				forceSourceDevice = null;
				var row = view.Row ?? MappedItemsFor(mapTo).Select(x => (Guid?)x.InstanceGuid).FirstOrDefault();
				UpdateFromCurrentGame(row);
				ShowDefaultsWithoutDevice();
				UpdateEnabledFromDevice(GetSelectedDevice());
				UpdateWheelChart(true);
			}
			finally
			{
				SettingsManager.Current.ResumeEvents();
			}
			SelectPage(PadTabControl, view.Page);
			// Selected already, the SDL page is drawn here for the controller now shown.
			UpdateSdlPage();
			SelectPage(DirectInputPanel.DeviceDetailsTabControl, view.DetailsPage);
			LeftMotorTestTrackBar.Value = view.LeftMotor;
			RightMotorTestTrackBar.Value = view.RightMotor;
			AutoScrollPosition = view.Scroll;
			if (Global.DHelper?.PassCount > 0)
				Global_UpdateControlFromStates(this, EventArgs.Empty);
			Program.StartupTrace.Mark(string.Format("pad: controller {0} shown in {1} ms", (int)mapTo, watch.ElapsedMilliseconds));
		}

		/// <summary>Shows the defaults while the controller on the page has no device, rather than the values the page held before.</summary>
		/// <remarks>
		/// Called when the page first takes its settings and each time it shows another controller, so a controller with no
		/// device shows the same values however it came to be shown: at start, after another controller's tab was opened, or
		/// after the AI door read every Controller tab, which puts the page on each in turn.
		/// </remarks>
		void ShowDefaultsWithoutDevice()
		{
			if (GetSelectedSetting() == null)
				SettingsManager.Current.SyncFormFromPadSetting(MappedTo, new PadSetting());
		}

		/// <summary>
		/// Shows no reading, as a controller's tab of its own showed none before its controller's first state: the General
		/// page's boxes and marks unlit, the numbers under the names and each axis row's DInput and XInput at 0, the controller picture at
		/// rest, each axis chart drawn from its settings alone, no reading on the Axis to D-Pad chart and no button pressed
		/// on the Buttons page.
		/// </summary>
		/// <remarks>
		/// The next state update shows the controller's own readings only while it is connected and has a device, so a
		/// controller with no device would otherwise go on showing those of the controller shown before.
		/// </remarks>
		void ClearReadings()
		{
			var rest = default(State);
			foreach (var ii in imageInfos)
			{
				_Imager.DrawState(ii, default(State).Gamepad);
				ii.ShowValue(rest.Gamepad);
			}
			_Imager.UpdateLights();
			foreach (var chart in _AxisCharts)
			{
				chart.SetExpression(null);
				chart.SetTuningEnabled(true);
				chart.DrawPoint(0, 0, false, false);
			}
			AxisToDPadChart.ClearReading();
			foreach (var button in AxisToButtonTableLayoutPanel.Controls.OfType<AxisToButtonUserControl>())
				button.Refresh(rest);
		}

		/// <summary>The rows a controller's tab lists for the game chosen.</summary>
		static IEnumerable<UserSetting> MappedItemsFor(MapTo mapTo)
		{
			var game = SettingsManager.CurrentGame;
			return SettingsManager.UserSettings.ItemsToArraySynchronized()
				.Where(x => x.MapTo == (int)mapTo && game != null && x.FileName == game.FileName && x.FileProductName == game.FileProductName);
		}

		#endregion

		//XINPUT_GAMEPAD GamePad;
		Guid _InstanceGuid;

		private void UpdatePassThroughRelatedControls()
		{
			// Each pass-through says where it goes for itself, so each box turns its own destination on. Full pass-through
			// belongs to x360ce 3 and is greyed out with its page, so it leaves this version's force pass-through alone.
			PassThroughIndexComboBox.Enabled = PassThroughCheckBox.Checked;
			ForcePassThroughIndexComboBox.Enabled = ForcePassThroughCheckBox.Checked;
		}

		/// <summary>
		/// Get selected Setting. If device is not selected then return null.
		/// </summary>
		public UserSetting GetSelectedSetting()
		{
			var grid = MappedDevicesDataGridView;
			var row = grid.SelectedRows.Cast<DataGridViewRow>().FirstOrDefault();
			if (row == null)
				return null;
			return (UserSetting)row.DataBoundItem;
		}

		/// <summary>
		/// Get selected device. If device is not connected then return null.
		/// </summary>
		public UserDevice GetSelectedDevice()
		{
			var setting = GetSelectedSetting();
			if (setting == null)
				return null;
			return SettingsManager.GetDevice(setting.InstanceGuid);
		}

		/// <summary>
		/// Get PadSetting from currently selected device.
		/// </summary>
		public PadSetting GetSelectedPadSetting()
		{
			var setting = GetSelectedSetting();
			if (setting == null)
				return new PadSetting();
			return SettingsManager.GetPadSetting(setting.PadSettingChecksum);
		}

		/// <summary>
		/// Get PadSetting from currently selected device.
		/// </summary>
		public PadSetting CloneCurrentPadSetting()
		{
			// Get settings related to PAD.
			var maps = SettingsManager.Current.GetPageMaps(MappedTo);
			PropertyInfo[] properties;
			if (!SettingsManager.ValidatePropertyNames(maps, out properties))
				return null;
			var ps = new PadSetting();
			foreach (var p in properties)
			{
				var map = maps[p.Name];
				// Get setting value from the form.
				var v = SettingsManager.Current.GetPresetValue(map);
				// Set value onto padSetting.
				p.SetValue(ps, v ?? "", null);
			}
			return SettingsManager.Current.KeepWhatWasNotChanged(MappedTo, ps);
		}

		object updateFromDirectInputLock = new object();

		#region Update Controls

		void UpdateDirectInputTabPage(UserDevice diDevice)
		{
			ControlsHelper.SetText(DirectInputTabPage, DirectInputTabTitle(diDevice));
		}

		/// <summary>The Direct Input tab's title: the source the device is read through, its instance, and whether it is offline or online with no state yet.</summary>
		/// <remarks>A Raw Input device has no DirectInput device; its state is the one the engine reads it into.</remarks>
		public static string DirectInputTabTitle(UserDevice diDevice)
		{
			if (diDevice == null)
				return UiLanguage.T("PadControl.NoDirectInputDevice", "Direct Input - Offline");
			var source = diDevice.IsDirectInput
				? UiLanguage.T("PadControl.DirectInput", "Direct Input") : AppHelper.GetInputSourceName(diDevice);
			var hasState = diDevice.IsDirectInput ? diDevice.Device != null : diDevice.SourceState != null;
			var format = !diDevice.IsOnline
				? UiLanguage.T("PadControl.InputOffline", "{0} - {1} - Offline")
				: hasState ? UiLanguage.T("PadControl.InputActive", "{0} - {1}") : UiLanguage.T("PadControl.InputOnline", "{0} - {1} - Online");
			return string.Format(format, source, diDevice.InstanceId);
		}

		#endregion

		// Old XInput state.
		State oldState;
		bool oldConnected;
		// Current XInput state.
		State newState;
		internal bool newConnected;


		// Check left thumbStick
		public float FloatToByte(float v)
		{
			// -1 to 1 int16.MinValue int16.MaxValue.
			return (Byte)Math.Round((double)v * (double)Byte.MaxValue);
		}

		string cRecord = "[Record]";
		string cAdjust = "[Adjust]";
		string cInvert = "[Invert]";
		string cRecentre = "[Recentre]";
		string cRoundDeadZone = "[Round Dead Zone]";
		string cTurbo = "[Turbo]";
		string cEmpty = "<empty>";
		string cPOVs = "POVs";

		// Function is recreated as soon as new DirectInput Device is available.
		public void ResetDiMenuStrip(UserDevice ud)
		{
			DiMenuStrip.Items.Clear();
			ToolStripMenuItem mi;
			mi = new ToolStripMenuItem(cEmpty);
			mi.ForeColor = SystemColors.GrayText;
			mi.Click += new EventHandler(DiMenuStrip_Click);
			DiMenuStrip.Items.Add(mi);
			// Return if direct input device is not available.
			if (ud == null)
				return;
			// Add [Record] button.
			mi = new ToolStripMenuItem(cRecord);
			mi.Click += new EventHandler(DiMenuStrip_Click);
			DiMenuStrip.Items.Add(mi);
			ControlsHelper.SetImage(mi, Properties.Resources.bullet_ball_glass_red_32x32);
			// Add [Adjust], which holds the changes made to what the box already reads.
			var adjust = new ToolStripMenuItem(cAdjust);
			DiMenuStrip.Items.Add(adjust);
			// [Invert] reads the box's control the other way round.
			mi = new ToolStripMenuItem(cInvert);
			mi.Click += new EventHandler(DiMenuStrip_Click);
			adjust.DropDownItems.Add(mi);
			// [Recentre] makes where the box's axis rests now read as its middle.
			mi = new ToolStripMenuItem(cRecentre);
			mi.ToolTipText = UiLanguage.T("PadControl.RecentreHint", "Leave the stick at rest, then pick this: where it rests now reads as the middle.");
			mi.Click += new EventHandler(DiMenuStrip_Click);
			adjust.DropDownItems.Add(mi);
			// [Round Dead Zone] gives the stick one dead zone for both of its axes, a circle round its middle.
			mi = new ToolStripMenuItem(cRoundDeadZone);
			mi.ToolTipText = UiLanguage.T("PadControl.RoundDeadZoneHint", "On a stick’s X or Y box: the stick reads nothing inside a circle round its middle, in every direction.");
			mi.Click += new EventHandler(DiMenuStrip_Click);
			adjust.DropDownItems.Add(mi);
			// [Turbo] makes the box's button press ten times a second while it is held.
			mi = new ToolStripMenuItem(cTurbo);
			mi.ToolTipText = UiLanguage.T("PadControl.TurboHint", "On a box mapped to a button: while the button is held, it presses ten times a second.");
			mi.Click += new EventHandler(DiMenuStrip_Click);
			adjust.DropDownItems.Add(mi);
			// Do not add menu items for keyboard, because user interface will become too sluggish.
			// Recording feature is preferred way to map keyboard button.
			if (!ud.IsKeyboard)
			{
				// Add Buttons.
				mi = new ToolStripMenuItem(UiLanguage.T("PadControl.MappingMenuButtons", "Buttons"));
				DiMenuStrip.Items.Add(mi);
				CreateItems(mi, UiLanguage.T("PadControl.MappingMenuInverted", "Inverted"), "IButton {0}", "-{0}", ud.CapButtonCount);
				CreateItems(mi, "Button {0}", "{0}", ud.CapButtonCount);
				if (ud.DiAxeMask > 0)
				{
					// Add Axes.
					mi = new ToolStripMenuItem(UiLanguage.T("PadControl.MappingMenuAxes", "Axes"));
					DiMenuStrip.Items.Add(mi);
					CreateItems(mi, UiLanguage.T("PadControl.MappingMenuInverted", "Inverted"), "IAxis {0}", "a-{0}", SourceState.MaxAxis, ud.DiAxeMask);
					CreateItems(mi, UiLanguage.T("PadControl.MappingMenuInvertedHalf", "Inverted Half"), "IHAxis {0}", "x-{0}", SourceState.MaxAxis, ud.DiAxeMask);
					CreateItems(mi, UiLanguage.T("PadControl.MappingMenuHalf", "Half"), "HAxis {0}", "x{0}", SourceState.MaxAxis, ud.DiAxeMask);
					CreateItems(mi, "Axis {0}", "a{0}", SourceState.MaxAxis, ud.DiAxeMask);
				}
				if (ud.DiSliderMask > 0)
				{
					// Add Sliders.            
					mi = new ToolStripMenuItem(UiLanguage.T("PadControl.MappingMenuSliders", "Sliders"));
					DiMenuStrip.Items.Add(mi);
					// 2 x Sliders, 2 x AccelerationSliders, 2 x state.ForceSliders, 2 x VelocitySliders
					CreateItems(mi, UiLanguage.T("PadControl.MappingMenuInverted", "Inverted"), "ISlider {0}", "s-{0}", SourceState.MaxSliders, ud.DiSliderMask);
					CreateItems(mi, UiLanguage.T("PadControl.MappingMenuInvertedHalf", "Inverted Half"), "IHSlider {0}", "h-{0}", SourceState.MaxSliders, ud.DiSliderMask);
					CreateItems(mi, UiLanguage.T("PadControl.MappingMenuHalf", "Half"), "HSlider {0}", "h{0}", SourceState.MaxSliders, ud.DiSliderMask);
					CreateItems(mi, "Slider {0}", "s{0}", SourceState.MaxSliders, ud.DiSliderMask);
				}
				// Add D-Pads.
				if (ud.CapPovCount > 0)
				{
					mi = new ToolStripMenuItem(cPOVs);
					DiMenuStrip.Items.Add(mi);
					// Add D-Pad Top, Right, Bottom, Left button.
					var dPadNames = Enum.GetNames(typeof(DPadEnum));
					for (int p = 0; p < ud.CapPovCount; p++)
					{
						var dPadItem = CreateItem("POV {0}", "{1}{0}", p + 1, SettingName.SType.POV);
						mi.DropDownItems.Add(dPadItem);
						for (int d = 0; d < dPadNames.Length; d++)
						{
							var dPadButtonIndex = p * 4 + d + 1;
							var dPadButtonItem = CreateItem("POV {0} {1}", "{2}{3}", p + 1, dPadNames[d], SettingName.SType.POVButton, dPadButtonIndex);
							dPadItem.DropDownItems.Add(dPadButtonItem);
						}
					}
				}
			}
		}

		void CreateItems(ToolStripMenuItem parent, string subMenu, string text, string tag, int count, int? mask = null)
		{
			var smi = new ToolStripMenuItem(subMenu);
			parent.DropDownItems.Add(smi);
			CreateItems(smi, text, tag, count, mask);
		}

		/// <summary>The most items one list of the mapping menu shows before they are grouped by tens.</summary>
		public const int MaxMenuItems = 20;

		/// <summary>
		/// Create menu items. More than <see cref="MaxMenuItems"/> are grouped by tens: "Button x" holds Buttons 1 to 9,
		/// "Button 1x" Buttons 10 to 19, and so on, so a device with 128 buttons does not fill the screen.
		/// </summary>
		/// <param name="mask">Mask contains information if item is present.</param>
		void CreateItems(ToolStripMenuItem parent, string text, string tag, int count, int? mask = null)
		{
			var items = new List<KeyValuePair<int, ToolStripMenuItem>>();
			for (int i = 0; i < count; i++)
			{
				// If mask specified and item is not present then...
				if (mask.HasValue && i < 32 && (((int)Math.Pow(2, i) & mask) == 0))
					continue;
				items.Add(new KeyValuePair<int, ToolStripMenuItem>(i + 1, CreateItem(text, tag, i + 1)));
			}
			if (items.Count <= MaxMenuItems)
			{
				foreach (var item in items)
					parent.DropDownItems.Add(item.Value);
				return;
			}
			foreach (var tens in items.GroupBy(x => x.Key / 10))
			{
				var group = new ToolStripMenuItem(string.Format(text, (tens.Key == 0 ? "" : tens.Key.ToString()) + "x"));
				group.DropDownItems.AddRange(tens.Select(x => (ToolStripItem)x.Value).ToArray());
				parent.DropDownItems.Add(group);
			}
		}

		ToolStripMenuItem CreateItem(string text, string tag, params object[] args)
		{
			var item = new ToolStripMenuItem(string.Format(text, args));
			item.Tag = string.Format(tag, args);
			item.DisplayStyle = ToolStripItemDisplayStyle.Text;
			item.Padding = new Padding(0);
			item.Margin = new Padding(0);
			item.Click += new EventHandler(DiMenuStrip_Click);
			return item;
		}


		void DiMenuStrip_Closed(object sender, ToolStripDropDownClosedEventArgs e)
		{
			EnableDPadMenu(false);
		}

		void DiMenuStrip_Click(object sender, EventArgs e)
		{
			ToolStripMenuItem item = (ToolStripMenuItem)sender;
			// The box this menu was opened for. Nothing else can be asked: by now the menu has
			// closed and CurrentCbx may already have been cleared.
			var cbx = MenuTargetCbx;
			if (cbx == null || cbx.IsDisposed)
				return;
			// A POV's own item, clicked on the way to one of its directions. Only the D-Pad box takes a whole POV; anywhere
			// else the click only opens the directions.
			Regex rx = new Regex("^(POV [0-9]+)$");
			if (rx.IsMatch(item.Text))
			{
				if (cbx == DPadComboBox)
				{
					SettingsManager.Current.SetComboBoxValue(cbx, item.Text);
					CurrentCbx = null;
					//DiMenuStrip.Close();
				}
			}
			else
			{
				if (item.Text == cRecord)
				{
					// Swapping the device rebuilds the map while the menu is open, so the row this
					// box belongs to can be gone by the time [Record] is picked.
					var map = SettingsManager.Current.SettingsMap.FirstOrDefault(x => x.Control == cbx);
					if (map != null)
						StartRecording(map);
				}
				else if (item.Text == cInvert)
				{
					// The same control, read the other way round.
					var inverted = SettingsConverter.InvertTextValue(cbx.Text);
					if (inverted != null)
						SettingsManager.Current.SetComboBoxValue(cbx, inverted);
					CurrentCbx = null;
				}
				else if (item.Text == cRecentre)
				{
					var recentred = RecentredText(cbx.Text, GetSelectedDevice()?.SourceState?.Axis);
					if (recentred != null)
						SettingsManager.Current.SetComboBoxValue(cbx, recentred);
					MainForm.Current.StatusTimerLabel.Text = recentred == null
						? UiLanguage.T("PadControl.RecentreNeedsAxis", "[Recentre] works on a box mapped to an axis of a connected device.")
						: string.Format(UiLanguage.T("PadControl.Recentred", "Recentred: where the stick rests now reads as the middle ({0})."), recentred);
					CurrentCbx = null;
				}
				else if (item.Text == cRoundDeadZone)
				{
					var stick = StickOf(cbx);
					var percent = stick == null ? 0 : stick.Item3.DeadZoneTrackBar.Value;
					var size = percent > 0 ? percent / 100.0 : DefaultRoundDeadZone;
					var texts = stick == null ? null : RoundDeadZoneTexts(stick.Item1.Text, stick.Item2.Text, size);
					if (texts != null)
					{
						SettingsManager.Current.SetComboBoxValue(stick.Item1, texts[0]);
						SettingsManager.Current.SetComboBoxValue(stick.Item2, texts[1]);
					}
					MainForm.Current.StatusTimerLabel.Text = texts == null
						? UiLanguage.T("PadControl.RoundDeadZoneNeedsAxes", "[Round Dead Zone] works on a stick’s X or Y box, with both boxes mapped to axes.")
						: string.Format(UiLanguage.T("PadControl.RoundDeadZoneSet", "Round dead zone: the stick reads nothing within {0:0} % of its middle, in every direction."), size * 100);
					CurrentCbx = null;
				}
				else if (item.Text == cTurbo)
				{
					var turbo = TurboText(cbx.Text);
					if (turbo != null)
						SettingsManager.Current.SetComboBoxValue(cbx, turbo);
					MainForm.Current.StatusTimerLabel.Text = turbo == null
						? UiLanguage.T("PadControl.TurboNeedsButton", "[Turbo] works on a box mapped to a button, such as Button 1.")
						: string.Format(UiLanguage.T("PadControl.TurboSet", "Turbo: while the button is held, it presses ten times a second ({0})."), turbo);
					CurrentCbx = null;
				}
				else if (item.Text == cEmpty)
				{
					SettingsManager.Current.SetComboBoxValue(cbx, string.Empty);
					CurrentCbx = null;
				}
				else
				{
					SettingsManager.Current.SetComboBoxValue(cbx, item.Text);
					CurrentCbx = null;
				}
			}
		}

		/// <summary>The mapping that reads a stick's axis from where it rests now, or null when the box maps no axis.</summary>
		/// <remarks>
		/// A formula subtracts the resting reading, in the units formulas use for a stick: -1 to 1 with the middle at
		/// nought. An axis read the other way round is turned round in the formula as well.
		/// </remarks>
		/// <param name="text">The box's mapping: "Axis N", "IAxis N", or a formula "=aN" or "=-aN" with or without an offset.</param>
		/// <param name="axes">The device's axes as they read now, 0 to 65535.</param>
		public static string RecentredText(string text, int[] axes)
		{
			if (string.IsNullOrEmpty(text) || axes == null)
				return null;
			var m = Regex.Match(text.Trim(), @"^(?:(?<inv>I?)Axis (?<n>\d+)|=(?<inv>-?)a(?<n>\d+)\s*(?:[+-]\s*[0-9.]+)?)$");
			if (!m.Success)
				return null;
			var index = int.Parse(m.Groups["n"].Value);
			if (index < 1 || index > axes.Length)
				return null;
			var inverted = m.Groups["inv"].Value.Length > 0;
			var rest = MapExpressionUnits.Centred(axes[index - 1]) * (inverted ? -1 : 1);
			var offset = Math.Round(rest, 3);
			if (offset == 0)
				return (inverted ? "IAxis " : "Axis ") + index;
			return "=" + (inverted ? "-a" : "a") + index + (offset > 0 ? "-" : "+")
				+ Math.Abs(offset).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
		}

		/// <summary>The mapping that presses a box's button ten times a second while it is held, or null when the box maps no button.</summary>
		/// <remarks>The formula Help gives for turbo, <see cref="MapExpressionHelp.TurboFormula"/>. A button read the other way round
		/// presses while it is released, so its turbo runs while it is released.</remarks>
		/// <param name="text">The box's mapping: "Button N" or "IButton N".</param>
		public static string TurboText(string text)
		{
			if (string.IsNullOrEmpty(text))
				return null;
			var m = Regex.Match(text.Trim(), @"^(?<inv>I?)Button (?<n>\d+)$");
			if (!m.Success)
				return null;
			var button = "b" + m.Groups["n"].Value;
			return string.Format(MapExpressionHelp.TurboFormula, m.Groups["inv"].Value.Length > 0 ? "(1-" + button + ")" : button);
		}

		/// <summary>The round dead zone's size, as a part of the stick's travel, while the stick's own Dead Zone slider is at nought.</summary>
		public const double DefaultRoundDeadZone = 0.2;

		/// <summary>The stick a box belongs to: its X box, its Y box and its X axis settings, or null for a box of no stick axis.</summary>
		Tuple<ComboBox, ComboBox, AxisMapUserControl> StickOf(ComboBox cbx)
		{
			if (cbx == LeftThumbAxisXComboBox || cbx == LeftThumbAxisYComboBox)
				return Tuple.Create(LeftThumbAxisXComboBox, LeftThumbAxisYComboBox, LeftThumbXUserControl);
			if (cbx == RightThumbAxisXComboBox || cbx == RightThumbAxisYComboBox)
				return Tuple.Create(RightThumbAxisXComboBox, RightThumbAxisYComboBox, RightThumbXUserControl);
			return null;
		}

		/// <summary>The axis a stick box reads, signed as a formula writes it ("a1", "-a2"), or null when the box reads something else.</summary>
		/// <remarks>Takes the box's axis back out of a round dead zone already there, so picking it again changes only its size.</remarks>
		static string StickAxisOf(string text)
		{
			if (string.IsNullOrEmpty(text))
				return null;
			var m = Regex.Match(text.Trim(),
				@"^(?:(?<inv>I?)Axis (?<n>\d+)|=(?<inv>-?)a(?<n>\d+)(?:\*\(1-[0-9.]+/max\(sqrt\(a\d+\^2\+a\d+\^2\),[0-9.]+\)\)/[0-9.]+)?)$");
			if (!m.Success)
				return null;
			return (m.Groups["inv"].Value.Length > 0 ? "-a" : "a") + m.Groups["n"].Value;
		}

		/// <summary>
		/// The mappings that give a stick one round dead zone for both axes, X first then Y, or null when either box maps no axis.
		/// </summary>
		/// <remarks>The formula Help gives, <see cref="MapExpressionHelp.RoundDeadZoneFormula"/>, keeping each box's axis and its way round.</remarks>
		/// <param name="xText">The stick's X box: "Axis N", "IAxis N", "=aN", "=-aN" or a round dead zone made here.</param>
		/// <param name="yText">The stick's Y box, read the same way.</param>
		/// <param name="size">The dead zone's radius, as a part of the stick's travel, more than 0 and less than 1.</param>
		public static string[] RoundDeadZoneTexts(string xText, string yText, double size)
		{
			var x = StickAxisOf(xText);
			var y = StickAxisOf(yText);
			if (x == null || y == null || size <= 0 || size >= 1)
				return null;
			var culture = System.Globalization.CultureInfo.InvariantCulture;
			var r = Math.Round(size, 2).ToString("0.##", culture);
			var rest = Math.Round(1 - size, 2).ToString("0.##", culture);
			var xn = x.TrimStart('-').Substring(1);
			var yn = y.TrimStart('-').Substring(1);
			return new[]
			{
				string.Format(MapExpressionHelp.RoundDeadZoneFormula, x, xn, yn, r, rest),
				string.Format(MapExpressionHelp.RoundDeadZoneFormula, y, xn, yn, r, rest),
			};
		}

		public void EnableDPadMenu(bool enable)
		{
			foreach (ToolStripMenuItem item in DiMenuStrip.Items)
			{
				if (!item.Text.StartsWith(cRecord)
					&& !item.Text.StartsWith(cEmpty)
					&& !item.Text.StartsWith(cPOVs))
				{
					item.Visible = !enable;
				}
				if (item.Text.StartsWith(cPOVs))
				{
					if (item.HasDropDownItems)
					{
						foreach (ToolStripMenuItem l1 in item.DropDownItems)
						{
							foreach (ToolStripMenuItem l2 in l1.DropDownItems)
								l2.Visible = !enable;
						}
					}
				}
			}
		}

		/// <summary>
		/// Shows each slider's value in the read-only box beside it, in the unit the box shows. A click on the box lets the
		/// person type the value in that unit, and Enter moves the slider.
		/// </summary>
		void AttachSliderValues()
		{
			SliderValueBox.Attach(AxisToDPadDeadZoneTrackBar, AxisToDPadDeadZoneTextBox, "{0} %");
			SliderValueBox.Attach(AxisToDPadOffsetTrackBar, AxisToDPadOffsetTextBox, "{0} %");
			SliderValueBox.Attach(ForceOverallTrackBar, ForceOverallTextBox, "{0} %");
			SliderValueBox.Attach(ForceSpringStrengthTrackBar, ForceSpringStrengthTextBox, "{0} %");
			SliderValueBox.Attach(ForceSpringCentreTrackBar, ForceSpringCentreTextBox, "{0}° ");
			SliderValueBox.Attach(ForceSpringPeakTrackBar, ForceSpringPeakTextBox, "{0}° ", zeroText: "Stop ");
			SliderValueBox.Attach(ForceSpringLighteningTrackBar, ForceSpringLighteningTextBox, "{0} %");
			SliderValueBox.Attach(ForceSpringDampingTrackBar, ForceSpringDampingTextBox, "{0} %");
			SliderValueBox.Attach(ForceSpringSpeedTrackBar, ForceSpringSpeedTextBox, "{0} km/h ");
			SliderValueBox.Attach(ForceSpringFrictionTrackBar, ForceSpringFrictionTextBox, "{0} %");
			SliderValueBox.Attach(LeftMotorStrengthTrackBar, LeftMotorStrengthTextBox, "{0} %");
			SliderValueBox.Attach(RightMotorStrengthTrackBar, RightMotorStrengthTextBox, "{0} %");
			SliderValueBox.Attach(LeftMotorTestTrackBar, LeftMotorTestTextBox, "{0} %");
			SliderValueBox.Attach(RightMotorTestTrackBar, RightMotorTestTextBox, "{0} %");
			SliderValueBox.Attach(LeftMotorPeriodTrackBar, LeftMotorPeriodTextBox, "{0}", PeriodMsPerStep);
			SliderValueBox.Attach(RightMotorPeriodTrackBar, RightMotorPeriodTextBox, "{0}", PeriodMsPerStep);
		}

		void ForceSpringStrengthTrackBar_ValueChanged(object sender, EventArgs e)
		{
			UpdateSpringChart();
		}

		/// <summary>Shows the car the values of the centering spring's curve match, and the curve.</summary>
		void ForceSpringCurveTrackBar_ValueChanged(object sender, EventArgs e)
		{
			ShowSpringCar();
			UpdateSpringChart();
		}

		void WheelRangeComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			UpdateSpringChart();
		}

		/// <summary>Sends the range to the wheel again when the person chooses it, also the range the list already names.</summary>
		/// <remarks>Another program can set the wheel to another range, and the list, naming the one chosen, would not change.</remarks>
		void WheelRangeComboBox_SelectionChangeCommitted(object sender, EventArgs e)
		{
			var ud = GetSelectedDevice();
			var driven = ud == null ? null : DInput.DeviceRouting.Current.ForceDevice(ud);
			var state = driven == null ? null : driven.FFState;
			if (state != null)
				state.SendRangeAgain();
		}

		/// <summary>Picks the cars' range when the centering spring is ticked with the range left as it is.</summary>
		/// <remarks>
		/// The spring's degrees are counted against the range, and no wheel says what range it turns, so the spring needs
		/// one chosen: a wheel that takes it is sent it, and any other is counted against it. Left as it is, a Logitech
		/// wheel turns the 200 degrees it powers up at, and a spring counted against 900 swung it at its centre.
		/// </remarks>
		void KeepRangeForSpring()
		{
			if (!ForceSpringEnableCheckBox.Checked || SelectedWheelRange() != 0)
				return;
			for (var r = 0; r < WheelRangeComboBox.Items.Count; r++)
			{
				var item = WheelRangeComboBox.Items[r] as KeyValuePair;
				if (item != null && item.Value == RoadCarRange.ToString())
					WheelRangeComboBox.SelectedIndex = r;
			}
		}

		/// <summary>Keeps the friction with the wheel.</summary>
		/// <remarks>
		/// Kept with the device whose motors the engine drives, a Raw Input device's DirectInput twin, so it holds for
		/// every car and every tab the wheel is on.
		/// </remarks>
		void ForceSpringFrictionTrackBar_ValueChanged(object sender, EventArgs e)
		{
			if (_showingFriction)
				return;
			var ud = GetSelectedDevice();
			var driven = ud == null ? null : DInput.DeviceRouting.Current.ForceDevice(ud);
			if (driven != null)
				driven.SetForceSpringFriction(ForceSpringFrictionTrackBar.Value);
		}

		/// <summary>Guards the friction slider against writing back the wheel's value while it shows it.</summary>
		bool _showingFriction;

		#region Wheel tab: cars and chart

		/// <summary>A car on the Car list: the values it puts on the centering spring's curve, the wheel range its kind of car turns, and what they are based on.</summary>
		/// <remarks>Neither Strength nor Friction is among them: Friction is the wheel's, which Auto measures, and Strength is left as it is.</remarks>
		public class SpringCar
		{
			public SpringCar(Func<string> name, int centre, int peak, int lightening, int damping, int speed, int range)
			{
				_name = name;
				Centre = centre;
				Peak = peak;
				Lightening = lightening;
				Damping = damping;
				Speed = speed;
				Range = range;
			}

			readonly Func<string> _name;

			/// <summary>The kind of car, its speed, and what its values are based on, in the language chosen.</summary>
			public string Name { get { return _name(); } }
			public readonly int Centre;
			public readonly int Peak;
			public readonly int Lightening;
			public readonly int Damping;
			public readonly int Speed;
			/// <summary>The wheel range, lock to lock, of the entry on the Wheel range list whose name is this kind of car.</summary>
			public readonly int Range;

			public override string ToString()
			{
				return Name;
			}
		}

		/// <summary>The cars on the Car list, in its order.</summary>
		/// <remarks>
		/// No standard sets how a steering wheel must feel, so each car names what it is based on. The family car at
		/// 100 km/h is worked out from measurements taken in the ISO 13674-1 weave test; in town and parking are the same
		/// car read at a lower speed; the sports car and the van are estimates within the range measured on many cars in
		/// the same test. The first is the settings' defaults. Each is a road car, so each turns the range the Wheel range
		/// list names for road and sports cars.
		/// </remarks>
		public static readonly SpringCar[] SpringCars =
		{
			new SpringCar(() => UiLanguage.T("PadControl.SpringCarFamily", "Family car, 100 km/h (ISO 13674-1 weave test, measured)"), 12, 60, 40, 5, 100, RoadCarRange),
			new SpringCar(() => UiLanguage.T("PadControl.SpringCarFamilyInTown", "Family car in town, 40 km/h (same car, slower)"), 12, 60, 40, 5, 40, RoadCarRange),
			new SpringCar(() => UiLanguage.T("PadControl.SpringCarParking", "Parking (same car, 10 km/h)"), 12, 60, 40, 0, 10, RoadCarRange),
			new SpringCar(() => UiLanguage.T("PadControl.SpringCarSports", "Sports car, 100 km/h (estimate, firm end of the ISO 13674-1 range)"), 8, 40, 30, 5, 100, RoadCarRange),
			new SpringCar(() => UiLanguage.T("PadControl.SpringCarHeavyVan", "Heavy van, 80 km/h (estimate, slow end of the ISO 13674-1 range)"), 30, 120, 50, 10, 80, RoadCarRange),
		};

		/// <summary>The range of "900° - Road and sports cars" on the Wheel range list.</summary>
		public const int RoadCarRange = 900;

		/// <summary>What the Car list shows when the values match no car.</summary>
		public const string CustomSpringCar = "Custom";

		/// <summary>The place on <see cref="SpringCars"/> of the car with these values, or -1 when none has them.</summary>
		/// <remarks>The wheel range is not compared: settings left empty keep the range as it is, and are still the family car.</remarks>
		public static int SpringCarIndex(int centre, int peak, int lightening, int damping, int speed)
		{
			for (var i = 0; i < SpringCars.Length; i++)
			{
				var car = SpringCars[i];
				if (car.Centre == centre && car.Peak == peak && car.Lightening == lightening && car.Damping == damping && car.Speed == speed)
					return i;
			}
			return -1;
		}

		/// <summary>Guards the Car list and the sliders against answering each other in a loop.</summary>
		bool _settingSpringCar;

		/// <summary>Shows on the Car list the car the sliders' values match, or Custom.</summary>
		void ShowSpringCar()
		{
			if (_settingSpringCar || ForceSpringCarComboBox.Items.Count == 0)
				return;
			_settingSpringCar = true;
			try
			{
				var i = SpringCarIndex(ForceSpringCentreTrackBar.Value, ForceSpringPeakTrackBar.Value, ForceSpringLighteningTrackBar.Value,
					ForceSpringDampingTrackBar.Value, ForceSpringSpeedTrackBar.Value);
				ForceSpringCarComboBox.SelectedIndex = i >= 0 ? i : SpringCars.Length;
			}
			finally
			{
				_settingSpringCar = false;
			}
		}

		/// <summary>A chosen car sets Centre, Peak, Lightening, Damping, Speed and the wheel range, which save as any other move does. Custom changes nothing.</summary>
		void ForceSpringCarComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			if (_settingSpringCar)
				return;
			var i = ForceSpringCarComboBox.SelectedIndex;
			if (i < 0 || i >= SpringCars.Length)
			{
				// The list goes back to the car the values still match, once the choice is over.
				BeginInvoke((Action)ShowSpringCar);
				return;
			}
			var car = SpringCars[i];
			_settingSpringCar = true;
			try
			{
				ForceSpringCentreTrackBar.Value = car.Centre;
				ForceSpringPeakTrackBar.Value = car.Peak;
				ForceSpringLighteningTrackBar.Value = car.Lightening;
				ForceSpringDampingTrackBar.Value = car.Damping;
				ForceSpringSpeedTrackBar.Value = car.Speed;
				for (var r = 0; r < WheelRangeComboBox.Items.Count; r++)
				{
					var item = WheelRangeComboBox.Items[r] as KeyValuePair;
					if (item != null && item.Value == car.Range.ToString())
						WheelRangeComboBox.SelectedIndex = r;
				}
			}
			finally
			{
				_settingSpringCar = false;
			}
		}

		/// <summary>The steering range chosen on the Wheel range list, or nought when it leaves the wheel as it is.</summary>
		int SelectedWheelRange()
		{
			var item = WheelRangeComboBox.SelectedItem as KeyValuePair;
			int range;
			return item != null && int.TryParse(item.Value, out range) ? range : 0;
		}

		/// <summary>Gives the chart the curve the page's settings make, counted against the range the engine counts it against on the tab's wheel. The chart draws it again only when it changed.</summary>
		void UpdateSpringChart()
		{
			var ud = GetSelectedDevice();
			var driven = ud == null ? null : DInput.DeviceRouting.Current.ForceDevice(ud);
			WheelChartUserControl.SetCurve(ForceSpringStrengthTrackBar.Value, ForceSpringCentreTrackBar.Value, ForceSpringPeakTrackBar.Value,
				ForceSpringLighteningTrackBar.Value, ForceFeedbackState.SpringRange(SelectedWheelRange(), driven), ForceSpringSpeedTrackBar.Value);
		}

		/// <summary>Puts the wheel's angle, the live speed and the friction Auto measured on the chart, while the Wheel tab is shown.</summary>
		/// <remarks>
		/// Read from the device whose motors the engine drives, a Raw Input device's DirectInput twin, as the engine reads
		/// it for the spring: the axis the spring's motor turns, or the first axis before force feedback has found it.
		/// </remarks>
		/// <param name="hidden">True to put them there while the tab is not shown too, as when the page shows another controller.</param>
		void UpdateWheelChart(bool hidden = false)
		{
			var onWheel = PadTabControl.SelectedTab == WheelTabPage;
			var onTelemetry = WheelTelemetryTabPage != null && PadTabControl.SelectedTab == WheelTelemetryTabPage;
			if ((onWheel || onTelemetry) && Global.DHelper != null)
				Global.DHelper.MarkWheelTelemetryMonitored();
			if (onTelemetry)
			{
				UpdateWheelTelemetryPluginUi();
				RefreshWheelTelemetryPluginStatus();
			}
			if (!hidden && !onWheel)
				return;
			// The wheel the range is counted for can change with the selection or arrive after the page was drawn.
			UpdateSpringChart();
			var ud = GetSelectedDevice();
			var driven = ud == null ? null : DInput.DeviceRouting.Current.ForceDevice(ud);
			// The friction is the wheel's, so the slider shows the wheel's, and the default greyed without one.
			ControlsHelper.SetEnabled(ForceSpringFrictionTrackBar, driven != null);
			var friction = driven == null ? UserDevice.DefaultForceSpringFriction : Math.Min(100, driven.GetForceSpringFriction());
			if (ForceSpringFrictionTrackBar.Value != friction)
			{
				_showingFriction = true;
				ForceSpringFrictionTrackBar.Value = friction;
				_showingFriction = false;
			}
			int? position = null;
			var state = driven == null ? null : driven.SourceState;
			// Only a wheel that is read, on an axis it has, has an angle: one offline, one whose reads fail, as while a game holds
			// it, or one without the axis reads nought, which the chart would show as the left stop, -450 degrees on a wheel
			// counted against 900, while the wheel stands at its centre.
			if (state != null && state.Axis != null && driven.IsOnline && driven.DiReadFailures == 0)
			{
				var index = driven.FFState != null && driven.FFState.SpringAxisIndex >= 0 ? driven.FFState.SpringAxisIndex : 0;
				if (index < state.Axis.Length && (driven.DiAxeMask & (1 << index)) != 0)
					position = state.Axis[index];
			}
			WheelChartUserControl.UpdateWheel(position,
				driven == null ? null : driven.ForceSpringSpeedOverride,
				friction);
			UpdateWheelRgbStrip(driven);
			UpdateWheelTelemetryPluginUi();
			RefreshWheelTelemetryPluginStatus();
		}

		Timer _wheelRgbTestTimer;
		int _wheelRgbTestStep;
		UserDevice _wheelRgbTestDevice;
		static readonly byte[] WheelRgbTestSteps = { 0x01, 0x03, 0x07, 0x0F, 0x1F, 0x00, 0x1F, 0x00, 0x1F, 0x00 };

		void UpdateWheelRgbStrip(UserDevice driven)
		{
			if (WheelRgbStripBar == null)
				return;
			if (_wheelRgbTestTimer != null && _wheelRgbTestTimer.Enabled)
				return;
			byte mask = 0;
			if (driven != null && driven.WheelLedMask != 0)
			{
				mask = driven.WheelLedMask;
			}
			else if (SettingsManager.Options.WheelRgbStripEnabled && Global.DHelper != null)
			{
				var s = Global.DHelper.GetLatestWheelTelemetry();
				var nowMs = WheelTelemetryMath.MonotonicNowMs();
				if (s.Active && !float.IsNaN(s.RpmFraction) && WheelTelemetryMath.Freshness(s.TimestampMs, nowMs) > 0.0)
					mask = LogitechWheel.RpmToLedMask(s.RpmFraction, nowMs);
			}
			WheelRgbStripBar.Mask = mask;
		}

		void WheelRgbTestButton_Click(object sender, EventArgs e)
		{
			var ud = GetSelectedDevice();
			var driven = ud == null ? null : DInput.DeviceRouting.Current.ForceDevice(ud);
			_wheelRgbTestDevice = driven;
			_wheelRgbTestStep = 0;
			if (_wheelRgbTestTimer == null)
			{
				_wheelRgbTestTimer = new Timer { Interval = 120 };
				_wheelRgbTestTimer.Tick += WheelRgbTestTimer_Tick;
			}
			ApplyWheelRgbTestStep();
			_wheelRgbTestTimer.Start();
		}

		void WheelRgbTestTimer_Tick(object sender, EventArgs e)
		{
			_wheelRgbTestStep++;
			if (_wheelRgbTestStep >= WheelRgbTestSteps.Length)
			{
				StopWheelRgbTest();
				return;
			}
			ApplyWheelRgbTestStep();
		}

		void ApplyWheelRgbTestStep()
		{
			var mask = WheelRgbTestSteps[_wheelRgbTestStep];
			WheelRgbStripBar.Mask = mask;
			var dev = _wheelRgbTestDevice;
			if (dev != null)
			{
				dev.WheelLedTestMask = mask;
				if (LogitechWheel.SupportsLeds(dev.DevVendorId, dev.DevProductId) && !string.IsNullOrEmpty(dev.HidDevicePath))
				{
					var path = dev.HidDevicePath;
					System.Threading.ThreadPool.QueueUserWorkItem(_ => LogitechWheel.SetLeds(path, mask));
				}
			}
		}

		void StopWheelRgbTest()
		{
			if (_wheelRgbTestTimer != null)
				_wheelRgbTestTimer.Stop();
			WheelRgbStripBar.Mask = 0;
			var dev = _wheelRgbTestDevice;
			_wheelRgbTestDevice = null;
			if (dev != null)
			{
				dev.WheelLedTestMask = -1;
				if (LogitechWheel.SupportsLeds(dev.DevVendorId, dev.DevProductId) && !string.IsNullOrEmpty(dev.HidDevicePath))
				{
					var path = dev.HidDevicePath;
					System.Threading.ThreadPool.QueueUserWorkItem(_ => LogitechWheel.SetLeds(path, 0));
				}
			}
		}

		void UpdateWheelTooltips()
		{
			if (MainToolTip == null)
				return;
			MainToolTip.SetToolTip(WheelSoftLockCheckBox, UiLanguage.T("PadControl.WheelSoftLockHint",
				"Enforce the chosen Wheel range with a software bump stop and scale the steering axis on wheels x360ce cannot set the hardware range of."));
			MainToolTip.SetToolTip(WheelRgbStripCheckBox, UiLanguage.T("PadControl.WheelRgbStripHint",
				"Drive supported steering wheels’ RGB/RPM shift LED strip (Logitech G27, G29, G923) from live game telemetry RPM."));
			MainToolTip.SetToolTip(WheelRgbTestButton, UiLanguage.T("PadControl.WheelRgbTestHint",
				"Sweeps the RGB/RPM LED strip on screen and on a connected Logitech G27, G29 or G923 wheel."));
		}

		#region Wheel telemetry plugin UI

		/// <summary>Dedicated tab hosted for an enabled wheel telemetry plugin's full page (similar to a plugin device tab); null while disabled.</summary>
		public TabPage WheelTelemetryTabPage { get; private set; }

		WheelTelemetryHost _wheelTelemetryHost;
		Plugins.PluginTelemetryType[] _wheelTelemetryHostedTypes = new Plugins.PluginTelemetryType[0];
		readonly List<x360ce.Plugins.IPluginWheelTelemetryControl> _wheelTelemetryControls = new List<x360ce.Plugins.IPluginWheelTelemetryControl>();
		Plugins.PluginManager _wheelTelemetryManager;

		void InitWheelTelemetryPluginUi()
		{
			_wheelTelemetryHost = new WheelTelemetryHost(this);
			HandleCreated += (s, e) =>
			{
				AttachWheelTelemetryManager(Plugins.PluginManager.Current);
				UpdateWheelTelemetryPluginUi();
			};
			HandleDestroyed += (s, e) => AttachWheelTelemetryManager(null);
			Disposed += (s, e) =>
			{
				StopWheelRgbTest();
				if (_wheelRgbTestTimer != null)
				{
					_wheelRgbTestTimer.Dispose();
					_wheelRgbTestTimer = null;
				}
				AttachWheelTelemetryManager(null);
				if (_wheelTelemetryHost != null)
				{
					_wheelTelemetryHost.Dispose();
					_wheelTelemetryHost = null;
				}
				if (WheelTelemetryTabPage != null && !WheelTelemetryTabPage.IsDisposed)
				{
					WheelTelemetryTabPage.Dispose();
					WheelTelemetryTabPage = null;
				}
				if (WheelTabPage != null && !WheelTabPage.IsDisposed && WheelTabPage.Parent == null)
					WheelTabPage.Dispose();
				if (MouseTabPage != null && !MouseTabPage.IsDisposed && MouseTabPage.Parent == null)
					MouseTabPage.Dispose();
			};
			AttachWheelTelemetryManager(Plugins.PluginManager.Current);
			UpdateWheelTelemetryPluginUi();
		}

		void AttachWheelTelemetryManager(Plugins.PluginManager manager)
		{
			if (ReferenceEquals(_wheelTelemetryManager, manager))
				return;
			if (_wheelTelemetryManager != null)
				_wheelTelemetryManager.Changed -= WheelTelemetryManager_Changed;
			_wheelTelemetryManager = manager;
			if (_wheelTelemetryManager != null)
				_wheelTelemetryManager.Changed += WheelTelemetryManager_Changed;
		}

		void WheelTelemetryManager_Changed(object sender, EventArgs e)
		{
			if (IsDisposed)
				return;
			// Asked of the thread: the control's own InvokeRequired is false while it has no handle.
			if (ControlsHelper.InvokeRequired)
			{
				ControlsHelper.BeginInvoke(() =>
				{
					if (!IsDisposed)
						UpdateWheelTelemetryPluginUi();
				});
				return;
			}
			UpdateWheelTelemetryPluginUi();
		}

		/// <summary>True when <paramref name="ud"/> is a steering wheel / driving controller that uses the Wheel tab.</summary>
		public static bool IsWheelDevice(UserDevice ud)
		{
			if (ud == null)
				return false;
			if (ud.CapType == (int)SharpDX.DirectInput.DeviceType.Driving)
				return true;
			if (LogitechWheel.SupportsRange(ud.DevVendorId, ud.DevProductId)
				|| LogitechWheel.SupportsLeds(ud.DevVendorId, ud.DevProductId))
				return true;
			var name = ud.ProductName;
			if (!string.IsNullOrEmpty(name) &&
				(name.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0 ||
				 name.IndexOf("steering", StringComparison.OrdinalIgnoreCase) >= 0))
				return true;
			return false;
		}

		/// <summary>True when <paramref name="ud"/> is a loaded plugin device whose class implements <see cref="x360ce.Plugins.IPluginTelemetryConsumer"/>.</summary>
		public static bool IsTelemetryConsumerDevice(UserDevice ud)
		{
			if (ud == null || ud.InputSourceType != (int)InputSourceType.Plugin)
				return false;
			var manager = Plugins.PluginManager.Current;
			var type = Plugins.PluginDevices.FindType(ud, manager);
			return type != null && !type.Faulted && typeof(x360ce.Plugins.IPluginTelemetryConsumer).IsAssignableFrom(type.Type);
		}

		/// <summary>Shows the Wheel tab only for Driving/wheel devices, the Game Telemetry tab only for Driving/wheel or telemetry-consuming devices, and the Mouse tab only for a mouse (never when no device is loaded).</summary>
		public void UpdateWheelTabs(UserDevice ud)
		{
			if (IsDisposed || PadTabControl == null || WheelTabPage == null)
				return;
			var exporting = Program.ExportUiFolder != null;
			var showWheel = exporting || (ud != null && IsWheelDevice(ud));
			var showTelemetry = exporting || (ud != null && (IsWheelDevice(ud) || IsTelemetryConsumerDevice(ud)));
			var wheelShown = PadTabControl.TabPages.Contains(WheelTabPage);
			if (showWheel && !wheelShown)
			{
				InsertTabAfter(WheelTabPage, ForceFeedbackTabPage);
			}
			else if (!showWheel && wheelShown)
			{
				if (PadTabControl.SelectedTab == WheelTabPage)
					PadTabControl.SelectedTab = GeneralTabPage;
				PadTabControl.TabPages.Remove(WheelTabPage);
			}
			if (WheelTelemetryTabPage != null)
			{
				var telemetryShown = PadTabControl.TabPages.Contains(WheelTelemetryTabPage);
				if (showTelemetry && !telemetryShown)
				{
					var anchor = PadTabControl.TabPages.Contains(WheelTabPage) ? WheelTabPage : ForceFeedbackTabPage;
					InsertTabAfter(WheelTelemetryTabPage, anchor);
				}
				else if (!showTelemetry && telemetryShown)
				{
					if (PadTabControl.SelectedTab == WheelTelemetryTabPage)
						PadTabControl.SelectedTab = GeneralTabPage;
					PadTabControl.TabPages.Remove(WheelTelemetryTabPage);
				}
			}
			// The Mouse page only for a mouse; a touchpad reports as one.
			var showMouse = exporting || (ud != null && ud.IsMouse);
			var mouseShown = PadTabControl.TabPages.Contains(MouseTabPage);
			if (showMouse && !mouseShown)
			{
				var anchor = new[] { WheelTelemetryTabPage, WheelTabPage, ForceFeedbackTabPage }
					.First(p => p != null && PadTabControl.TabPages.Contains(p));
				InsertTabAfter(MouseTabPage, anchor);
			}
			else if (!showMouse && mouseShown)
			{
				if (PadTabControl.SelectedTab == MouseTabPage)
					PadTabControl.SelectedTab = GeneralTabPage;
				PadTabControl.TabPages.Remove(MouseTabPage);
			}
		}

		/// <summary>Puts a page on the strip after another and gives it the theme.</summary>
		void InsertTabAfter(TabPage page, TabPage anchor)
		{
			var anchorIndex = anchor == null ? -1 : PadTabControl.TabPages.IndexOf(anchor);
			if (anchorIndex >= 0 && anchorIndex + 1 < PadTabControl.TabPages.Count)
			{
				if (PadTabControl.IsHandleCreated)
				{
					PadTabControl.TabPages.Insert(anchorIndex + 1, page);
				}
				else
				{
					var after = PadTabControl.TabPages.Cast<TabPage>().Skip(anchorIndex + 1).ToArray();
					foreach (var p in after)
						PadTabControl.TabPages.Remove(p);
					PadTabControl.TabPages.Add(page);
					PadTabControl.TabPages.AddRange(after);
				}
			}
			else
			{
				PadTabControl.TabPages.Add(page);
			}
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(page);
		}

		/// <summary>Makes the windows of the pages that join the strip only for a device that needs them, and shows each once on the strip, unseen, a step at a time.</summary>
		/// <remarks>
		/// A page not on the strip is laid out the first time it is put there, which takes a few hundred milliseconds for the
		/// Mouse page and each Wheel page. Picking the device does that while the page it replaces stays shown, so it is done here instead.
		/// </remarks>
		internal IEnumerable<object> MakeSparePagesReady()
		{
			var spare = new[] { MouseTabPage, WheelTabPage, WheelTelemetryTabPage };
			foreach (var page in spare.Where(x => x != null && !PadTabControl.TabPages.Contains(x)).ToArray())
			{
				foreach (var step in MainForm.MakeWindows(MainForm.ShownWith(page)))
					yield return step;
				// A pick may have put the page on the strip meanwhile, and a change of plugins may have replaced the Wheel Telemetry page.
				if (!IsDisposed && !page.IsDisposed && !PadTabControl.TabPages.Contains(page))
				{
					InsertTabAfter(page, ForceFeedbackTabPage);
					PadTabControl.TabPages.Remove(page);
				}
				yield return null;
			}
		}

		/// <summary>Loads or unloads the wheel telemetry plugin's dedicated "Wheel Telemetry" tab (single source of truth; no duplicate controls on the Wheel tab).</summary>
		public void UpdateWheelTelemetryPluginUi()
		{
			if (IsDisposed || PadTabControl == null)
				return;
			var manager = Plugins.PluginManager.Current;
			if (IsHandleCreated)
				AttachWheelTelemetryManager(manager);
			var desired = manager == null
				? new Plugins.PluginTelemetryType[0]
				: manager.TelemetryTypes.Where(t => !t.Faulted && t.ControlType != null).ToArray();
			if (_wheelTelemetryHostedTypes.SequenceEqual(desired))
			{
				UpdateWheelTabs(GetSelectedDevice());
				return;
			}
			_wheelTelemetryHostedTypes = desired;
			_wheelTelemetryControls.Clear();
			var host = _wheelTelemetryHost ?? (_wheelTelemetryHost = new WheelTelemetryHost(this));

			var pageType = desired.FirstOrDefault();
			var wasSelected = WheelTelemetryTabPage != null && PadTabControl.SelectedTab == WheelTelemetryTabPage;
			if (WheelTelemetryTabPage != null)
			{
				if (PadTabControl.TabPages.Contains(WheelTelemetryTabPage))
					PadTabControl.TabPages.Remove(WheelTelemetryTabPage);
				WheelTelemetryTabPage.Dispose();
				WheelTelemetryTabPage = null;
			}
			if (pageType != null)
			{
				var pageControl = CreateTelemetryControl(pageType.ControlType, host);
				pageControl.Dock = DockStyle.Fill;
				// Render the plugin's Markdown help with x360ce's shared MarkdownRtf viewer, matching PluginDeviceUserControl.
				var helpBox = pageControl.Controls.Find("HelpRichTextBox", true).OfType<RichTextBox>().FirstOrDefault();
				var helpProp = pageControl.GetType().GetProperty("HelpMarkdown", BindingFlags.Public | BindingFlags.Instance);
				var helpMarkdown = helpProp == null ? null : helpProp.GetValue(pageControl) as string;
				if (helpBox != null && !string.IsNullOrWhiteSpace(helpMarkdown))
					AppHelper.ShowHelp(helpBox, helpMarkdown);
				var title = !string.IsNullOrWhiteSpace(pageControl.Text)
					? pageControl.Text
					: (string.IsNullOrWhiteSpace(pageType.Name) ? "Game Telemetry" : pageType.Name);
				var accessibleName = !string.IsNullOrWhiteSpace(pageControl.AccessibleName)
					? pageControl.AccessibleName
					: (string.IsNullOrWhiteSpace(pageType.Name) ? "Game Telemetry" : pageType.Name);
				var tab = new TabPage
				{
					Name = nameof(WheelTelemetryTabPage),
					Text = title,
					AccessibleName = accessibleName,
					AccessibleDescription = "Live game telemetry ports, force feel tuning, vehicle readings and protocol help.",
					BackColor = System.Drawing.SystemColors.Control,
					Padding = AppHelper.PagePadding,
				};
				pageControl.TextChanged += (s, e) =>
				{
					if (!tab.IsDisposed && !string.IsNullOrWhiteSpace(pageControl.Text))
						tab.Text = pageControl.Text;
				};
				tab.Controls.Add(pageControl);
				// The pages are as tall as the plugin's page needs too, whose own tabs tell their room once Windows has made them.
				foreach (var inner in pageControl.Controls.OfType<TabControl>())
					inner.HandleCreated += (s, e) => PadTableLayoutPanel.PerformLayout();
				UiTree.UiHelp.Attach(tab);
				WheelTelemetryTabPage = tab;
			}

			UpdateWheelTabs(GetSelectedDevice());
			if (wasSelected && WheelTelemetryTabPage != null && PadTabControl.TabPages.Contains(WheelTelemetryTabPage))
				PadTabControl.SelectedTab = WheelTelemetryTabPage;

			RefreshWheelTelemetryPluginStatus();
		}

		Control CreateTelemetryControl(Type controlType, WheelTelemetryHost host)
		{
			try
			{
				var ctor = controlType.GetConstructor(new[] { typeof(x360ce.Plugins.IPluginWheelTelemetryHost) });
				var control = ctor != null
					? (Control)ctor.Invoke(new object[] { host })
					: (Control)Activator.CreateInstance(controlType);
				var refreshable = control as x360ce.Plugins.IPluginWheelTelemetryControl;
				if (refreshable != null)
					_wheelTelemetryControls.Add(refreshable);
				return control;
			}
			catch (Exception ex)
			{
				var inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
				return new Label
				{
					AutoSize = true,
					Text = string.Format(UiLanguage.T("PadControl.PluginControlsNotMade", "The plugin’s controls could not be made: {0}: {1}"),
						inner.GetType().Name, inner.Message),
				};
			}
		}

		void RefreshWheelTelemetryPluginStatus()
		{
			for (var i = 0; i < _wheelTelemetryControls.Count; i++)
				_wheelTelemetryControls[i].RefreshStatus();
		}

		sealed class WheelTelemetryHost : x360ce.Plugins.IPluginWheelTelemetryHost, IDisposable
		{
			readonly PadControl _pad;
			bool _disposed;

			public WheelTelemetryHost(PadControl pad)
			{
				_pad = pad;
				SettingsManager.Options.PropertyChanged += Options_PropertyChanged;
			}

			public event EventHandler SettingsChanged;

			void Options_PropertyChanged(object sender, PropertyChangedEventArgs e)
			{
				if (_disposed)
					return;
				switch (e.PropertyName)
				{
					case nameof(Options.WheelTelemetryEnabled):
					case nameof(Options.WheelTelemetryStandardPorts):
					case nameof(Options.WheelTelemetryPort):
					case nameof(Options.WheelTelemetryForwardEnabled):
					case nameof(Options.WheelTelemetryForwardIp):
					case nameof(Options.WheelTelemetryForwardPort):
					case nameof(Options.WheelTelemetryForwardTargets):
					case nameof(Options.WheelTelemetryAlignStrength):
					case nameof(Options.WheelTelemetryUndersteerStrength):
					case nameof(Options.WheelTelemetryCurbStrength):
					case nameof(Options.WheelTelemetryDampingStrength):
					case nameof(Options.WheelRumbleUndersteer):
					case nameof(Options.WheelRumbleSource):
					case nameof(Options.WheelGearChangeRumble):
					case nameof(Options.WheelSteeringLeadMs):
						var handler = SettingsChanged;
						if (handler != null)
							handler(this, EventArgs.Empty);
						break;
				}
			}

			UserDevice DrivenDevice()
			{
				var ud = _pad.GetSelectedDevice();
				return ud == null ? null : DeviceRouting.Current.ForceDevice(ud);
			}

			public bool Enabled
			{
				get { return SettingsManager.Options.WheelTelemetryEnabled; }
				set { SettingsManager.Options.WheelTelemetryEnabled = value; }
			}

			public bool ListenStandardPorts
			{
				get { return SettingsManager.Options.WheelTelemetryStandardPorts; }
				set { SettingsManager.Options.WheelTelemetryStandardPorts = value; }
			}

			public int Port
			{
				get { return SettingsManager.Options.WheelTelemetryPort; }
				set { SettingsManager.Options.WheelTelemetryPort = value; }
			}

			public bool ForwardEnabled
			{
				get { return SettingsManager.Options.WheelTelemetryForwardEnabled; }
				set { SettingsManager.Options.WheelTelemetryForwardEnabled = value; }
			}

			public string ForwardIp
			{
				get { return SettingsManager.Options.WheelTelemetryForwardIp; }
				set { SettingsManager.Options.WheelTelemetryForwardIp = value; }
			}

			public int ForwardPort
			{
				get { return SettingsManager.Options.WheelTelemetryForwardPort; }
				set { SettingsManager.Options.WheelTelemetryForwardPort = value; }
			}

			public int AlignStrength
			{
				get { return SettingsManager.Options.WheelTelemetryAlignStrength; }
				set { SettingsManager.Options.WheelTelemetryAlignStrength = value; }
			}

			public int UndersteerStrength
			{
				get { return SettingsManager.Options.WheelTelemetryUndersteerStrength; }
				set { SettingsManager.Options.WheelTelemetryUndersteerStrength = value; }
			}

			public int CurbStrength
			{
				get { return SettingsManager.Options.WheelTelemetryCurbStrength; }
				set { SettingsManager.Options.WheelTelemetryCurbStrength = value; }
			}

			public int DampingStrength
			{
				get { return SettingsManager.Options.WheelTelemetryDampingStrength; }
				set { SettingsManager.Options.WheelTelemetryDampingStrength = value; }
			}

			public int RumbleUndersteer
			{
				get { return SettingsManager.Options.WheelRumbleUndersteer; }
				set { SettingsManager.Options.WheelRumbleUndersteer = value; }
			}

			public x360ce.Plugins.WheelRumbleSource RumbleSource
			{
				get { return SettingsManager.Options.WheelRumbleSource; }
				set { SettingsManager.Options.WheelRumbleSource = value; }
			}

			public int GearChangeRumble
			{
				get { return SettingsManager.Options.WheelGearChangeRumble; }
				set { SettingsManager.Options.WheelGearChangeRumble = value; }
			}

			public int SteeringLeadMs
			{
				get { return SettingsManager.Options.WheelSteeringLeadMs; }
				set { SettingsManager.Options.WheelSteeringLeadMs = value; }
			}

			public void ResetDefaults()
			{
				var o = SettingsManager.Options;
				o.WheelTelemetryEnabled = true;
				o.WheelTelemetryPort = 37150;
				o.WheelTelemetryStandardPorts = false;
				o.WheelTelemetryForwardEnabled = false;
				o.WheelTelemetryForwardIp = "127.0.0.1";
				o.WheelTelemetryForwardPort = 0;
				o.WheelTelemetryForwardTargets = "";
				o.WheelTelemetryAlignStrength = 100;
				o.WheelTelemetryUndersteerStrength = 100;
				o.WheelTelemetryCurbStrength = 100;
				o.WheelTelemetryDampingStrength = 100;
				o.WheelRumbleUndersteer = 0;
				o.WheelRumbleSource = x360ce.Plugins.WheelRumbleSource.Telemetry;
				o.WheelGearChangeRumble = 0;
				o.WheelSteeringLeadMs = 0;
			}

			public string Source
			{
				get
				{
					var driven = DrivenDevice();
					if (driven != null && !string.IsNullOrEmpty(driven.WheelTelemetrySource))
						return driven.WheelTelemetrySource;
					if (Global.DHelper != null)
					{
						var latest = Global.DHelper.GetLatestWheelTelemetry();
						if (latest.Active && WheelTelemetryMath.Freshness(latest.TimestampMs, WheelTelemetryMath.MonotonicNowMs()) > 0.0)
							return latest.Source;
					}
					return null;
				}
			}

			public int? SpeedKmh
			{
				get
				{
					var driven = DrivenDevice();
					if (driven != null && driven.ForceSpringSpeedOverride.HasValue)
						return driven.ForceSpringSpeedOverride;
					if (Global.DHelper != null)
					{
						var latest = Global.DHelper.GetLatestWheelTelemetry();
						if (latest.Active && !float.IsNaN(latest.SpeedKmh) && latest.SpeedKmh >= 0f
							&& WheelTelemetryMath.Freshness(latest.TimestampMs, WheelTelemetryMath.MonotonicNowMs()) > 0.0)
							return (int)Math.Round(latest.SpeedKmh);
					}
					return null;
				}
			}

			public x360ce.Plugins.WheelTelemetry LiveTelemetry
			{
				get
				{
					if (Global.DHelper == null)
						return x360ce.Plugins.WheelTelemetry.Neutral;
					var s = Global.DHelper.GetLatestWheelTelemetry();
					if (!s.Active)
						return x360ce.Plugins.WheelTelemetry.Neutral;
					return new x360ce.Plugins.WheelTelemetry
					{
						SpeedKmh = s.SpeedKmh,
						AlignAngleDeg = s.AlignAngleDeg,
						FrontGrip = s.FrontGrip,
						LateralG = s.LateralG,
						Impulse = s.Impulse,
						Jolt = s.Jolt,
						LongitudinalG = s.LongitudinalG,
						VerticalG = s.VerticalG,
						Gear = s.Gear,
						DistanceMeters = s.DistanceMeters,
						PositionX = s.PositionX,
						PositionY = s.PositionY,
						PositionZ = s.PositionZ,
						DampingScale = s.DampingScale,
						RpmFraction = s.RpmFraction,
						PitchDeg = s.PitchDeg,
						TimestampMs = s.TimestampMs,
						Source = s.Source,
					};
				}
			}

			public double Freshness
			{
				get
				{
					if (Global.DHelper == null)
						return 0.0;
					var s = Global.DHelper.GetLatestWheelTelemetry();
					return s.Active ? WheelTelemetryMath.Freshness(s.TimestampMs, WheelTelemetryMath.MonotonicNowMs()) : 0.0;
				}
			}

			public int PacketRateHz
			{
				get { return Global.DHelper == null ? 0 : Global.DHelper.WheelTelemetryPacketRateHz; }
			}

			public string PortStatus
			{
				get { return Global.DHelper == null ? null : Global.DHelper.WheelTelemetryPortStatus; }
			}

			public void Dispose()
			{
				if (_disposed)
					return;
				_disposed = true;
				SettingsManager.Options.PropertyChanged -= Options_PropertyChanged;
			}
		}

		#endregion

		#endregion

		/// <summary>The device the Auto button's run is on, held here because the tab can be switched to another while it runs.</summary>
		UserDevice springAutoDevice;

		/// <summary>Starts the run that measures the wheel's friction and sets Friction a tenth above it.</summary>
		/// <remarks>
		/// The engine drives the wheel and does the measuring; this side only starts it, watches it
		/// through a timer, and keeps the answer with the wheel, where the Friction slider shows it.
		/// The button waits, greyed, until the run ends on its own, which it does within a minute whatever happens.
		/// </remarks>
		void ForceSpringAutoButton_Click(object sender, EventArgs e)
		{
			var ud = GetSelectedDevice();
			// The device whose motors the engine drives, which runs the measuring: a Raw Input device's DirectInput twin.
			var driven = ud == null ? null : DInput.DeviceRouting.Current.ForceDevice(ud);
			if (driven == null || driven.DiActuatorCount == 0 || !ForceSpringEnableCheckBox.Checked)
			{
				WheelDescriptionLabel.Text = UiLanguage.T("PadControl.AutoNeedsWheel", "Auto needs a connected wheel with force feedback, with Centering Spring ticked.");
				return;
			}
			// The engine drives the run only for a device whose spring the routing takes from this tab. A tab switched
			// off, or a device unticked in the tab's list or on the Devices page, drives nothing, and the run would
			// never end.
			if (!SpringFromThisTab(ud))
			{
				WheelDescriptionLabel.Text = UiLanguage.T("PadControl.AutoNeedsThisTab",
					"Auto needs this controller tab switched on, this device ticked in its list and on the Devices page, and no other controller tab’s settings driving it. Otherwise nothing drives the wheel.");
				return;
			}
			WheelDescriptionLabel.Text = UiLanguage.T("PadControl.HandsOffTheWheel", "Hands off the wheel.");
			ForceSpringAutoButton.Text = "Wait...";
			ForceSpringAutoButton.Enabled = false;
			springAutoDevice = driven;
			driven.SpringCalibration = new SpringCalibration(GetSelectedPadSetting(), driven.ForceSpringSpeedOverride, driven);
			SpringAutoTimer.Start();
		}

		/// <summary>Whether the engine holds the device's centering spring with this tab's settings.</summary>
		/// <remarks>
		/// Only for a device on this tab, with the tab switched on for the current game, the device ticked in its list and on
		/// the Devices page, and no other tab's settings driving it. Asked of the device whose motors the engine drives: a Raw
		/// Input device's DirectInput twin.
		/// </remarks>
		bool SpringFromThisTab(UserDevice ud)
		{
			var route = ForceRoute(DInput.DeviceRouting.ForGame(SettingsManager.CurrentGame), ud);
			return route != null && route.SettingsPad == (int)MappedTo - 1;
		}

		/// <summary>Where the force of the device whose motors the engine drives for this one comes from, or null when it is on no switched-on tab.</summary>
		/// <remarks>The device driven is a Raw Input device's DirectInput twin, or else the device itself.</remarks>
		static DInput.DeviceForce ForceRoute(DInput.DeviceRouting routing, UserDevice ud)
		{
			var driven = ud == null ? null : routing.ForceDevice(ud);
			DInput.DeviceForce route;
			return driven != null && routing.TryGetForce(driven.InstanceGuid, out route) ? route : null;
		}

		/// <summary>What the page says while the centering spring is ticked but does not reach the wheel, or null.</summary>
		/// <param name="springOn">Whether the centering spring is ticked.</param>
		/// <param name="pad">This tab's pad index, 0 to 3.</param>
		/// <param name="route">Where the wheel's force comes from, as <see cref="ForceRoute"/> gives it, or null when it is on no switched-on tab.</param>
		public static string SpringNote(bool springOn, int pad, DInput.DeviceForce route)
		{
			if (!springOn)
				return null;
			if (route == null)
				return UiLanguage.T("PadControl.SpringReachesNothing",
					"The centering spring does nothing now: this controller tab is switched off for the current game, or the wheel is unticked in its list or on the Devices page.");
			if (route.SettingsPad >= 0 && route.SettingsPad != pad)
				return string.Format(UiLanguage.T("PadControl.SpringFromOtherTab",
					"The centering spring here does nothing: Controller {0} is the lowest enabled controller tab this wheel is on, so its settings drive it. Change the spring there."),
					route.SettingsPad + 1);
			return null;
		}

		/// <summary>What the page says while a Wheel range is chosen for a wheel that x360ce cannot set the range of, or null.</summary>
		/// <remarks>
		/// Only the wheels <see cref="LogitechWheel.SupportsRange"/> names take a range from a program. Any other turns the range its own
		/// software sets, and Wheel range only tells the centering spring what range that is, so a player who chose 270° still steered
		/// the whole wheel (issue #1650).
		/// </remarks>
		/// <param name="wheelRange">The range chosen on the Wheel range list, or nought when it leaves the wheel as it is.</param>
		/// <param name="takesRange">Whether the wheel whose motors the engine drives takes a range from x360ce.</param>
		public static string RangeNote(int wheelRange, bool takesRange)
		{
			if (wheelRange <= 0 || takesRange)
				return null;
			return string.Format(UiLanguage.T("PadControl.RangeNotSet",
				"x360ce cannot set this wheel’s range: it turns what its own software sets. Set {0}° there, or shorten the steering with a formula in the steering box: =a1*900/270 steers as 270° on a wheel set to 900°."),
				wheelRange);
		}

		/// <summary>Whether the wheel whose motors the engine drives for this device takes a range from x360ce.</summary>
		static bool TakesRange(UserDevice ud)
		{
			var driven = DInput.DeviceRouting.Current.ForceDevice(ud);
			return LogitechWheel.SupportsRange(driven.DevVendorId, driven.DevProductId);
		}

		/// <summary>Whether the page shows <see cref="SpringNote"/> or <see cref="RangeNote"/>, and the text it showed before, put back when the note goes.</summary>
		bool springNoteShown;
		string springNoteHid;

		/// <summary>Shows or takes away the note that the spring or the wheel range reaches nothing, when that changes.</summary>
		/// <remarks>
		/// The spring's strength changes nothing while the tab is switched off for the current game, and the wheel range
		/// changes nothing on a wheel that takes no range, so the page says why. Left alone while Auto runs, which writes
		/// the same line.
		/// </remarks>
		void UpdateSpringNote()
		{
			if (springAutoDevice != null)
				return;
			var ud = GetSelectedDevice();
			var selectedRange = SelectedWheelRange();
			var softLockNote = ud != null && SettingsManager.Options.WheelSoftLockEnabled && selectedRange > 0 && !TakesRange(ud)
				? string.Format(UiLanguage.T("PadControl.SoftLockHolds", "Soft lock holds this wheel at {0}° and scales steering to match."), selectedRange)
				: null;
			var note = ud == null ? null : SpringNote(ForceSpringEnableCheckBox.Checked, (int)MappedTo - 1, ForceRoute(DInput.DeviceRouting.ForGame(SettingsManager.CurrentGame), ud))
				?? softLockNote
				?? RangeNote(selectedRange, TakesRange(ud));
			// A note already shown is written again when its reason changes, as when another tab comes to drive the wheel.
			if (note != null && springNoteShown)
			{
				ControlsHelper.SetText(WheelDescriptionLabel, "{0}", note);
				return;
			}
			if ((note != null) == springNoteShown)
				return;
			springNoteShown = note != null;
			if (springNoteShown)
			{
				springNoteHid = WheelDescriptionLabel.Text;
				WheelDescriptionLabel.Text = note;
			}
			else
			{
				WheelDescriptionLabel.Text = springNoteHid;
			}
		}

		void SpringAutoTimer_Tick(object sender, EventArgs e)
		{
			var ud = springAutoDevice;
			var run = ud?.SpringCalibration;
			if (run != null && !run.IsFinished)
			{
				// The run says what it is doing and what it is after, so the page is not silent for half a minute.
				WheelDescriptionLabel.Text = run.Status;
				return;
			}
			SpringAutoTimer.Stop();
			ForceSpringAutoButton.Text = "Auto";
			ForceSpringAutoButton.Enabled = true;
			springAutoDevice = null;
			if (run == null)
				return;
			ud.SpringCalibration = null;
			if (run.Result > 0)
			{
				// Kept with the wheel, for every car; the slider shows it on the next refresh.
				ud.SetForceSpringFriction(run.Result);
				WheelDescriptionLabel.Text = string.Format(UiLanguage.T("PadControl.FrictionSet",
					"Friction set to {0} %: the wheel turns at {1} % and {2} % from the two stops, comes home within {3} s at {4} % and {5} %, and a tenth more starts it every time. "
					+ "Outside the centre the spring never pushes less, so the wheel comes home from any angle, and Strength adds the car’s steering on top."),
					run.Result, run.LowTurnsAt, run.HighTurnsAt, SpringCalibration.ReturnWithinMs / 1000, run.LowLevel, run.HighLevel);
			}
			else
			{
				WheelDescriptionLabel.Text = run.Message;
			}
		}

		void MotorTrackBar_ValueChanged(object sender, EventArgs e)
		{
			//if (gamePadState == null) return;
			UpdateForceFeedBack();
		}

		void MotorPeriodTrackBar_ValueChanged(object sender, EventArgs e)
		{
			// Convert Direct Input Period force feedback effect parameter value.
			int leftMotorPeriod = (int)LeftMotorPeriodTrackBar.Value * PeriodMsPerStep;
			int rightMotorPeriod = (int)RightMotorPeriodTrackBar.Value * PeriodMsPerStep;
			ShowMotorPeriodPreset(leftMotorPeriod, rightMotorPeriod);
		}

		/// <summary>Milliseconds per step of the period sliders: 0 to 400, so every preset lands on a step.</summary>
		const int PeriodMsPerStep = 4;

		/// <summary>Guards the preset box and the sliders against answering each other in a loop.</summary>
		bool _settingMotorPeriods;

		/// <summary>Shows in the preset box which multiplier the two sliders stand for, or Custom.</summary>
		void ShowMotorPeriodPreset(int leftMs, int rightMs)
		{
			if (_settingMotorPeriods)
				return;
			_settingMotorPeriods = true;
			try
			{
				var k = MotorModel.MultiplierOf(leftMs, rightMs);
				MotorPeriodPresetComboBox.SelectedIndex = k.HasValue ? Array.IndexOf(MotorModel.Multipliers, k.Value) + 1 : 0;
			}
			finally
			{
				_settingMotorPeriods = false;
			}
		}

		/// <summary>Fills the preset box: Custom, then every multiplier the model offers.</summary>
		void InitMotorPeriodPresets()
		{
			MotorPeriodPresetComboBox.Items.Clear();
			MotorPeriodPresetComboBox.Items.Add("Custom");
			foreach (var k in MotorModel.Multipliers)
				MotorPeriodPresetComboBox.Items.Add(MotorModel.Describe(k));
			MotorPeriodPresetComboBox.SelectedIndex = 0;
		}

		/// <summary>A chosen multiplier sets both period sliders; Custom changes nothing.</summary>
		private void MotorPeriodPresetComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			if (_settingMotorPeriods || MotorPeriodPresetComboBox.SelectedIndex < 1)
				return;
			var k = MotorModel.Multipliers[MotorPeriodPresetComboBox.SelectedIndex - 1];
			_settingMotorPeriods = true;
			try
			{
				LeftMotorPeriodTrackBar.Value = MotorModel.PeriodAtFullMs(k, true) / PeriodMsPerStep;
				RightMotorPeriodTrackBar.Value = MotorModel.PeriodAtFullMs(k, false) / PeriodMsPerStep;
			}
			finally
			{
				_settingMotorPeriods = false;
			}
		}

		/// <summary>Shows what the motors do and what the presets mean: the Force Feedback help document.</summary>
		private void MotorInfoButton_Click(object sender, EventArgs e)
		{
			HelpForm.Show(this, UiLanguage.T("PadControl.MotorsAndPeriodsTitle", "Force Feedback: motors and periods"), AppHelper.HelpForceFeedbackResource);
		}

		/// <summary>Puts every setting on the Force Feedback page back to its default.</summary>
		/// <remarks>
		/// Only this page: the mappings, dead zones and the rest of the pad stay as they are. The
		/// defaults are the ones the settings declare, read the same way a new mapping reads them.
		/// </remarks>
		private void ForceDefaultsButton_Click(object sender, EventArgs e)
		{
			foreach (var map in SettingsManager.Current.SettingsMap.Where(x => x.MapTo == MappedTo && IsOnForceFeedbackPage(x.Control)))
				SettingsManager.Current.LoadSetting(map.Control, map.IniKey, string.Format("{0}", map.DefaultValue ?? ""));
		}

		bool IsOnForceFeedbackPage(Control control)
		{
			for (var c = control; c != null; c = c.Parent)
				if (c == ForceFeedbackTabPage)
					return true;
			return false;
		}

		public void UpdateForceFeedBack()
		{
			if (MainForm.Current.Main.ControllerIndex == -1)
				return;
			SendVibration(MappedTo, LeftMotorTestTrackBar.Value, RightMotorTestTrackBar.Value);
			//UnsafeNativeMethods.Enable(false);
			//UnsafeNativeMethods.Enable(true);
		}

		/// <summary>Sends what the Test sliders ask for, by every route this tab actually uses.</summary>
		/// <remarks>
		/// The test has to exercise the same path a game would, or it tests something nobody uses. That
		/// is two paths, and a tab can be using both: the force this program drives on the mapped device,
		/// and the force passed on to a real controller whose motors are reachable no other way.
		///
		/// It read a place by tab number through the emulator's own XInput library, which is neither the
		/// place the tab's controller is in nor a library that is always loaded, so it usually did nothing
		/// at all.
		/// </remarks>
		/// <param name="mapTo">The controller whose motors are tested.</param>
		/// <param name="left">The left slider, 0 to 100.</param>
		/// <param name="right">The right slider, 0 to 100.</param>
		void SendVibration(MapTo mapTo, int left, int right)
		{
			var game = SettingsManager.CurrentGame;
			if (game == null)
				return;
			var largeMotor = (byte)ConvertHelper.ConvertRange(0, 100, byte.MinValue, byte.MaxValue, left);
			var smallMotor = (byte)ConvertHelper.ConvertRange(0, 100, byte.MinValue, byte.MaxValue, right);
			// Into the same place a game's rumble arrives, so everything downstream of it is exercised:
			// the mapped device this program drives, and the pass-through to a real controller.
			if (((EmulationType)game.EmulationType).HasFlag(EmulationType.Virtual))
				Global.DHelper.SetVibration(mapTo, largeMotor, smallMotor, 0);
			// Straight to the real controller when nothing is being emulated, because then there is no
			// rumble arriving for anything to pass on. Asked of Windows' own XInput rather than the one
			// this program can put in a game's path: the force has to reach the device, not the emulation.
			PadSetting ps;
			var place = AppHelper.GetForcePassThroughPlace(mapTo, out ps);
			if (place >= 0 && !((EmulationType)game.EmulationType).HasFlag(EmulationType.Virtual))
				// Scaled by the strengths, the same as a game's rumble is, or the test would say the
				// motors do something they will not do once a game is running.
				SystemXInput.SetVibration(place,
					(ushort)(ps.ApplyForceStrength(largeMotor, true) * 257),
					(ushort)(ps.ApplyForceStrength(smallMotor, false) * 257),
					TimeSpan.FromMilliseconds(DInputHelper.XiAnswerMs));
		}

		/// <summary>Stops the motors the Test sliders set, on every controller the page has shown, through the path the sliders set them by.</summary>
		/// <remarks>
		/// The sliders are put at nought and the stop is sent by <see cref="SendVibration"/>. It is sent here as well as
		/// by the sliders' own handler, which sends only while a controller tab is shown. A controller shown before keeps
		/// its sliders in its view, and its motors run on until stopped here.
		/// </remarks>
		public bool StopTestVibration()
		{
			var stopped = false;
			foreach (var pair in _Views)
			{
				if (pair.Key == MappedTo || (pair.Value.LeftMotor == 0 && pair.Value.RightMotor == 0))
					continue;
				pair.Value.LeftMotor = 0;
				pair.Value.RightMotor = 0;
				SendVibration(pair.Key, 0, 0);
				stopped = true;
			}
			if (LeftMotorTestTrackBar.Value == 0 && RightMotorTestTrackBar.Value == 0)
				return stopped;
			LeftMotorTestTrackBar.Value = 0;
			RightMotorTestTrackBar.Value = 0;
			SendVibration(MappedTo, 0, 0);
			return true;
		}

		void AxisToDPadOffsetTrackBar_ValueChanged(object sender, EventArgs e)
		{
			UpdateAxisToDPadChart();
		}

		void AxisToDPadDeadZoneTrackBar_ValueChanged(object sender, EventArgs e)
		{
			UpdateAxisToDPadChart();
		}

		/// <summary>Draws the Axis to D-Pad chart for the sliders, as the values they store.</summary>
		void UpdateAxisToDPadChart()
		{
			Func<TrackBar, string, int> stored = (bar, key) => Convert.ToInt32(bar.Value / 100F * SettingsManager.TrackBarFullScale(key));
			AxisToDPadChart.SetSettings(stored(AxisToDPadDeadZoneTrackBar, SettingName.AxisToDPadDeadZone),
				stored(AxisToDPadOffsetTrackBar, SettingName.AxisToDPadOffset));
		}

		void ClearPresetButton_Click(object sender, EventArgs e)
		{
			ClearAll();
		}

		bool ClearAll()
		{
			var description = Attributes.GetDescription(MappedTo);
			var text = string.Format(UiLanguage.T("PadControl.DoYouWantToClearAll", "Do you want to clear all {0} settings?"), description);
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			var result = form.ShowForm(text, UiLanguage.T("PadControl.ClearControllerSettings", "Clear Controller Settings"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
			if (result != DialogResult.Yes)
				return false;
			SettingsManager.Current.LoadPadSettingsIntoSelectedDevice(MappedTo, GetSelectedSetting(), null);
			return true;
		}

		void ResetPresetButton_Click(object sender, EventArgs e)
		{
			var description = Attributes.GetDescription(MappedTo);
			var text = string.Format(UiLanguage.T("PadControl.DoYouReallyWantToReset", "Do you really want to reset all {0} settings?"), description);
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			var result = form.ShowForm(text, UiLanguage.T("PadControl.ResetControllerSettings", "Reset Controller Settings"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
			if (result == DialogResult.Yes)
			{
				//MainForm.Current.ReloadXinputSettings();
			}
		}

		private void AutoPresetButton_Click(object sender, EventArgs e)
		{
			var ud = GetSelectedDevice();
			if (ud == null)
				return;
			var description = Attributes.GetDescription(MappedTo);
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			var buttons = MessageBoxButtons.YesNo;
			var text = string.Format(UiLanguage.T("PadControl.DoYouWantToFillAll", "Do you want to fill all {0} settings automatically?"), description);
			if (!AutoMapHelper.CanGetAutoPreset(ud))
			{
				text = string.Format(UiLanguage.T("PadControl.DeviceIsOfflinePleaseConnectDevice", "Device is offline. Please connect device to fill all {0} settings automatically."), description);
				buttons = MessageBoxButtons.OK;
			}
			var result = form.ShowForm(text, UiLanguage.T("PadControl.AutoControllerSettings", "Auto Controller Settings"), buttons, MessageBoxIcon.Question);
			if (result != DialogResult.Yes)
				return;
			string note;
			var padSetting = AutoMapHelper.GetAutoPreset(ud, out note);
			// Load created setting.
			SettingsManager.Current.LoadPadSettingsIntoSelectedDevice(MappedTo, GetSelectedSetting(), padSetting);
			// Says whether SDL's controller database or x360ce's own guess filled it.
			MainForm.Current.StatusTimerLabel.Text = note;
		}

		#region SDL page

		/// <summary>The SDL page: the mapping Auto gives the selected device, from x360ce's controller database and SDL's.</summary>
		internal TabPage SdlTabPage;
		SdlUserControl SdlPanel;

		/// <summary>
		/// Draws the SDL page for the controller shown, when it is the page selected: as it is selected, and as another
		/// controller is shown on it. The state updates draw it too, but only at their next pass, which would leave the
		/// controller shown before on it until then.
		/// </summary>
		void UpdateSdlPage()
		{
			if (PadTabControl.SelectedTab == SdlTabPage)
				SdlPanel.UpdateFrom(GetSelectedDevice(), GetSelectedPadSetting());
		}

		/// <summary>Fills every mapping box as the SDL page shows it, from x360ce's row and SDL's, and leaves the controller's other settings as they are.</summary>
		/// <remarks>A box the rows leave empty is emptied, so nothing mapped before stays beside the databases' mapping.</remarks>
		void SdlPanel_ApplyClicked(object sender, EventArgs e)
		{
			var sdl = SdlPanel.Translation;
			var setting = GetSelectedSetting();
			var ps = sdl == null || setting == null ? null : CloneCurrentPadSetting();
			if (ps == null)
				return;
			foreach (var code in SdlConverter.MappingBoxes)
				SdlConverter.SetValue(ps, code, SdlConverter.GetValue(sdl.Setting, code));
			ps.PadSettingChecksum = ps.CleanAndGetCheckSum();
			SettingsManager.Current.LoadPadSettingsIntoSelectedDevice(MappedTo, setting, ps);
			MainForm.Current.StatusTimerLabel.Text = sdl.Note;
		}

		void SdlPanel_CopyClicked(object sender, EventArgs e)
		{
			SettingsManager.CopyPresetToClipboard(GetSelectedPadSetting(), SettingsManager.PresetFormat.Sdl, GetSelectedDevice());
			MainForm.Current.StatusTimerLabel.Text = UiLanguage.T("PadControl.CopiedAsSdlRow", "Copied this controller’s mapping as a row of SDL’s controller database.");
		}

		#endregion


		/// <summary> 
		/// Clean up any resources being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				// What these belong to lives as long as the program. Left subscribed, a page made and
				// let go of went on handling every change afterwards, on whichever thread had made it.
				Global.UpdateControlFromStates -= Global_UpdateControlFromStates;
				SettingsManager.OptionsData.Items.ListChanged -= Items_ListChanged;
				SettingsManager.Current.SettingChanged -= Current_SettingChanged;
				SettingsManager.UserSettings.Items.ListChanged -= UserSettings_Items_ListChanged;
			}
			if (disposing && (components != null))
			{
				_Imager.Dispose();
				components.Dispose();
			}
			base.Dispose(disposing);
		}

		/// <summary>
		/// Show or hide every navigation glyph on this controller picture at once.
		/// </summary>
		/// <returns>How many glyphs were switched.</returns>
		/// <remarks>Used by the debug panel to check glyph placement in a single look.</remarks>
		public int ShowAllNavImages(bool show)
		{
			if (XboxImage == null)
				return 0;
			_Imager.ShowAllMarks = show;
			_Imager.UpdateLights();
			return imageInfos.Count;
		}

		/// <summary>Puts the pointer on a mapping's box, or takes it off with null, and lights the box and its mark at once.</summary>
		void PointBox(MapCode? code)
		{
			_Imager.PointedBox = code;
			_Imager.UpdateLights();
		}

		private void PassThroughCheckBox_CheckedChanged(object sender, EventArgs e)
		{
			UpdatePassThroughRelatedControls();
		}

		private void ForcesPassThroughCheckBox_CheckedChanged(object sender, EventArgs e)
		{
			UpdatePassThroughRelatedControls();
		}

		private void GameControllersButton_Click(object sender, EventArgs e)
		{
			var path = System.Environment.GetFolderPath(Environment.SpecialFolder.System);
			path += "\\joy.cpl";
			ControlsHelper.OpenPath(path);
		}


		LoadPresetsForm presetForm;

		private void LoadPresetButton_Click(object sender, EventArgs e)
		{
			ShowPresetForm();
		}

		void ShowPresetForm()
		{
			if (presetForm == null)
			{
				presetForm = new LoadPresetsForm();
				presetForm.Owner = MainForm.Current;
			}
			presetForm.StartPosition = FormStartPosition.CenterParent;
			presetForm.InitForm(GetSelectedDevice());
			ControlsHelper.CheckTopMost(presetForm);
			var result = presetForm.ShowDialog();
			if (result == DialogResult.OK)
			{
				var ps = presetForm.SelectedItem;
				if (ps != null)
				{
					SettingsManager.Current.LoadPadSettingsIntoSelectedDevice(MappedTo, GetSelectedSetting(), ps);
					if (!string.IsNullOrEmpty(presetForm.SelectedNote))
						MainForm.Current.StatusTimerLabel.Text = presetForm.SelectedNote;
				}
			}
			presetForm.UnInitForm();
		}

		#region Mapped Devices

		private void AddMapButton_Click(object sender, EventArgs e)
		{
			var game = SettingsManager.CurrentGame;
			// Return if game is not selected.
			if (game == null)
				return;
			// Show form which allows to select device.
			var selectedUserDevices = MainForm.Current.ShowDeviceForm();
			// Return if no devices were selected.
			if (selectedUserDevices == null || selectedUserDevices.Length == 0)
				return;
			MapDevices(game, selectedUserDevices);
		}

		/// <summary>Asks whether devices already on another tab are moved here or copied: Yes moves them, No copies them, anything else adds nothing.</summary>
		/// <remarks>Given the question, shown in bold, and what each answer does under it. A test replaces it, since the real one opens a window.</remarks>
		public static Func<string, string, DialogResult> AskMoveOrCopy = AskAboutSharedDevices;

		static DialogResult AskAboutSharedDevices(string heading, string text)
		{
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			ControlsHelper.CheckTopMost(form);
			var answer = form.ShowForm(text, UiLanguage.T("PadControl.DeviceAlreadyOnAController", "Device already on a controller"),
				MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
				MessageBoxDefaultButton.Button1,
				new[] { UiLanguage.T("PadControl.Move", "&Move"), UiLanguage.T("PadControl.Copy", "&Copy") }, heading);
			form.Dispose();
			return answer;
		}

		/// <summary>The devices already on another tab of the game, each with the tabs it is on.</summary>
		/// <remarks>A device already on this tab is left out: adding it again changes nothing.</remarks>
		static List<KeyValuePair<string, MapTo[]>> SharedDevices(UserGame game, MapTo mappedTo, UserDevice[] devices)
		{
			var shared = new List<KeyValuePair<string, MapTo[]>>();
			foreach (var ud in devices)
			{
				var tabs = SettingsManager.GetDeviceTabs(game.FileName, ud.InstanceGuid);
				if (tabs.Length == 0 || tabs.Contains(mappedTo))
					continue;
				var name = string.IsNullOrEmpty(ud.ProductName) ? ud.InstanceName : ud.ProductName;
				shared.Add(new KeyValuePair<string, MapTo[]>(name, tabs));
			}
			return shared;
		}

		/// <summary>The question Add asks, shown in bold, or null when no device is on another tab.</summary>
		public static string SharedDeviceHeading(UserGame game, MapTo mappedTo, UserDevice[] devices)
		{
			var shared = SharedDevices(game, mappedTo, devices);
			return shared.Count == 0 ? null : string.Format(UiLanguage.T("PadControl.MoveOrCopy", "Move or Copy {0}?"), string.Join(", ", shared.Select(x => x.Key)));
		}

		/// <summary>What Add says under the question: what each answer does. Null when no device is on another tab.</summary>
		public static string SharedDeviceQuestion(UserGame game, MapTo mappedTo, UserDevice[] devices)
		{
			var shared = SharedDevices(game, mappedTo, devices);
			if (shared.Count == 0)
				return null;
			var from = string.Join(", ", shared.SelectMany(x => x.Value).Distinct().OrderBy(x => x)
				.Select(x => Attributes.GetDescription(x)));
			return string.Format(UiLanguage.T("PadControl.MoveAddHereAndRemoveFrom", "Move - add here and remove from {0}."), from) + Environment.NewLine
				+ UiLanguage.T("PadControl.CopyAddHereAndLeaveOthers", "Copy - add here and leave others.");
		}

		/// <summary>Asks whether Xbox controllers picked through DirectInput are added through Raw Input instead: Yes uses Raw Input, No adds the rows picked, anything else adds nothing.</summary>
		/// <remarks>Given the question, shown in bold, and what each answer does under it. A test replaces it, since the real one opens a window.</remarks>
		public static Func<string, string, DialogResult> AskRawInput = AskAboutRawInput;

		static DialogResult AskAboutRawInput(string heading, string text)
		{
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			ControlsHelper.CheckTopMost(form);
			var answer = form.ShowForm(text, UiLanguage.T("PadControl.XboxControllerThroughDirectInput", "Xbox controller through DirectInput"),
				MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning,
				MessageBoxDefaultButton.Button1,
				new[] { UiLanguage.T("PadControl.UseRawInput", "Use &Raw Input"), UiLanguage.T("PadControl.AddDirectInput", "Add &DirectInput") }, heading);
			form.Dispose();
			return answer;
		}

		/// <summary>The devices to add, with each Xbox controller picked through DirectInput swapped for its Raw Input row when the person says so; null when they cancel.</summary>
		/// <remarks>
		/// Windows feeds an Xbox controller's DirectInput row only to the program in front, so the controller works on this
		/// program's pages and does nothing in the game (<see cref="DInput.XInputPlaces.ReadsOnlyInFront"/>). Asked only when
		/// the controller has a Raw Input row to offer instead.
		/// </remarks>
		public static UserDevice[] PreferRawInput(UserDevice[] devices)
		{
			var all = SettingsManager.UserDevices.ItemsToArraySynchronized();
			var twins = devices.Select(x => DInput.XInputPlaces.ReadsOnlyInFront(x) ? x.RawInputTwin(all) : null).ToArray();
			if (twins.All(x => x == null))
				return devices;
			var names = string.Join(", ", devices.Where((x, i) => twins[i] != null)
				.Select(x => string.IsNullOrEmpty(x.ProductName) ? x.InstanceName : x.ProductName).Distinct());
			var answer = AskRawInput(string.Format(UiLanguage.T("PadControl.AddThroughRawInputInstead", "Add {0} through Raw Input instead?"), names),
				UiLanguage.T("PadControl.XboxReadsOnlyInFront",
					"Windows lets only the program in front read an Xbox controller through DirectInput, so it stops working once a game is in front. Raw Input keeps working.\r\n"
					+ "Use Raw Input - add the controller’s Raw Input row.\r\n"
					+ "Add DirectInput - add the row picked, which works only while x360ce is in front."));
			if (answer == DialogResult.Yes)
				return devices.Select((x, i) => twins[i] ?? x).Distinct().ToArray();
			if (answer == DialogResult.No)
				return devices;
			return null;
		}

		/// <summary>Maps the devices to this controller for the game and selects the first of them.</summary>
		/// <remarks>
		/// A device just added is the one the person means to set up next. The list kept whatever row
		/// was selected before, so with a device already mapped the new one arrived unselected and the
		/// page went on showing the old one's settings until it was picked by hand.
		///
		/// A device already on another tab of the game is asked about first: moved here, copied, or
		/// not added.
		/// </remarks>
		public void MapDevices(UserGame game, UserDevice[] devices)
		{
			devices = PreferRawInput(devices);
			if (devices == null)
				return;
			var copy = false;
			var question = SharedDeviceQuestion(game, MappedTo, devices);
			if (question != null)
			{
				var answer = AskMoveOrCopy(SharedDeviceHeading(game, MappedTo, devices), question);
				if (answer != DialogResult.Yes && answer != DialogResult.No)
					return;
				copy = answer == DialogResult.No;
			}
			SettingsManager.MapGamePadDevices(game, MappedTo, devices,
				SettingsManager.Options.HidHideConfigureAutomatically, copy);
			// Selecting the row loads its settings into the page and saves the page into it.
			ShowHideAndSelectGridRows(devices[0].InstanceGuid);
		}

		private void RemoveMapButton_Click(object sender, EventArgs e)
		{
			var game = SettingsManager.CurrentGame;
			// Return if game is not selected.
			if (game == null)
				return;
			var setting = GetSelectedSetting();
			SettingsManager.UnMapGamePadDevices(game, setting,
				SettingsManager.Options.HidHideConfigureAutomatically);
		}

		void UpdateGridButtons()
		{
			ControlsHelper.SetEnabled(RemoveMapButton, MappedDevicesDataGridView.SelectedRows.Count > 0);
		}

		/// <summary>Shows the XInput places again, sized to what they now say.</summary>
		/// <remarks>
		/// The place text is made while the table paints and stored nowhere, so the column that
		/// sizes itself to its cells never saw a change and kept the width of the first paint; a
		/// device reaching several places was cut off. Measured again whenever the places can have
		/// moved, which is whenever the device list has been read.
		/// </remarks>
		public void RefreshPlaces()
		{
			// Asked of the thread: the control's own InvokeRequired is false while it has no handle.
			if (ControlsHelper.InvokeRequired)
			{
				ControlsHelper.BeginInvoke(RefreshPlaces);
				return;
			}
			if (IsDisposed)
				return;
			MappedDevicesDataGridView.AutoResizeColumn(XInputPlaceColumn.Index);
			MappedDevicesDataGridView.Invalidate();
		}

		/// <summary>The tooltip of a row's Enabled box when its device is unticked on the Devices page.</summary>
		const string SwitchedOffOnDevicesPage = "Switched off on the Devices page";

		private void MappedDevicesDataGridView_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			var item = AppHelper.BoundItem<Engine.Data.UserSetting>(grid, e.RowIndex);
			if (item is null)
				return;
			var column = grid.Columns[e.ColumnIndex];
			// A setting can outlive the device it maps to, so the device is null for a mapping whose device is gone.
			var device = SettingsManager.GetDevice(item.InstanceGuid);
			// Tinted by the source the device is read through, as on the Devices page.
			e.CellStyle.BackColor = AppHelper.GetInputSourceTint(device);
			if (column == ActivityColumn)
			{
				DeviceActivity activity;
				if (device != null && _Activity.TryGetValue(device.InstanceGuid, out activity) && activity.Active)
				{
					e.CellStyle.BackColor = e.CellStyle.SelectionBackColor = PadControlImager.LightColor(NavImageType.Active);
				}
				return;
			}
			if (column == IsOnlineColumn)
			{
				e.Value = AppHelper.GetOnlineIcon(item.IsOnline);
			}
			else if (column == IsEnabledColumn)
			{
				// A device unticked on the Devices page is left out of every game, whatever its box here says.
				var off = device != null && !device.IsEnabled;
				grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = off ? UiLanguage.T("PadControl.SwitchedOffOnDevicesPage", SwitchedOffOnDevicesPage) : "";
				if (off)
				{
					e.CellStyle.BackColor = SystemColors.Control;
					// The darker grey, which the selected text reads on in both themes.
					e.CellStyle.SelectionBackColor = SystemColors.ControlDarkDark;
				}
			}
			else if (column == ConnectionClassColumn)
			{
				// A mapping whose device is gone has an unknown connection class.
				e.Value = AppHelper.GetConnectionClassIcon(device?.ConnectionClass ?? Guid.Empty);
			}
			else
			{
				var text = DeviceText(column, item, device);
				if (text != null)
					e.Value = text;
				// A name too long for the narrow list ends in "..." and is read in full from the mouse.
				if (column == ProductNameColumn)
					grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = text;
			}
		}

		/// <summary>What a column of the mapped devices list says about a mapping and its device; null for a column that shows no text of its own.</summary>
		string DeviceText(DataGridViewColumn column, UserSetting item, UserDevice device)
		{
			if (column == XInputPlaceColumn)
				return AppHelper.GetXInputPlaces(device);
			// Hide device Instance GUID from public eyes. Show part of checksum.
			if (column == InstanceIdColumn)
				return EngineHelper.GetID(item.InstanceGuid);
			if (column == SourceColumn)
				return AppHelper.GetInputSourceName(device);
			if (column == ScriptNameColumn)
			{
				int number;
				return _deviceNumbers.TryGetValue(item, out number) ? "c" + item.MapTo + ".d" + number : "";
			}
			// Hide device Setting GUID from public eyes. Show part of checksum.
			if (column == SettingIdColumn)
				return EngineHelper.GetID(item.PadSettingChecksum);
			if (column == VendorNameColumn)
				return device == null ? "" : device.DevManufacturer;
			// The device's name as it is now: the setting keeps the one the device had when it was mapped.
			if (column == ProductNameColumn)
				return device != null && !string.IsNullOrEmpty(device.ProductName) ? device.ProductName : item.ProductName;
			return null;
		}

		/// <summary>The columns of the mapped devices list that the details panel names, in the order it lists them.</summary>
		DataGridViewColumn[] DetailColumns
		{
			get
			{
				return new DataGridViewColumn[]
				{
					VendorNameColumn, ProductNameColumn, InstanceIdColumn, SettingIdColumn, SourceColumn, CompletionColumn,
					IsOnlineColumn, ConnectionClassColumn, XInputPlaceColumn, ScriptNameColumn,
				};
			}
		}

		/// <summary>Sets up the details panel: a grid of names and values below the list, in the theme's darker colour, which only reads.</summary>
		void InitDeviceDetails()
		{
			var grid = DeviceDetailsDataGridView;
			JocysCom.ClassLibrary.Controls.ControlsHelper.ApplyBorderStyle(grid);
			ShowDetailColors();
			// A grid is as tall as the rows it holds, which it cannot tell its table: the table's row is as tall as the grid.
			grid.RowHeightChanged += (s, e) => FitDetailsHeight();
			// Only the list's selection is a selection: a click on the details marks nothing.
			grid.SelectionChanged += (s, e) => grid.ClearSelection();
			// The names and the Yes and No are set when a device is selected, so a language switched after that leaves them in the old one.
			// Run after the switch has translated the grid's headings, which the names are read from.
			EventHandler languageChanged = (s, e) => { if (IsHandleCreated) BeginInvoke(new Action(UpdateDeviceDetails)); };
			UiLanguage.Changed += languageChanged;
			Disposed += (s, e) => UiLanguage.Changed -= languageChanged;
			// The list's face is its whole rectangle, so its four rounded corners are alike: the first row has no line above it.
			grid.CellPainting += (s, e) =>
			{
				if (e.RowIndex == 0)
					e.AdvancedBorderStyle.Top = DataGridViewAdvancedCellBorderStyle.None;
			};
		}

		/// <summary>Draws the details panel in the theme's colours: the darker panel colour, the names in the dimmer text colour.</summary>
		void ShowDetailColors()
		{
			var grid = DeviceDetailsDataGridView;
			grid.BackgroundColor = SystemColors.ControlLight;
			SetCellColors(grid.DefaultCellStyle, SystemColors.ControlLight, SystemColors.ControlText);
			SetCellColors(DetailNameColumn.DefaultCellStyle, SystemColors.ControlLight, SystemColors.GrayText);
			DetailNameColumn.DefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
		}

		/// <summary>Gives a cell style one colour for a cell, selected or not.</summary>
		static void SetCellColors(DataGridViewCellStyle style, Color back, Color fore)
		{
			style.BackColor = style.SelectionBackColor = back;
			style.ForeColor = style.SelectionForeColor = fore;
		}

		/// <summary>Makes the details panel's rows: one for each of <see cref="DetailColumns"/>, the AHK name only while scripts are allowed.</summary>
		void ShowDetailRows()
		{
			var grid = DeviceDetailsDataGridView;
			var columns = DetailColumns.Where(x => x != ScriptNameColumn || SettingsManager.Options.AllowAutoHotkeyScripts).ToArray();
			grid.Rows.Clear();
			foreach (var column in columns)
				grid.Rows[grid.Rows.Add("", "")].Tag = column;
			FitDetailsHeight();
		}

		/// <summary>Makes the details panel as tall as its rows.</summary>
		void FitDetailsHeight()
		{
			var grid = DeviceDetailsDataGridView;
			var height = grid.Height - grid.ClientSize.Height + grid.Rows.GetRowsHeight(DataGridViewElementStates.Visible);
			if (grid.Height != height)
				grid.Height = height;
		}

		/// <summary>The text of a row of the details panel: the pair the list shows in a column, or says in an icon.</summary>
		string DetailText(DataGridViewColumn column, UserSetting item, UserDevice device)
		{
			if (column == IsOnlineColumn)
				return item.IsOnline ? UiLanguage.T("PadControl.Yes", "Yes") : UiLanguage.T("PadControl.No", "No");
			if (column == ConnectionClassColumn)
				return device == null || device.ConnectionClass == Guid.Empty
					? "" : JocysCom.ClassLibrary.IO.DeviceDetector.GetClassDescription(device.ConnectionClass);
			if (column == CompletionColumn)
				return item.Completion.ToString();
			return DeviceText(column, item, device);
		}

		/// <summary>The names the details panel's rows should have now, in the language shown.</summary>
		internal string[] DetailHeaderNames()
		{
			return DeviceDetailsDataGridView.Rows.Cast<DataGridViewRow>().Select(x => (DataGridViewColumn)x.Tag)
				.Select(column => column == IsOnlineColumn || column == ConnectionClassColumn ? column.ToolTipText : column.HeaderText).ToArray();
		}

		/// <summary>Shows the selected device's details: each pair of what the list leaves out, as the list's columns would say it.</summary>
		internal void UpdateDeviceDetails()
		{
			var setting = GetSelectedSetting();
			var device = setting == null ? null : SettingsManager.GetDevice(setting.InstanceGuid);
			foreach (DataGridViewRow row in DeviceDetailsDataGridView.Rows)
			{
				var column = (DataGridViewColumn)row.Tag;
				// An icon column's full name is its tooltip; the others say it in their heading.
				var name = column == IsOnlineColumn || column == ConnectionClassColumn ? column.ToolTipText : column.HeaderText;
				var value = setting == null ? "" : DetailText(column, setting, device);
				if ((string)row.Cells[DetailNameColumn.Index].Value != name)
					row.Cells[DetailNameColumn.Index].Value = name;
				if ((string)row.Cells[DetailValueColumn.Index].Value != value)
					row.Cells[DetailValueColumn.Index].Value = value;
			}
		}

		public event EventHandler<EventArgs<UserSetting>> OnSettingChanged;

		private void MappedDevicesDataGridView_SelectionChanged(object sender, EventArgs e)
		{
			// While rows come and go the grid moves its selection several times; the one that
			// stands once they are in place is announced by the rebuild itself.
			if (_RowsUpdating)
				return;
			AnnounceSelection();
		}

		/// <summary>Whether a selection has been put on the page yet, and which row with which settings.</summary>
		bool _Announced;
		UserSetting _AnnouncedSetting;
		Guid _AnnouncedChecksum;

		/// <summary>Loads the selected device's settings into the form and tells the listeners, when they are not there already.</summary>
		/// <remarks>The grid raises its selection whenever it is bound, given its window or shown, with the same row selected.</remarks>
		void AnnounceSelection()
		{
			var setting = GetSelectedSetting();
			if (!_Announced || setting != _AnnouncedSetting || (setting != null && setting.PadSettingChecksum != _AnnouncedChecksum))
			{
				var padSetting = setting == null
					? null
					: SettingsManager.GetPadSetting(setting.PadSettingChecksum);
				SettingsManager.Current.LoadPadSettingsIntoSelectedDevice(MappedTo, setting, padSetting);
				_Announced = true;
				_AnnouncedSetting = setting;
				_AnnouncedChecksum = setting == null ? Guid.Empty : setting.PadSettingChecksum;
				OnSettingChanged?.Invoke(this, new EventArgs<UserSetting>(setting));
			}
			UpdateGridButtons();
			UpdateDeviceDetails();
			UpdateForceFeedbackTitle();
			UpdateEffectDescription();
			UpdateForceSource();
			UpdateWheelTabs(GetSelectedDevice());
		}

		/// <summary>The Force Feedback page's title, naming the other tabs the selected device is on.</summary>
		/// <remarks>
		/// Each tab's Enable switch decides whether that tab's game rumbles the device, so a device on two
		/// tabs is felt from every switched-on tab where it is on. The title says where else it is, and the
		/// Force Source box says which of them it plays and whose settings shape it.
		/// </remarks>
		public static string ForceFeedbackTitle(MapTo[] otherTabs)
		{
			if (otherTabs == null || otherTabs.Length == 0)
				return UiLanguage.T("PadControl.ForceFeedbackTitle", "Force Feedback");
			var format = otherTabs.Length == 1
				? UiLanguage.T("PadControl.ForceFeedbackSharedWithController", "Force Feedback - Shared with Controller {0}")
				: UiLanguage.T("PadControl.ForceFeedbackSharedWithControllers", "Force Feedback - Shared with Controllers {0}");
			return string.Format(format, string.Join(", ", otherTabs.Select(x => ((int)x).ToString())));
		}

		/// <summary>Shows on the Force Feedback page which other tabs the selected device is on.</summary>
		void UpdateForceFeedbackTitle()
		{
			ControlsHelper.SetText(ForceFeedbackGroupBox, "{0}", ForceFeedbackTitle(OtherTabs(GetSelectedSetting())));
		}

		/// <summary>The other controller tabs of the current game the row's controller is on, lowest first.</summary>
		/// <remarks>
		/// The controller counts with its twin, the same controller read through another source (<see cref="UserDevice.IsTwinOf"/>):
		/// a Raw Input row on one tab and its DirectInput twin on another drive the same motors.
		/// </remarks>
		MapTo[] OtherTabs(UserSetting setting)
		{
			var game = SettingsManager.CurrentGame;
			if (game == null || setting == null)
				return new MapTo[0];
			var devices = new HashSet<Guid> { setting.InstanceGuid };
			var ud = SettingsManager.GetDevice(setting.InstanceGuid);
			if (ud != null)
				foreach (var device in SettingsManager.UserDevices.ItemsToArraySynchronized())
					if (ud.IsTwinOf(device))
						devices.Add(device.InstanceGuid);
			return devices
				.SelectMany(x => SettingsManager.GetDeviceTabs(game.FileName, x))
				.Where(x => x != MappedTo)
				.Distinct()
				.OrderBy(x => x)
				.ToArray();
		}

		private void MappedDevicesDataGridView_CellClick(object sender, DataGridViewCellEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			var column = grid.Columns[e.ColumnIndex];
			// If user clicked on the CheckBox column then...
			if (column == IsEnabledColumn)
			{
				var row = grid.Rows[e.RowIndex];
				var item = (Engine.Data.UserSetting)row.DataBoundItem;
				// Changed check (enabled state) of the current item.
				item.IsEnabled = !item.IsEnabled;
				// An unticked device is not used by the game, so it is not hidden from it either.
				var game = SettingsManager.CurrentGame;
				if (game != null && SettingsManager.Options.HidHideConfigureAutomatically)
					SettingsManager.HideMappedDevices(game, item.InstanceGuid);
			}
		}

		#endregion

		/// <summary>Turns the controller on or off for the game as the box is ticked; the page sets the box to the game's own value without changing the game.</summary>
		private void EnableButton_CheckedChanged(object sender, EventArgs e)
		{
			var game = SettingsManager.CurrentGame;
			// If no game selected then the box stays unticked.
			if (game == null)
			{
				EnableButton.Checked = false;
				return;
			}
			var flag = AppHelper.GetMapFlag(MappedTo);
			var on = ((MapToMask)game.EnableMask & flag) != 0;
			if (EnableButton.Checked != on)
				SettingsManager.SetTabEnabled(game, MappedTo, EnableButton.Checked);
		}

		#region Plugin device tab

		/// <summary>The tab of the plugin device selected on this page; null while it has none.</summary>
		TabPage PluginTabPage;

		/// <summary>What the plugin device's tab holds.</summary>
		PluginDeviceUserControl PluginPanel;

		/// <summary>When the plugin device's status was last read, by <see cref="Environment.TickCount"/>.</summary>
		int _pluginStatusTick;

		/// <summary>Shows the tab of the selected device when it is a plugin device with settings or a control, and reads its status once a second.</summary>
		void UpdatePluginTab(UserDevice ud)
		{
			var manager = Plugins.PluginManager.Current;
			// An export describes the program as every computer has it; a plugin device's tab is this computer's.
			var type = ud != null && ud.InputSourceType == (int)InputSourceType.Plugin && manager != null && Program.ExportUiFolder == null
				? Plugins.PluginDevices.FindType(ud, manager)
				: null;
			var device = type == null || Global.DHelper == null ? null : Global.DHelper.GetPluginDevice(ud.InstanceGuid);
			ShowPluginTab(ud == null ? Guid.Empty : ud.InstanceGuid, type, device);
			if (PluginPanel != null && unchecked(Environment.TickCount - _pluginStatusTick) >= 1000)
			{
				_pluginStatusTick = Environment.TickCount;
				PluginPanel.RefreshStatus();
			}
		}

		/// <summary>Shows a plugin device's tab, last and named after the device, or takes it away.</summary>
		/// <remarks>
		/// The tab is made again when the device, its kind or the plugin instance the engine reads changes, so the plugin's
		/// own control always works the instance that is read. A device with neither settings nor a control, a kind
		/// switched off after it failed, and any other device have no tab.
		/// </remarks>
		/// <param name="instanceGuid">The device, as the device list knows it.</param>
		/// <param name="type">The device's kind, or null when it is not a plugin device.</param>
		/// <param name="device">The plugin instance the engine reads for it, or null while it reads none.</param>
		public void ShowPluginTab(Guid instanceGuid, Plugins.PluginDeviceType type, x360ce.Plugins.IPluginDevice device)
		{
			var show = type != null && !type.Faulted && type.HasTab;
			var panel = PluginPanel;
			if (show && panel != null && panel.InstanceGuid == instanceGuid && panel.Type == type && panel.Device == device)
				return;
			// Same device toggled on/off (engine reader created or disposed): keep the existing TabPage in place so the tab never disappears and reappears.
			if (show && PluginTabPage != null && panel != null && panel.InstanceGuid == instanceGuid && panel.Type == type)
			{
				var subTab = panel.SelectedSubTabIndex;
				PluginTabPage.SuspendLayout();
				try
				{
					PluginTabPage.Controls.Remove(panel);
					panel.Dispose();
					PluginPanel = new PluginDeviceUserControl(instanceGuid, type, device, Plugins.PluginSettings.Current) { Dock = DockStyle.Fill };
					PluginPanel.SelectSubTab(subTab);
					PluginTabPage.Controls.Add(PluginPanel);
					JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(PluginTabPage);
				}
				finally
				{
					PluginTabPage.ResumeLayout(true);
				}
				return;
			}
			// A tab made again while it is open stays open.
			var selected = PluginTabPage != null && PadTabControl.SelectedTab == PluginTabPage;
			if (PluginTabPage != null)
			{
				PadTabControl.TabPages.Remove(PluginTabPage);
				PluginTabPage.Dispose();
				PluginTabPage = null;
				PluginPanel = null;
			}
			if (!show)
				return;
			PluginPanel = new PluginDeviceUserControl(instanceGuid, type, device, Plugins.PluginSettings.Current) { Dock = DockStyle.Fill };
			PluginTabPage = new TabPage { Name = nameof(PluginTabPage), Text = type.Name, AccessibleName = type.Name, BackColor = System.Drawing.SystemColors.Control, Padding = AppHelper.PagePadding };
			PluginTabPage.AccessibleDescription = "The settings of the plugin device mapped here, and the controls its plugin adds.";
			PluginTabPage.Controls.Add(PluginPanel);
			PadTabControl.TabPages.Add(PluginTabPage);
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(PluginTabPage);
			if (selected)
				PadTabControl.SelectedTab = PluginTabPage;
		}

		#endregion

		private void MapNameComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			var item = (Layout)MapNameComboBox.SelectedItem;
			UiLanguage.SetText(ButtonALabel, "Text", item.ButtonA);
			UiLanguage.SetText(ButtonBLabel, "Text", item.ButtonB);
			UiLanguage.SetText(ButtonBackLabel, "Text", item.ButtonBack);
			UiLanguage.SetText(ButtonGuideLabel, "Text", item.ButtonGuide);
			UiLanguage.SetText(ButtonStartLabel, "Text", item.ButtonStart);
			UiLanguage.SetText(ButtonXLabel, "Text", item.ButtonX);
			UiLanguage.SetText(ButtonYLabel, "Text", item.ButtonY);
			UiLanguage.SetText(DPadLabel, "Text", item.DPad);
			UiLanguage.SetText(DPadDownLabel, "Text", item.DPadDown);
			UiLanguage.SetText(DPadLeftLabel, "Text", item.DPadLeft);
			UiLanguage.SetText(DPadRightLabel, "Text", item.DPadRight);
			UiLanguage.SetText(DPadUpLabel, "Text", item.DPadUp);
			UiLanguage.SetText(LeftShoulderLabel, "Text", item.LeftShoulder);
			UiLanguage.SetText(LeftThumbAxisXLabel, "Text", item.LeftThumbAxisX);
			UiLanguage.SetText(LeftThumbAxisYLabel, "Text", item.LeftThumbAxisY);
			UiLanguage.SetText(LeftThumbButtonLabel, "Text", item.LeftThumbButton);
			UiLanguage.SetText(LeftThumbDownLabel, "Text", item.LeftThumbDown);
			UiLanguage.SetText(LeftThumbLeftLabel, "Text", item.LeftThumbLeft);
			UiLanguage.SetText(LeftThumbRightLabel, "Text", item.LeftThumbRight);
			UiLanguage.SetText(LeftThumbUpLabel, "Text", item.LeftThumbUp);
			UiLanguage.SetText(LeftTriggerLabel, "Text", item.LeftTrigger);
			UiLanguage.SetText(RightShoulderLabel, "Text", item.RightShoulder);
			UiLanguage.SetText(RightThumbAxisXLabel, "Text", item.RightThumbAxisX);
			UiLanguage.SetText(RightThumbAxisYLabel, "Text", item.RightThumbAxisY);
			UiLanguage.SetText(RightThumbButtonLabel, "Text", item.RightThumbButton);
			UiLanguage.SetText(RightThumbDownLabel, "Text", item.RightThumbDown);
			UiLanguage.SetText(RightThumbLeftLabel, "Text", item.RightThumbLeft);
			UiLanguage.SetText(RightThumbRightLabel, "Text", item.RightThumbRight);
			UiLanguage.SetText(RightThumbUpLabel, "Text", item.RightThumbUp);
			UiLanguage.SetText(RightTriggerLabel, "Text", item.RightTrigger);
		}

		private void ForceTypeComboBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			UpdateEffectDescription();
			UpdateForceControls();
		}

		/// <summary>Whether another tab's settings shape the selected device's force, as <see cref="UpdateForceSource"/> last worked it out.</summary>
		bool otherTabShapesForce;

		/// <summary>Greys out the force settings that do nothing: every setting that shapes the force while another tab's settings shape it, and the motor periods while the effect type is Constant, which has no period.</summary>
		/// <remarks>
		/// Enable, Pass Through, Send To and the Test sliders stay live on every tab: they belong to this tab's virtual
		/// controller, not to the device. Auto stays live too, and says why it does not start.
		/// </remarks>
		void UpdateForceControls()
		{
			var shapes = !otherTabShapesForce;
			var periodic = !(ForceTypeComboBox.SelectedItem is ForceEffectType)
				|| ((ForceEffectType)ForceTypeComboBox.SelectedItem & ~ForceEffectType._Type2) != ForceEffectType.Constant;
			var shaping = new Control[]
			{
				label1, ForceTypeComboBox, ForceSwapMotorCheckBox,
				OveralEffectsStengthLabel, ForceOverallTrackBar, ForceOverallTextBox,
				LeftMotorDirectionLabel, LeftMotorDirectionComboBox, LeftMotorStrengthLabel, LeftMotorStrengthTrackBar, LeftMotorStrengthTextBox,
				RightMotorDirectionLabel, RightMotorDirectionComboBox, RightMotorStrengthLabel, RightMotorStrengthTrackBar, RightMotorStrengthTextBox,
				ForceSpringEnableCheckBox, ForceSpringCarLabel, ForceSpringCarComboBox,
				ForceSpringStrengthLabel, ForceSpringStrengthTrackBar, ForceSpringStrengthTextBox,
				ForceSpringCentreLabel, ForceSpringCentreTrackBar, ForceSpringCentreTextBox,
				ForceSpringPeakLabel, ForceSpringPeakTrackBar, ForceSpringPeakTextBox,
				ForceSpringLighteningLabel, ForceSpringLighteningTrackBar, ForceSpringLighteningTextBox,
				ForceSpringDampingLabel, ForceSpringDampingTrackBar, ForceSpringDampingTextBox,
				ForceSpringSpeedLabel, ForceSpringSpeedTrackBar, ForceSpringSpeedTextBox,
			};
			foreach (var control in shaping)
				ControlsHelper.SetEnabled(control, shapes);
			var periods = new Control[]
			{
				MotorPeriodPresetLabel, MotorPeriodPresetComboBox,
				LeftMotorPeriodLabel, LeftMotorPeriodTrackBar, LeftMotorPeriodTextBox,
				RightMotorPeriodLabel, RightMotorPeriodTrackBar, RightMotorPeriodTextBox,
			};
			foreach (var control in periods)
				ControlsHelper.SetEnabled(control, shapes && periodic);
		}

		/// <summary>The routing, row and device the Force Source box was last written for.</summary>
		DInput.DeviceRouting forceSourceRouting;
		UserSetting forceSourceSetting;
		UserDevice forceSourceDevice;

		/// <summary>Shows the Force Source box while the selected controller is on another tab too, and greys out the settings another tab's settings overrule, when the routing or the selection changes.</summary>
		/// <remarks>Asked on every state update, so it costs a reference compare unless something changed.</remarks>
		void UpdateForceSource()
		{
			// The game this page shows, which the engine may not be emulating now.
			var routing = DInput.DeviceRouting.ForGame(SettingsManager.CurrentGame);
			var setting = GetSelectedSetting();
			var ud = GetSelectedDevice();
			if (routing == forceSourceRouting && setting == forceSourceSetting && ud == forceSourceDevice)
				return;
			forceSourceRouting = routing;
			forceSourceSetting = setting;
			forceSourceDevice = ud;
			var pad = (int)MappedTo - 1;
			var route = ForceRoute(routing, ud);
			otherTabShapesForce = route != null && route.SettingsPad >= 0 && route.SettingsPad != pad;
			// Only for a controller on another tab too. A device that no force reaches is not shown it either:
			// the effect description already says so.
			var shared = ud != null && OtherTabs(setting).Length > 0
				&& NoForceNote(ud,SettingsManager.UserDevices.ItemsToArraySynchronized()) == null;
			ControlsHelper.SetText(ForceSourceLabel, "{0}", shared ? ForceSourceNote(pad, route) : string.Empty);
			ForceSourceGroupBox.Visible = shared;
			UpdateForceControls();
		}

		/// <summary>What the Force Source box says: whose settings shape the device's force, and which controllers' force it plays.</summary>
		/// <param name="pad">This tab's pad index, 0 to 3.</param>
		/// <param name="route">Where the device's force comes from, as <see cref="ForceRoute"/> gives it, or null when it is on no switched-on tab.</param>
		public static string ForceSourceNote(int pad, DInput.DeviceForce route)
		{
			if (route == null)
				return UiLanguage.T("PadControl.ForceNotReachingDevice", "No force reaches this device: this controller tab is switched off for the current game, or the device is unticked in its list or on the Devices page.");
			var lines = new List<string>();
			if (route.SettingsPad == pad)
				lines.Add(UiLanguage.T("PadControl.ForceSettingsOnThisTab", "This is the lowest enabled controller tab the device is on, so these settings shape its force."));
			else if (route.SettingsPad >= 0)
				lines.Add(string.Format(UiLanguage.T("PadControl.ForceSettingsOnAnotherTab", "Controller {0} is the lowest enabled controller tab the device is on, so its settings shape the force. Change them there; here they are greyed out."), route.SettingsPad + 1));
			var pads = route.ForcePads.Select(x => (x + 1).ToString()).ToArray();
			if (pads.Length == 0)
				lines.Add(route.Spring
					? UiLanguage.T("PadControl.OnlyCenteringSpring", "No game force reaches it: Force Feedback Enable is off on every controller tab it is on. Only the centering spring holds it.")
					: UiLanguage.T("PadControl.NoGameForce", "No game force reaches it: Force Feedback Enable is off on every controller tab it is on."));
			else if (pads.Length == 1)
				lines.Add(string.Format(UiLanguage.T("PadControl.ForceFromOneController", "It plays Controller {0}’s force."), pads[0]));
			else
				lines.Add(string.Format(UiLanguage.T("PadControl.ForceFromSeveralControllers", "It plays the strongest force of Controllers {0} and {1}: each motor at the highest value any of them asks for."),
					string.Join(", ", pads, 0, pads.Length - 1), pads[pads.Length - 1]));
			return string.Join(Environment.NewLine + Environment.NewLine, lines);
		}

		/// <summary>What the Force Feedback page says for a device that no force feedback reaches, or null.</summary>
		/// <remarks>
		/// Raw Input only reads, so a Raw Input device's force goes through its DirectInput twin (<see cref="UserDevice.ForceTwin"/>),
		/// and the note is for one with no twin that takes it, such as an Xbox controller. A DirectInput device gets the note
		/// when its driver declares no force feedback, as Windows' own driver for a PlayStation 4 or 5 controller does; a
		/// DragonRise pad is the exception, rumbled by reports on its HID interface rather than by its driver's effects.
		/// A device whose capabilities were never read does not get it, nor does a plugin device, which takes its force through its
		/// plugin. Pass Through goes to an XInput place, not through the device's source, so it reaches an Xbox controller
		/// from either row.
		/// </remarks>
		/// <param name="devices">The devices listed, among which the twin is looked for.</param>
		public static string NoForceNote(UserDevice ud, IEnumerable<UserDevice> devices)
		{
			if (ud == null)
				return null;
			if (ud.InputSource == InputSourceType.RawInput)
				return ud.ForceTwin(devices) == null
					? UiLanguage.T("PadControl.RawInputForceNote",
						"No vibration or wheel forces reach this controller: Raw Input only reads, and its DirectInput side takes none. Pass Through reaches an Xbox controller.")
					: null;
			// A DragonRise pad is rumbled by reports on its HID interface, which its driver's
			// capabilities say nothing about, so no force reaches it only when it is neither.
			var caps = (SharpDX.DirectInput.DeviceFlags)ud.CapFlags;
			return ud.IsDirectInput && caps != 0
				&& !caps.HasFlag(SharpDX.DirectInput.DeviceFlags.Emulated)
				&& !caps.HasFlag(SharpDX.DirectInput.DeviceFlags.ForceFeedback)
				&& !DragonRiseRumble.Supports(ud)
				? UiLanguage.T("PadControl.DirectInputForceNote",
					"No vibration or wheel forces reach this controller: its driver takes none through DirectInput. Pass Through reaches an Xbox controller.")
				: null;
		}

		bool _showingNoForceNote;

		/// <summary>Shows what the chosen effect type does, or <see cref="NoForceNote"/> in its place for a device no force reaches.</summary>
		/// <remarks>Written when the effect type changes and when another device is selected, so neither leaves the other's text.</remarks>
		void UpdateEffectDescription()
		{
			var note = NoForceNote(GetSelectedDevice(), SettingsManager.UserDevices.ItemsToArraySynchronized());
			if (note != null)
			{
				_showingNoForceNote = true;
				EffectDescriptionLabel.Text = note;
				return;
			}
			if (_showingNoForceNote)
			{
				_showingNoForceNote = false;
				EffectDescriptionLabel.Text = string.Empty;
			}
			if (ForceTypeComboBox.SelectedItem == null)
				return;
			var type = (ForceEffectType)ForceTypeComboBox.SelectedItem;
			var list = new List<string>();
			if (type == ForceEffectType.Constant || type == ForceEffectType._Type2)
				list.Add(UiLanguage.T("PadControl.ConstantForceDescription", "Constant force type. Good for vibrating motors on game pads, and for wheels."));
			if (type.HasFlag(ForceEffectType.PeriodicSine))
				list.Add(UiLanguage.T("PadControl.SineWaveDescription", "Periodic 'Sine Wave' force type. Good for car/plane engine vibration."));
			if (type.HasFlag(ForceEffectType.PeriodicSawtooth))
				list.Add(UiLanguage.T("PadControl.SawtoothDescription", "Periodic 'Sawtooth Down Wave' force type. Good for gun recoil."));
			if (type.HasFlag(ForceEffectType._Type2))
				list.Add(UiLanguage.T("PadControl.AlternativeForceDescription", "Alternative implementation - two motors / actuators per effect."));
			EffectDescriptionLabel.Text = string.Format("{0} ({1}) - {2}", EffectText(type), (int)type, string.Join(" ", list));
		}

		private void CalibrateButton_Click(object sender, EventArgs e)
		{
			FileInfo fi;
			var error = EngineHelper.ExtractFile("DXTweak2.exe", out fi);
			if (error != null)
			{
				MessageBox.Show(error.Message);
				return;
			}
			ControlsHelper.OpenPath(fi.FullName);
		}

		private void CopyPresetButton_Click(object sender, EventArgs e)
		{
			SettingsManager.CopyPresetToClipboard(GetSelectedPadSetting());
		}

		private void CopyPresetFormatButton_Click(object sender, EventArgs e)
		{
			SettingsManager.ShowCopyPresetMenu(CopyPresetButton, GetSelectedPadSetting(), GetSelectedDevice());
		}

		private void SavePresetButton_Click(object sender, EventArgs e)
		{
			// Named after the device, so a folder of presets says which controller each one is for.
			var ud = GetSelectedDevice();
			var name = ud == null || string.IsNullOrEmpty(ud.DisplayName) ? "Preset" : ud.DisplayName;
			foreach (var c in System.IO.Path.GetInvalidFileNameChars())
				name = name.Replace(c, '_');
			using (var dialog = new SaveFileDialog())
			{
				dialog.Title = UiLanguage.T("PadControl.SavePresetTitle", "Save Preset");
				// The notations Copy Preset writes, SDL for the selected device.
				dialog.Filter = SettingsManager.PresetSaveFilter(ud != null);
				dialog.DefaultExt = "xml";
				dialog.AddExtension = true;
				dialog.FileName = name + ".xml";
				// The dialog opened in the working folder, which is the game's folder when the program
				// is started from there, and a game under Program Files refuses the write.
				dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
				if (dialog.ShowDialog(this) != DialogResult.OK)
					return;
				string refusal;
				var format = SettingsManager.PresetFormatForFile(dialog.FileName, dialog.FilterIndex, ud != null);
				if (SettingsManager.TrySavePadSetting(dialog.FileName, GetSelectedPadSetting(), out refusal, format, ud))
					return;
				// Said where the file was chosen, and the program stays up.
				var form = new JocysCom.ClassLibrary.Controls.MessageBoxForm();
				form.StartPosition = FormStartPosition.CenterParent;
				ControlsHelper.CheckTopMost(form);
				form.ShowForm(refusal);
				form.Dispose();
			}
		}

		private void PastePresetButton_Click(object sender, EventArgs e)
		{
			try
			{
				// XML, JSON or YAML, whichever Copy Preset wrote or a person typed, or SDL rows, read for the device.
				string note;
				var ps = SettingsManager.PadSettingFromText(Clipboard.GetText(), GetSelectedDevice(), out note);
				SettingsManager.Current.LoadPadSettingsIntoSelectedDevice(MappedTo, GetSelectedSetting(), ps);
				if (note.Length > 0)
					MainForm.Current.StatusTimerLabel.Text = note;
			}
			catch (Exception ex)
			{
				var form = new JocysCom.ClassLibrary.Controls.MessageBoxForm();
				form.StartPosition = FormStartPosition.CenterParent;
				ControlsHelper.CheckTopMost(form);
				form.ShowForm(ex.Message);
				form.Dispose();
				return;
			}
		}

		List<SettingsMapItem> RecordAllMaps = new List<SettingsMapItem>();

		/// <summary>The device as it was when Remap All began: at rest, which each next control waits for.</summary>
		SourceState RemapRest;

		/// <summary>How long Remap All shows a recorded control before it starts the next one.</summary>
		/// <remarks>Short, as the next control also waits for the device to come to rest; without it the boxes moved on faster than people could follow.</remarks>
		public static TimeSpan RemapAllPause = TimeSpan.FromMilliseconds(500);

		public string RemapName = "Remap All";

		/// <summary>What Remap All reads while it runs, in the language shown.</summary>
		public string RemapStopName { get { return RemapStopText; } }

		static string RemapStopText { get { return UiLanguage.T("PadControl.RemapStop", "STOP"); } }

		/// <summary>The two texts Remap All shows in turn, in the language shown.</summary>
		string[] RemapTexts()
		{
			return new[] { UiLanguage.Find("PadControl.RemapAllButton.Text", RemapName) ?? RemapName, RemapStopText };
		}

		private void RemapAllButton_Click(object sender, EventArgs e)
		{
			// If stop mode then...
			if (RemapAllButton.Text == RemapStopText)
			{
				StopRecording();
				return;
			}
			if (!ClearAll())
				return;
			StopRecording();
			// Buttons to record.
			var codes = new List<MapCode> {
				MapCode.LeftTrigger,
				MapCode.RightTrigger,
				MapCode.LeftShoulder,
				MapCode.RightShoulder,
				MapCode.ButtonBack,
				MapCode.ButtonStart,
				MapCode.DPad,
				MapCode.LeftThumbUp,
				MapCode.LeftThumbRight,
				MapCode.LeftThumbButton,
				MapCode.RightThumbUp,
				MapCode.RightThumbRight,
				MapCode.RightThumbButton,
				MapCode.ButtonY,
				MapCode.ButtonX,
				MapCode.ButtonB,
				MapCode.ButtonA,
			};
			RecordAllMaps = SettingsManager.Current.SettingsMap.Where(x => x.MapTo == MappedTo && codes.Contains(x.Code))
				// Order as same as in the list above.
				.OrderBy(x => codes.IndexOf(x.Code))
				.ToList();
			// A copy: the input thread fills its states again as it reads.
			RemapRest = GetSelectedDevice()?.SourceState?.Clone();
			StartRecording();
		}

	}
}
