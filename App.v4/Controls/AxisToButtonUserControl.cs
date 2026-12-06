using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using SharpDX.XInput;
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace x360ce.App.Controls
{
	public partial class AxisToButtonUserControl : UserControl
	{

		public AxisToButtonUserControl()
		{
			InitializeComponent();
			// Scaled by the font once, after the designer's tables have resumed their layout: scaled in the designer, Windows
			// Forms scales a table as it resumes and then again with the control. The mode first, as changing it clears the
			// dimensions.
			SuspendLayout();
			AutoScaleMode = AutoScaleMode.Font;
			AutoScaleDimensions = new SizeF(6F, 13F);
			ResumeLayout(false);
			// The pictures stay square at the screen's scale: scaled by the font, a row is scaled more down than across.
			var side = (int)Math.Round(24 * ControlsHelper.DpiScale);
			ButtonImagePictureBox.Size = new Size(side, side);
			ArrowPictureBox.Size = new Size(side, side);
			LayoutPanel.Layout += LayoutPanel_Layout;
			FitNameColumn();
			if (ControlsHelper.IsDesignMode(this))
				return;
			controlsLink = new DeadZoneControlsLink(DeadZoneTrackBar, DeadZoneNumericUpDown, DeadZoneTextBox, short.MaxValue);
		}

		private readonly DeadZoneControlsLink controlsLink;
		private GamepadButtonFlags _GamepadButton;

		[DefaultValue(GamepadButtonFlags.None)]
		[DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
		public GamepadButtonFlags GamepadButton
		{
			get => _GamepadButton;
			set
			{
				_GamepadButton = value;
				UpdateName();
				ButtonImagePictureBox.Invalidate();
			}
		}

		/// <summary>The name shown for a button, as the label and the accessible name spell it.</summary>
		static string ButtonName(GamepadButtonFlags button)
		{
			var name = button.ToString();
			name = name.Replace("DPad", "D-Pad ");
			name = name.Replace("Shoulder", " Bumper");
			name = name.Replace("Thumb", " Stick Button");
			if (name.Length == 1) name += " Button";
			return name;
		}

		/// <summary>
		/// Fifteen of these sit one under another, each laying itself out, so the name is as wide as the longest name any row
		/// shows, as it is drawn, and every slider starts on the same line; the name's column is sized by the name, so the
		/// table never measures it with Windows' room round its text and wraps it.
		/// </summary>
		void FitNameColumn()
		{
			var widest = 0;
			foreach (GamepadButtonFlags button in Enum.GetValues(typeof(GamepadButtonFlags)))
				widest = Math.Max(widest, FormsTheme.GetLabelWidth(ButtonNameLabel, ButtonName(button)));
			ButtonNameLabel.MinimumSize = new Size(widest, 0);
			// A name the theme sized keeps the width it was given until it is sized again, so it is given this one.
			if (!ButtonNameLabel.AutoSize)
				ButtonNameLabel.Width = widest;
		}

		/// <summary>
		/// Makes the row as tall as its tallest content with a control's margin above and below, so the rows stand a row's gap
		/// apart between their tallest content: the boxes, as tall as the font makes them, or the button's picture, which is
		/// drawn at its own size.
		/// </summary>
		/// <remarks>
		/// The room round the table is read from the control, not from the table's height, which waits for the table to be laid
		/// out: each pass before then would add that room again.
		/// </remarks>
		private void LayoutPanel_Layout(object sender, LayoutEventArgs e)
		{
			var height = Height - DisplayRectangle.Height + AppHelper.RowsHeight(LayoutPanel);
			if (Height != height)
				Height = height;
		}

		/// <summary>The theme draws the name once the row is on a themed window, which is before Windows makes the row.</summary>
		protected override void OnHandleCreated(EventArgs e)
		{
			base.OnHandleCreated(e);
			FitNameColumn();
		}

		protected override void OnFontChanged(EventArgs e)
		{
			base.OnFontChanged(e);
			FitNameColumn();
		}

		/// <summary>Names the row after its button, for the label and the accessible name.</summary>
		private void UpdateName()
		{
			var name = ButtonName(GamepadButton);
			ButtonNameLabel.Text = name;
			// The panel is one of fifteen alike, and only the button it belongs to tells them
			// apart. Without this a screen reader announces fifteen identical panels, and the
			// exported tree lists fifteen identical rows.
			AccessibleName = name + " press point";
		}

		/// <summary>Draws the arrow in the theme in use, to fill its box.</summary>
		private void ArrowPictureBox_Paint(object sender, PaintEventArgs e)
		{
			ButtonArt.DrawArrow(e.Graphics, new RectangleF(0, 0, ArrowPictureBox.Width, ArrowPictureBox.Height), FormsTheme.IsDark);
		}

		private readonly object monitorComboBoxLock = new object();
		private ComboBox _MonitorComboBox;

		[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
		public ComboBox MonitorComboBox
		{
			get => _MonitorComboBox;
			set
			{
				lock (monitorComboBoxLock)
				{
					if (_MonitorComboBox != null)
					{
						_MonitorComboBox.SelectedIndexChanged -= _MonitorComboBox_TextChanged;
						_MonitorComboBox.TextChanged -= _MonitorComboBox_TextChanged;
					}
					_MonitorComboBox = value;
					if (_MonitorComboBox != null)
					{
						_MonitorComboBox.SelectedIndexChanged += _MonitorComboBox_TextChanged;
						_MonitorComboBox.TextChanged += _MonitorComboBox_TextChanged;
					}
				}
			}
		}

		private void _MonitorComboBox_TextChanged(object sender, EventArgs e)
		{
			lock (monitorComboBoxLock)
			{
				var en = (_MonitorComboBox != null && (_MonitorComboBox.Text.Contains("Axis") || _MonitorComboBox.Text.Contains("Slider")));
				MappedAxisTextBox.Text = en ? _MonitorComboBox.Text : "";
				foreach (Control c in Controls)
				{
					c.Enabled = en;
				}
				// If enabled and value is 0.
				if (en && DeadZoneNumericUpDown.Value == 0)
				{
					DeadZoneNumericUpDown.Value = 8192;
				}
				else if (!en && DeadZoneNumericUpDown.Value > 0)
				{
					DeadZoneNumericUpDown.Value = 0;
				}
			}
		}

		/// <summary> 
		/// Clean up any resources being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null))
			{
				// Made only outside design mode.
				controlsLink?.Dispose();
				components.Dispose();
			}
			base.Dispose(disposing);
		}

		/// <summary>Whether the picture shows the button pressed; not known until the first state.</summary>
		private bool? _shownOn;

		/// <summary>
		/// Shows whether the button is pressed: on every state update, but the picture is drawn again only when that changes.
		/// </summary>
		public void Refresh(State gamePadState)
		{
			var on = (gamePadState.Gamepad.Buttons & _GamepadButton) == _GamepadButton;
			if (_shownOn == on)
				return;
			_shownOn = on;
			ButtonNameLabel.ForeColor = on ? AppHelper.VirtualOutputColor : SystemColors.ControlText;
			ButtonImagePictureBox.Invalidate();
		}

		/// <summary>Draws the button's picture to fill its box, in the theme in use, faded while the row is unavailable.</summary>
		private void ButtonImagePictureBox_Paint(object sender, PaintEventArgs e)
		{
			var box = new RectangleF(0, 0, ButtonImagePictureBox.Width, ButtonImagePictureBox.Height);
			ButtonArt.Draw(e.Graphics, box, _GamepadButton, FormsTheme.IsDark, _shownOn == true, ButtonImagePictureBox.BackColor, ButtonImagePictureBox.Enabled);
		}

	}
}
