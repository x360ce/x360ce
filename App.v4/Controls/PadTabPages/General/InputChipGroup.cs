using JocysCom.ClassLibrary;
using JocysCom.ClassLibrary.Controls;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace x360ce.App.Controls
{
	/// <summary>
	/// One row-wrapped grid of chips, drawn as a single control: the buttons, the axes, the
	/// sliders or the POVs of a device, each lit while it is used, with its reading beneath it.
	/// </summary>
	/// <remarks>
	/// Drawn rather than built from one control per chip, the way the controller picture is: a
	/// device with thirty buttons would otherwise add forty controls to the tab and forty entries
	/// to the navigation tree for what is one thing. The whole grid repaints only when a reading
	/// changed, which the model reports, so an idle device costs nothing per tick.
	/// </remarks>
	public class InputChipGroup : Control
	{
		public InputChipGroup()
		{
			SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
				| ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
			BackColor = SystemColors.Control;
			TabStop = false;
			Height = 0;
		}

		/// <summary>The chips shown, in order. Replaced whole when the device changes.</summary>
		public IList<InputChip> Chips
		{
			get { return _Chips; }
			set
			{
				_Chips = value ?? new List<InputChip>();
				Relayout();
				Invalidate();
			}
		}
		IList<InputChip> _Chips = new List<InputChip>();

		/// <summary>Whether a reading is drawn under each chip. Buttons carry none.</summary>
		public bool ShowsValues { get; set; }

		/// <summary>Raised when a chip is clicked; the chip's payload is the text that maps it.</summary>
		public event EventHandler<EventArgs<InputChip>> ChipClicked;

		/// <summary>Raised when a chip is picked up to be dragged, and when the drag is over.</summary>
		public event EventHandler DragStarted;
		public event EventHandler DragEnded;

		/// <summary>
		/// The room between chips, the window's one gap between items, and the room round its caption across and above and
		/// below, in device-independent pixels.
		/// </summary>
		const int Gap = 8;
		const int PadX = 4;
		const int PadY = 4;

		int _Columns = 1;
		Font _ValueFont;
		int _ChipWidth;
		int _ChipHeight;
		int _ValueHeight;

		/// <summary><see cref="Gap"/>, <see cref="AppHelper.CornerRadius"/> and <see cref="PadX"/> in this screen's pixels, set as the chips are laid out.</summary>
		int _Gap, _Radius, _PadX;
		InputChip _Pressed;
		Point _PressedAt;
		InputChip _Dragging;

		/// <summary>The widest reading a chip shows: an axis at its lowest.</summary>
		const string WidestReading = "-32768";

		/// <summary>
		/// A chip's width: the widest caption needs, and the widest reading where readings are shown, in the fonts they are drawn
		/// in; never narrower than the chip is high.
		/// </summary>
		/// <remarks>
		/// Chips keep this width at any width of the strip, and a wider strip fits more of them a row, so a keyboard's hundred
		/// keys fit on the screen when the window is widened. x360ce 5 stretches eight a row instead.
		/// </remarks>
		int ChipWidth()
		{
			var flags = TextFormatFlags.NoPadding;
			var widest = ShowsValues ? TextRenderer.MeasureText(WidestReading, ValueFont, Size.Empty, flags).Width : 0;
			foreach (var chip in _Chips)
				widest = Math.Max(widest, TextRenderer.MeasureText(chip.Caption, Font, Size.Empty, flags).Width + _PadX * 2);
			return Math.Max(widest, _ChipHeight);
		}

		Font ValueFont
		{
			get
			{
				if (_ValueFont == null)
					_ValueFont = new Font(Font.FontFamily, Font.Size * 0.8f, Font.Style);
				return _ValueFont;
			}
		}

		protected override void OnFontChanged(EventArgs e)
		{
			base.OnFontChanged(e);
			if (_ValueFont != null)
			{
				_ValueFont.Dispose();
				_ValueFont = null;
			}
			Relayout();
		}

		protected override void OnResize(EventArgs e)
		{
			base.OnResize(e);
			Relayout();
		}

		protected override void OnPaddingChanged(EventArgs e)
		{
			base.OnPaddingChanged(e);
			Relayout();
		}

		/// <summary>
		/// Sets the chips a row, as many as fit the current width, and the height they need, with the strip's padding round them,
		/// so the section above grows with them.
		/// </summary>
		void Relayout()
		{
			var scale = JocysCom.ClassLibrary.Controls.ControlsHelper.DpiScale;
			_Gap = (int)Math.Round(Gap * scale);
			_Radius = (int)Math.Round(AppHelper.CornerRadius * scale);
			_PadX = (int)Math.Round(PadX * scale);
			_ChipHeight = Font.Height + (int)Math.Round(PadY * scale) * 2;
			_ChipWidth = ChipWidth();
			_Columns = Math.Max(1, (ClientSize.Width - Padding.Horizontal + _Gap) / (_ChipWidth + _Gap));
			_ValueHeight = ShowsValues ? ValueFont.Height + 2 : 0;
			var rows = (_Chips.Count + _Columns - 1) / _Columns;
			var needed = rows == 0 ? 0 : rows * (_ChipHeight + _ValueHeight) + (rows - 1) * _Gap + Padding.Vertical;
			if (Height != needed)
				Height = needed;
		}

		/// <summary>Repaints only when a reading changed, which the model reports.</summary>
		/// <param name="presses">The device's count of each button's presses, so a press between two readings lights its button.</param>
		public void Refresh(Engine.SourceState state, int[] presses)
		{
			if (InputChips.Update(_Chips, state, InputChips.Now, presses))
				Invalidate();
		}

		/// <summary>A chip's place, inside the strip's padding: rows from the left, the room a row does not fill left at its right.</summary>
		Rectangle CellBounds(int index)
		{
			var row = index / _Columns;
			var column = index % _Columns;
			var left = Padding.Left + column * (_ChipWidth + _Gap);
			return new Rectangle(left, Padding.Top + row * (_ChipHeight + _ValueHeight + _Gap), _ChipWidth, _ChipHeight + _ValueHeight);
		}

		/// <summary>Where the chip is drawn, in client coordinates; empty when it is not shown here.</summary>
		public Rectangle BoundsOf(InputChip chip)
		{
			var index = _Chips.IndexOf(chip);
			return index < 0 ? Rectangle.Empty : CellBounds(index);
		}

		/// <summary>The chip under the point, or null.</summary>
		public InputChip HitTest(Point location)
		{
			for (var i = 0; i < _Chips.Count; i++)
				if (CellBounds(i).Contains(location))
					return _Chips[i];
			return null;
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			var g = e.Graphics;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
			for (var i = 0; i < _Chips.Count; i++)
			{
				var chip = _Chips[i];
				var cell = CellBounds(i);
				var face = new Rectangle(cell.X, cell.Y, cell.Width, _ChipHeight);
				var marked = chip == _Dragging || chip.Lit;
				var back = chip == _Dragging ? PadControlImager.LightColor(NavImageType.Record) : chip.Lit ? PadControlImager.LightColor(NavImageType.Active) : SystemColors.ControlLight;
				using (var path = AppHelper.RoundedRectangle(new Rectangle(face.X, face.Y, face.Width - 1, face.Height - 1), _Radius))
				using (var brush = new SolidBrush(back))
					g.FillPath(brush, path);
				// The status colours are as light in both themes, so the text on them is the light theme's.
				var text = marked ? JocysCom.ClassLibrary.Controls.Themes.FormsTheme.LightPalette["ForegroundBlack"] : SystemColors.ControlText;
				TextRenderer.DrawText(g, chip.Caption, Font, face, text, flags);
				if (ShowsValues)
				{
					var strip = new Rectangle(cell.X, cell.Y + _ChipHeight, cell.Width, _ValueHeight);
					TextRenderer.DrawText(g, chip.Value == InputChips.NoReading ? "-" : chip.Value.ToString(), ValueFont, strip, SystemColors.GrayText, flags);
				}
			}
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			if (e.Button != MouseButtons.Left)
				return;
			_Pressed = HitTest(e.Location);
			_PressedAt = e.Location;
			UpdatePointer(e.Location);
		}

		/// <summary>
		/// The pointer for a chip: the open hand over a chip with no button down, which says it can be picked up and is all the
		/// instruction it needs, the closed hand from the press on a chip until the button is released, wherever the pointer
		/// goes, and over a mapping box that will not take the chip the closed hand with a stop sign.
		/// </summary>
		/// <param name="overChip">The pointer is over a chip.</param>
		/// <param name="held">A chip is pressed or in the air.</param>
		/// <param name="takes">Whether the place under the pointer takes the chip held: false where it does not, null where there is nothing to say.</param>
		internal static Cursor PointerFor(bool overChip, bool held, bool? takes)
		{
			if (!held)
				return overChip ? CursorArt.OpenHand : Cursors.Default;
			return takes == false ? CursorArt.GrabbingHandStop : CursorArt.GrabbingHand;
		}

		/// <summary>Shows the pointer that belongs where the mouse is, a point of the control's client area, and what is held.</summary>
		void UpdatePointer(Point at)
		{
			var pointer = PointerFor(HitTest(at) != null, _Pressed != null || _Dragging != null, null);
			if (Cursor != pointer)
				Cursor = pointer;
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			UpdatePointer(e.Location);
			if (_Pressed == null || _Dragging != null || (e.Button & MouseButtons.Left) == 0)
				return;
			var drag = SystemInformation.DragSize;
			if (Math.Abs(e.X - _PressedAt.X) < drag.Width / 2 && Math.Abs(e.Y - _PressedAt.Y) < drag.Height / 2)
				return;
			// Past the drag threshold: the chip travels to a mapping box. The chip is painted red
			// while it is in the air, the places that take it blue, and DoDragDrop returns when it lands.
			_Dragging = _Pressed;
			_Pressed = null;
			Invalidate();
			var started = DragStarted;
			if (started != null)
				started(this, EventArgs.Empty);
			try
			{
				DoDragDrop(_Dragging.Payload, DragDropEffects.Copy);
			}
			finally
			{
				_Dragging = null;
				Invalidate();
				UpdatePointer(PointToClient(MousePosition));
				var ended = DragEnded;
				if (ended != null)
					ended(this, EventArgs.Empty);
			}
		}

		/// <summary>The chip in the air, or null.</summary>
		public InputChip Dragging { get { return _Dragging; } }

		/// <summary>
		/// Whether the place at a point of the screen takes a chip's payload: true where it lands, false on a box that will not
		/// take it, and null where there is no box at all.
		/// </summary>
		public Func<Point, string, bool?> TakesAt;

		/// <summary>
		/// Shows the chip held in a closed hand while it is in the air, and the closed hand with a stop sign only over a box or a
		/// mark that will not take it. The places it may land in are lit blue, so a stop over the rest of the window, its own panel
		/// first, would say nothing more.
		/// </summary>
		protected override void OnGiveFeedback(GiveFeedbackEventArgs e)
		{
			base.OnGiveFeedback(e);
			e.UseDefaultCursors = false;
			var takes = _Dragging == null || TakesAt == null ? null : TakesAt(MousePosition, _Dragging.Payload);
			Cursor.Current = PointerFor(true, true, takes);
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			base.OnMouseLeave(e);
			Cursor = PointerFor(false, _Pressed != null || _Dragging != null, null);
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			base.OnMouseUp(e);
			var pressed = _Pressed;
			_Pressed = null;
			if (pressed != null)
				UpdatePointer(e.Location);
			if (pressed == null || e.Button != MouseButtons.Left)
				return;
			if (HitTest(e.Location) != pressed)
				return;
			var handler = ChipClicked;
			if (handler != null)
				handler(this, new EventArgs<InputChip>(pressed));
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && _ValueFont != null)
			{
				_ValueFont.Dispose();
				_ValueFont = null;
			}
			base.Dispose(disposing);
		}
	}
}
