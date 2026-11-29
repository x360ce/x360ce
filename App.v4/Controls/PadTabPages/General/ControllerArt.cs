using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	/// <summary>
	/// The controller picture of the General page as vector art: each theme's body as an EMF+ picture, and each mark, the
	/// letter or icon over it and each axis dot as an outline in canvas millimetres, by the <see cref="MapCode"/> it is
	/// drawn for.
	/// </summary>
	/// <remarks>
	/// scripts/art/build_controller_vector writes the outlines into ControllerArt.Generated.cs and the bodies into
	/// Controller{Light,Dark}.emf, from the CorelDRAW art in scripts/art/controller. This part holds the types the
	/// generated part fills, and builds from them, once, the paths and pictures every controller page shares.
	/// </remarks>
	internal static partial class ControllerArt
	{

		#region Types the generated part fills

		/// <summary>One outline of the art: the mapping it is drawn for, and its path's fill mode, points and point types.</summary>
		sealed class Part
		{
			public Part(MapCode code, FillMode mode, float[] points, byte[] types)
			{
				Code = code;
				Mode = mode;
				Points = points;
				Types = types;
			}

			public readonly MapCode Code;
			public readonly FillMode Mode;

			/// <summary>X and Y of each point in turn, in millimetres.</summary>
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
		}

		/// <summary>An axis dot: the mapping whose value moves it, where it rests and its radius, in millimetres.</summary>
		sealed class Dot
		{
			public Dot(MapCode code, float x, float y, float radius)
			{
				Code = code;
				X = x;
				Y = y;
				Radius = radius;
			}

			public readonly MapCode Code;
			public readonly float X, Y, Radius;
		}

		#endregion

		#region Marks, symbols and axis dots

		/// <summary>
		/// Builds the shared paths once, after every field of both parts of this class is set: the order the parts' field
		/// initialisers run in is not defined.
		/// </summary>
		static ControllerArt()
		{
			var marks = new List<MapCode>();
			foreach (var part in MarkParts)
			{
				var path = part.ToPath();
				Marks.Add(part.Code, path);
				Bounds.Add(part.Code, path.GetBounds());
				marks.Add(part.Code);
			}
			MarkCodes = marks.ToArray();
			var symbols = new List<MapCode>();
			foreach (var part in SymbolParts)
			{
				Symbols.Add(part.Code, part.ToPath());
				symbols.Add(part.Code);
			}
			SymbolCodes = symbols.ToArray();
		}

		static readonly Dictionary<MapCode, GraphicsPath> Marks = new Dictionary<MapCode, GraphicsPath>();
		static readonly Dictionary<MapCode, RectangleF> Bounds = new Dictionary<MapCode, RectangleF>();
		static readonly Dictionary<MapCode, GraphicsPath> Symbols = new Dictionary<MapCode, GraphicsPath>();

		/// <summary>The mapping each mark is drawn for, in paint order.</summary>
		public static readonly MapCode[] MarkCodes;

		/// <summary>The mapping whose mark each letter or icon lies on, in paint order.</summary>
		public static readonly MapCode[] SymbolCodes;

		/// <summary>A mapping's mark, shared and never to be disposed, or null when the art draws none for it.</summary>
		/// <remarks>An axis has no mark of its own: see <see cref="GetNameCode"/>.</remarks>
		public static GraphicsPath GetMark(MapCode code)
		{
			GraphicsPath path;
			return Marks.TryGetValue(code, out path) ? path : null;
		}

		/// <summary>The letter or icon over a mapping's mark, shared and never to be disposed, or null when it has none.</summary>
		public static GraphicsPath GetSymbol(MapCode code)
		{
			GraphicsPath path;
			return Symbols.TryGetValue(code, out path) ? path : null;
		}

		/// <summary>
		/// The colour of a letter or icon on its bare cap, in both themes, so each shows on its dark cap: A, B, X and Y in
		/// their own colours and every icon in light grey, as x360ce 5's buttons draw them (scripts/art/buttons, the dark
		/// theme's symbol grey). On a lit mark it is drawn in the theme's <see cref="SymbolColorLight"/> or
		/// <see cref="SymbolColorDark"/> instead.
		/// </summary>
		public static Color RestSymbolColor(MapCode code)
		{
			switch (code)
			{
				case MapCode.ButtonA: return Color.FromArgb(0x42, 0xC7, 0x65);
				case MapCode.ButtonB: return Color.FromArgb(0xFF, 0x6B, 0x66);
				case MapCode.ButtonX: return Color.FromArgb(0x66, 0x99, 0xFF);
				case MapCode.ButtonY: return Color.FromArgb(0xFF, 0xCC, 0x66);
				default: return Color.FromArgb(0xCA, 0xCA, 0xCA);
			}
		}

		/// <summary>The rectangle a mapping's mark fills, in millimetres, or empty when the art draws none for it.</summary>
		public static RectangleF MarkBounds(MapCode code)
		{
			RectangleF bounds;
			return Bounds.TryGetValue(code, out bounds) ? bounds : RectangleF.Empty;
		}

		/// <summary>The middle of a mapping's mark, in millimetres: the middle of the rectangle it fills.</summary>
		public static PointF MarkCentre(MapCode code)
		{
			var bounds = MarkBounds(code);
			return new PointF(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
		}

		/// <summary>Where an axis dot rests and its radius, in millimetres, by the mapping whose value moves it.</summary>
		/// <param name="code">A trigger, which moves its dot up its slot, or a stick's button, whose stick moves its dot.</param>
		/// <returns>False when the art has no dot for the mapping.</returns>
		public static bool TryGetAxisDot(MapCode code, out PointF rest, out float radius)
		{
			foreach (var dot in AxisDots)
			{
				if (dot.Code != code)
					continue;
				rest = new PointF(dot.X, dot.Y);
				radius = dot.Radius;
				return true;
			}
			rest = PointF.Empty;
			radius = 0f;
			return false;
		}

		/// <summary>
		/// The mapping a mark is actually drawn for.
		/// </summary>
		/// <remarks>
		/// An axis and its positive direction share one mark, because they mark the same place on
		/// the controller. Without this they would draw on top of each other and read twice as dark.
		/// </remarks>
		public static MapCode GetNameCode(MapCode code)
		{
			if (code == MapCode.LeftThumbAxisX)
				return MapCode.LeftThumbRight;
			if (code == MapCode.LeftThumbAxisY)
				return MapCode.LeftThumbUp;
			if (code == MapCode.RightThumbAxisX)
				return MapCode.RightThumbRight;
			if (code == MapCode.RightThumbAxisY)
				return MapCode.RightThumbUp;
			return code;
		}

		#endregion

		#region Bodies

		/// <summary>The bodies loaded, by theme: true for the dark one.</summary>
		static readonly Dictionary<bool, Metafile> Bodies = new Dictionary<bool, Metafile>();

		/// <summary>The streams the bodies were loaded from, kept for as long as the bodies, which read them.</summary>
		static readonly List<Stream> BodyStreams = new List<Stream>();

		/// <summary>The body of the light or the dark theme, shared by every controller page and never to be disposed.</summary>
		/// <remarks>Loaded once, as <see cref="EngineHelper.GetResourcePicture"/> loads a picture: the four controller pages draw the same body.</remarks>
		public static Metafile GetBody(bool dark)
		{
			lock (Bodies)
			{
				Metafile body;
				if (Bodies.TryGetValue(dark, out body))
					return body;
				var stream = new MemoryStream();
				using (var resource = EngineHelper.GetResourceStream(dark ? "Images.ControllerDark.emf" : "Images.ControllerLight.emf"))
					resource.CopyTo(stream);
				stream.Position = 0;
				body = new Metafile(stream);
				BodyStreams.Add(stream);
				Bodies.Add(dark, body);
				return body;
			}
		}

		/// <summary>The body drawn once into a premultiplied bitmap of the size given, for a control to paint pixel for pixel.</summary>
		/// <remarks>
		/// The bitmap is cleared to transparent and the picture is drawn with <see cref="CompositingMode.SourceOver"/>, so
		/// each of its shapes blends its anti-aliased edge into the shapes under it; with SourceCopy, which suits copying one
		/// picture, each shape would replace what lies under its edge. GDI+ draws a premultiplied bitmap at its own size
		/// without converting or resampling it, the fastest way it draws, which counts because a moving stick paints the
		/// picture again and again; playing the metafile on every paint would cost several times as much.
		/// </remarks>
		public static Bitmap RenderBody(bool dark, Size size)
		{
			var bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
			using (var g = Graphics.FromImage(bitmap))
			{
				g.Clear(Color.Transparent);
				g.CompositingMode = CompositingMode.SourceOver;
				// One picture is shared, and GDI+ refuses to draw an image that is being drawn elsewhere.
				lock (Bodies)
					g.DrawImage(GetBody(dark), new Rectangle(Point.Empty, bitmap.Size));
			}
			return bitmap;
		}

		#endregion

	}
}
