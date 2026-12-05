using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BuildControllerVector
{
	/// <summary>
	/// Reads the CorelDRAW X8 SVG exports of the x360ce controller in scripts/art/controller and writes v4's controller
	/// picture from them: each theme's body as an EMF+ Dual metafile, and the marks, symbols and axis dots as path data
	/// keyed by MapCode in ControllerArt.Generated.cs. It also writes the shapes of the Buttons page's pictures from
	/// scripts/art/buttons/X360_Buttons.svg into ButtonArt.Generated.cs.
	/// </summary>
	/// <remarks>
	/// Canvas units are millimetres: the SVG viewBox (0 0 2150000 2380000) is in micrometres, so every coordinate is
	/// multiplied by 0.001 on reading. The artboard frame (a shape whose bounds are the whole viewBox) is not art and is
	/// dropped.
	/// </remarks>
	static class Program
	{
		const float Scale = 0.001f;
		const float CanvasWidth = 2150f;
		const float CanvasHeight = 2380f;

		/// <summary>The masters read, in scripts/art/controller; the generated file records each one's SHA-256.</summary>
		static readonly string[] Masters =
		{
			"X360_Controller_Light_Theme.svg",
			"X360_Controller_Dark_Theme.svg",
			"X360_Controller_Overlays_Input.svg",
			"X360_Controller_Overlays_ABXY_Light_Theme.svg",
			"X360_Controller_Overlays_ABXY_Dark_Theme.svg",
			"X360_Controller_Overlays_Axis_Positions.svg",
		};

		static int Main(string[] args)
		{
			var repo = DefaultRepo();
			for (var i = 0; i < args.Length; i++)
			{
				if (args[i] == "--repo" && i + 1 < args.Length)
				{
					repo = args[++i];
					continue;
				}
				Console.Error.WriteLine("Usage: BuildControllerVector [--repo <repository root>]");
				return 1;
			}
			repo = Path.GetFullPath(repo);
			var svg = Path.Combine(repo, "scripts", "art", "controller");
			var xbox = Path.Combine(repo, "Resources", "Images", "v4", "xbox");
			foreach (var theme in new[] { "Light", "Dark" })
			{
				var body = Shape.Read(Path.Combine(svg, "X360_Controller_" + theme + "_Theme.svg"));
				var emf = Path.Combine(xbox, "Controller" + theme + ".emf");
				WriteEmf(body, emf);
				Console.WriteLine("wrote {0}: {1} shapes, {2:N0} bytes", emf, body.Count, new FileInfo(emf).Length);
			}
			var marks = ReadMarks(svg);
			var generated = Path.Combine(repo, "App.v4", "Controls", "PadTabPages", "General", "ControllerArt.Generated.cs");
			File.WriteAllText(generated, Generate(marks, svg), new UTF8Encoding(false));
			Console.WriteLine("wrote {0}: {1} marks, {2} symbols, {3} axis dots", generated, marks.ByCode.Count, marks.Symbols.Count, marks.Axis.Count);
			var buttons = ReadButtons(Path.Combine(repo, "scripts", "art", "buttons", ButtonsMaster));
			var buttonsGenerated = Path.Combine(repo, "App.v4", "Controls", "ButtonArt.Generated.cs");
			File.WriteAllText(buttonsGenerated, GenerateButtons(buttons, Path.Combine(repo, "scripts", "art", "buttons")), new UTF8Encoding(false));
			Console.WriteLine("wrote {0}: {1} buttons and the arrow", buttonsGenerated, buttons.Rows.Length - 1);
			var cursors = Path.Combine(repo, "scripts", "art", "cursors");
			var cursorsGenerated = Path.Combine(repo, "App.v4", "Controls", "PadTabPages", "General", "CursorArt.Generated.cs");
			File.WriteAllText(cursorsGenerated, GenerateCursors(cursors), new UTF8Encoding(false));
			Console.WriteLine("wrote {0}: {1} hands", cursorsGenerated, CursorMasters.Length);
			return 0;
		}

		/// <summary>The repository that holds this converter: three folders up from its source in scripts/art/build_controller_vector.</summary>
		static string DefaultRepo([CallerFilePath] string source = null)
		{
			return Path.Combine(Path.GetDirectoryName(source), "..", "..", "..");
		}

		#region Shapes

		/// <summary>One filled (and maybe stroked) shape of an SVG, in canvas millimetres.</summary>
		class Shape
		{
			public GraphicsPath Path;
			public Color Fill;
			public Color Stroke;
			public float StrokeWidth;

			/// <summary>Reads every drawable shape of a CorelDRAW SVG in document order, dropping the artboard frame.</summary>
			/// <param name="skipUnpainted">Leaves out the shapes that have neither a fill nor a stroke: the layout guides of an export.</param>
			public static List<Shape> Read(string file, bool skipUnpainted = false)
			{
				var doc = XDocument.Load(file);
				XNamespace ns = "http://www.w3.org/2000/svg";
				var classes = ReadClasses(doc.Descendants(ns + "style").Select(x => x.Value).FirstOrDefault() ?? "");
				var result = new List<Shape>();
				foreach (var e in doc.Descendants())
				{
					var name = e.Name.LocalName;
					if (name != "path" && name != "polygon" && name != "circle" && name != "rect" && name != "ellipse")
						continue;
					if (e.Name.Namespace != ns)
						continue;
					var style = new Dictionary<string, string> { { "fill-rule", "evenodd" } };
					foreach (var cls in ((string)e.Attribute("class") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
					{
						Dictionary<string, string> values;
						if (!classes.TryGetValue(cls, out values))
							throw new InvalidDataException(file + ": unknown class " + cls);
						foreach (var pair in values)
							style[pair.Key] = pair.Value;
					}
					string painted;
					if (skipUnpainted && (!style.TryGetValue("fill", out painted) || painted == "none") && !style.ContainsKey("stroke"))
						continue;
					if (e.Attribute("style") != null || e.Attribute("transform") != null || e.Attribute("fill") != null)
						throw new InvalidDataException(file + ": inline style, transform or fill attribute is not handled: " + e);
					var path = new GraphicsPath(style["fill-rule"] == "nonzero" ? FillMode.Winding : FillMode.Alternate);
					switch (name)
					{
						case "path": AddPathData(path, (string)e.Attribute("d")); break;
						case "polygon": path.AddPolygon(ParsePoints((string)e.Attribute("points"))); break;
						case "circle":
							{
								var cx = F(e, "cx"); var cy = F(e, "cy"); var r = F(e, "r");
								path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
								break;
							}
						case "ellipse":
							{
								var cx = F(e, "cx"); var cy = F(e, "cy"); var rx = F(e, "rx"); var ry = F(e, "ry");
								path.AddEllipse(cx - rx, cy - ry, 2 * rx, 2 * ry);
								break;
							}
						case "rect": AddRect(path, F(e, "x"), F(e, "y"), F(e, "width"), F(e, "height"), e.Attribute("rx"), e.Attribute("ry")); break;
					}
					var b = path.GetBounds();
					// The artboard frame covers the whole viewBox and is not art.
					if (b.Width >= CanvasWidth - 0.01f && b.Height >= CanvasHeight - 0.01f)
					{
						path.Dispose();
						continue;
					}
					var shape = new Shape { Path = path };
					string fill;
					shape.Fill = style.TryGetValue("fill", out fill) && fill != "none" ? ParseColor(fill) : Color.Empty;
					string stroke;
					if (style.TryGetValue("stroke", out stroke) && stroke != "none")
					{
						shape.Stroke = ParseColor(stroke);
						shape.StrokeWidth = float.Parse(style["stroke-width"], CultureInfo.InvariantCulture) * Scale;
					}
					result.Add(shape);
				}
				return result;
			}

			public void Draw(Graphics g)
			{
				if (!Fill.IsEmpty)
					using (var brush = new SolidBrush(Fill))
						g.FillPath(brush, Path);
				if (!Stroke.IsEmpty)
					using (var pen = new Pen(Stroke, StrokeWidth) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
						g.DrawPath(pen, Path);
			}

			public PointF Centre
			{
				get
				{
					var b = Path.GetBounds();
					return new PointF(b.X + b.Width / 2, b.Y + b.Height / 2);
				}
			}
		}

		/// <summary>An attribute's number in millimetres; an attribute an SVG leaves out is 0.</summary>
		static float F(XElement e, string name)
		{
			var value = (string)e.Attribute(name);
			return value == null ? 0f : float.Parse(value, CultureInfo.InvariantCulture) * Scale;
		}

		/// <summary>CorelDRAW puts every style into classes such as .fil0 {fill:red} inside one style element.</summary>
		static Dictionary<string, Dictionary<string, string>> ReadClasses(string css)
		{
			var result = new Dictionary<string, Dictionary<string, string>>();
			foreach (Match m in Regex.Matches(css, @"\.([\w-]+)\s*\{([^}]*)\}"))
			{
				var values = new Dictionary<string, string>();
				foreach (var part in m.Groups[2].Value.Split(';'))
				{
					var kv = part.Split(new[] { ':' }, 2);
					if (kv.Length == 2)
						values[kv[0].Trim()] = kv[1].Trim();
				}
				result[m.Groups[1].Value] = values;
			}
			return result;
		}

		static Color ParseColor(string value)
		{
			return value.StartsWith("#") ? ColorTranslator.FromHtml(value) : Color.FromName(value);
		}

		static PointF[] ParsePoints(string points)
		{
			var n = Regex.Matches(points, @"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?").Cast<Match>()
				.Select(x => float.Parse(x.Value, CultureInfo.InvariantCulture) * Scale).ToArray();
			var result = new PointF[n.Length / 2];
			for (var i = 0; i < result.Length; i++)
				result[i] = new PointF(n[i * 2], n[i * 2 + 1]);
			return result;
		}

		static void AddRect(GraphicsPath path, float x, float y, float w, float h, XAttribute rxAttr, XAttribute ryAttr)
		{
			float rx = rxAttr == null ? -1 : float.Parse(rxAttr.Value, CultureInfo.InvariantCulture) * Scale;
			float ry = ryAttr == null ? -1 : float.Parse(ryAttr.Value, CultureInfo.InvariantCulture) * Scale;
			if (rx < 0) rx = ry;
			if (ry < 0) ry = rx;
			rx = Math.Min(Math.Max(rx, 0), w / 2);
			ry = Math.Min(Math.Max(ry, 0), h / 2);
			if (rx <= 0 || ry <= 0)
			{
				path.AddRectangle(new RectangleF(x, y, w, h));
				return;
			}
			path.StartFigure();
			path.AddArc(x + w - 2 * rx, y, 2 * rx, 2 * ry, 270, 90);
			path.AddArc(x + w - 2 * rx, y + h - 2 * ry, 2 * rx, 2 * ry, 0, 90);
			path.AddArc(x, y + h - 2 * ry, 2 * rx, 2 * ry, 90, 90);
			path.AddArc(x, y, 2 * rx, 2 * ry, 180, 90);
			path.CloseFigure();
		}

		/// <summary>Adds SVG path data: M L H V C S Q Z, absolute and relative, with implicit repeats. Arcs are refused.</summary>
		static void AddPathData(GraphicsPath path, string d)
		{
			var tokens = Regex.Matches(d, @"[A-Za-z]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?").Cast<Match>().Select(x => x.Value).ToList();
			var i = 0;
			char cmd = ' ';
			PointF cur = PointF.Empty, start = PointF.Empty, lastControl = PointF.Empty;
			char lastCmd = ' ';
			Func<float> num = () => float.Parse(tokens[i++], CultureInfo.InvariantCulture) * Scale;
			while (i < tokens.Count)
			{
				if (char.IsLetter(tokens[i][0]))
					cmd = tokens[i++][0];
				var rel = char.IsLower(cmd);
				var c = char.ToUpperInvariant(cmd);
				var ox = rel ? cur.X : 0;
				var oy = rel ? cur.Y : 0;
				switch (c)
				{
					case 'M':
						{
							var p = new PointF(ox + num(), oy + num());
							path.StartFigure();
							cur = start = p;
							// Further pairs after a move are lines.
							cmd = rel ? 'l' : 'L';
							break;
						}
					case 'L': { var p = new PointF(ox + num(), oy + num()); path.AddLine(cur, p); cur = p; break; }
					case 'H': { var p = new PointF(ox + num(), cur.Y); path.AddLine(cur, p); cur = p; break; }
					case 'V': { var p = new PointF(cur.X, oy + num()); path.AddLine(cur, p); cur = p; break; }
					case 'C':
						{
							var p1 = new PointF(ox + num(), oy + num());
							var p2 = new PointF(ox + num(), oy + num());
							var p = new PointF(ox + num(), oy + num());
							path.AddBezier(cur, p1, p2, p);
							lastControl = p2; cur = p;
							break;
						}
					case 'S':
						{
							var p1 = "CS".IndexOf(char.ToUpperInvariant(lastCmd)) >= 0 ? new PointF(2 * cur.X - lastControl.X, 2 * cur.Y - lastControl.Y) : cur;
							var p2 = new PointF(ox + num(), oy + num());
							var p = new PointF(ox + num(), oy + num());
							path.AddBezier(cur, p1, p2, p);
							lastControl = p2; cur = p;
							break;
						}
					case 'Q':
						{
							var q = new PointF(ox + num(), oy + num());
							var p = new PointF(ox + num(), oy + num());
							path.AddBezier(cur, Lerp(cur, q, 2f / 3), Lerp(p, q, 2f / 3), p);
							lastControl = q; cur = p;
							break;
						}
					case 'Z':
						path.CloseFigure();
						cur = start;
						break;
					default:
						throw new NotSupportedException("Path command " + cmd + " is not handled (arcs must be converted to curves in CorelDRAW).");
				}
				lastCmd = cmd;
			}
		}

		static PointF Lerp(PointF a, PointF b, float t)
		{
			return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
		}

		#endregion

		#region EMF+

		/// <summary>Records the shapes as an EMF+ Dual metafile whose frame is the canvas, drawn anti-aliased.</summary>
		/// <remarks>
		/// GDI+ reads a metafile's frame at the recording screen's physical DPI (from its size in millimetres) but records
		/// drawing at its logical DPI, so on a screen where the two differ the art filled only part of its own frame (two
		/// thirds at 150 %). The frame is therefore given in millimetres, an empty metafile with the same frame is recorded
		/// first to learn how many of its pixels the frame spans, and the art is drawn in those pixels. The file then fills
		/// its frame on every machine, whatever screen recorded it; its bytes depend on that screen, the picture does not.
		/// </remarks>
		static void WriteEmf(List<Shape> shapes, string file)
		{
			var frame = new RectangleF(0, 0, CanvasWidth, CanvasHeight);
			using (var screen = Graphics.FromHwnd(IntPtr.Zero))
			{
				var hdc = screen.GetHdc();
				try
				{
					Rectangle bounds;
					using (var stream = new MemoryStream())
					{
						// The probe: nothing is drawn, only its header is wanted.
						using (var probe = new Metafile(stream, hdc, frame, MetafileFrameUnit.Millimeter, EmfType.EmfPlusDual))
						using (var g = Graphics.FromImage(probe))
						{
						}
						stream.Position = 0;
						using (var probe = new Metafile(stream))
							bounds = probe.GetMetafileHeader().Bounds;
					}
					using (var mf = new Metafile(file, hdc, frame, MetafileFrameUnit.Millimeter, EmfType.EmfPlusDual, "x360ce controller"))
					using (var g = Graphics.FromImage(mf))
					{
						g.PageUnit = GraphicsUnit.Pixel;
						g.ScaleTransform(bounds.Width / CanvasWidth, bounds.Height / CanvasHeight);
						g.SmoothingMode = SmoothingMode.AntiAlias;
						g.PixelOffsetMode = PixelOffsetMode.HighQuality;
						foreach (var s in shapes)
							s.Draw(g);
					}
				}
				finally
				{
					screen.ReleaseHdc(hdc);
				}
			}
		}

		#endregion

		#region Marks

		/// <summary>Where each mark of X360_Controller_Overlays_Input.svg roughly sits, in millimetres: names the unnamed shapes by the nearest seed.</summary>
		static readonly Dictionary<string, PointF> Seeds = new Dictionary<string, PointF>
		{
			{ "LeftTrigger", new PointF(533, 45) }, { "RightTrigger", new PointF(1631, 45) },
			{ "LeftShoulder", new PointF(473, 555) }, { "RightShoulder", new PointF(1677, 555) },
			{ "ButtonY", new PointF(1655, 1146) }, { "ButtonX", new PointF(1502, 1300) },
			{ "ButtonB", new PointF(1811, 1300) }, { "ButtonA", new PointF(1655, 1456) },
			{ "ButtonBack", new PointF(862, 1313) }, { "ButtonGuide", new PointF(1075, 1313) }, { "ButtonStart", new PointF(1288, 1313) },
			{ "DPad", new PointF(768, 1645) }, { "DPadUp", new PointF(768, 1539) }, { "DPadDown", new PointF(768, 1752) },
			{ "DPadLeft", new PointF(662, 1645) }, { "DPadRight", new PointF(874, 1645) },
			{ "LeftThumbButton", new PointF(493, 1299) }, { "LeftThumbUp", new PointF(493, 1110) }, { "LeftThumbDown", new PointF(493, 1488) },
			{ "LeftThumbLeft", new PointF(304, 1299) }, { "LeftThumbRight", new PointF(682, 1299) },
			{ "RightThumbButton", new PointF(1347, 1645) }, { "RightThumbUp", new PointF(1347, 1456) }, { "RightThumbDown", new PointF(1347, 1834) },
			{ "RightThumbLeft", new PointF(1157, 1645) }, { "RightThumbRight", new PointF(1536, 1645) },
		};

		/// <summary>Where each axis dot of X360_Controller_Overlays_Axis_Positions.svg roughly sits, by the mapping whose value moves it.</summary>
		static readonly Dictionary<string, PointF> AxisSeeds = new Dictionary<string, PointF>
		{
			{ "LeftTrigger", new PointF(526, 392) }, { "RightTrigger", new PointF(1624, 392) },
			{ "LeftThumbButton", new PointF(493, 1299) }, { "RightThumbButton", new PointF(1347, 1645) },
		};

		/// <summary>The marks, the symbols over them and the axis dots, each named by its MapCode, in paint order.</summary>
		class Marks
		{
			public List<KeyValuePair<string, Shape>> ByCode = new List<KeyValuePair<string, Shape>>();
			public List<KeyValuePair<string, Shape>> Symbols = new List<KeyValuePair<string, Shape>>();
			public List<KeyValuePair<string, Shape>> Axis = new List<KeyValuePair<string, Shape>>();
			public Color SymbolLight, SymbolDark, AxisColor;
		}

		/// <summary>
		/// Reads the mark geometry from X360_Controller_Overlays_Input.svg (the state colours stay in the program's theme), the
		/// letters of both themes and the axis dots.
		/// </summary>
		static Marks ReadMarks(string folder)
		{
			var m = new Marks();
			m.ByCode = Match(Shape.Read(Path.Combine(folder, "X360_Controller_Overlays_Input.svg")), Seeds, "Input");
			var light = Shape.Read(Path.Combine(folder, "X360_Controller_Overlays_ABXY_Light_Theme.svg"));
			var dark = Shape.Read(Path.Combine(folder, "X360_Controller_Overlays_ABXY_Dark_Theme.svg"));
			if (light.Count != dark.Count || !light.Zip(dark, (a, b) => a.Path.PathPoints.SequenceEqual(b.Path.PathPoints)).All(x => x))
				throw new InvalidDataException("The light and dark symbols differ in shape.");
			m.SymbolLight = light.Select(x => x.Fill).Distinct().Single();
			m.SymbolDark = dark.Select(x => x.Fill).Distinct().Single();
			// A symbol belongs to the mark that holds its middle.
			foreach (var s in light)
			{
				var owner = m.ByCode.Where(x => x.Value.Path.IsVisible(s.Centre)).Select(x => x.Key).ToArray();
				if (owner.Length != 1)
					throw new InvalidDataException("A symbol at " + s.Centre + " lies on " + owner.Length + " marks.");
				if (m.Symbols.Any(x => x.Key == owner[0]))
					throw new InvalidDataException("Two symbols lie on " + owner[0] + ".");
				m.Symbols.Add(new KeyValuePair<string, Shape>(owner[0], s));
			}
			var axis = Shape.Read(Path.Combine(folder, "X360_Controller_Overlays_Axis_Positions.svg"));
			m.Axis = Match(axis, AxisSeeds, "Axis");
			m.AxisColor = axis.Select(x => x.Fill).Distinct().Single();
			return m;
		}

		/// <summary>Names each shape by its nearest seed, in the shapes' order; every seed takes exactly one shape, within 40 mm.</summary>
		static List<KeyValuePair<string, Shape>> Match(List<Shape> shapes, Dictionary<string, PointF> seeds, string what)
		{
			var result = new List<KeyValuePair<string, Shape>>();
			foreach (var s in shapes)
			{
				var c = s.Centre;
				var best = seeds.OrderBy(x => Dist(x.Value, c)).First();
				var d = Dist(best.Value, c);
				if (d > 40 || result.Any(x => x.Key == best.Key))
					throw new InvalidDataException(what + ": the shape at " + c + " matches no seed or a taken one (" + best.Key + ", " + d.ToString("0.0") + " mm).");
				result.Add(new KeyValuePair<string, Shape>(best.Key, s));
			}
			if (result.Count != seeds.Count)
				throw new InvalidDataException(what + ": " + string.Join(", ", seeds.Keys.Except(result.Select(x => x.Key))) + " have no shape.");
			return result;
		}

		static double Dist(PointF a, PointF b)
		{
			double dx = a.X - b.X, dy = a.Y - b.Y;
			return Math.Sqrt(dx * dx + dy * dy);
		}

		#endregion

		#region Buttons

		/// <summary>The master of the Buttons page's pictures, in scripts/art/buttons.</summary>
		const string ButtonsMaster = "X360_Buttons.svg";

		/// <summary>
		/// The master's four columns, left to right: the light theme at rest, the light theme pressed, the dark theme at rest and
		/// the dark theme pressed. Each holds one cell for every entry of <see cref="ButtonRows"/>, top to bottom.
		/// </summary>
		const int ButtonColumns = 4;

		/// <summary>The distance from one cell to the next across and down, and a cell's side, in millimetres.</summary>
		const float CellPitchX = 426.117f, CellPitchY = 376.5677f, CellSide = 351.794f;

		/// <summary>What each cell of a column draws, as the names of SharpDX's GamepadButtonFlags, the arrow first.</summary>
		static readonly string[] ButtonRows =
		{
			"Arrow", "A", "B", "X", "Y", "LeftShoulder", "RightShoulder", "Back", "Start", "LeftThumb", "RightThumb",
			"DPadUp", "DPadDown", "DPadLeft", "DPadRight",
		};

		/// <summary>One shape of a picture, in its cell's millimetres, with the colour it has at rest in each theme.</summary>
		class ButtonPiece
		{
			public string Role;
			public GraphicsPath Path;
			public Color Light, Dark;
		}

		class ButtonData
		{
			public List<ButtonPiece>[] Rows;
			public Color SymbolOn;
		}

		/// <summary>
		/// Reads the master's shapes into cells, matches each shape of the light column at rest with its twin in the other three,
		/// and names what it is by what changes when the button is pressed.
		/// </summary>
		/// <remarks>
		/// A face is the larger of the two shapes that change colour on a press and takes the theme's green; the other is the
		/// symbol or letter, which takes one dark colour; every other shape keeps its colour. The art must follow that rule
		/// in both themes, or the converter stops with a message.
		/// </remarks>
		static ButtonData ReadButtons(string file)
		{
			var cells = new List<Shape>[ButtonColumns, ButtonRows.Length];
			foreach (var shape in Shape.Read(file, true))
			{
				var c = shape.Centre;
				var column = (int)Math.Floor(c.X / CellPitchX);
				var row = (int)Math.Floor(c.Y / CellPitchY);
				var b = shape.Path.GetBounds();
				if (column < 0 || column >= ButtonColumns || row < 0 || row >= ButtonRows.Length
					|| b.X < column * CellPitchX - 1 || b.Right > column * CellPitchX + CellSide + 1
					|| b.Y < row * CellPitchY - 1 || b.Bottom > row * CellPitchY + CellSide + 1)
					throw new InvalidDataException("The shape at " + c + " does not lie in a cell of the master.");
				if (!shape.Stroke.IsEmpty || shape.Fill.IsEmpty)
					throw new InvalidDataException("The shape at " + c + " is not a plain fill.");
				if (cells[column, row] == null)
					cells[column, row] = new List<Shape>();
				cells[column, row].Add(shape);
			}
			var data = new ButtonData { Rows = new List<ButtonPiece>[ButtonRows.Length] };
			Color? face = null, symbol = null;
			for (var row = 0; row < ButtonRows.Length; row++)
			{
				var name = ButtonRows[row];
				var rest = cells[0, row] ?? new List<Shape>();
				var twins = new List<Shape>[ButtonColumns];
				for (var k = 1; k < ButtonColumns; k++)
					twins[k] = new List<Shape>(cells[k, row] ?? new List<Shape>());
				// Each shape with its colour in the four columns.
				var found = new List<Tuple<Shape, Color[]>>();
				foreach (var shape in rest)
				{
					var colours = new Color[ButtonColumns];
					colours[0] = shape.Fill;
					for (var k = 1; k < ButtonColumns; k++)
					{
						var twin = twins[k].FirstOrDefault(t => SameShape(shape, t, k * CellPitchX));
						if (twin == null)
							throw new InvalidDataException(name + ": a shape at " + shape.Centre + " has no twin in column " + k + ".");
						twins[k].Remove(twin);
						colours[k] = twin.Fill;
					}
					found.Add(Tuple.Create(shape, colours));
				}
				for (var k = 1; k < ButtonColumns; k++)
					if (twins[k].Count > 0)
						throw new InvalidDataException(name + ": column " + k + " has " + twins[k].Count + " shape(s) the first column has not.");
				var pieces = new List<ButtonPiece>();
				var moved = found.Where(x => x.Item2[0] != x.Item2[1] || x.Item2[2] != x.Item2[3])
					.OrderByDescending(x => { var b = x.Item1.Path.GetBounds(); return b.Width * b.Height; }).ToList();
				if (row == 0 ? moved.Count != 0 : moved.Count != 2)
					throw new InvalidDataException(name + ": " + moved.Count + " shapes change colour when pressed, not " + (row == 0 ? 0 : 2) + ".");
				foreach (var x in found)
				{
					var role = row == 0 ? "Arrow" : x == moved.FirstOrDefault() ? "Face" : moved.Contains(x) ? "Symbol" : "Body";
					var c = x.Item2;
					if (role == "Face" || role == "Symbol")
					{
						if (c[1] != c[3])
							throw new InvalidDataException(name + ": the pressed " + role + " differs between themes.");
						if (role == "Face")
							face = Same(face, c[1], name + " face");
						else
							symbol = Same(symbol, c[1], name + " symbol");
					}
					var piece = new ButtonPiece { Role = role, Path = Translated(x.Item1.Path, 0, -row * CellPitchY), Light = c[0], Dark = c[2] };
					pieces.Add(piece);
				}
				// Painted back to front: body, face, symbol; the arrow stands alone.
				data.Rows[row] = pieces.OrderBy(x => x.Role == "Body" ? 0 : x.Role == "Face" ? 1 : x.Role == "Symbol" ? 2 : 3).ToList();
			}
			data.SymbolOn = symbol.Value;
			return data;
		}

		/// <summary>The colour every shape of a kind has when pressed; stops at the first that differs.</summary>
		static Color Same(Color? known, Color value, string what)
		{
			if (known.HasValue && known.Value != value)
				throw new InvalidDataException(what + " is " + ColorCode(value) + ", not " + ColorCode(known.Value) + " as the others are.");
			return value;
		}

		/// <summary>Whether two shapes of different columns are the same outline, the second moved right by the columns' distance.</summary>
		static bool SameShape(Shape a, Shape b, float moved)
		{
			var p = a.Path.GetBounds();
			var q = b.Path.GetBounds();
			return a.Path.PointCount == b.Path.PointCount
				&& Math.Abs(p.X + moved - q.X) < 0.05f && Math.Abs(p.Y - q.Y) < 0.05f
				&& Math.Abs(p.Width - q.Width) < 0.05f && Math.Abs(p.Height - q.Height) < 0.05f;
		}

		static GraphicsPath Translated(GraphicsPath path, float dx, float dy)
		{
			var copy = (GraphicsPath)path.Clone();
			using (var move = new Matrix())
			{
				move.Translate(dx, dy);
				copy.Transform(move);
			}
			return copy;
		}

		static string GenerateButtons(ButtonData data, string folder)
		{
			var sb = new StringBuilder();
			sb.AppendLine("// <auto-generated>");
			sb.AppendLine("// Written by scripts/art/build_controller_vector from the CorelDRAW art in scripts/art/buttons. Do not edit:");
			sb.AppendLine("// change the art and run the converter again. The master's SHA-256, its line endings as LF:");
			sb.AppendLine("// " + ButtonsMaster + " sha256 " + Sha256(Path.Combine(folder, ButtonsMaster)));
			sb.AppendLine("// </auto-generated>");
			sb.AppendLine("using SharpDX.XInput;");
			sb.AppendLine("using System.Drawing;");
			sb.AppendLine("using System.Drawing.Drawing2D;");
			sb.AppendLine();
			sb.AppendLine("namespace x360ce.App.Controls");
			sb.AppendLine("{");
			sb.AppendLine("\tinternal static partial class ButtonArt");
			sb.AppendLine("\t{");
			sb.AppendLine("\t\t/// <summary>The side of a picture's square cell, in millimetres: what the outlines' coordinates are measured in.</summary>");
			sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "\t\tpublic const float CellSide = {0}f;", CellSide));
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>The colour of a pressed button's letter or symbol, the same in both themes.</summary>");
			sb.AppendLine("\t\tpublic static readonly Color SymbolOnColor = " + ColorCode(data.SymbolOn) + ";");
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>The arrow beside a button.</summary>");
			sb.AppendLine("\t\tstatic readonly Piece[] ArrowPieces =");
			sb.AppendLine("\t\t{");
			foreach (var piece in data.Rows[0])
				sb.AppendLine(PieceCode(piece, 3));
			sb.AppendLine("\t\t};");
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>Each button's shapes, back to front.</summary>");
			sb.AppendLine("\t\tstatic readonly Picture[] Pictures =");
			sb.AppendLine("\t\t{");
			for (var row = 1; row < ButtonRows.Length; row++)
			{
				sb.AppendLine("\t\t\tnew Picture(GamepadButtonFlags." + ButtonRows[row] + ", new[]");
				sb.AppendLine("\t\t\t{");
				foreach (var piece in data.Rows[row])
					sb.AppendLine(PieceCode(piece, 4));
				sb.AppendLine("\t\t\t}),");
			}
			sb.AppendLine("\t\t};");
			sb.AppendLine("\t}");
			sb.AppendLine("}");
			return sb.ToString();
		}

		static string PieceCode(ButtonPiece piece, int depth)
		{
			var tabs = new string('\t', depth);
			var points = piece.Path.PathPoints;
			var sb = new StringBuilder();
			sb.AppendFormat("{0}new Piece(PieceRole.{1}, FillMode.{2}, {3}, {4},", tabs, piece.Role, piece.Path.FillMode, ColorCode(piece.Light), ColorCode(piece.Dark));
			sb.AppendLine();
			sb.Append(tabs + "\tnew float[] { ");
			sb.Append(string.Join(", ", points.Select(p => Number(p.X) + "f, " + Number(p.Y) + "f")));
			sb.Append(" },");
			sb.AppendLine();
			sb.Append(tabs + "\tnew byte[] { ");
			sb.Append(string.Join(", ", piece.Path.PathTypes.Select(t => t.ToString(CultureInfo.InvariantCulture))));
			sb.Append(" }),");
			return sb.ToString();
		}

		#endregion

		#region Cursors

		/// <summary>The masters of the pointer's art, in scripts/art/cursors: the open hand, the closed hand, and the closed hand with its stop sign.</summary>
		static readonly string[] CursorMasters = { "Open_Hand.svg", "Grabbing_Hand.svg", "Grabbing_Hand_Sign_2.svg" };

		static XDocument ReadSvg(string file)
		{
			var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null };
			using (var reader = System.Xml.XmlReader.Create(file, settings))
				return XDocument.Load(reader);
		}

		/// <summary>
		/// One path of a pointer's art as a path in canvas units, a thousandth of the SVG's, with its stroke width and its fill and
		/// stroke colours. A hand is one path styled inline (fill, stroke, stroke-width, fill-rule), which the root element's
		/// style also gives, white with a black outline; a sign is a path with no fill and its own stroke colour.
		/// </summary>
		static string GeneratePiece(string name, string summary, XElement root, XElement path, string file, bool hand)
		{
			var style = ReadStyle((string)root.Attribute("style"));
			foreach (var pair in ReadStyle((string)path.Attribute("style")))
				style[pair.Key] = pair.Value;
			if (!style.ContainsKey("stroke") || !style.ContainsKey("stroke-width"))
				throw new InvalidDataException(file + ": a pointer's path has a stroke and a stroke width");
			string fillText;
			var filled = style.TryGetValue("fill", out fillText) && fillText != "none";
			var line = ParseColor(style["stroke"]);
			if (hand && (!filled || ParseColor(fillText).ToArgb() != Color.White.ToArgb() || line.ToArgb() != Color.Black.ToArgb()))
				throw new InvalidDataException(file + ": a hand is white with a black outline");
			if (!hand && filled)
				throw new InvalidDataException(file + ": a sign is not filled");
			var stroke = float.Parse(style["stroke-width"].Replace("px", ""), CultureInfo.InvariantCulture) * Scale;
			string rule;
			using (var shape = new GraphicsPath(style.TryGetValue("fill-rule", out rule) && rule == "nonzero" ? FillMode.Winding : FillMode.Alternate))
			{
				AddPathData(shape, (string)path.Attribute("d"));
				var sb = new StringBuilder();
				sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "\t\t/// <summary>{0}, outlined {1} wide.</summary>", summary, Number(stroke)));
				sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "\t\tstatic readonly Piece {0}Art = new Piece({1}f, FillMode.{2}, 0x{3:X8}u, 0x{4:X8}u,", name, Number(stroke), shape.FillMode, filled ? (uint)ParseColor(fillText).ToArgb() : 0u, (uint)line.ToArgb()));
				sb.Append("\t\t\tnew float[] { ");
				sb.Append(string.Join(", ", shape.PathPoints.Select(p => Number(p.X) + "f, " + Number(p.Y) + "f")));
				sb.AppendLine(" },");
				sb.Append("\t\t\tnew byte[] { ");
				sb.Append(string.Join(", ", shape.PathTypes.Select(t => t.ToString(CultureInfo.InvariantCulture))));
				sb.Append(" });");
				return sb.ToString();
			}
		}

		/// <summary>The properties of an inline style attribute, such as "fill:#fff;stroke:#000".</summary>
		static Dictionary<string, string> ReadStyle(string style)
		{
			var result = new Dictionary<string, string>();
			foreach (var part in (style ?? "").Split(';'))
			{
				var kv = part.Split(new[] { ':' }, 2);
				if (kv.Length == 2)
					result[kv[0].Trim()] = kv[1].Trim();
			}
			return result;
		}

		/// <summary>
		/// The art's pieces: each hand is the one path of its SVG, and the sign is the second path of the SVG that draws the closed
		/// hand again under it. All three are drawn on one canvas, and the hand in the sign's SVG is the closed hand's own, so
		/// the sign sits on the hand where it was drawn.
		/// </summary>
		static string GenerateCursors(string folder)
		{
			var docs = CursorMasters.Select(x => ReadSvg(Path.Combine(folder, x))).ToArray();
			XNamespace ns = "http://www.w3.org/2000/svg";
			var paths = docs.Select(x => x.Descendants(ns + "path").ToList()).ToArray();
			if (paths[0].Count != 1 || paths[1].Count != 1 || paths[2].Count != 2)
				throw new InvalidDataException("scripts/art/cursors: each hand is one path and the sign's SVG is the closed hand and the sign, two paths.");
			if (docs.Select(x => (string)x.Root.Attribute("viewBox")).Distinct().Count() != 1)
				throw new InvalidDataException("scripts/art/cursors: the hands and the sign are drawn on one canvas.");
			if ((string)paths[2][0].Attribute("d") != (string)paths[1][0].Attribute("d") || (string)paths[2][0].Attribute("style") != (string)paths[1][0].Attribute("style"))
				throw new InvalidDataException(CursorMasters[2] + ": its hand is not the hand of " + CursorMasters[1] + ".");
			var sb = new StringBuilder();
			sb.AppendLine("// <auto-generated>");
			sb.AppendLine("// Written by scripts/art/build_controller_vector from the art in scripts/art/cursors. Do not edit:");
			sb.AppendLine("// change the art and run the converter again. Each master's SHA-256, its line endings as LF:");
			foreach (var name in CursorMasters)
				sb.AppendLine("// " + name + " sha256 " + Sha256(Path.Combine(folder, name)));
			sb.AppendLine("// </auto-generated>");
			sb.AppendLine("using System.Drawing.Drawing2D;");
			sb.AppendLine();
			sb.AppendLine("namespace x360ce.App.Controls");
			sb.AppendLine("{");
			sb.AppendLine("\tinternal static partial class CursorArt");
			sb.AppendLine("\t{");
			sb.AppendLine(GeneratePiece("OpenHand", "The open hand", docs[0].Root, paths[0][0], CursorMasters[0], true));
			sb.AppendLine();
			sb.AppendLine(GeneratePiece("GrabbingHand", "The closed hand", docs[1].Root, paths[1][0], CursorMasters[1], true));
			sb.AppendLine();
			sb.AppendLine(GeneratePiece("StopSign", "The stop sign on the closed hand", docs[2].Root, paths[2][1], CursorMasters[2], false));
			sb.AppendLine("\t}");
			sb.AppendLine("}");
			return sb.ToString();
		}

		#endregion

		#region Generated file

		/// <summary>
		/// The SHA-256 of a master with its line endings as LF, as the repository stores it, so every checkout of the same
		/// file gives the same value. Tests/Common/ControllerArtTest.cs computes it the same way.
		/// </summary>
		static string Sha256(string file)
		{
			var bytes = File.ReadAllBytes(file);
			var lf = new List<byte>(bytes.Length);
			for (var i = 0; i < bytes.Length; i++)
				if (bytes[i] != '\r' || i + 1 >= bytes.Length || bytes[i + 1] != '\n')
					lf.Add(bytes[i]);
			using (var sha = SHA256.Create())
				return string.Concat(sha.ComputeHash(lf.ToArray()).Select(x => x.ToString("x2")));
		}

		static string Generate(Marks m, string folder)
		{
			var sb = new StringBuilder();
			sb.AppendLine("// <auto-generated>");
			sb.AppendLine("// Written by scripts/art/build_controller_vector from the CorelDRAW art in scripts/art/controller. Do not edit:");
			sb.AppendLine("// change the art and run the converter again. Each master's SHA-256, its line endings as LF:");
			foreach (var name in Masters)
				sb.AppendLine("// " + name + " sha256 " + Sha256(Path.Combine(folder, name)));
			sb.AppendLine("// </auto-generated>");
			sb.AppendLine("using System.Drawing;");
			sb.AppendLine("using System.Drawing.Drawing2D;");
			sb.AppendLine("using x360ce.Engine;");
			sb.AppendLine();
			sb.AppendLine("namespace x360ce.App.Controls");
			sb.AppendLine("{");
			sb.AppendLine("\tinternal static partial class ControllerArt");
			sb.AppendLine("\t{");
			sb.AppendLine("\t\t/// <summary>The artboard, in millimetres: both views of the controller, the body pictures' frame.</summary>");
			sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "\t\tpublic const float CanvasWidth = {0}f;", CanvasWidth));
			sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "\t\tpublic const float CanvasHeight = {0}f;", CanvasHeight));
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>The colour of the letters and icons in the light theme and in the dark theme.</summary>");
			sb.AppendLine("\t\tpublic static readonly Color SymbolColorLight = " + ColorCode(m.SymbolLight) + ";");
			sb.AppendLine("\t\tpublic static readonly Color SymbolColorDark = " + ColorCode(m.SymbolDark) + ";");
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>The colour of the axis dots.</summary>");
			sb.AppendLine("\t\tpublic static readonly Color AxisColor = " + ColorCode(m.AxisColor) + ";");
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>Each mark's outline, in paint order, by the mapping it is drawn for.</summary>");
			sb.AppendLine("\t\tstatic readonly Part[] MarkParts =");
			sb.AppendLine("\t\t{");
			foreach (var pair in m.ByCode)
				sb.AppendLine(PartCode(pair.Key, pair.Value));
			sb.AppendLine("\t\t};");
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>The letter or icon drawn over a mark, by the mapping whose mark it lies on.</summary>");
			sb.AppendLine("\t\tstatic readonly Part[] SymbolParts =");
			sb.AppendLine("\t\t{");
			foreach (var pair in m.Symbols)
				sb.AppendLine(PartCode(pair.Key, pair.Value));
			sb.AppendLine("\t\t};");
			sb.AppendLine();
			sb.AppendLine("\t\t/// <summary>Where each axis dot rests and its radius, by the mapping whose value moves it.</summary>");
			sb.AppendLine("\t\tstatic readonly Dot[] AxisDots =");
			sb.AppendLine("\t\t{");
			foreach (var pair in m.Axis)
			{
				var b = pair.Value.Path.GetBounds();
				sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "\t\t\tnew Dot(MapCode.{0}, {1}f, {2}f, {3}f),", pair.Key,
					Math.Round(b.X + b.Width / 2, 3), Math.Round(b.Y + b.Height / 2, 3), Math.Round(b.Width / 2, 3)));
			}
			sb.AppendLine("\t\t};");
			sb.AppendLine("\t}");
			sb.AppendLine("}");
			return sb.ToString();
		}

		static string ColorCode(Color c)
		{
			return string.Format("Color.FromArgb(0x{0:X2}, 0x{1:X2}, 0x{2:X2})", c.R, c.G, c.B);
		}

		static string PartCode(string code, Shape s)
		{
			var points = s.Path.PathPoints;
			var types = s.Path.PathTypes;
			var sb = new StringBuilder();
			sb.AppendFormat("\t\t\tnew Part(MapCode.{0}, FillMode.{1},", code, s.Path.FillMode);
			sb.AppendLine();
			sb.Append("\t\t\t\tnew float[] { ");
			sb.Append(string.Join(", ", points.Select(p => Number(p.X) + "f, " + Number(p.Y) + "f")));
			sb.Append(" },");
			sb.AppendLine();
			sb.Append("\t\t\t\tnew byte[] { ");
			sb.Append(string.Join(", ", types.Select(t => t.ToString(CultureInfo.InvariantCulture))));
			sb.Append(" }),");
			return sb.ToString();
		}

		/// <summary>A coordinate in millimetres, to a micrometre, as the masters give it.</summary>
		static string Number(float value)
		{
			return Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);
		}

		#endregion
	}
}
