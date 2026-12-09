using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace x360ce.App.Controls
{
	/// <summary>
	/// The mouse pointer's hands, at the pointer's size: an open hand over an input chip that can be picked up, ready to grab,
	/// a closed hand from the press on it until the button is released, and the closed hand with a stop sign over a mapping
	/// box that will not take it.
	/// </summary>
	/// <remarks>
	/// The hands are made from the hand Windows shows over a link (<see cref="FromWindowsHand"/>), so they match the pointer
	/// beside them in size, outline and colour. When the pointer scheme's hand is shaped otherwise, they are drawn from the
	/// art in scripts/art/cursors, which scripts/art/build_controller_vector writes into CursorArt.Generated.cs; the stop sign
	/// is always the art's. A pointer is a Windows object, so each one is made once for the size the screen shows pointers at,
	/// kept, and made again, with the old one destroyed, only when that size changes or the program ends. The picture is as
	/// large as Windows' own pointers (<see cref="SystemInformation.CursorSize"/>), and the pointer's point is the middle of
	/// the hand.
	/// </remarks>
	internal static partial class CursorArt
	{
		/// <summary>One path of the art: the width of its outline in the art's units, its fill mode, points and point types, and its fill and outline colours as ARGB, a fill of 0 meaning none.</summary>
		sealed class Piece
		{
			public Piece(float stroke, FillMode mode, uint fill, uint line, float[] points, byte[] types)
			{
				Stroke = stroke;
				Mode = mode;
				Fill = fill;
				Line = line;
				Points = points;
				Types = types;
			}

			public readonly float Stroke;
			public readonly FillMode Mode;
			public readonly uint Fill, Line;

			/// <summary>X and Y of each point in turn.</summary>
			public readonly float[] Points;
			public readonly byte[] Types;

			/// <summary>The outline as a path, exactly as the converter built it.</summary>
			public GraphicsPath ToPath()
			{
				var points = new PointF[Points.Length / 2];
				for (var i = 0; i < points.Length; i++)
					points[i] = new PointF(Points[i * 2], Points[i * 2 + 1]);
				return new GraphicsPath(points, Types, Mode);
			}

			/// <summary>The room the piece takes, its outline included.</summary>
			public RectangleF Bounds()
			{
				using (var path = ToPath())
				{
					var bounds = path.GetBounds();
					bounds.Inflate(Stroke / 2, Stroke / 2);
					return bounds;
				}
			}

			/// <summary>Draws the piece at <paramref name="scale"/> pixels to the art's unit, its outline never thinner than a pixel.</summary>
			public void Draw(Graphics g, float scale)
			{
				using (var path = ToPath())
				using (var pen = new Pen(Color.FromArgb(unchecked((int)Line)), Math.Max(Stroke, 1 / scale)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
				{
					if (Fill != 0)
						using (var brush = new SolidBrush(Color.FromArgb(unchecked((int)Fill))))
							g.FillPath(brush, path);
					g.DrawPath(pen, path);
				}
			}
		}

		/// <summary>The pointers, in the order they are kept.</summary>
		internal enum Look
		{
			/// <summary>Over a chip with no button down.</summary>
			OpenHand,
			/// <summary>From the press on a chip until the button is released.</summary>
			GrabbingHand,
			/// <summary>Carrying a chip over a mapping box that will not take it.</summary>
			GrabbingHandStop,
		}

		/// <summary>
		/// How much of the picture the art's hand takes with its longer side. Windows' own pointers take from half of theirs, the
		/// unavailable circle, to three quarters, the hand pointer, and none takes all of it.
		/// </summary>
		internal const float HandFill = 0.625f;

		/// <summary>The open hand, for the pointer over an input that can be picked up.</summary>
		public static Cursor OpenHand { get { return Get(Look.OpenHand); } }

		/// <summary>The closed hand, for the pointer while an input is held down and carried.</summary>
		public static Cursor GrabbingHand { get { return Get(Look.GrabbingHand); } }

		/// <summary>The closed hand with a stop sign, for the pointer over a mapping box that will not take what is carried.</summary>
		public static Cursor GrabbingHandStop { get { return Get(Look.GrabbingHandStop); } }

		/// <summary>The pointers made, in the order of <see cref="Look"/>, for <see cref="_Size"/>, and the icon handle each was made from.</summary>
		static readonly Cursor[] _Cursors = new Cursor[3];
		static readonly IntPtr[] _Handles = new IntPtr[3];

		/// <summary>The pointer size, in pixels, the hands were made for, or 0 when none was.</summary>
		static int _Size;

		static bool _ExitHooked;

		static Cursor Get(Look look)
		{
			var size = SystemInformation.CursorSize.Width;
			if (size != _Size)
				Release();
			var index = (int)look;
			if (_Cursors[index] == null)
			{
				using (var picture = Draw(look, size))
					_Handles[index] = picture.GetHicon();
				_Cursors[index] = new Cursor(_Handles[index]);
				_Size = size;
				if (!_ExitHooked)
				{
					_ExitHooked = true;
					Application.ApplicationExit += (s, e) => Release();
				}
			}
			return _Cursors[index];
		}

		/// <summary>Destroys the pointers made; the next ask makes them again.</summary>
		/// <remarks>A pointer made from an icon handle does not own it, so the handle is destroyed here.</remarks>
		internal static void Release()
		{
			for (var i = 0; i < _Handles.Length; i++)
			{
				_Cursors[i] = null;
				if (_Handles[i] != IntPtr.Zero)
					DestroyIcon(_Handles[i]);
				_Handles[i] = IntPtr.Zero;
			}
			_Size = 0;
		}

		[DllImport("user32.dll")]
		static extern bool DestroyIcon(IntPtr icon);

		/// <summary>
		/// The place both hands share, in the art's units: where their outlines reach together. Every pointer is placed by it, so
		/// the hand stays where it is when the open hand closes or a sign appears.
		/// </summary>
		internal static RectangleF Frame()
		{
			return RectangleF.Union(OpenHandArt.Bounds(), GrabbingHandArt.Bounds());
		}

		/// <summary>
		/// A pointer's picture: a square of the given size with the hand in its middle, made from Windows' hand when it is shaped
		/// as Windows' own, else drawn from the art.
		/// </summary>
		/// <param name="look">The pointer to draw.</param>
		/// <param name="size">The width and height of the picture, in pixels.</param>
		internal static Bitmap Draw(Look look, int size)
		{
			// Windows draws a pointer from the picture its file holds at that size, else from the next larger one made
			// smaller; the hands are made from the same picture and made smaller the same way.
			var file = WindowsHandFile();
			var held = HeldSize(file, size);
			var hands = held == 0 ? null : FromWindowsHand(LoadPointer(file, held), held);
			if (hands == null)
				return DrawArt(look, size);
			var hand = hands[look == Look.OpenHand ? 0 : 1];
			var picture = ToBitmap(hand, held);
			if (look == Look.GrabbingHandStop)
			{
				// The sign is as large on the hand as the art draws it on its own closed hand. It sits on the middle of the
				// hand's lowest row, a third of its width above the inside of the outline there, moved to whole pixels so its
				// edge stays sharp.
				var reach = Reach(hand, held);
				var art = GrabbingHandArt.Bounds();
				var scale = Math.Min(reach.Width / art.Width, reach.Height / art.Height);
				// The circle's own reach, from its outline made of straight lines: its box reaches out to its curves' control
				// points, past the circle.
				RectangleF sign;
				using (var path = StopSignArt.ToPath())
				{
					path.Flatten(null, 0.001f);
					sign = path.GetBounds();
				}
				var radius = (sign.Width + StopSignArt.Stroke) / 2 * scale;
				// The lowest row with a solid pixel, the run of them across it, and the row the outline begins at above
				// the run's middle.
				int bottom = reach.Bottom, left = reach.Right, right;
				while (left == reach.Right && bottom > reach.Top)
				{
					bottom--;
					left = reach.Left;
					while (left < reach.Right && !Solid(hand, held, left, bottom))
						left++;
				}
				Run(hand, held, left, bottom, out left, out right);
				var middle = (left + right) / 2;
				var inner = bottom;
				while (Solid(hand, held, middle, inner - 1) && Distance(hand[(inner - 1) * held + middle], hand[bottom * held + middle]) < 128)
					inner--;
				using (var g = Graphics.FromImage(picture))
				{
					// Whole numbers are the edges of pixels, as the hand's rows and columns are counted.
					g.SmoothingMode = SmoothingMode.AntiAlias;
					g.PixelOffsetMode = PixelOffsetMode.HighQuality;
					g.TranslateTransform((float)Math.Round((left + right + 1) / 2f - radius) + radius, (float)Math.Round(inner - radius * 8 / 3) + radius);
					g.ScaleTransform(scale, scale);
					g.TranslateTransform(-(sign.X + sign.Width / 2), -(sign.Y + sign.Height / 2));
					StopSignArt.Draw(g, scale);
				}
			}
			if (held == size)
				return picture;
			using (picture)
			{
				var sized = new Bitmap(size, size, PixelFormat.Format32bppArgb);
				using (var g = Graphics.FromImage(sized))
				{
					g.InterpolationMode = InterpolationMode.HighQualityBicubic;
					g.PixelOffsetMode = PixelOffsetMode.HighQuality;
					g.DrawImage(picture, 0, 0, size, size);
				}
				return sized;
			}
		}

		/// <summary>A pointer's picture drawn from the art: a square of the given size, with the hand <see cref="HandFill"/> of it, its middle in the middle of the square.</summary>
		/// <param name="look">The pointer to draw.</param>
		/// <param name="size">The width and height of the picture, in pixels.</param>
		internal static Bitmap DrawArt(Look look, int size)
		{
			var frame = Frame();
			var scale = size * HandFill / Math.Max(frame.Width, frame.Height);
			var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
			using (var g = Graphics.FromImage(picture))
			{
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TranslateTransform(size / 2f, size / 2f);
				g.ScaleTransform(scale, scale);
				g.TranslateTransform(-(frame.X + frame.Width / 2), -(frame.Y + frame.Height / 2));
				if (look == Look.OpenHand)
					OpenHandArt.Draw(g, scale);
				else
				{
					GrabbingHandArt.Draw(g, scale);
					if (look == Look.GrabbingHandStop)
						StopSignArt.Draw(g, scale);
				}
			}
			return picture;
		}
	}
}
