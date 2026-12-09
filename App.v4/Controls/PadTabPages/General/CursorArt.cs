using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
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

		#region The hands from Windows' hand

		/// <summary>
		/// The open and the closed hand made from Windows' hand, each as ARGB pixels row by row in a square of the size; or null
		/// when there is no hand, or it is not shaped as Windows' own: a pointing finger straight up, a thumb to its left and,
		/// to its right, three shorter fingers as wide.
		/// </summary>
		/// <param name="hand">Windows' hand as ARGB pixels row by row, from <see cref="LoadPointer"/>.</param>
		/// <param name="size">The width and height of the square, in pixels.</param>
		/// <remarks>
		/// The open hand's fingers are as long as a hand's: the middle finger the longest, the pointing and ring fingers two
		/// thirds of a finger's width shorter, and the little finger a width shorter still. The closed hand keeps Windows' short
		/// fingers, lowers the pointing finger to the ring finger's height and folds the thumb against the palm, as a hand
		/// holding something does. Every finger is drawn from Windows' pointing finger, so both hands keep its outline and
		/// colours. The two are placed as one, their reach together in the middle of the square, so the palm stays still when
		/// the hand closes.
		/// </remarks>
		internal static int[][] FromWindowsHand(int[] hand, int size)
		{
			if (hand == null)
				return null;
			var n = size;
			// The tip of the pointing finger, the hand's top, and the column down its middle.
			int tip = -1, middle = 0;
			for (var y = 0; y < n && tip < 0; y++)
				for (var x = 0; x < n && tip < 0; x++)
					if (Solid(hand, n, x, y))
					{
						int a, b;
						Run(hand, n, x, y, out a, out b);
						tip = y;
						middle = (a + b) / 2;
					}
			if (tip < 0)
				return null;
			// The pointing finger's left outline column l and its width w, outlines included, below its rounded tip: the first
			// row whose run of pixels holds for half its width further down.
			int l = 0, r = 0, full = tip;
			for (; full < n - 1; full++)
			{
				Run(hand, n, middle, full, out l, out r);
				var holds = true;
				for (var y = full + 1; y <= full + Math.Max(2, (r - l) / 2) && holds; y++)
				{
					int l2, r2;
					Run(hand, n, middle, y, out l2, out r2);
					holds = l2 == l && r2 == r;
				}
				if (holds)
					break;
			}
			var w = r - l + 1;
			if (w < 4 || full >= n - w)
				return null;
			// A row across the finger where its sides run straight: its outline is solid there, unlike at the rounded tip.
			var straight = (full + w / 2) * n;
			var line = hand[straight + l];
			var fill = hand[straight + middle];
			if (Distance(line, fill) < 128)
				return null;
			Func<int, bool> isFill = c => Alpha(c) >= 128 && Distance(c, fill) < Distance(c, line);
			Func<int, bool> isLine = c => Alpha(c) >= 128 && !isFill(c);
			// The pitch from one finger to the next, where a row first crosses four fingers' fill evenly: a finger's width,
			// or a column less where two fingers share their outline.
			var pitch = 0;
			for (var y = full; y < n && pitch == 0; y++)
			{
				var fills = new int[5];
				var count = 0;
				var was = false;
				for (var x = l; count < 5 && Solid(hand, n, x, y); x++)
				{
					var now = isFill(hand[y * n + x]);
					if (now && !was)
						fills[count++] = x;
					was = now;
				}
				if (count == 4 && fills[1] - fills[0] == fills[2] - fills[1] && fills[2] - fills[1] == fills[3] - fills[2])
					pitch = fills[1] - fills[0];
			}
			if ((pitch != w && pitch != w - 1) || l < pitch || l + 3 * pitch + w > n)
				return null;
			var shared = pitch < w;
			// Where the fill of the pointing, middle, ring and little finger begins, down each one's middle.
			var starts = new int[4];
			for (var k = 0; k < 4; k++)
			{
				var y = tip;
				while (y < n && !isFill(hand[y * n + l + k * pitch + w / 2]))
					y++;
				starts[k] = y;
			}
			// Where the palm begins, below the pointing finger's right outline, and where the thumb joins the pointing
			// finger, below its left outline.
			var palm = starts[1];
			while (palm < n && !isFill(hand[palm * n + l + w - 1]))
				palm++;
			var joint = full;
			while (joint < n && isLine(hand[joint * n + l]))
				joint++;
			var shorter = (int)Math.Round(pitch * 2 / 3.0);
			var thumb = palm - shorter;
			if (starts[1] <= full + w || starts[1] > starts[2] || starts[2] > starts[3] || starts[3] >= palm
				|| tip + shorter + pitch + w >= palm || thumb <= starts[2] || joint <= palm || joint >= n)
				return null;
			// Both hands' fingers are drawn again from the pointing finger, each from its tip, the given rows below the
			// pointing finger's, down to the palm. A column two fingers share keeps the more opaque of the pixels both draw
			// there, so the outline stays whole where the soft edge of one finger's tip meets the other's side.
			Func<int[], int[]> fingers = lower =>
			{
				var drawn = (int[])hand.Clone();
				for (var y = tip; y < palm; y++)
					Array.Clear(drawn, y * n + l, 3 * pitch + w);
				for (var k = 0; k < 4; k++)
					for (var y = tip + lower[k]; y < palm; y++)
						for (var x = 0; x < w; x++)
						{
							var to = y * n + l + k * pitch + x;
							var from = hand[(y - lower[k]) * n + l + x];
							if (shared && (x == 0 || x == w - 1) && Alpha(drawn[to]) >= Alpha(from))
								continue;
							drawn[to] = from;
						}
				return drawn;
			};
			// The open hand's are as long as a hand's. The closed hand's begin where Windows' own short fingers begin, the
			// pointing finger as low as the ring finger.
			var open = fingers(new[] { shorter, 0, shorter, shorter + pitch });
			var closed = fingers(new[] { starts[2] - starts[0], starts[1] - starts[0], starts[2] - starts[0], starts[3] - starts[0] });
			// The closed hand's thumb folded against the palm: the pointing finger's tip a finger to its left, from a little
			// above the palm down to the joint. What lay further left is cleared, down to where Windows' own edge of the palm,
			// its soft pixels included, comes in that far, and the edge is drawn straight down to it, as thick as the finger's
			// straight outline.
			var side = l - pitch;
			var corner = n;
			for (var y = tip; y < n; y++)
			{
				var edge = 0;
				while (edge < n && Alpha(hand[y * n + edge]) == 0)
					edge++;
				if (y >= joint && edge >= side)
				{
					corner = y;
					break;
				}
				Array.Clear(closed, y * n, y < thumb ? l : side);
				for (var x = 0; y >= joint && isLine(hand[straight + l + x]); x++)
					closed[y * n + side + x] = hand[straight + l + x];
			}
			for (var y = thumb; y < joint; y++)
				for (var x = 0; x < w; x++)
				{
					var to = y * n + side + x;
					var from = hand[(tip + y - thumb) * n + l + x];
					if (shared && x == w - 1 && Alpha(closed[to]) >= Alpha(from))
						continue;
					closed[to] = from;
				}
			// The corner where that edge meets Windows' own, slanting down to the right, is rounded as wide as a finger. The
			// pixels between the round's ends are drawn again by how far inside it each one's middle lies: the outline across
			// its thickness, then the fill, each pixel in the colour of Windows' hand that shows most like it. Where the
			// slanting edge crosses a row is read from how much of the row is clear.
			Func<int, double> clear = y =>
			{
				var sum = 0.0;
				for (var x = 0; x <= side + w; x++)
					sum += 1 - Alpha(hand[y * n + x]) / 255.0;
				return sum;
			};
			var slant = corner + 3 < n ? (clear(corner + 3) - clear(corner)) / 3 : 0;
			if (slant > 0.2 && slant < 5)
			{
				var thick = 0;
				while (isLine(hand[straight + l + thick]))
					thick++;
				var colours = new HashSet<int>(hand);
				double cx = side + w, cy = corner + 0.5 - (clear(corner) - side) / slant - w * slant / (1 + Math.Sqrt(1 + slant * slant));
				for (var y = (int)cy; y < cy + w && y < n; y++)
					for (var x = side; x < cx; x++)
					{
						double across = x + 0.5 - cx, down = y + 0.5 - cy, depth = w - Math.Sqrt(across * across + down * down);
						if (down >= 0 && down <= -across * slant && depth <= thick + 1)
							closed[y * n + x] = Nearest(colours, Blend(line, fill, depth - thick + 0.5, depth + 0.5));
					}
			}
			var both = Rectangle.Union(Reach(open, n), Reach(closed, n));
			var dx = (n - both.Width) / 2 - both.X;
			var dy = (n - both.Height) / 2 - both.Y;
			return new[] { Move(open, n, dx, dy), Move(closed, n, dx, dy) };
		}

		/// <summary>The file of the hand Windows shows over a link: the pointer scheme's, else Windows' own.</summary>
		internal static string WindowsHandFile()
		{
			var file = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "Hand", null) as string;
			return string.IsNullOrEmpty(file)
				? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Cursors", "aero_link.cur")
				: Environment.ExpandEnvironmentVariables(file);
		}

		/// <summary>
		/// The size of the picture in a pointer file that Windows draws the pointer from at the given size: the smallest it holds
		/// that is as large, else its largest; or 0 when the file is missing or not a pointer file, such as an animated one.
		/// </summary>
		internal static int HeldSize(string file, int size)
		{
			if (!File.Exists(file))
				return 0;
			using (var reader = new BinaryReader(File.OpenRead(file)))
			{
				// A pointer file starts with 0 and 2, then the count of its pictures, each listed in 16 bytes that start with
				// its width, 0 meaning 256.
				var length = reader.BaseStream.Length;
				if (length < 6 || reader.ReadUInt16() != 0 || reader.ReadUInt16() != 2)
					return 0;
				var count = reader.ReadUInt16();
				int larger = 0, largest = 0;
				for (var i = 0; i < count && reader.BaseStream.Position + 16 <= length; i++)
				{
					var width = reader.ReadByte();
					reader.ReadBytes(15);
					var held = width == 0 ? 256 : width;
					if (held >= size && (larger == 0 || held < larger))
						larger = held;
					largest = Math.Max(largest, held);
				}
				return larger > 0 ? larger : largest;
			}
		}

		/// <summary>A pointer file's picture at the size, as ARGB pixels row by row, or null when the file does not load.</summary>
		/// <remarks>
		/// The pointer is drawn on white and on black: each pixel differs between the two by how much of the background it lets
		/// through, which gives its opacity, whatever kind of pointer the file holds.
		/// </remarks>
		internal static int[] LoadPointer(string file, int size)
		{
			var pointer = LoadImage(IntPtr.Zero, file, IMAGE_CURSOR, size, size, LR_LOADFROMFILE);
			if (pointer == IntPtr.Zero)
				return null;
			try
			{
				var onWhite = Render(pointer, size, 0xFFFFFF);
				var onBlack = Render(pointer, size, 0);
				var pixels = new int[size * size];
				for (var i = 0; i < pixels.Length; i++)
				{
					var w = Color.FromArgb(onWhite[i]);
					var b = Color.FromArgb(onBlack[i]);
					var alpha = Math.Max(0, Math.Min(255, 255 - (w.R - b.R + w.G - b.G + w.B - b.B) / 3));
					if (alpha > 0)
						pixels[i] = Color.FromArgb(alpha, Math.Min(255, b.R * 255 / alpha), Math.Min(255, b.G * 255 / alpha),
							Math.Min(255, b.B * 255 / alpha)).ToArgb();
				}
				return pixels;
			}
			finally
			{
				DestroyCursor(pointer);
			}
		}

		/// <summary>A pointer drawn on a square of one colour, given as RGB, as ARGB pixels row by row.</summary>
		/// <remarks>
		/// It is drawn into a 32-bit picture of Windows' own: drawn through a GDI+ device context, it is drawn from its mask,
		/// each pixel clear or solid, and the soft edge of its outline is lost.
		/// </remarks>
		static int[] Render(IntPtr pointer, int size, int back)
		{
			var header = new BitmapInfoHeader { Size = 40, Width = size, Height = -size, Planes = 1, BitCount = 32 };
			IntPtr bits;
			var picture = CreateDIBSection(IntPtr.Zero, ref header, 0, out bits, IntPtr.Zero, 0);
			var dc = CreateCompatibleDC(IntPtr.Zero);
			var old = SelectObject(dc, picture);
			try
			{
				var pixels = new int[size * size];
				for (var i = 0; i < pixels.Length; i++)
					pixels[i] = back;
				Marshal.Copy(pixels, 0, bits, pixels.Length);
				DrawIconEx(dc, 0, 0, pointer, size, size, 0, IntPtr.Zero, DI_NORMAL);
				GdiFlush();
				Marshal.Copy(bits, pixels, 0, pixels.Length);
				return pixels;
			}
			finally
			{
				SelectObject(dc, old);
				DeleteDC(dc);
				DeleteObject(picture);
			}
		}

		/// <summary>ARGB pixels row by row as a picture of the size.</summary>
		static Bitmap ToBitmap(int[] pixels, int size)
		{
			var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
			var data = picture.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
			Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
			picture.UnlockBits(data);
			return picture;
		}

		/// <summary>The pixels moved across and down, what moves out of the square left out.</summary>
		static int[] Move(int[] pixels, int n, int dx, int dy)
		{
			var moved = new int[pixels.Length];
			for (var y = Math.Max(0, dy); y < Math.Min(n, n + dy); y++)
				for (var x = Math.Max(0, dx); x < Math.Min(n, n + dx); x++)
					moved[y * n + x] = pixels[(y - dy) * n + x - dx];
			return moved;
		}

		/// <summary>The box round every pixel that shows at all.</summary>
		internal static Rectangle Reach(int[] pixels, int n)
		{
			int left = n, top = n, right = -1, bottom = -1;
			for (var y = 0; y < n; y++)
				for (var x = 0; x < n; x++)
					if (Alpha(pixels[y * n + x]) > 0)
					{
						left = Math.Min(left, x);
						top = Math.Min(top, y);
						right = Math.Max(right, x);
						bottom = Math.Max(bottom, y);
					}
			return right < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
		}

		/// <summary>The run of at least half opaque pixels along the row through the given one.</summary>
		static void Run(int[] pixels, int n, int x, int y, out int left, out int right)
		{
			left = x;
			right = x;
			while (Solid(pixels, n, left - 1, y))
				left--;
			while (Solid(pixels, n, right + 1, y))
				right++;
		}

		/// <summary>Whether the pixel is in the square and at least half opaque.</summary>
		static bool Solid(int[] pixels, int n, int x, int y)
		{
			return x >= 0 && y >= 0 && x < n && y < n && Alpha(pixels[y * n + x]) >= 128;
		}

		static int Alpha(int argb)
		{
			return (argb >> 24) & 255;
		}

		/// <summary>How far apart two colours are: the sum of their red, green and blue differences.</summary>
		static int Distance(int a, int b)
		{
			return Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)) + Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) + Math.Abs((a & 255) - (b & 255));
		}

		/// <summary>
		/// A pixel a shape's edge crosses: <paramref name="line"/> blended into <paramref name="fill"/> by how much of the pixel
		/// the fill covers, as opaque as the shape covers it. Each cover runs from 0, none of the pixel, to 1, all of it.
		/// </summary>
		static int Blend(int line, int fill, double filled, double covered)
		{
			covered = Math.Max(0, Math.Min(1, covered));
			var part = covered == 0 ? 0 : Math.Max(0, Math.Min(1, filled)) / covered;
			var argb = 0;
			for (var shift = 0; shift < 32; shift += 8)
			{
				var channel = ((line >> shift) & 255) * (1 - part) + ((fill >> shift) & 255) * part;
				argb |= (int)Math.Round(shift == 24 ? channel * covered : channel) << shift;
			}
			return argb;
		}

		/// <summary>The colour that shows most like the given one: the nearest in opacity, which counts three times, and in red, green and blue as each shows over black.</summary>
		static int Nearest(IEnumerable<int> colours, int argb)
		{
			int nearest = 0, least = int.MaxValue;
			foreach (var c in colours)
			{
				var apart = 3 * Math.Abs(Alpha(c) - Alpha(argb));
				for (var shift = 0; shift < 24; shift += 8)
					apart += Math.Abs(((c >> shift) & 255) * Alpha(c) - ((argb >> shift) & 255) * Alpha(argb)) / 255;
				if (apart < least)
				{
					least = apart;
					nearest = c;
				}
			}
			return nearest;
		}

		const uint IMAGE_CURSOR = 2;
		const uint LR_LOADFROMFILE = 0x10;
		const int DI_NORMAL = 3;

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint load);

		[DllImport("user32.dll")]
		static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, int step, IntPtr brush, int flags);

		[DllImport("user32.dll")]
		static extern bool DestroyCursor(IntPtr cursor);

		[StructLayout(LayoutKind.Sequential)]
		struct BitmapInfoHeader
		{
			public int Size, Width, Height;
			public short Planes, BitCount;
			public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ColorsUsed, ColorsImportant;
		}

		[DllImport("gdi32.dll")]
		static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);

		[DllImport("gdi32.dll")]
		static extern IntPtr CreateCompatibleDC(IntPtr dc);

		[DllImport("gdi32.dll")]
		static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

		[DllImport("gdi32.dll")]
		static extern bool DeleteDC(IntPtr dc);

		[DllImport("gdi32.dll")]
		static extern bool DeleteObject(IntPtr item);

		[DllImport("gdi32.dll")]
		static extern bool GdiFlush();

		#endregion
	}
}
