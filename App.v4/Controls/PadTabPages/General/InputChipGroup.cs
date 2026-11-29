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

		/// <summary>The General tab's green of a control that moves, as its mapping box and its mark on the picture are lit.</summary>
		static readonly Color LitColor = PadControlImager.ActiveColor;

		/// <summary>
		/// The room between chips, the window's one gap between items, the rounding of a chip's corners, and the room round its
		/// caption across and above and below, in device-independent pixels.
		/// </summary>
		const int Gap = 8;
		const int Radius = 4;
		const int PadX = 4;
		const int PadY = 4;

		int _Columns = 1;
		Font _ValueFont;
		int _ChipWidth;
		int _ChipHeight;
		int _ValueHeight;

		/// <summary><see cref="Gap"/>, <see cref="Radius"/> and <see cref="PadX"/> in this screen's pixels, set as the chips are laid out.</summary>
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
			_Radius = (int)Math.Round(Radius * scale);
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
				var back = chip == _Dragging ? PadControlImager.LightColor(NavImageType.Record) : chip.Lit ? LitColor : SystemColors.ControlLight;
				using (var path = AppHelper.RoundedRectangle(new Rectangle(face.X, face.Y, face.Width - 1, face.Height - 1), _Radius))
				using (var brush = new SolidBrush(back))
					g.FillPath(brush, path);
				// The status colours are as light in both themes, so the text on them is the light theme's.
				var text = marked ? JocysCom.ClassLibrary.Controls.Themes.FormsTheme.LightPalette["ForegroundBlack"] : SystemColors.ControlText;
				TextRenderer.DrawText(g, chip.Caption, Font, face, text, flags);
				if (ShowsValues)
				{
					var strip = new Rectangle(cell.X, cell.Y + _ChipHeight, cell.Width, _ValueHeight);
					TextRenderer.DrawText(g, chip.Value.ToString(), ValueFont, strip, SystemColors.GrayText, flags);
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
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			// The hand says a chip can be picked up, which is all the instruction it needs.
			Cursor = HitTest(e.Location) == null ? Cursors.Default : Cursors.Hand;
			if (_Pressed == null || _Dragging != null || (e.Button & MouseButtons.Left) == 0)
				return;
			var drag = SystemInformation.DragSize;
			if (Math.Abs(e.X - _PressedAt.X) < drag.Width / 2 && Math.Abs(e.Y - _PressedAt.Y) < drag.Height / 2)
				return;
			// Past the drag threshold: the chip travels to a mapping box. The chip is painted red
			// while it is in the air, the boxes that take it yellow, and DoDragDrop returns when it lands.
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
		/// Shows the chip held in a closed hand while it is in the air, and the "no drop" cursor only over a box that will not
		/// take it. The boxes it may land in are lit yellow, so "no drop" over the rest of the window, its own panel first, would
		/// say nothing more.
		/// </summary>
		protected override void OnGiveFeedback(GiveFeedbackEventArgs e)
		{
			base.OnGiveFeedback(e);
			e.UseDefaultCursors = false;
			var takes = _Dragging == null || TakesAt == null ? null : TakesAt(MousePosition, _Dragging.Payload);
			Cursor.Current = takes == false ? Cursors.No : Grabbing;
		}

		/// <summary>The closed hand a chip is carried in, at the screen's pointer size; made once.</summary>
		/// <remarks>Windows has no such cursor. Its point is the middle of the picture, where the hand holds the chip.</remarks>
		static Cursor Grabbing
		{
			get
			{
				if (_Grabbing == null)
					using (var picture = DrawGrabbing(SystemInformation.CursorSize.Width))
						_Grabbing = new Cursor(picture.GetHicon());
				return _Grabbing;
			}
		}
		static Cursor _Grabbing;

		/// <summary>
		/// A closed hand seen from its back, drawn the way Windows draws its hand pointer (Cursors\link.svg): white, outlined
		/// in black, on a square of 32 units scaled to the size given.
		/// </summary>
		/// <param name="size">The cursor's width and height, in pixels.</param>
		public static Bitmap DrawGrabbing(int size)
		{
			var picture = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			var parts = new List<GraphicsPath>();
			try
			{
				// The thumb along the left side, then the back of the hand narrowing to the wrist, then the four fingers curled
				// over it: each part covers the outline of those under it.
				var thumb = Finger(0, 0, 3.5f, 7.5f);
				using (var turn = new Matrix())
				{
					turn.Translate(7f, 12.5f);
					turn.Rotate(-25);
					thumb.Transform(turn);
				}
				parts.Add(thumb);
				var palm = new GraphicsPath();
				palm.AddLine(10.5f, 13.5f, 22.5f, 13.5f);
				palm.AddLine(22.5f, 13.5f, 22.5f, 18.5f);
				palm.AddBezier(22.5f, 18.5f, 22.5f, 20.5f, 20.5f, 21.5f, 20.5f, 22.5f);
				palm.AddLine(20.5f, 22.5f, 20.5f, 24.5f);
				palm.AddLine(20.5f, 24.5f, 12.5f, 24.5f);
				palm.AddLine(12.5f, 24.5f, 12.5f, 22.5f);
				palm.AddBezier(12.5f, 22.5f, 12.5f, 21.5f, 10.5f, 20.5f, 10.5f, 18.5f);
				palm.CloseFigure();
				parts.Add(palm);
				for (var i = 0; i < 4; i++)
					parts.Add(Finger(10.5f + i * 3, 9.5f, 3, 7));
				using (var g = Graphics.FromImage(picture))
				using (var pen = new Pen(Color.Black, 1f) { LineJoin = LineJoin.Round })
				{
					g.SmoothingMode = SmoothingMode.AntiAlias;
					// Lines on half units fill whole pixels at 32.
					g.PixelOffsetMode = PixelOffsetMode.Half;
					g.ScaleTransform(size / 32f, size / 32f);
					foreach (var part in parts)
					{
						g.FillPath(Brushes.White, part);
						g.DrawPath(pen, part);
					}
				}
			}
			finally
			{
				foreach (var part in parts)
					part.Dispose();
			}
			return picture;
		}

		/// <summary>A finger: an upright bar with round ends, as wide as given.</summary>
		static GraphicsPath Finger(float left, float top, float width, float height)
		{
			var path = new GraphicsPath();
			path.AddArc(left, top, width, width, 180, 180);
			path.AddLine(left + width, top + width / 2, left + width, top + height - width / 2);
			path.AddArc(left, top + height - width, width, width, 0, 180);
			path.CloseFigure();
			return path;
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			base.OnMouseUp(e);
			var pressed = _Pressed;
			_Pressed = null;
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
