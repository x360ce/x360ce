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
	/// and a closed hand from the press on it until the button is released.
	/// </summary>
	/// <remarks>
	/// They are drawn from the art in scripts/art/cursors, which scripts/art/build_controller_vector writes into
	/// CursorArt.Generated.cs: smooth, as tall as the hand Windows shows over a link (<see cref="WindowsHandHeight"/>), and
	/// outlined a whole number of pixels wide, as Windows outlines its hand. The pointer's point is the middle of the picture,
	/// where the open hand is. A pointer is a Windows object, so each one is made once for the size the screen shows pointers
	/// at (<see cref="SystemInformation.CursorSize"/>), kept, and made again, with the old one destroyed, only when that size
	/// changes or the program ends.
	/// </remarks>
	internal static partial class CursorArt
	{
		/// <summary>One path of the art: its fill mode, points and point types, and its fill and line colours as ARGB.</summary>
		sealed class Piece
		{
			public Piece(FillMode mode, uint fill, uint line, float[] points, byte[] types)
			{
				Mode = mode;
				Fill = fill;
				Line = line;
				Points = points;
				Types = types;
			}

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

			/// <summary>Fills the piece and draws its line <paramref name="width"/> wide, in the units <paramref name="g"/> draws in.</summary>
			public void Draw(Graphics g, float width)
			{
				using (var path = ToPath())
				using (var brush = new SolidBrush(Color.FromArgb(unchecked((int)Fill))))
				using (var pen = new Pen(Color.FromArgb(unchecked((int)Line)), width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
				{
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
		}

		/// <summary>The open hand, for the pointer over an input that can be picked up.</summary>
		public static Cursor OpenHand { get { return Get(Look.OpenHand); } }

		/// <summary>The closed hand, for the pointer while an input is held down and carried.</summary>
		public static Cursor GrabbingHand { get { return Get(Look.GrabbingHand); } }

		/// <summary>The pointers made, in the order of <see cref="Look"/>, for <see cref="_Size"/>, and the icon handle each was made from.</summary>
		static readonly Cursor[] _Cursors = new Cursor[2];
		static readonly IntPtr[] _Handles = new IntPtr[2];

		/// <summary>The pointer size, in pixels, the pointers were made for, or 0 when none was.</summary>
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
				using (var picture = Draw(look, size, WindowsHandHeight(size)))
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

		/// <summary>
		/// How tall the hand Windows shows over a link is in a pointer of the given size, in pixels: the rows of its picture that
		/// show at all, or the whole size when none does.
		/// </summary>
		/// <remarks>
		/// It is the pointer scheme's hand, as Windows has made it for the pointer's size; WinForms' <see cref="Cursors.Hand"/> is
		/// an older hand of its own. Its rows are counted in its own picture and brought to the size given.
		/// </remarks>
		internal static int WindowsHandHeight(int size)
		{
			// Windows' own pointer, shared: it is not destroyed.
			var hand = LoadCursor(IntPtr.Zero, new IntPtr(IDC_HAND));
			if (hand == IntPtr.Zero)
				return size;
			using (var icon = Icon.FromHandle(hand))
			using (var picture = icon.ToBitmap())
			{
				int top = -1, bottom = -1;
				for (var y = 0; y < picture.Height; y++)
					for (var x = 0; x < picture.Width; x++)
						if (picture.GetPixel(x, y).A > 0)
						{
							if (top < 0)
								top = y;
							bottom = y;
							break;
						}
				return top < 0 ? size : (int)Math.Round((bottom - top + 1) * (double)size / picture.Height);
			}
		}

		const int IDC_HAND = 32649;

		[DllImport("user32.dll")]
		static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

		[DllImport("user32.dll")]
		static extern bool DestroyIcon(IntPtr icon);

		/// <summary>
		/// A pointer's picture: a square of the given size with the open hand in its middle, <paramref name="height"/> pixels
		/// tall with its outline, and the closed hand as large, where the art puts it beside the open one.
		/// </summary>
		/// <param name="look">The pointer to draw.</param>
		/// <param name="size">The width and height of the picture, in pixels.</param>
		/// <param name="height">How tall the open hand is, its outline included, in pixels.</param>
		/// <remarks>
		/// The line is a pixel wide for every 64 pixels of the pointer, and never under one, as Windows outlines its hand: 1 pixel
		/// at 32, 48 and 64 pixels and 2 at 96 and 128. The open hand's top and bottom fall on pixels' edges, so the rows it
		/// takes are the rows Windows' hand takes. Across, both hands are moved by the eighth of a pixel, at most half a pixel,
		/// that leaves them crispest, so their fingers' upright lines fall on whole pixels rather than grey across two.
		/// </remarks>
		internal static Bitmap Draw(Look look, int size, int height)
		{
			var line = Math.Max(1, (int)Math.Round(size / 64.0));
			RectangleF hand;
			using (var path = OpenHandArt.ToPath())
			{
				// Curves reach out to their control points, so the box is taken round the outline made of straight lines.
				path.Flatten();
				hand = path.GetBounds();
			}
			var scale = (height - line) / hand.Height;
			var top = (float)Math.Floor((size - height) / 2f) + line / 2f;
			Func<Piece, float, Bitmap> draw = (piece, across) =>
			{
				var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
				using (var g = Graphics.FromImage(picture))
				{
					g.SmoothingMode = SmoothingMode.AntiAlias;
					// Whole numbers are the edges of pixels.
					g.PixelOffsetMode = PixelOffsetMode.HighQuality;
					g.TranslateTransform(size / 2f + across, top);
					g.ScaleTransform(scale, scale);
					g.TranslateTransform(-(hand.X + hand.Width / 2), -hand.Y);
					piece.Draw(g, line / scale);
				}
				return picture;
			};
			float shift = 0;
			var least = double.MaxValue;
			for (var eighth = -4; eighth < 4; eighth++)
			{
				var softness = 0.0;
				foreach (var piece in new[] { OpenHandArt, GrabbingHandArt })
					using (var picture = draw(piece, eighth / 8f))
						softness += Softness(picture);
				if (softness < least)
				{
					least = softness;
					shift = eighth / 8f;
				}
			}
			return draw(look == Look.OpenHand ? OpenHandArt : GrabbingHandArt, shift);
		}

		/// <summary>How soft a picture is: the sum, over its pixels, of how far each is from solid or clear and, as far as it shows, from black or white.</summary>
		static double Softness(Bitmap picture)
		{
			var data = picture.LockBits(new Rectangle(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
			var pixels = new int[picture.Width * picture.Height];
			Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
			picture.UnlockBits(data);
			var sum = 0.0;
			foreach (var c in pixels)
			{
				int alpha = (c >> 24) & 255, light = (((c >> 16) & 255) + ((c >> 8) & 255) + (c & 255)) / 3;
				sum += Math.Min(alpha, 255 - alpha) + alpha / 255.0 * Math.Min(light, 255 - light);
			}
			return sum;
		}
	}
}
