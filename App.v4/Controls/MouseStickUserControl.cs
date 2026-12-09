using JocysCom.ClassLibrary.Controls.Themes;
using JocysCom.ClassLibrary.Controls.UiTree;
using System;
using System.Drawing;
using System.Windows.Forms;
using x360ce.App.DInput;

namespace x360ce.App.Controls
{
	/// <summary>
	/// How a mouse, or any control that reports movement, moves one stick: the style, the sensitivity across and up or down,
	/// the smoothing, the return to the centre, and the button that turns it on and off. One for each stick on a
	/// controller's Mouse page.
	/// </summary>
	/// <remarks>A setting that does nothing in the style or activation chosen is greyed out, not hidden, so the page keeps its shape.</remarks>
	public partial class MouseStickUserControl : UserControl, IMessageFilter
	{
		public MouseStickUserControl()
		{
			InitializeComponent();
			// Scaled by the font once, after the designer's tables have resumed their layout: scaled in the designer, Windows
			// Forms scales a table as it resumes and then again with the control. The mode first, as changing it clears the
			// dimensions.
			SuspendLayout();
			AutoScaleMode = AutoScaleMode.Font;
			AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
			ResumeLayout(false);
			foreach (var box in new[] { StyleComboBox, ActiveComboBox, ButtonComboBox })
			{
				box.DisplayMember = nameof(KeyValuePair.Key);
				box.ValueMember = nameof(KeyValuePair.Value);
			}
			foreach (var style in new[] { MouseStyle.Position, MouseStyle.Speed, MouseStyle.Screen, MouseStyle.Wheel })
				StyleComboBox.Items.Add(new KeyValuePair("", ((int)style).ToString()));
			foreach (var active in new[] { MouseActive.Always, MouseActive.HeldCentre, MouseActive.HeldStay, MouseActive.Toggle })
				ActiveComboBox.Items.Add(new KeyValuePair("", ((int)active).ToString()));
			for (var i = 0; i <= MouseButtonCount; i++)
				ButtonComboBox.Items.Add(new KeyValuePair("", i.ToString()));
			StyleComboBox.Format += (s, e) =>
			{
				var style = (MouseStyle)ValueOf(e.ListItem);
				e.Value = string.Format(UiLanguage.T("MouseStickUserControl.StyleChoice", "{0}: {1}"), StyleName(style), StyleExplanation(style));
			};
			ActiveComboBox.Format += (s, e) => e.Value = ActiveText((MouseActive)ValueOf(e.ListItem));
			ButtonComboBox.Format += (s, e) => e.Value = ButtonText((e.ListItem as KeyValuePair)?.Value);
			foreach (var box in new[] { StyleComboBox, ActiveComboBox, ButtonComboBox })
			{
				box.FormattingEnabled = true;
				box.SelectedIndex = 0;
			}
			EventHandler languageChanged = (s, e) => UiLanguage.Relist(StyleComboBox, ActiveComboBox, ButtonComboBox);
			UiLanguage.Changed += languageChanged;
			Disposed += (s, e) =>
			{
				UiLanguage.Changed -= languageChanged;
				StopRecording();
			};
			VisibleChanged += (s, e) =>
			{
				if (!Visible)
					StopRecording();
			};
			RecordButton.Click += (s, e) =>
			{
				if (_recording)
					StopRecording();
				else
					StartRecording();
			};
			ButtonComboBox.SizeChanged += (s, e) => FitRecordButton();
			FitRecordButton();
			StyleComboBox.SelectedIndexChanged += (s, e) => UpdateEnabled();
			ActiveComboBox.SelectedIndexChanged += (s, e) => UpdateEnabled();
			foreach (var box in new[] { StyleComboBox, ActiveComboBox, ButtonComboBox })
				box.SelectedIndexChanged += (s, e) => SettingsChanged?.Invoke(this, EventArgs.Empty);
			foreach (var slider in new[] { SensitivityXTrackBar, SensitivityYTrackBar, SmoothingTrackBar, ReturnTrackBar })
				slider.ValueChanged += (s, e) => SettingsChanged?.Invoke(this, EventArgs.Empty);
			// Only a choice the person makes, not a setting loaded.
			StyleComboBox.SelectionChangeCommitted += (s, e) => StyleChosen?.Invoke(this, EventArgs.Empty);
			// Each slider's value beside it, as on the stick and force feedback pages.
			SliderValueBox.Attach(SensitivityXTrackBar, SensitivityXTextBox, "{0} %");
			SliderValueBox.Attach(SensitivityYTrackBar, SensitivityYTextBox, "{0} %");
			SliderValueBox.Attach(SmoothingTrackBar, SmoothingTextBox, "{0} ms");
			SliderValueBox.Attach(ReturnTrackBar, ReturnTextBox, "{0} ms");
			LayoutPanel.SizeChanged += (s, e) => FitHeight();
			UpdateEnabled();
		}

		protected override void OnLoad(EventArgs e)
		{
			base.OnLoad(e);
			FitHeight();
		}

		/// <summary>Fits the control's height to where its settings end, whatever the font and the display scale.</summary>
		/// <remarks>A group box that sizes itself counts its caption twice and leaves a line's worth of space below.</remarks>
		void FitHeight()
		{
			Height = LayoutPanel.Bottom + StickGroupBox.Height - StickGroupBox.DisplayRectangle.Bottom;
		}

		/// <summary>Raised when a setting of this stick changes, whoever changes it.</summary>
		public event EventHandler SettingsChanged;

		/// <summary>Raised when the person chooses a style in the Style list.</summary>
		public event EventHandler StyleChosen;

		/// <summary>The settings as the controls hold them now, as the engine reads them from a preset.</summary>
		public MouseStickSettings ReadSettings()
		{
			int button, key;
			MouseStickSettings.ParseButton((ButtonComboBox.SelectedItem as KeyValuePair)?.Value, out button, out key);
			return new MouseStickSettings
			{
				Style = (MouseStyle)Selected(StyleComboBox),
				SensitivityX = SensitivityXTrackBar.Value,
				SensitivityY = SensitivityYTrackBar.Value,
				SmoothingMs = SmoothingTrackBar.Value,
				ReturnMs = ReturnTrackBar.Value,
				Active = (MouseActive)Selected(ActiveComboBox),
				Button = button,
				Key = key,
			};
		}

		internal static string StyleName(MouseStyle style)
		{
			switch (style)
			{
				case MouseStyle.Speed: return UiLanguage.T("MouseStickUserControl.Speed", "Speed");
				case MouseStyle.Screen: return UiLanguage.T("MouseStickUserControl.Screen", "Screen");
				case MouseStyle.Wheel: return UiLanguage.T("MouseStickUserControl.Wheel", "Wheel");
				default: return UiLanguage.T("MouseStickUserControl.Position", "Position");
			}
		}

		internal static string StyleExplanation(MouseStyle style)
		{
			switch (style)
			{
				case MouseStyle.Speed: return UiLanguage.T("MouseStickUserControl.SpeedExplanation", "follows how fast the mouse moves");
				case MouseStyle.Screen: return UiLanguage.T("MouseStickUserControl.ScreenExplanation", "follows where the pointer is");
				case MouseStyle.Wheel: return UiLanguage.T("MouseStickUserControl.WheelExplanation", "like Position, then back to centre");
				default: return UiLanguage.T("MouseStickUserControl.PositionExplanation", "follows how far the mouse moved");
			}
		}

		static string ActiveText(MouseActive active)
		{
			switch (active)
			{
				case MouseActive.HeldCentre: return UiLanguage.T("MouseStickUserControl.HeldCentre", "While the button is held, then centre");
				case MouseActive.HeldStay: return UiLanguage.T("MouseStickUserControl.HeldStay", "While the button is held, then stay");
				case MouseActive.Toggle: return UiLanguage.T("MouseStickUserControl.Toggle", "The button turns it on and off");
				default: return UiLanguage.T("MouseStickUserControl.Always", "Always");
			}
		}

		static string ButtonText(string value)
		{
			int button, key;
			MouseStickSettings.ParseButton(value, out button, out key);
			if (key != 0)
				return string.Format(UiLanguage.T("MouseStickUserControl.KeyName", "Key {0}"), (Keys)key);
			if (button == 0)
				return UiLanguage.T("MouseStickUserControl.NoButton", "None");
			var format = button == 1 ? UiLanguage.T("MouseStickUserControl.LeftMouseButton", "Button {0} (mouse left)")
				: button == 2 ? UiLanguage.T("MouseStickUserControl.RightMouseButton", "Button {0} (mouse right)")
				: button == 3 ? UiLanguage.T("MouseStickUserControl.MiddleMouseButton", "Button {0} (mouse middle)")
				: UiLanguage.T("MouseStickUserControl.ButtonNumber", "Button {0}");
			return string.Format(format, button);
		}

		/// <summary>The stick the control sets, shown as the group's title.</summary>
		public string StickName
		{
			get { return StickGroupBox.Text; }
			set { StickGroupBox.Text = value; }
		}

		static int Selected(ComboBox box)
		{
			return ValueOf(box.SelectedItem);
		}

		static int ValueOf(object valueItem)
		{
			var item = valueItem as KeyValuePair;
			int value;
			return item != null && int.TryParse(item.Value, out value) ? value : 0;
		}

		/// <summary>Greys out what the style and the activation chosen do not use.</summary>
		void UpdateEnabled()
		{
			var style = (MouseStyle)Selected(StyleComboBox);
			var active = (MouseActive)Selected(ActiveComboBox);
			Enable(style != MouseStyle.Position && style != MouseStyle.Wheel, SmoothingLabel, SmoothingTrackBar, SmoothingTextBox);
			// A wheel goes back to the centre only once the mouse lets it go.
			var returns = style == MouseStyle.Wheel ? active == MouseActive.HeldCentre || active == MouseActive.Toggle : style != MouseStyle.Screen;
			Enable(returns, ReturnLabel, ReturnTrackBar, ReturnTextBox);
			Enable(active != MouseActive.Always, ButtonLabel, ButtonComboBox, RecordButton);
			if (!RecordButton.Enabled)
				StopRecording();
		}

		#region Record a button or a key

		/// <summary>The buttons a mouse has, which the Button list holds after None: left, right, middle and the two side buttons.</summary>
		internal const int MouseButtonCount = 5;

		/// <summary>
		/// The index of the Button list's one other item, after None and the mouse's buttons: a keyboard key, or a device's
		/// button past the mouse's, recorded or stored.
		/// </summary>
		const int OtherItemIndex = MouseButtonCount + 1;

		const int WmKeyDown = 0x100, WmSysKeyDown = 0x104;
		const int WmNcLButtonDown = 0xA1, WmNcRButtonDown = 0xA4, WmNcMButtonDown = 0xA7, WmNcXButtonDown = 0xAB;
		const int WmLButtonDown = 0x201, WmRButtonDown = 0x204, WmMButtonDown = 0x207, WmXButtonDown = 0x20B;

		/// <summary>The bit of a key message that says the key was down already: set on each repeat of a key held.</summary>
		const long KeyWasDown = 1L << 30;

		bool _recording;
		Form _recordingForm;

		/// <summary>True while the next mouse button or keyboard key pressed is taken as the stick's button.</summary>
		internal bool IsRecording { get { return _recording; } }

		void StartRecording()
		{
			if (_recording || !RecordButton.Enabled)
				return;
			_recording = true;
			Application.AddMessageFilter(this);
			_recordingForm = FindForm();
			if (_recordingForm != null)
				_recordingForm.Deactivate += RecordingFormDeactivated;
			ShowRecording();
		}

		void StopRecording()
		{
			if (!_recording)
				return;
			_recording = false;
			Application.RemoveMessageFilter(this);
			if (_recordingForm != null)
				_recordingForm.Deactivate -= RecordingFormDeactivated;
			_recordingForm = null;
			if (!ButtonComboBox.IsDisposed)
				ShowRecording();
		}

		void RecordingFormDeactivated(object sender, EventArgs e)
		{
			StopRecording();
		}

		/// <summary>
		/// Makes the Record button square and as tall as the Button list beside it, which the theme gives a button's height, so
		/// the record dot has the same room on every side at any scale.
		/// </summary>
		/// <remarks>A button that sizes itself keeps room round a text it does not have, and would be wider than it is tall.</remarks>
		void FitRecordButton()
		{
			var side = ButtonComboBox.Height;
			if (RecordButton.Size != new Size(side, side))
				RecordButton.Size = new Size(side, side);
		}

		/// <summary>
		/// Lights the Button list red while the next press is taken, as the General page lights the box it records into, and
		/// gives it the theme's look back after. The Record button shows the record dot, and the stop square while it records.
		/// </summary>
		void ShowRecording()
		{
			FormsTheme.SetLight(ButtonComboBox, _recording ? PadControlImager.LightColor(NavImageType.Record) : Color.Empty,
				FormsTheme.LightPalette["ForegroundBlack"]);
			RecordButton.Image = _recording ? Properties.Resources.stop_32x32 : Properties.Resources.bullet_ball_glass_red_32x32;
		}

		bool IMessageFilter.PreFilterMessage(ref Message m)
		{
			return Record(ref m);
		}

		/// <summary>Takes the mouse button or keyboard key a message presses as the stick's button, while recording.</summary>
		/// <returns>True when the message was taken, which keeps it from the control it was for.</returns>
		internal bool Record(ref Message m)
		{
			if (!_recording)
				return false;
			switch (m.Msg)
			{
				case WmKeyDown:
				case WmSysKeyDown:
					// A key held from before, such as the Enter that pressed Record, repeats: only a new press is taken.
					if ((m.LParam.ToInt64() & KeyWasDown) == 0)
						OnRecorded(0, KeyOf(m));
					return true;
				case WmLButtonDown:
				case WmNcLButtonDown:
					return RecordMouse(m, 1);
				case WmRButtonDown:
				case WmNcRButtonDown:
					return RecordMouse(m, 2);
				case WmMButtonDown:
				case WmNcMButtonDown:
					return RecordMouse(m, 3);
				case WmXButtonDown:
				case WmNcXButtonDown:
					var side = (int)((m.WParam.ToInt64() >> 16) & 0xFFFF);
					return side == 1 || side == 2 ? RecordMouse(m, 3 + side) : false;
				default:
					return false;
			}
		}

		bool RecordMouse(Message m, int button)
		{
			// A press on the Record button is for the button: it stops the recording.
			if (Control.FromHandle(m.HWnd) == RecordButton)
				return false;
			OnRecorded(button, 0);
			return true;
		}

		/// <summary>The virtual-key code a key message presses, the left or right of Shift, Ctrl and Alt told apart.</summary>
		static int KeyOf(Message m)
		{
			var key = (int)(m.WParam.ToInt64() & 0xFF);
			var details = m.LParam.ToInt64();
			var extended = (details & 0x1000000) != 0;
			switch ((Keys)key)
			{
				case Keys.ShiftKey: return (int)(((details >> 16) & 0xFF) == 0x36 ? Keys.RShiftKey : Keys.LShiftKey);
				case Keys.ControlKey: return (int)(extended ? Keys.RControlKey : Keys.LControlKey);
				case Keys.Menu: return (int)(extended ? Keys.RMenu : Keys.LMenu);
				default: return key;
			}
		}

		/// <summary>Stops recording and chooses what was pressed in the Button list, as a person choosing it does.</summary>
		/// <param name="button">The device's button counted from 1, or 0 when a key was pressed.</param>
		/// <param name="key">The virtual-key code of the key pressed, or 0.</param>
		internal void OnRecorded(int button, int key)
		{
			StopRecording();
			if (key != 0)
				SelectOther(ButtonComboBox, MouseStickSettings.KeyText(key));
			else
				ButtonComboBox.SelectedIndex = button;
			// The key pressed may still be held and repeat: not on the Record button, where it would press it again.
			ButtonComboBox.Focus();
		}

		/// <summary>
		/// Chooses a keyboard key, or a device's button past the mouse's, in a Button list: its item is the one after the
		/// mouse's buttons, added or given the value.
		/// </summary>
		/// <param name="box">The Button list.</param>
		/// <param name="value">The value as it is stored: K and a virtual-key code, or a button's number.</param>
		static void SelectOther(ComboBox box, string value)
		{
			var item = new KeyValuePair("", value);
			if (box.Items.Count <= OtherItemIndex)
				box.Items.Add(item);
			else if (((KeyValuePair)box.Items[OtherItemIndex]).Value != item.Value)
				box.Items[OtherItemIndex] = item;
			box.SelectedIndex = OtherItemIndex;
		}

		/// <summary>Chooses a stored keyboard key, or a stored button past the mouse's, in a Button list.</summary>
		/// <returns>False when the stored value is None or one of the mouse's buttons, which the list holds already.</returns>
		internal static bool ShowOther(ComboBox box, string value)
		{
			int button, key;
			MouseStickSettings.ParseButton(value, out button, out key);
			if (key == 0 && button <= MouseButtonCount)
				return false;
			SelectOther(box, key != 0 ? MouseStickSettings.KeyText(key) : button.ToString());
			return true;
		}

		#endregion

		static void Enable(bool enabled, params Control[] controls)
		{
			foreach (var control in controls)
				control.Enabled = enabled;
		}
	}
}
