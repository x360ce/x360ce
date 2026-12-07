using JocysCom.ClassLibrary.Controls.Themes;
using JocysCom.ClassLibrary.Controls.UiTree;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	/// <summary>
	/// The small "fx" switch that turns a mapping box into an expression, in the manner of a
	/// spreadsheet formula bar.
	/// </summary>
	/// <remarks>
	/// It is quiet until it is wanted: a plate like the boxes beside it with faint letters while off, a button
	/// of the theme's own while on, and the theme's hover colour under the mouse. Whether the formula works is
	/// not said here but in the colour of its text.
	/// </remarks>
	public class MapExpressionToggle : CheckBox
	{

		/// <summary>The switch's width, beside its box.</summary>
		public const int ToggleWidth = 20;

		/// <summary>The two letters on the face, which are the same on every one of these.</summary>
		/// <remarks>
		/// Kept apart from <see cref="Control.Text"/>, which has to say which row this switch belongs
		/// to so that it can be told from the other twenty nine.
		/// </remarks>
		public const string Label = "fx";

		public MapExpressionToggle()
		{
			Appearance = Appearance.Button;
			FlatStyle = FlatStyle.Flat;
			// Windows reports a button of this kind by its text, and by nothing else: the accessible
			// name and the control name are both ignored for it. So the text carries who this switch
			// belongs to, and the two letters on the face are drawn separately.
			Text = "Formula";
			Font = new Font("Segoe UI", 7f, FontStyle.Regular);
			TextAlign = ContentAlignment.MiddleCenter;
			Margin = Padding.Empty;
			Padding = Padding.Empty;
			TabStop = false;
			FlatAppearance.BorderSize = 0;
			FlatAppearance.CheckedBackColor = Color.Transparent;
			FlatAppearance.MouseOverBackColor = Color.Transparent;
			FlatAppearance.MouseDownBackColor = Color.Transparent;
			AccessibleRole = AccessibleRole.CheckButton;
		}

		/// <summary>
		/// Describes this switch to a screen reader, and to anything driving the window by name.
		/// </summary>
		/// <remarks>
		/// Given outright rather than left to the default, which reports a button that draws its own
		/// label as an unnamed blank area with no role. What a person hears, and what a test asks for,
		/// then does not exist.
		/// </remarks>
		protected override AccessibleObject CreateAccessibilityInstance()
		{
			return new ToggleAccessibleObject(this);
		}

		private sealed class ToggleAccessibleObject : Control.ControlAccessibleObject
		{
			public ToggleAccessibleObject(MapExpressionToggle owner) : base(owner) { }

			private MapExpressionToggle Toggle { get { return (MapExpressionToggle)Owner; } }

			public override string Name
			{
				get { return Owner.AccessibleName ?? "Formula"; }
				set { Owner.AccessibleName = value; }
			}

			public override string Description { get { return Owner.AccessibleDescription; } }

			public override AccessibleRole Role { get { return AccessibleRole.CheckButton; } }

			public override AccessibleStates State
			{
				get
				{
					var state = AccessibleStates.Focusable;
					if (Toggle.Checked)
						state |= AccessibleStates.Checked;
					if (!Toggle.Enabled)
						state |= AccessibleStates.Unavailable;
					return state;
				}
			}

			/// <summary>What pressing it does now, which depends on which way it is set.</summary>
			public override string DefaultAction
			{
				get { return Toggle.Checked ? "Use a single control" : "Write a formula"; }
			}

			public override void DoDefaultAction()
			{
				Toggle.Checked = !Toggle.Checked;
			}
		}

		/// <summary>
		/// Names this switch after the row it belongs to, for anything driving the window without a
		/// mouse.
		/// </summary>
		/// <param name="rowName">The row, as a person reads it, such as "Right Trigger".</param>
		/// <remarks>
		/// Three separate names are needed and they are not interchangeable.
		///
		/// The control's own <see cref="Control.Name"/> is what Windows reports as the automation
		/// identifier. Left unset it reports the window handle instead, which is a different number
		/// every run, so nothing can ever ask for the same switch twice.
		///
		/// The accessible name is what a screen reader says and what a test asks for by name. One name
		/// shared by thirty switches identifies none of them, so it carries the row.
		///
		/// The description says what pressing it does, which the name deliberately does not.
		/// </remarks>
		public void NameAfterRow(string rowName)
		{
			var plain = string.IsNullOrEmpty(rowName) ? "Mapping" : rowName;
			Name = plain.Replace(" ", "") + "ExpressionToggle";
			// The text is what Windows actually reports, so it is the one that has to be distinct.
			Text = plain + " formula";
			AccessibleName = Text;
			AccessibleDescription = "Writes the " + plain + " mapping as a formula instead of choosing one control.";
		}

		private bool _hovered;

		/// <summary>Whether what the box holds is a formula the program can run.</summary>
		public enum FormulaState
		{
			/// <summary>Not a formula, so there is nothing to say about it.</summary>
			None,
			/// <summary>Understood, compiled, and driving the row now.</summary>
			Working,
			/// <summary>Written down but not understood, so the row is doing nothing.</summary>
			Broken,
		}

		private FormulaState _state;
		private string _problem;

		/// <summary>Whether the formula in the box works, as this switch is currently showing it.</summary>
		public FormulaState State { get { return _state; } }


		protected override void OnMouseEnter(EventArgs e)
		{
			_hovered = true;
			Invalidate();
			base.OnMouseEnter(e);
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			_hovered = false;
			Invalidate();
			base.OnMouseLeave(e);
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			Invalidate();
			base.OnMouseDown(e);
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			Invalidate();
			base.OnMouseUp(e);
		}

		protected override void OnCheckedChanged(EventArgs e)
		{
			Invalidate();
			base.OnCheckedChanged(e);
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			// Drawn entirely here, without the button underneath. The button pads its own label, which
			// at this width clips a two letter word down to a stray mark, and letting it draw as well
			// would put that mark behind this one.
			var background = Parent == null ? SystemColors.Control : Parent.BackColor;
			using (var brush = new SolidBrush(background))
				e.Graphics.FillRectangle(brush, ClientRectangle);
			// Off, a plate in the field colour with the edge of the theme's check box, rounded as the boxes beside it are, so it sits in
			// a row of boxes as one of them. On, a button as every other button of the program is, and under the mouse the colour
			// every other button has there, pressed or not.
			var down = _hovered && MouseButtons == MouseButtons.Left;
			var plate = FormsTheme.GetColor(down ? "BackgroundDarkPressed" : _hovered ? "BackgroundDarkSelected" : Checked ? "BackgroundDark" : "BackgroundWhite");
			var edge = _hovered || Checked ? plate : FormsTheme.GetColor("BorderCheck");
			// Faint while off, so a row of them is barely noticed; plain on a button of the theme's.
			var colour = Checked || _hovered ? SystemColors.ControlText : Blend(plate, SystemColors.WindowText, 0.22);
			var alpha = Enabled ? 255 : 64;
			var smoothing = e.Graphics.SmoothingMode;
			e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			var radius = (int)Math.Round(AppHelper.CornerRadius * JocysCom.ClassLibrary.Controls.ControlsHelper.DpiScale);
			using (var path = AppHelper.RoundedRectangle(new Rectangle(0, 0, Width - 1, Height - 1), radius))
			using (var brush = new SolidBrush(Color.FromArgb(alpha, plate)))
			using (var pen = new Pen(Color.FromArgb(alpha, edge)))
			{
				e.Graphics.FillPath(brush, path);
				e.Graphics.DrawPath(pen, path);
			}
			e.Graphics.SmoothingMode = smoothing;
			// The text is drawn without transparency, so a switch that cannot be used has its colour faded towards the plate instead.
			TextRenderer.DrawText(e.Graphics, Label, Font, ClientRectangle, Enabled ? colour : Blend(plate, colour, 0.25),
				TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
		}

		/// <summary>The colour of a formula's text while the program does not understand it: the red of a mapping being recorded.</summary>
		public static Color BrokenTextColour { get { return PadControlImager.LightColor(NavImageType.Record); } }

		/// <summary>True when the box holds a formula the program does not understand, which drives nothing.</summary>
		public static bool IsBroken(ComboBox box)
		{
			var toggle = For(box);
			return toggle != null && toggle._state == FormulaState.Broken;
		}

		/// <summary>Shows a formula the program does not understand in red text, and any other text in the box's own colour.</summary>
		private static void ShowFormulaText(ComboBox box, FormulaState state)
		{
			var broken = BrokenTextColour;
			if (state == FormulaState.Broken)
			{
				if (box.ForeColor != broken)
					box.ForeColor = broken;
			}
			else if (box.ForeColor == broken)
				box.ResetForeColor();
		}

		private static Color Blend(Color from, Color to, double amount)
		{
			return Color.FromArgb(
				(int)(from.R + (to.R - from.R) * amount),
				(int)(from.G + (to.G - from.G) * amount),
				(int)(from.B + (to.B - from.B) * amount));
		}

		#region Attaching to a mapping box

		private static readonly Dictionary<ComboBox, MapExpressionToggle> Attached =
			new Dictionary<ComboBox, MapExpressionToggle>();

		/// <summary>
		/// The row a mapping box belongs to, in the words a person reads on screen.
		/// </summary>
		/// <remarks>
		/// Taken from the box's own accessible name where it has one, because that is already the row
		/// as a person reads it. Otherwise from the control name, which is written as one word.
		/// </remarks>
		public static string RowNameFor(ComboBox box)
		{
			if (box == null)
				return null;
			if (!string.IsNullOrEmpty(box.AccessibleName))
				return box.AccessibleName;
			var name = box.Name ?? "";
			if (name.EndsWith("ComboBox", StringComparison.Ordinal))
				name = name.Substring(0, name.Length - "ComboBox".Length);
			// "RightTrigger" reads as "Right Trigger".
			var spaced = new System.Text.StringBuilder(name.Length + 8);
			for (int i = 0; i < name.Length; i++)
			{
				if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
					spaced.Append(' ');
				spaced.Append(name[i]);
			}
			return spaced.ToString();
		}

		/// <summary>Switch belonging to a mapping box, or null when it has none.</summary>
		public static MapExpressionToggle For(ComboBox box)
		{
			MapExpressionToggle toggle;
			return box != null && Attached.TryGetValue(box, out toggle) ? toggle : null;
		}

		/// <summary>True when this box is currently holding an expression rather than one control.</summary>
		public static bool IsWritingExpression(ComboBox box)
		{
			var toggle = For(box);
			return toggle != null && toggle.Checked;
		}

		/// <summary>
		/// Puts a switch just before a mapping box, in the cell its table keeps for it, as tall as the box.
		/// </summary>
		/// <remarks>
		/// The box's own margins stand the switch apart from it and from the row above and below, so the row keeps the
		/// height and the gaps of every other row of boxes. A box that does not stand in a table gets no switch.
		/// </remarks>
		public static MapExpressionToggle AttachTo(ComboBox box)
		{
			var table = box == null ? null : box.Parent as TableLayoutPanel;
			if (table == null || Attached.ContainsKey(box))
				return For(box);
			var toggle = new MapExpressionToggle
			{
				Size = new Size(ToggleWidth, box.Height),
				Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Right,
				Margin = new Padding(box.Margin.Left, box.Margin.Top, 0, box.Margin.Bottom),
				// Read with its box by the interface tree, which lists a table's controls in this order.
				TabIndex = box.TabIndex,
			};
			// Named after the box it belongs to, which already carries the row. "RightTriggerComboBox"
			// becomes "Right Trigger", so the switch answers to the same words a person reads on screen.
			toggle.NameAfterRow(RowNameFor(box));
			var cell = table.GetCellPosition(box);
			table.Controls.Add(toggle, cell.Column - 1, cell.Row);
			Attached.Add(box, toggle);
			toggle.CheckedChanged += (sender, e) => Switch(box, toggle.Checked);
			// Every keystroke is checked, so the switch says whether the formula works while it is
			// being written. Applying it is not done here: the box reports its own typing once it has
			// been switched over, the same way every other box that is typed into does.
			box.TextChanged += (sender, e) => ShowValidity(box);
			// A theme taken on puts the box's own text colour back, so the red of a formula that is not understood is put on again.
			EventHandler themed = (sender, e) => ShowValidity(box);
			FormsTheme.ThemeChanged += themed;
			box.Disposed += (sender, e) => FormsTheme.ThemeChanged -= themed;
			// Hovering shows the formula this row's settings already amount to, before anything is
			// switched. That is where somebody first learns the feature exists, and what their own dead
			// zone and sensitivity actually do, without having to commit to anything.
			toggle.MouseEnter += (sender, e) => ShowHint(toggle, box);
			return toggle;
		}

		/// <summary>
		/// Puts a box into expression mode showing a stored expression, when the value is one.
		/// </summary>
		/// <returns>True when the value was an expression and the box now shows it.</returns>
		/// <remarks>
		/// Loading has to restore the switch as well as the text. A row holding a function whose switch
		/// was off would show an empty dropdown, tell the person nothing is mapped, and replace their
		/// function with nothing the next time anything was saved.
		/// </remarks>
		public static bool ShowExpression(ComboBox box, string value)
		{
			if (!MapExpression.IsExpression(value))
			{
				// Coming back to a plain mapping, the switch has to come back off, or the row would
				// stay editable while holding a value chosen from a list.
				var current = For(box);
				if (current != null && current.Checked)
					current.Checked = false;
				return false;
			}
			// The text is put in first and the switch is set afterwards. Setting the switch first runs
			// the change-over against whatever the box still held, which seeds a formula from the old
			// mapping only to overwrite it a line later.
			box.DropDownStyle = ComboBoxStyle.DropDown;
			box.Text = value;
			// A switch that is not there yet does not stop the formula being shown. Saying otherwise
			// sent the value back down the path that reads it as the name of a control, which turns a
			// formula into nothing and loses what the person wrote.
			var toggle = For(box);
			if (toggle != null)
				toggle.Checked = true;
			return true;
		}

		private static readonly ToolTip Hint = new ToolTip { AutoPopDelay = 20000, InitialDelay = 400 };

		/// <summary>
		/// Puts this row's dead zone, sensitivity and anti dead zone on the switch as the formula that
		/// produces them.
		/// </summary>
		private static void ShowWhatTheSettingsAmountTo(MapExpressionToggle toggle, ComboBox box)
		{
			var seed = SeedFor(box);
			Hint.SetToolTip(toggle, string.IsNullOrEmpty(seed)
				? UiLanguage.T("MapExpressionToggle.WriteFormula", "Write this mapping as a formula.")
				: string.Format(UiLanguage.T("MapExpressionToggle.EquivalentFormula",
					"Write this mapping as a formula. These settings are the same as:\r\n{0}\r\n\r\n" +
					"Switching over replaces the dead zone, anti dead zone and sensitivity on this row " +
					"with the formula, which starts out doing exactly what they do now."), seed));
		}

		/// <summary>
		/// This row's current settings written as an expression, or null when there is nothing to write.
		/// </summary>
		/// <remarks>
		/// Only a stick or a trigger is seeded. The shaping settings count in the destination's own
		/// units, and a button has no travel to shape, so seeding one would invent a number rather than
		/// preserve a setting.
		/// </remarks>
		private static string SeedFor(ComboBox box)
		{
			var map = SettingsManager.Current.SettingsMap.FirstOrDefault(x => x.Control == box);
			if (map == null || string.IsNullOrEmpty(map.IniKey))
				return null;
			// Written the way a formula names the control, not the way it is stored. The two disagree
			// about buttons: storage keeps button one as "1", which inside a formula is the number one.
			var source = MapExpressionSeed.AsExpressionSource(SettingsConverter.ToIniValue(box.Text));
			if (string.IsNullOrEmpty(source))
				return null;
			var destinationMax = DestinationMax(map.Code);
			if (destinationMax <= 0f)
				return MapExpression.Prefix + source;
			return MapExpressionSeed.FromSettings(source,
				NumberFor(map, "DeadZone"), NumberFor(map, "AntiDeadZone"), NumberFor(map, "Linear"),
				destinationMax);
		}

		/// <summary>Range the row drives, or nought when it is not one that gets shaped.</summary>
		private static float DestinationMax(MapCode code)
		{
			switch (code)
			{
				case MapCode.LeftTrigger:
				case MapCode.RightTrigger:
					return MapExpressionSeed.TriggerMax;
				case MapCode.LeftThumbAxisX:
				case MapCode.LeftThumbAxisY:
				case MapCode.RightThumbAxisX:
				case MapCode.RightThumbAxisY:
					return MapExpressionSeed.ThumbMax;
				default:
					return 0f;
			}
		}

		/// <summary>
		/// Value of one of this row's companion settings, read from the control that shows it.
		/// </summary>
		/// <remarks>
		/// Read from the interface rather than from storage so the formula matches what the person is
		/// looking at, including a change they have made but not yet saved.
		/// </remarks>
		private static float NumberFor(SettingsMapItem map, string suffix)
		{
			var path = map.IniPath + suffix;
			var companion = SettingsManager.Current.SettingsMap
				.FirstOrDefault(x => string.Equals(x.IniPath, path, StringComparison.OrdinalIgnoreCase));
			if (companion == null)
				return 0f;
			var trackBar = companion.Control as TrackBar;
			if (trackBar != null)
				return trackBar.Value;
			var number = companion.Control as NumericUpDown;
			if (number != null)
				return (float)number.Value;
			float parsed;
			return companion.Control != null
				&& float.TryParse(companion.Control.Text, System.Globalization.NumberStyles.Float,
					System.Globalization.CultureInfo.InvariantCulture, out parsed)
				? parsed : 0f;
		}

		/// <summary>Reads what the box now holds and shows on the switch whether it works.</summary>
		/// <remarks>
		/// Run on every keystroke. Reading a formula this short is far cheaper than the poll it feeds,
		/// and it is the only way the person can be told which of the two states they are in while they
		/// are still typing.
		/// </remarks>
		private static void ShowValidity(ComboBox box)
		{
			var toggle = For(box);
			if (toggle == null)
				return;
			var state = FormulaState.None;
			string problem = null;
			if (MapExpression.IsExpression(box.Text))
			{
				MapExpression parsed;
				string error;
				int position;
				if (MapExpression.TryParse(box.Text, out parsed, out error, out position))
				{
					state = FormulaState.Working;
				}
				else
				{
					state = FormulaState.Broken;
					problem = error;
				}
			}
			ShowFormulaText(box, state);
			if (toggle._state == state && toggle._problem == problem)
				return;
			toggle._state = state;
			toggle._problem = problem;
			toggle.Invalidate();
		}

		/// <summary>What the switch says when it is pointed at, which depends on the state it is in.</summary>
		private static void ShowHint(MapExpressionToggle toggle, ComboBox box)
		{
			if (!toggle.Checked)
			{
				ShowWhatTheSettingsAmountTo(toggle, box);
				return;
			}
			Hint.SetToolTip(toggle, toggle._state == FormulaState.Broken
				? string.Format(UiLanguage.T("MapExpressionToggle.BrokenFormula",
					"This formula is not understood, so the row is doing nothing: {0}"), toggle._problem)
				: UiLanguage.T("MapExpressionToggle.WorkingFormula", "This formula is understood and is driving the row."));
		}

		/// <summary>What a box held before its formula was written, so switching the formula off gives it back.</summary>
		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ComboBox, string> PlainText =
			new System.Runtime.CompilerServices.ConditionalWeakTable<ComboBox, string>();

		/// <summary>Turns writing an expression on or off for one mapping box.</summary>
		private static void Switch(ComboBox box, bool on)
		{
			if (on)
			{
				PlainText.Remove(box);
				if (!MapExpression.IsExpression(box.Text) && !string.IsNullOrEmpty(box.Text))
					PlainText.Add(box, box.Text);
				// Editable, because an expression is typed. The list still works, and now inserts a
				// control name where the cursor is rather than replacing everything.
				box.DropDownStyle = ComboBoxStyle.DropDown;
				// A box being typed into announces itself through different events than a list, and the
				// program chose which to listen to when it first attached, long before this. Without
				// asking it to listen again, a formula reports nothing while it is written and the row
				// keeps doing whatever it did before. Done before the text is put in, so the formula it
				// starts with is applied rather than sitting there unused.
				SettingsManager.Current.RewireControl(box);
				if (!MapExpression.IsExpression(box.Text))
					// Seeded from what the row already does, so switching over changes nothing until
					// the person edits it, and they are shown their own tuning in the new syntax.
					box.Text = SeedFor(box) ?? MapExpression.Prefix;
				box.Focus();
				box.SelectionStart = box.Text.Length;
				box.SelectionLength = 0;
			}
			else
			{
				// Leaving expression mode discards the expression: a half-written one is not a mapping,
				// and keeping it while the box says otherwise would be worse than losing it. Cleared
				// before the shape changes, so the clearing is reported and the row stops at once.
				string plain;
				if (MapExpression.IsExpression(box.Text))
					box.Text = "";
				box.DropDownStyle = ComboBoxStyle.DropDownList;
				SettingsManager.Current.RewireControl(box);
				// The mapping the box had before the formula comes back, so the row works again and its box lights again.
				// It is put in as the list puts a chosen mapping in. A list that changed shape, or whose text was set, selects its
				// matching item without reporting it, which leaves the box showing a mapping that was never saved; so nothing is
				// left selected, and the selecting is what reports.
				if (PlainText.TryGetValue(box, out plain) && (string.IsNullOrEmpty(box.Text) || box.Text == plain))
				{
					PlainText.Remove(box);
					box.SelectedIndex = -1;
					SettingsManager.ShowComboBoxValue(box, plain);
				}
			}
			ShowValidity(box);
		}

		/// <summary>
		/// Writes a control name into a box that is holding an expression, at the cursor.
		/// </summary>
		/// <returns>True when the box was holding an expression and the name was inserted.</returns>
		/// <remarks>
		/// This is what lets the existing list and the recorder keep working while an expression is
		/// being written: both already produce a control name, and both call the same place to deliver
		/// it. Inserting rather than replacing is the only difference.
		/// </remarks>
		public static bool InsertControlName(ComboBox box, string displayText)
		{
			if (!IsWritingExpression(box) || string.IsNullOrEmpty(displayText))
				return false;
			// The list shows "Axis 1"; an expression is written in the stored form, "a1".
			var name = SettingsConverter.ToIniValue(displayText);
			if (string.IsNullOrEmpty(name))
				return false;
			var text = box.Text ?? "";
			var at = box.SelectionStart;
			if (at < 0 || at > text.Length)
				at = text.Length;
			var remove = Math.Min(box.SelectionLength, text.Length - at);
			box.Text = text.Substring(0, at) + name + text.Substring(at + remove);
			// The cursor lands after what was inserted, and the box keeps focus, so a name can be
			// followed straight away by the arithmetic it belongs to.
			box.SelectionStart = at + name.Length;
			box.SelectionLength = 0;
			box.Focus();
			return true;
		}

		#endregion

	}
}
