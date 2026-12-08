using System;
using System.Collections.Generic;
using System.Data;
using System.Text;
using System.Windows.Forms;
using SharpDX.DirectInput;
using System.Linq;
using x360ce.Engine;
using x360ce.Engine.Data;
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;

namespace x360ce.App.Controls
{
	public partial class DirectInputUserControl : UserControl
	{
		public DirectInputUserControl()
		{
			oldState = new JoystickState();
			emptyState = new JoystickState();
			InitializeComponent();
			if (ControlsHelper.IsDesignMode(this))
				return;
			InitDirectInputTab();
			DiObjectsDataGridView.CellFormatting += DiObjectsDataGridView_CellFormatting;
		}

		/// <summary>What a mapping box shows for a button: the box numbers buttons from 1, where Windows names them from 0.</summary>
		/// <returns>Empty for an axis, a slider or a hat, which Windows names without a number.</returns>
		internal static string MapsAs(DeviceObjectItem item)
		{
			return item != null && (item.Type == ObjectGuid.Button || item.Type == ObjectGuid.Key)
				? SettingsConverter.ToTextValue(MapType.Button, item.DiIndex + 1)
				: "";
		}

		void DiObjectsDataGridView_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex != MapsAsColumn.Index)
				return;
			e.Value = MapsAs(DiObjectsDataGridView.Rows[e.RowIndex].DataBoundItem as DeviceObjectItem);
			e.FormattingApplied = true;
		}

		internal DataTable DiAxisTable;
		internal DataTable DiSlidersTable;
		internal DataTable DiPovsTable;
		DataTable DiEffectsTable;

		/// <summary>The narrowest a value cell of the state lists is, and the room the theme keeps before a list's first column, at 100 %.</summary>
		const int CellWidth = 33;
		const int FirstColumnRoom = 4;

		/// <summary>The lists of values read from the device: each is as wide as its columns.</summary>
		DataGridView[] ValueGrids => new[] { DiAxisDataGridView, DiSlidersDataGridView, DiPovsDataGridView };

		void InitDirectInputTab()
		{
			// The lists keep the columns their designer made, bound to the data by name. A list that made its own would put copies
			// in their place as it is first shown, and the theme would give the copy of the first column its room a second time.
			foreach (var grid in ValueGrids.Concat(new[] { DiEffectsDataGridView, DiObjectsDataGridView }))
				grid.AutoGenerateColumns = false;
			CreateAxisTable();
			CreateSlidersTable();
			CreatePovsTable();
			CreateEffectsTable();
			DiButtonsDataGridView.Rows.Add("");
			DiButtonsDataGridView.ClearSelection();
			var room = (int)Math.Round(FirstColumnRoom * ControlsHelper.DpiScale);
			foreach (var grid in ValueGrids)
			{
				foreach (DataGridViewColumn column in grid.Columns)
				{
					// The theme keeps room before the first heading and its values; the same is kept after them, so they stay in the middle.
					var first = column.Index == 0;
					column.DefaultCellStyle = new DataGridViewCellStyle(column.DefaultCellStyle)
					{
						Alignment = DataGridViewContentAlignment.MiddleCenter,
						Padding = first ? new Padding(0, 0, room, 0) : column.DefaultCellStyle.Padding,
					};
					column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
					column.HeaderCell.Style.Padding = first ? new Padding(0, 0, room, 0) : new Padding(1, 0, 1, 0);
				}
				// A column grows to a longer value and keeps that width while the device stays, so values that change
				// every frame never make the columns jump back and forth.
				grid.ColumnWidthChanged += StateGrid_ColumnWidthChanged;
			}
			// The pressed buttons stand under their heading.
			DiButtonsColumn.DefaultCellStyle.Padding = new Padding(room, 0, 0, 0);
			foreach (var grid in ValueGrids.Concat(new[] { DiButtonsDataGridView }))
			{
				grid.CellPainting += StateGrid_CellPainting;
				// Rounded as the boxes beside them are, once the list has drawn its heading and cells.
				grid.Paint += (sender, e) => AppHelper.PaintRoundedCorners(e.Graphics, (Control)sender);
				// As its rows and columns arrive from the data, change size or show, and as the theme sets the heights: a list
				// is not laid out again while it is held at its size.
				grid.DataBindingComplete += (sender, e) => FitStateGrid((DataGridView)sender);
				grid.RowsAdded += (sender, e) => FitStateGrid((DataGridView)sender);
				grid.ColumnStateChanged += (sender, e) => FitStateGrid((DataGridView)sender);
				grid.ColumnHeadersHeightChanged += (sender, e) => FitStateGrid((DataGridView)sender);
				grid.RowHeightChanged += (sender, e) => FitStateGrid((DataGridView)sender);
				FitStateGrid(grid);
			}
			ReleaseStateColumns();
		}

		void StateGrid_ColumnWidthChanged(object sender, DataGridViewColumnEventArgs e)
		{
			if (e.Column.MinimumWidth < e.Column.Width)
				e.Column.MinimumWidth = e.Column.Width;
			FitStateGrid((DataGridView)sender);
		}

		/// <summary>
		/// Holds a list at the height of its heading and rows, and a list of values at the width of its columns: the table sizes
		/// its cell to the list, which a list does not measure by its columns and rows itself. The pressed buttons are as wide as
		/// the room the others leave.
		/// </summary>
		void FitStateGrid(DataGridView grid)
		{
			var size = new System.Drawing.Size(
				grid == DiButtonsDataGridView ? 0 : grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible),
				grid.ColumnHeadersHeight + grid.Rows.GetRowsHeight(DataGridViewElementStates.Visible));
			if (grid.MinimumSize == size)
				return;
			// A width of nothing is no limit.
			grid.MaximumSize = System.Drawing.Size.Empty;
			grid.MinimumSize = size;
			grid.MaximumSize = size;
			grid.Parent?.PerformLayout(grid, nameof(grid.MinimumSize));
		}

		/// <summary>Lets the state grids' columns fit the next device's values, narrower ones too.</summary>
		void ReleaseStateColumns()
		{
			var width = (int)Math.Round(CellWidth * ControlsHelper.DpiScale);
			foreach (var grid in ValueGrids)
				foreach (DataGridViewColumn column in grid.Columns)
					column.MinimumWidth = width;
		}

		/// <summary>
		/// Draws a value in its own grey cell, a pixel clear of the cells beside and below it, so each list reads as separate
		/// cells. A selected cell looks as the others: there is nothing to pick here.
		/// </summary>
		/// <remarks>
		/// No gap at the list's own edge: its cells end where its heading does, so its four rounded corners are alike.
		/// </remarks>
		void StateGrid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			var box = e.CellBounds;
			using (var gap = new System.Drawing.SolidBrush(FormsTheme.GetColor("BackgroundLight")))
				e.Graphics.FillRectangle(gap, box);
			if (box.Right < grid.ClientSize.Width)
				box.Width--;
			if (box.Bottom < grid.ClientSize.Height)
				box.Height--;
			using (var cell = new System.Drawing.SolidBrush(FormsTheme.GetColor("BackgroundDark")))
				e.Graphics.FillRectangle(cell, box);
			var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
			if (e.CellStyle.Alignment == DataGridViewContentAlignment.MiddleCenter)
				flags |= TextFormatFlags.HorizontalCenter;
			// Across, the room the list measures a value by: the whole cell inside its padding, which holds the room the theme
			// keeps before a list's first column. The pixel kept clear at its right is not taken from the text, so a value its
			// column is wide enough for is never cut, and one it is not ends in "..." and is read whole in the list's tooltip.
			box = System.Drawing.Rectangle.FromLTRB(e.CellBounds.Left + e.CellStyle.Padding.Left, box.Top, e.CellBounds.Right - e.CellStyle.Padding.Right, box.Bottom);
			TextRenderer.DrawText(e.Graphics, e.FormattedValue as string, e.CellStyle.Font, box, e.CellStyle.ForeColor, flags);
			e.Handled = true;
		}

		/// <summary>
		/// Use this event handler to remove selection from DataGridView.
		/// </summary>
		private void DataGridView_DataBindingComplete(object sender, DataGridViewBindingCompleteEventArgs e)
		{
			((DataGridView)sender).ClearSelection();
		}

		#region Effects Table

		void CreateEffectsTable()
		{
			DiEffectsTable = new DataTable();
			DiEffectsTable.Columns.Add("Effect", typeof(string));
			DiEffectsTable.Columns.Add("Parameters", typeof(string));
			DiEffectsTable.Columns.Add("DynamicParameters", typeof(string));
			DiEffectsDataGridView.DataBindingComplete += DataGridView_DataBindingComplete;
			DiEffectsDataGridView.DataSource = DiEffectsTable;
		}

		#endregion

		#region Buttons

		string oldButtons;

		void UpdateButtons(JoystickState state)
		{
			bool[] buttons = state.Buttons;
			var buttonsText = "";
			if (buttons != null)
			{
				var ids = new List<string>();
				// From 1, as the mapping boxes number them, so a button pressed here is found under the same number there.
				for (int i = 0; i < buttons.Length; i++)
					if (buttons[i])
						ids.Add((i + 1).ToString("00"));
				buttonsText = string.Join(" ", ids);
			}
			if (oldButtons != buttonsText)
			{
				oldButtons = buttonsText;
				DiButtonsDataGridView.Rows[0].Cells[0].Value = buttonsText;
			}
		}

		#endregion

		#region Axis Table

		void CreateAxisTable()
		{
			DiAxisTable = new DataTable();
			// http://msdn.microsoft.com/en-us/library/windows/desktop/bb151904%28v=vs.85%29.aspx
			DiAxisTable.Columns.Add("Axis", typeof(string));
			DiAxisTable.Columns.Add("M", typeof(int));
			DiAxisTable.Columns.Add("R", typeof(int)); // Rotation
			DiAxisTable.Columns.Add("A", typeof(int)); // Acceleration
			DiAxisTable.Columns.Add("AR", typeof(int)); // AngularAcceleration
			DiAxisTable.Columns.Add("F", typeof(int)); // Force
			DiAxisTable.Columns.Add("FR", typeof(int)); // Torque
			DiAxisTable.Columns.Add("V", typeof(int)); // Velocity
			DiAxisTable.Columns.Add("VR", typeof(int)); // AngularVelocity
			DiAxisTable.Rows.Add(DiAxisTable.NewRow()); // X
			DiAxisTable.Rows.Add(DiAxisTable.NewRow()); // Y
			DiAxisTable.Rows.Add(DiAxisTable.NewRow()); // Z
			DiAxisTable.Rows[0][0] = "X";
			DiAxisTable.Rows[1][0] = "Y";
			DiAxisTable.Rows[2][0] = "Z";
			DiAxisDataGridView.DataBindingComplete += DataGridView_DataBindingComplete;
			DiAxisDataGridView.DataSource = DiAxisTable;
		}

		void UpdateAxisTable(JoystickState state)
		{
			// X-axis.
			if (oldState.X != state.X)
				DiAxisTable.Rows[0][1] = state.X;
			if (oldState.RotationX != state.RotationX)
				DiAxisTable.Rows[0][2] = state.RotationX;
			if (oldState.AccelerationX != state.AccelerationX)
				DiAxisTable.Rows[0][3] = state.AccelerationX;
			if (oldState.AngularAccelerationX != state.AngularAccelerationX)
				DiAxisTable.Rows[0][4] = state.AngularAccelerationX;
			if (oldState.ForceX != state.ForceX)
				DiAxisTable.Rows[0][5] = state.ForceX;
			if (oldState.TorqueX != state.TorqueX)
				DiAxisTable.Rows[0][6] = state.TorqueX;
			if (oldState.VelocityX != state.VelocityX)
				DiAxisTable.Rows[0][7] = state.VelocityX;
			if (oldState.AngularVelocityX != state.AngularVelocityX)
				DiAxisTable.Rows[0][8] = state.AngularVelocityX;
			// Y-axis.
			if (oldState.Y != state.Y)
				DiAxisTable.Rows[1][1] = state.Y;
			if (oldState.RotationY != state.RotationY)
				DiAxisTable.Rows[1][2] = state.RotationY;
			if (oldState.AccelerationY != state.AccelerationY)
				DiAxisTable.Rows[1][3] = state.AccelerationY;
			if (oldState.AngularAccelerationY != state.AngularAccelerationY)
				DiAxisTable.Rows[1][4] = state.AngularAccelerationY;
			if (oldState.ForceY != state.ForceY)
				DiAxisTable.Rows[1][5] = state.ForceY;
			if (oldState.TorqueY != state.TorqueY)
				DiAxisTable.Rows[1][6] = state.TorqueY;
			if (oldState.VelocityY != state.VelocityY)
				DiAxisTable.Rows[1][7] = state.VelocityY;
			if (oldState.AngularVelocityY != state.AngularVelocityY)
				DiAxisTable.Rows[1][8] = state.AngularVelocityY;
			// Z-axis.
			if (oldState.Z != state.Z)
				DiAxisTable.Rows[2][1] = state.Z;
			if (oldState.RotationZ != state.RotationZ)
				DiAxisTable.Rows[2][2] = state.RotationZ;
			if (oldState.AccelerationZ != state.AccelerationZ)
				DiAxisTable.Rows[2][3] = state.AccelerationZ;
			if (oldState.AngularAccelerationZ != state.AngularAccelerationZ)
				DiAxisTable.Rows[2][4] = state.AngularAccelerationZ;
			if (oldState.ForceZ != state.ForceZ)
				DiAxisTable.Rows[2][5] = state.ForceZ;
			if (oldState.TorqueZ != state.TorqueZ)
				DiAxisTable.Rows[2][6] = state.TorqueZ;
			if (oldState.VelocityZ != state.VelocityZ)
				DiAxisTable.Rows[2][7] = state.VelocityZ;
			if (oldState.AngularVelocityZ != state.AngularVelocityZ)
				DiAxisTable.Rows[2][8] = state.AngularVelocityZ;
		}

		#endregion

		#region Sliders Table

		void CreateSlidersTable()
		{
			DiSlidersTable = new DataTable();
			// http://msdn.microsoft.com/en-us/library/windows/desktop/bb151904%28v=vs.85%29.aspx
			DiSlidersTable.Columns.Add("Slider", typeof(string));
			DiSlidersTable.Columns.Add("M", typeof(int));
			DiSlidersTable.Columns.Add("A", typeof(int)); // Acceleration
			DiSlidersTable.Columns.Add("F", typeof(int)); // Force
			DiSlidersTable.Columns.Add("V", typeof(int)); // Velocity
			DiSlidersTable.Rows.Add(DiSlidersTable.NewRow()); // X
			DiSlidersTable.Rows.Add(DiSlidersTable.NewRow()); // Y
			DiSlidersTable.Rows[0][0] = "0";
			DiSlidersTable.Rows[1][0] = "1";
			DiSlidersDataGridView.DataBindingComplete += DataGridView_DataBindingComplete;
			DiSlidersDataGridView.DataSource = DiSlidersTable;
		}


		void UpdateSlidersTable(JoystickState state)
		{
			for (int i = 0; i <= 1; i++)
			{
				if (oldState.Sliders[i] != state.Sliders[i])
					DiSlidersTable.Rows[i][1] = state.Sliders[i];
				if (oldState.AccelerationSliders[i] != state.AccelerationSliders[i])
					DiSlidersTable.Rows[i][2] = state.AccelerationSliders[i];
				if (oldState.ForceSliders[i] != state.ForceSliders[i])
					DiSlidersTable.Rows[i][3] = state.ForceSliders[i];
				if (oldState.VelocitySliders[i] != state.VelocitySliders[i])
					DiSlidersTable.Rows[i][4] = state.VelocitySliders[i];
			}
		}

		#endregion

		#region POVs Table

		/// <summary>Two hats to a row, each value beside the number of its hat.</summary>
		void CreatePovsTable()
		{
			DiPovsTable = new DataTable();
			// http://msdn.microsoft.com/en-us/library/windows/desktop/bb151904%28v=vs.85%29.aspx
			DiPovsTable.Columns.Add("POV", typeof(string));
			DiPovsTable.Columns.Add("M", typeof(int));
			DiPovsTable.Columns.Add("POV2", typeof(string));
			DiPovsTable.Columns.Add("M2", typeof(int));
			DiPovsTable.Rows.Add("0", DBNull.Value, "2", DBNull.Value);
			DiPovsTable.Rows.Add("1", DBNull.Value, "3", DBNull.Value);
			DiPovsDataGridView.DataBindingComplete += DataGridView_DataBindingComplete;
			DiPovsDataGridView.DataSource = DiPovsTable;
		}

		void UpdatePovsTable(JoystickState state)
		{
			for (int i = 0; i < 4; i++)
				if (oldState.PointOfViewControllers[i] != state.PointOfViewControllers[i])
					DiPovsTable.Rows[i % 2][i < 2 ? 1 : 3] = state.PointOfViewControllers[i];
		}

		#endregion

		void ShowDeviceInfo(UserDevice ud)
		{
			if (ud == null)
			{
				// clean everything here.
				ControlsHelper.SetText(DiCapFfStateTextBox, "");
				ControlsHelper.SetText(DiCapButtonsTextBox, "");
				ControlsHelper.SetText(DiCapPovsTextBox, "");
				ControlsHelper.SetText(ActuatorsTextBox, "");
				ControlsHelper.SetText(DiCapAxesTextBox, "");
				ControlsHelper.SetText(DiSlidersTextBox, "");
				ControlsHelper.SetText(DeviceVidTextBox, "");
				ControlsHelper.SetText(DevicePidTextBox, "");
				ControlsHelper.SetText(DeviceRevTextBox, "");
				ControlsHelper.SetText(DeviceProductNameTextBox, "");
				ControlsHelper.SetText(DeviceVendorNameTextBox, "");
				ControlsHelper.SetText(DeviceProductGuidTextBox, "");
				ControlsHelper.SetText(DeviceInstanceGuidTextBox, "");
				ControlsHelper.SetText(DeviceTypeTextBox, "");
				if (DiEffectsTable.Rows.Count > 0) DiEffectsTable.Rows.Clear();
				DiObjectsDataGridView.DataSource = null;
				return;
			}
			// This must be done for the first time device is connected in order to retrieve 
			// Force feedback information.
			// XInput must be unloaded in case it tries to lock the device exclusively.
			if (DiEffectsTable.Rows.Count > 0)
				DiEffectsTable.Rows.Clear();
			var effects = ud.DeviceEffects;
			if (effects != null)
			{
				foreach (var eff in ud.DeviceEffects)
				{
					DiEffectsTable.Rows.Add(
						eff.Name,
						eff.StaticParameters.ToString(),
						eff.DynamicParameters.ToString()
					);
				}
			}
			var forceFeedbackState = ((DeviceFlags)ud.CapFlags).HasFlag(DeviceFlags.ForceFeedback) ? "YES" : "NO";
			ControlsHelper.SetText(DiCapFfStateTextBox, forceFeedbackState);
			ControlsHelper.SetText(DiCapButtonsTextBox, ud.CapButtonCount.ToString());
			ControlsHelper.SetText(DiCapPovsTextBox, ud.CapPovCount.ToString());
			var objects = ud.DeviceObjects;

			DiObjectsDataGridView.DataBindingComplete += DataGridView_DataBindingComplete;
			DiObjectsDataGridView.DataSource = objects;
			if (objects != null)
			{
				var actuators = objects.Where(x => x.Flags.HasFlag(DeviceObjectTypeFlags.ForceFeedbackActuator));
				ControlsHelper.SetText(ActuatorsTextBox, actuators.Count().ToString());
				var slidersCount = objects.Where(x => x.Type.Equals(SharpDX.DirectInput.ObjectGuid.Slider)).Count();
				// https://msdn.microsoft.com/en-us/library/windows/desktop/microsoft.directx_sdk.reference.dijoystate2(v=vs.85).aspx
				ControlsHelper.SetText(DiCapAxesTextBox, (ud.CapAxeCount - slidersCount).ToString());
				ControlsHelper.SetText(DiSlidersTextBox, slidersCount.ToString());
			}
			// Update PID and VID always so they wont be overwritten by load settings.
			short vid = BitConverter.ToInt16(ud.ProductGuid.ToByteArray(), 0);
			short pid = BitConverter.ToInt16(ud.ProductGuid.ToByteArray(), 2);
			ControlsHelper.SetText(DeviceVidTextBox, "0x{0:X4}", vid);
			ControlsHelper.SetText(DevicePidTextBox, "0x{0:X4}", pid);
			ControlsHelper.SetText(DeviceProductNameTextBox, ud.ProductName);
			ControlsHelper.SetText(DeviceVendorNameTextBox, "{0}", ud.HidManufacturer);
			ControlsHelper.SetText(DeviceRevTextBox, "0x{0:X4}", ud.DevRevision);
			ControlsHelper.SetText(DeviceProductGuidTextBox, ud.ProductGuid.ToString());
			ControlsHelper.SetText(DeviceInstanceGuidTextBox, ud.InstanceGuid.ToString());
			ControlsHelper.SetText(DeviceTypeTextBox, ((SharpDX.DirectInput.DeviceType)ud.CapType).ToString());
		}

		/// <summary>The values the tables show, as the tab's own copy. A cell is written only where the state drawn differs from it.</summary>
		JoystickState oldState;
		JoystickState emptyState;
		/// <summary>The tab's own copy of the state being drawn. It takes turns with <see cref="oldState"/>.</summary>
		JoystickState drawState = new JoystickState();
		/// <summary>Axis and slider values on their way from the engine's state to the tab's copy, reserved so a copy makes nothing.</summary>
		readonly int[] copyAxis = new int[SourceState.MaxAxis];
		readonly int[] copySliders = new int[SourceState.MaxSliders];

		/// <summary>Copies every value of a DirectInput state into one of the tab's own.</summary>
		void CopyState(JoystickState from, JoystickState into)
		{
			SourceState.FillAxis(from, copyAxis);
			SourceState.SetStateFromAxis(into, copyAxis);
			SourceState.FillSliders(from, copySliders);
			SourceState.SetStateFromSliders(into, copySliders);
			Array.Copy(from.PointOfViewControllers, into.PointOfViewControllers, into.PointOfViewControllers.Length);
			Array.Copy(from.Buttons, into.Buttons, into.Buttons.Length);
		}

		/// <summary>Copies every value of the engine's state of a device into one of the tab's own, in DirectInput's places.</summary>
		void CopyState(SourceState from, JoystickState into)
		{
			SourceState.SetStateFromAxis(into, from.Axis);
			SourceState.SetStateFromSliders(into, from.Sliders);
			Array.Copy(from.Povs, into.PointOfViewControllers, into.PointOfViewControllers.Length);
			Array.Copy(from.Buttons, into.Buttons, into.Buttons.Length);
		}

		/// <summary>
		/// Update DirectInput control from DirectInput device.
		/// </summary>
		/// <param name="ud">The device: a DirectInput device is drawn from its DirectInput state, a Raw Input device, which has none, from the state the engine reads it into, which keeps DirectInput's places and ranges.</param>
		/// <returns>List of buttons/DPad pressed, axis/sliders turned.</returns>
		void ShowDirectInputState(UserDevice ud)
		{
			// Drawn from the tab's own copy, taken at once. The engine fills its states again two polls after it
			// replaces them, so the one handed here can change while it is drawn, and one kept as the last drawn
			// would change under it: a value written into it would read as already shown.
			var newState = drawState;
			var sourceState = ud == null || ud.IsDirectInput ? null : ud.SourceState;
			if (sourceState != null)
				CopyState(sourceState, newState);
			else
				CopyState(ud?.JoState ?? emptyState, newState);

			UpdateButtons(newState);
			UpdateAxisTable(newState);
			UpdateSlidersTable(newState);
			UpdatePovsTable(newState);

			// The copy just drawn is the one the next draw compares with, and the other takes the next copy.
			drawState = oldState;
			oldState = newState;

			var rows = DiAxisTable.Rows;
			var cols = DiAxisTable.Columns;
			int v;
			int axisNum;
			for (int r = 0; r < rows.Count; r++)
			{
				for (int c = 1; c < cols.Count; c++)
				{
					if (System.DBNull.Value == rows[r][c]) continue;
					v = (int)rows[r][c];
					axisNum = (c - 1) * rows.Count + r + 1;
					//addAction(actions, v, "Axis", axisNum);
				}
			}

			// Point of view buttons
			int[] dPad = newState.PointOfViewControllers;
			//DiPovTextBox.Text = "";
			//if (dPad != null)
			//{
			//	for (int i = 0; i < dPad.Length; i++)
			//	{
			//		v = dPad[i];
			//		if (DiPovTextBox.Text.Length > 0) DiPovTextBox.Text += " ";
			//		if (v != -1)
			//		{
			//			DiPovTextBox.Text += "[" + i + "," + v.ToString() + "]";
			//			//if ((DPadEnum)v == DPadEnum.Up) actions.Add(string.Format("DPad {0} {1}", i + 1, DPadEnum.Up.ToString()));
			//			//if ((DPadEnum)v == DPadEnum.Right) actions.Add(string.Format("DPad {0} {1}", i + 1, DPadEnum.Right.ToString()));
			//			//if ((DPadEnum)v == DPadEnum.Down) actions.Add(string.Format("DPad {0} {1}", i + 1, DPadEnum.Down.ToString()));
			//			//if ((DPadEnum)v == DPadEnum.Left) actions.Add(string.Format("DPad {0} {1}", i + 1, DPadEnum.Left.ToString()));
			//		}
			//	}
			//}
			//return actions;
		}

		void addAction(List<string> actions, int v, string type, int index)
		{
			string d = DetectDirection(v);
			if (d == null) return;
			actions.Add(string.Format("{0}{1} {2:0}", d, type, index));
		}

		public string DetectDirection(int v)
		{
			// Threshold mark at which action on axis/slider is detected.
			// If value gets in-between of specified range then action is recorded.
			// [       ""           "IH"              "H"           "I"      ]
			// [--[p1]----[p2]--[n1]----[n2]--|--[p3]----[p4]--[n3]----[n4]--]
			// [--    --->          <---             --->          <---      ]
			// Point width.
			int p1 = 2000;
			// Calculate space between points (~13384).
			int space = (ushort.MaxValue - (p1 * 6)) / 4;
			int p2 = p1 + space;
			int n1 = p2 + p1;
			int n2 = n1 + space;
			int p3 = n2 + (p1 * 2);
			int p4 = p3 + space;
			int n3 = p4 + p1;
			int n4 = n3 + space;
			if (v > p1 && v < p2) return "";
			if (v > n1 && v < n2) return (isWheel) ? "IH" : "I";
			if (v > p3 && v < p4) return (isWheel) ? "H" : "";
			if (v > n3 && v < n4) return "I";
			return null;
		}

		Guid _DeviceInstanceGuid;
		bool isWheel = false;

		public void UpdateFrom(UserDevice ud)
		{
			var instanceGuid = ud == null ? Guid.Empty : ud.InstanceGuid;
			bool deviceChanged = false;
			if (ud != null)
			{
				deviceChanged = ud.DeviceChanged;
				ud.DeviceChanged = false;
			}
			// If this is different device then...
			if (!instanceGuid.Equals(_DeviceInstanceGuid))
				deviceChanged = true;
			// If device information changed.
			if (deviceChanged)
			{
				ReleaseStateColumns();
				ShowDeviceInfo(ud);
				_DeviceInstanceGuid = instanceGuid;
				isWheel = ud == null
					? false : ud.CapType == (int)SharpDX.DirectInput.DeviceType.Driving;
			}
			ShowDirectInputState(ud);
		}

		#region Copy Data

		private void CopyWithHeadersMenuItem_Click(object sender, EventArgs e)
		{
			var menuItem = sender as MenuItem;
			var toolItem = sender as ToolStripItem;
			var sourceControl = menuItem == null
				? (toolItem.Owner as ContextMenuStrip).SourceControl
				: menuItem.GetContextMenu().SourceControl;
			// Get the control that is displaying this context menu
			if (sourceControl == DiObjectsDataGridView)
				CopyDiObjectsInformation();
			if (sourceControl == DiEffectsDataGridView)
				CopyDiEffectsInformation();
		}

		void CopyDiObjectsInformation()
		{
			var objects = DiObjectsDataGridView.DataSource as DeviceObjectItem[];
			if (objects == null)
				return;
			var sb = new StringBuilder();
			var maxTypeName = objects.Max(x => x.TypeName.Length);
			var maxName = objects.Max(x => x.Name.Length);
			var maxFlags = objects.Max(x => x.Flags.ToString().Length);
			var maxAspectName = objects.Max(x => x.AspectName.Length);
			var maxMapsAs = Math.Max("Maps as".Length, objects.Max(x => MapsAs(x).Length));
			var names = new string[] { "Offset", "Type", "Aspect", "Flags", "Instance", "Maps as", "Name" };
			var sizes = new int[] { "Offset".Length, -maxTypeName, -maxAspectName, -maxFlags, "Instance".Length, -maxMapsAs, -maxName };
			// Create format line.
			var format = "// ";
			for (int i = 0; i < sizes.Length; i++)
			{
				if (i > 0) format += "  ";
				format += "{" + i.ToString() + "," + sizes[i].ToString() + "}";
			}
			sb.AppendFormat(format, names).AppendLine();
			sb.Append("// ");
			for (int i = 0; i < sizes.Length; i++)
			{
				if (i > 0) sb.Append("  ");
				sb.Append('-', Math.Abs(sizes[i]));
			}
			sb.AppendLine();
			for (int i = 0; i < objects.Length; i++)
			{
				var o = objects[i];
				sb.AppendFormat(format, o.Offset, o.TypeName, o.AspectName, o.Flags, o.Instance, MapsAs(o), o.Name);
				sb.AppendLine();
			}
			ControlsHelper.CopyToClipboardOrWarn(sb.ToString());
		}

		[System.ComponentModel.Localizable(false)]
		void CopyDiEffectsInformation()
		{
			var objects = DiEffectsDataGridView.DataSource as DeviceEffectItem[];
			if (objects == null)
				return;
			var sb = new StringBuilder();
			var maxName = objects.Max(x => x.Name.Length);
			var maxSParams = objects.Max(x => x.StaticParameters.ToString().Length);
			var maxDParams = objects.Max(x => x.DynamicParameters.ToString().Length);
			var names = new string[] { "Effect Name", "Static Parameters", "Dynamic Parameters" };
			// Use minus to align left.
			var sizes = new int[] { -maxName, -maxSParams, -maxDParams };
			// Create format line.
			var format = "// ";
			for (int i = 0; i < sizes.Length; i++)
			{
				if (i > 0) format += "  ";
				format += "{" + i.ToString() + "," + sizes[i].ToString() + "}";
			}
			sb.AppendFormat(format, names).AppendLine();
			sb.Append("// ");
			for (int i = 0; i < sizes.Length; i++)
			{
				if (i > 0) sb.Append("  ");
				sb.Append('-', Math.Abs(sizes[i]));
			}
			sb.AppendLine();
			for (int i = 0; i < objects.Length; i++)
			{
				var o = objects[i];
				sb.AppendFormat(format, o.Name, o.StaticParameters, o.DynamicParameters);
				sb.AppendLine();
			}
			ControlsHelper.CopyToClipboardOrWarn(sb.ToString());
		}


		#endregion
	}

}
