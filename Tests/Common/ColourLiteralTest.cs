// @under-test: App.v4, Engine, Plugins, PluginApi
// @area: ui   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace x360ce.Tests
{
	/// <summary>
	/// The colours written out in the program's code are never two shades of one colour: a colour that is wanted twice is the
	/// same colour both times, and one that is wanted twice with a hint of a difference is a leftover of an older one.
	/// </summary>
	/// <remarks>
	/// Every colour written as <c>Color.FromArgb(r, g, b)</c> or as <c>#RRGGBB</c> in the code is compared with every other, by
	/// CIE76 distance in CIE L*a*b*, where about 2.3 is the least a trained eye tells apart and 5 is plain when two colours
	/// are side by side. The theme (Engine/JocysCom, whose palette holds a family of shades on purpose), the owner's art
	/// (*.Generated.cs) and the designers (which hold the colours of a control as the designer wrote them) are left out.
	/// </remarks>
	[TestClass]
	public class ColourLiteralTest
	{
		public TestContext TestContext { get; set; }

		/// <summary>Colours closer than this are one colour written twice.</summary>
		const double SameColour = 5.0;

		static readonly Regex FromArgb = new Regex(@"Color\.FromArgb\(\s*(?:(?:0x[0-9A-Fa-f]{1,2}|\d{1,3})\s*,\s*)?(?<r>0x[0-9A-Fa-f]{1,2}|\d{1,3})\s*,\s*(?<g>0x[0-9A-Fa-f]{1,2}|\d{1,3})\s*,\s*(?<b>0x[0-9A-Fa-f]{1,2}|\d{1,3})\s*\)");
		static readonly Regex Hex = new Regex("\"#(?<rgb>[0-9A-Fa-f]{6})\"");

		static int Channel(string text)
		{
			return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
				? int.Parse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
				: int.Parse(text, CultureInfo.InvariantCulture);
		}

		/// <summary>A colour in CIE L*a*b*, with the D65 white.</summary>
		static double[] Lab(int rgb)
		{
			Func<int, double> linear = shift =>
			{
				var c = ((rgb >> shift) & 0xFF) / 255.0;
				return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
			};
			double r = linear(16), g = linear(8), b = linear(0);
			var x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
			var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
			var z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
			Func<double, double> f = t => t > 0.008856 ? Math.Pow(t, 1.0 / 3) : 7.787 * t + 16.0 / 116;
			return new[] { 116 * f(y) - 16, 500 * (f(x) - f(y)), 200 * (f(y) - f(z)) };
		}

		static double Distance(int a, int b)
		{
			double[] la = Lab(a), lb = Lab(b);
			return Math.Sqrt(la.Zip(lb, (p, q) => (p - q) * (p - q)).Sum());
		}

		[TestMethod, TestCategory("ui")]
		[Description("The distance measures two shades of one green as the same colour")]
		public void Two_shades_of_one_colour_are_measured_as_one()
		{
			Assert.IsTrue(Distance(0x42C765, 0x33CC66) < SameColour, "The green of the first design and the green after it are one colour.");
			Assert.IsTrue(Distance(0x44CC65, 0x33CC66) < SameColour, "The green of the second design and the green after it are one colour.");
			Assert.IsTrue(Distance(0x33CC66, 0xFFCC66) > 3 * SameColour, "The green and the yellow are two colours.");
		}

		[TestMethod, TestCategory("ui")]
		[Description("No two colours written in the code are shades of one colour")]
		public void No_two_colours_in_the_code_are_shades_of_one()
		{
			var root = Ui.RepoRoot.FullName;
			var uses = new Dictionary<int, string>();
			foreach (var folder in new[] { "App.v4", "Engine", "Plugins", "PluginApi" })
			{
				var path = Path.Combine(root, folder);
				if (!Directory.Exists(path))
					continue;
				foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
				{
					var relative = file.Substring(root.Length + 1).Replace('\\', '/');
					if (relative.Contains("/bin/") || relative.Contains("/obj/") || relative.StartsWith("Engine/JocysCom/")
						|| relative.EndsWith(".Generated.cs") || relative.EndsWith(".Designer.cs"))
						continue;
					var lines = File.ReadAllLines(file);
					for (var i = 0; i < lines.Length; i++)
					{
						var comment = lines[i].IndexOf("//", StringComparison.Ordinal);
						var code = comment < 0 ? lines[i] : lines[i].Substring(0, comment);
						var found = new List<int>();
						foreach (Match m in FromArgb.Matches(code))
							found.Add(Channel(m.Groups["r"].Value) << 16 | Channel(m.Groups["g"].Value) << 8 | Channel(m.Groups["b"].Value));
						foreach (Match m in Hex.Matches(code))
							found.Add(int.Parse(m.Groups["rgb"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
						foreach (var rgb in found)
							if (!uses.ContainsKey(rgb))
								uses[rgb] = relative + ":" + (i + 1);
					}
				}
			}
			TestContext.WriteLine(uses.Count + " different colours written in the code.");
			Assert.IsTrue(uses.Count > 20, "Only " + uses.Count + " colours were found, so the search looked in the wrong place.");
			var faults = new List<string>();
			var colours = uses.Keys.OrderBy(x => x).ToArray();
			for (var i = 0; i < colours.Length; i++)
				for (var j = i + 1; j < colours.Length; j++)
				{
					var distance = Distance(colours[i], colours[j]);
					if (distance < SameColour)
						faults.Add("#" + colours[i].ToString("X6") + " (" + uses[colours[i]] + ") and #" + colours[j].ToString("X6")
							+ " (" + uses[colours[j]] + ") are " + distance.ToString("0.0", CultureInfo.InvariantCulture) + " apart.");
				}
			Assert.AreEqual(0, faults.Count, faults.Count + " pair(s) of colours too close to tell apart; write the one that was meant:"
				+ Environment.NewLine + string.Join(Environment.NewLine, faults));
		}
	}
}
