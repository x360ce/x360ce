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
	/// keyed by MapCode in ControllerArt.Generated.cs.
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
			"X360_Controller_Light_Theme_Controller.svg",
			"X360_Controller_Dark_Theme_Controller.svg",
			"X360_Controller_Default.svg",
			"X360_Controller_Light_Theme_Symbols.svg",
			"X360_Controller_Dark_Theme_Symbols.svg",
			"X360_Controller_Axis_Positions.svg",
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
				var body = Shape.Read(Path.Combine(svg, "X360_Controller_" + theme + "_Theme_Controller.svg"));
				var emf = Path.Combine(xbox, "Controller" + theme + ".emf");
				WriteEmf(body, emf);
				Console.WriteLine("wrote {0}: {1} shapes, {2:N0} bytes", emf, body.Count, new FileInfo(emf).Length);
			}
			var marks = ReadMarks(svg);
			var generated = Path.Combine(repo, "App.v4", "Controls", "PadTabPages", "General", "ControllerArt.Generated.cs");
			File.WriteAllText(generated, Generate(marks, svg), new UTF8Encoding(false));
			Console.WriteLine("wrote {0}: {1} marks, {2} symbols, {3} axis dots", generated, marks.ByCode.Count, marks.Symbols.Count, marks.Axis.Count);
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
			public static List<Shape> Read(string file)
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

		static float F(XElement e, string name)
		{
			return float.Parse((string)e.Attribute(name), CultureInfo.InvariantCulture) * Scale;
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

		/// <summary>Where each mark of X360_Controller_Default.svg roughly sits, in millimetres: names the unnamed shapes by the nearest seed.</summary>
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

		/// <summary>Where each axis dot of X360_Controller_Axis_Positions.svg roughly sits, by the mapping whose value moves it.</summary>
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
		/// Reads the mark geometry from X360_Controller_Default.svg (the state colours stay in the program's theme), the
		/// symbols of both themes and the axis dots.
		/// </summary>
		static Marks ReadMarks(string folder)
		{
			var m = new Marks();
			m.ByCode = Match(Shape.Read(Path.Combine(folder, "X360_Controller_Default.svg")), Seeds, "Default");
			var light = Shape.Read(Path.Combine(folder, "X360_Controller_Light_Theme_Symbols.svg"));
			var dark = Shape.Read(Path.Combine(folder, "X360_Controller_Dark_Theme_Symbols.svg"));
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
			var axis = Shape.Read(Path.Combine(folder, "X360_Controller_Axis_Positions.svg"));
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
