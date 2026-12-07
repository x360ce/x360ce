using JocysCom.ClassLibrary.Controls.Themes;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	public partial class PadControlImager : IDisposable
	{

		public PadControlImager()
		{
			Recorder = new Recorder();
		}

		public Recorder Recorder;

		public XboxImageUserControl ImageControl;

		public void SetImages(bool enabled)
		{
			if (ImageControl != null)
				ImageControl.SetEnabled(enabled);
		}

		#region Lights

		/// <summary>The mappings this picture and its boxes show: each with its place on the picture and its box.</summary>
		public ImageInfos Infos;

		/// <summary>Whether the pointer is on the controller picture, which shows every mark at once.</summary>
		public bool OverlaysShown;

		/// <summary>Shows every mark on the picture, to check where they stand.</summary>
		public bool ShowAllMarks;

		/// <summary>
		/// The payload of a chip of the Source Input panel being dragged, or null: every box and every mark that takes it
		/// (<see cref="TakesNow"/>) is lit blue, and the one the chip is over yellow (<see cref="DropTarget"/>).
		/// </summary>
		public string Dropping;

		/// <summary>
		/// Whether a mapping's box takes a control, as its menu offers them: the D-Pad's takes a whole POV and nothing else, and
		/// every other box anything but a whole POV.
		/// </summary>
		/// <param name="code">The mapping the box is for.</param>
		/// <param name="payload">What maps the control: "Button 6", "Axis 1", "POV 1", "POV 1 Up".</param>
		public static bool Takes(MapCode code, string payload)
		{
			MapType type;
			int index;
			if (!SettingsConverter.TryParseTextValue(payload, out type, out index))
				return false;
			return (code == MapCode.DPad) == (type == MapType.POV);
		}

		/// <summary>
		/// Whether a mapping takes the chip being dragged now: its box is on and takes the payload (<see cref="Takes"/>). The
		/// box and the mark of such a mapping are the places the chip may land.
		/// </summary>
		public bool TakesNow(MapCode code, string payload)
		{
			if (Infos == null)
				return false;
			foreach (var ii in Infos)
				if (ii.Code == code)
					return ii.Control != null && ii.Control.Enabled && Takes(code, payload);
			return false;
		}

		/// <summary>
		/// The mapping a chip dropped on a mark of the picture goes to: of the mappings that share the mark, the one that takes
		/// it, an axis or a slider going to the axis of a stick and anything else to its direction.
		/// </summary>
		/// <param name="mark">The mark, as the code it is drawn for (<see cref="ControllerArt.GetNameCode"/>).</param>
		/// <param name="payload">What maps the control: "Button 6", "Axis 1", "POV 1".</param>
		/// <returns>The mapping, or null when none sharing the mark takes the payload.</returns>
		public MapCode? DropCode(MapCode mark, string payload)
		{
			MapType type;
			int index;
			if (Infos == null || !SettingsConverter.TryParseTextValue(payload, out type, out index))
				return null;
			var axis = type == MapType.Axis || type == MapType.Slider;
			MapCode? found = null;
			foreach (var ii in Infos)
			{
				if (ControllerArt.GetNameCode(ii.Code) != mark || !TakesNow(ii.Code, payload))
					continue;
				// A stick's axis has no mark of its own: it is the mapping whose code is not the mark's.
				if (!found.HasValue || (ii.Code != mark) == axis)
					found = ii.Code;
			}
			return found;
		}

		/// <summary>
		/// The mapping whose box or mark a dragged chip is over, or null. It is lit yellow, its box and its mark together, as
		/// the pointer lights them; the other places the chip may land stay blue.
		/// </summary>
		public MapCode? DropTarget;

		/// <summary>Puts the dragged chip over a mapping, or off every mapping with null.</summary>
		/// <param name="code">The mapping whose box or mark the chip is over, or null.</param>
		/// <param name="payload">What the chip maps.</param>
		/// <returns>Whether the mapping takes the chip; it is lit yellow only then.</returns>
		public bool DragOver(MapCode? code, string payload)
		{
			var takes = code.HasValue && TakesNow(code.Value, payload);
			var target = takes ? code : null;
			if (DropTarget != target)
			{
				DropTarget = target;
				UpdateLights();
			}
			return takes;
		}

		/// <summary>The text a drag carries, or null.</summary>
		public static string DroppedText(IDataObject data)
		{
			return data.GetDataPresent(DataFormats.Text) ? data.GetData(DataFormats.Text) as string : null;
		}

		/// <summary>
		/// Writes a dropped chip into a mapping's box, the way choosing it from the box's list does. The one way in for a chip
		/// dropped on the box and a chip dropped on its mark on the picture.
		/// </summary>
		/// <param name="code">The mapping dropped on.</param>
		/// <param name="payload">What the chip maps; only what the mapping takes is written, so a stray drop leaves nothing in a box.</param>
		public void Drop(MapCode? code, string payload)
		{
			DragOver(null, null);
			if (!code.HasValue || !TakesNow(code.Value, payload))
				return;
			SettingsManager.Current.SetComboBoxValue((ComboBox)Infos.Find(x => x.Code == code.Value).Control, payload);
		}

		/// <summary>The mapping whose box the pointer is on, or null.</summary>
		public MapCode? PointedBox;

		/// <summary>The mark the pointer is on, as the code it is drawn for (<see cref="ControllerArt.GetNameCode"/>), or null.</summary>
		public MapCode? PointedMark;

		/// <summary>
		/// The one rule for how a mapping is lit, the same on its box and on its mark on the picture, whatever its box holds, a
		/// control or a formula: recording outranks the pointer, the pointer outranks activity, and activity outranks the
		/// default.
		/// </summary>
		/// <param name="recording">The mapping is being recorded.</param>
		/// <param name="pointed">The pointer, or a dragged chip, is on its box or on its mark.</param>
		/// <param name="moving">The controller is given something for the part now (<see cref="ImageInfo.Active"/>).</param>
		/// <param name="normal">
		/// Its default blue applies: its mark is shown, the pointer being on the picture, or a dragged chip may land on it.
		/// </param>
		/// <returns>The state that wins, or null when the mapping is not lit.</returns>
		public static NavImageType? Light(bool recording, bool pointed, bool moving, bool normal)
		{
			if (recording)
				return NavImageType.Record;
			if (pointed)
				return NavImageType.Over;
			if (moving)
				return NavImageType.Active;
			if (normal)
				return NavImageType.Normal;
			return null;
		}

		/// <summary>The colour of a state, which its mark and its box are drawn in.</summary>
		/// <remarks>
		/// Default.xaml's colours, the same in both themes: red (ColorRecord) while recording or dragged, yellow (ColorOver)
		/// under the pointer or under a dragged chip, green (ColorActive) while moving, blue (ColorNormal) for a mark shown or
		/// a place a dragged chip may land.
		/// </remarks>
		public static Color LightColor(NavImageType type)
		{
			switch (type)
			{
				case NavImageType.Record:
					return FormsTheme.GetColor("ColorRecord");
				case NavImageType.Over:
					return FormsTheme.GetColor("ColorOver");
				case NavImageType.Active:
					return FormsTheme.GetColor("ColorActive");
				default:
					return FormsTheme.GetColor("ColorNormal");
			}
		}

		/// <summary>The state each mark is drawn in, by the code it is drawn for: kept to be filled again on each update.</summary>
		readonly Dictionary<MapCode, NavImageType?> _Marks = new Dictionary<MapCode, NavImageType?>();

		/// <summary>
		/// Lights every box and every mark from the state now, each by <see cref="Light"/>: what is recorded, where the pointer
		/// is, and what the controller is given for each part.
		/// </summary>
		/// <remarks>
		/// On the interface thread, from what the interface already holds: the recorder, the pointer and each part's activity,
		/// which <see cref="DrawState"/> read from the state the engine last published. The engine is not asked anything. The
		/// activity is the controller's output, so a box lights the same whether it holds a control, an inverted or half one,
		/// an axis that presses a button, or a formula. Two mappings that share a mark, such as a stick's X axis and its right,
		/// light it in the stronger of their two states. While a chip is dragged, the boxes and the marks that take it are blue
		/// and the one it is over yellow, by the same rule; a mark that does not take it is shown only as the pointer shows it.
		/// </remarks>
		public void UpdateLights()
		{
			if (Infos == null || ImageControl == null)
				return;
			var recorded = Recorder.Recording ? Recorder.CurrentMap : null;
			_Marks.Clear();
			foreach (var ii in Infos)
			{
				var mark = ControllerArt.GetNameCode(ii.Code);
				var recording = recorded != null && recorded.Code == ii.Code;
				var pointed = PointedBox == ii.Code || PointedMark == mark || DropTarget == ii.Code;
				var dropOn = Dropping != null && TakesNow(ii.Code, Dropping);
				// A formula that is not understood drives nothing, so nothing it held a moment ago keeps its box or its mark lit.
				var moving = ii.Active && !MapExpressionToggle.IsBroken(ii.Control as ComboBox);
				var boxLight = Light(recording, pointed, moving, dropOn);
				var light = Light(recording, pointed, moving, dropOn || ShowAllMarks || OverlaysShown);
				SetBoxColor(ii.Control as ComboBox, boxLight.HasValue ? LightColor(boxLight.Value) : Color.Empty);
				NavImageType? other;
				if (!_Marks.TryGetValue(mark, out other) || light.HasValue && (!other.HasValue || light.Value > other.Value))
					_Marks[mark] = light;
			}
			foreach (var pair in _Marks)
			{
				var light = pair.Value;
				// A mark being recorded blinks.
				var show = light.HasValue && (light.Value != NavImageType.Record || Recorder.DrawRecordingImage);
				ImageControl.SetImage(pair.Key, light ?? NavImageType.Normal, show);
			}
			// A recording that ends by itself changes what a click on the mark under the pointer does.
			ImageControl.ShowPointedHelp();
		}

		readonly Dictionary<ComboBox, Color> _Boxes = new Dictionary<ComboBox, Color>();

		/// <summary>
		/// Lights a mapping box in a colour, or puts it back to the theme's look with an empty one. The theme draws it
		/// (<see cref="FormsTheme.SetLight"/>), the same for a box that drops down and for one holding a formula, which is a
		/// text field, with the light theme's text colour on every lit colour, as the lit colours are as light in both themes.
		/// </summary>
		void SetBoxColor(ComboBox box, Color color)
		{
			if (box == null)
				return;
			Color current;
			if (!_Boxes.TryGetValue(box, out current) && color.IsEmpty)
				return;
			_Boxes[box] = color;
			FormsTheme.SetLight(box, color, FormsTheme.LightPalette["ForegroundBlack"]);
		}

		/// <summary>The colour a box is lit in now, or empty; what the box shows.</summary>
		public Color GetBoxColor(ComboBox box)
		{
			Color color;
			return box != null && _Boxes.TryGetValue(box, out color) ? color : Color.Empty;
		}

		#endregion

		/// <summary>A trigger's 0 to 255 on the scale of a source axis, 0 to 65535, which <see cref="InputChips.MoveStep"/> is a step of.</summary>
		const int TriggerScale = 257;

		/// <summary>Shows a part at rest with nothing lit, whatever it was doing a moment ago, as for a controller that is gone.</summary>
		public void DrawRest(ImageInfo ii)
		{
			ii.Motion.Reset();
			DrawState(ii, default(Gamepad));
		}

		/// <summary>
		/// Shows what the controller is given for one part: a trigger's bar, a stick's dot, and its name lit while it is used. A
		/// button is lit while it is pressed; a trigger, a stick axis or a stick direction while its value moves and for
		/// <see cref="InputChips.HoldMs"/> after, as the chip of a source axis is, wherever it rests.
		/// </summary>
		/// <param name="nowMs">The time, in milliseconds that never go back; <see cref="InputChips.Now"/> when not given.</param>
		public void DrawState(ImageInfo ii, Gamepad gp, long? nowMs = null)
		{
			bool on;
			// A trigger's dot rises with its travel.
			if (ii.Code == MapCode.LeftTrigger || ii.Code == MapCode.RightTrigger)
			{
				var isLeft = ii.Code == MapCode.LeftTrigger;
				var y = isLeft ? gp.LeftTrigger : gp.RightTrigger;
				ImageControl.SetTriggerLevel(isLeft, y / (float)byte.MaxValue);
			}
			// A stick's dot follows its axes.
			if (ii.Code == MapCode.LeftThumbButton || ii.Code == MapCode.RightThumbButton)
			{
				var isLeft = ii.Code == MapCode.LeftThumbButton;
				var x = isLeft ? gp.LeftThumbX : gp.RightThumbX;
				var y = isLeft ? gp.LeftThumbY : gp.RightThumbY;
				ImageControl.SetThumbPosition(isLeft, x / (float)short.MaxValue, y / (float)short.MaxValue);
			}
			// The D-Pad is on while one of its directions is held.
			if (ii.Code == MapCode.DPad)
			{
				on =
					gp.Buttons.HasFlag(GamepadButtonFlags.DPadUp) ||
					gp.Buttons.HasFlag(GamepadButtonFlags.DPadLeft) ||
					gp.Buttons.HasFlag(GamepadButtonFlags.DPadRight) ||
					gp.Buttons.HasFlag(GamepadButtonFlags.DPadDown);
			}
			// A trigger, a stick axis and a stick direction have no button of their own: they light while their value moves, by
			// the rule that lights the chip of a source axis, so one held still, or at its limit, goes dark and a wobble does not
			// light it. A direction's value is 0 while the stick points the other way, so it moves only as the stick does that way.
			else if (ii.Button == GamepadButtonFlags.None)
			{
				var trigger = ii.Code == MapCode.LeftTrigger || ii.Code == MapCode.RightTrigger;
				on = ii.Motion.Moved(ii.GetValue(gp) * (trigger ? TriggerScale : 1), nowMs ?? InputChips.Now);
			}
			else
			{
				on = gp.Buttons.HasFlag(ii.Button);
			}
			// A box that maps nothing is not lit, even while another box moves the same stick.
			on = on && ii.IsMapped;
			ii.Active = on;
			if (ii.Label != null)
				setLabelColor(on, ii.Label);
		}

		void setLabelColor(bool on, Control label)
		{
			var c = on ? AppHelper.VirtualOutputColor : SystemColors.ControlText;
			if (label.ForeColor != c)
				label.ForeColor = c;
		}

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		#region IDisposable

		// The bulk of the clean-up code is implemented in Dispose(bool)
		protected virtual void Dispose(bool disposing)
		{
			if (disposing)
			{
				Recorder.Dispose();
			}
		}

		#endregion
	}

}
