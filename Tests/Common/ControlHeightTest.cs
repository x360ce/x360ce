// @under-test: Engine/JocysCom/Controls/Themes/Default.Forms.cs, App.v4/Controls, App.v4/Forms
// @area: interface   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace x360ce.Tests
{
	/// <summary>
	/// A button, drop-down list, text box and number box with a line of text stands the standard height of the theme's
	/// defaults, and no designer keeps a height of its own under it.
	/// </summary>
	[TestClass]
	public class ControlHeightTest
	{
		/// <summary>The standard height in device-independent pixels beside the default text: Default.xaml's button, 16 of text and 4 above and below.</summary>
		const int Standard = 24;

		[TestMethod, TestCategory("interface")]
		[Description("No v4 designer gives a push button a minimum height or a fixed height under the standard 24, so the theme's standard height is the button's")]
		public void No_designer_keeps_a_button_under_the_standard_height()
		{
			var faults = new List<string>();
			var root = Path.Combine(Ui.RepoRoot.FullName, "App.v4");
			foreach (var file in Directory.GetFiles(root, "*.Designer.cs", SearchOption.AllDirectories)
				.Where(x => !x.Contains(@"\bin\") && !x.Contains(@"\obj\")))
			{
				var text = File.ReadAllText(file);
				foreach (Match button in Regex.Matches(text, @"this\.(\w+) = new System\.Windows\.Forms\.Button\(\)"))
				{
					var name = button.Groups[1].Value;
					foreach (Match size in Regex.Matches(text, @"this\." + name + @"\.MinimumSize = new System\.Drawing\.Size\((\d+), (\d+)\)"))
						if (int.Parse(size.Groups[2].Value) != 0)
							faults.Add(Path.GetFileName(file) + ": " + name + " has a minimum height of " + size.Groups[2].Value + ".");
					if (!text.Contains("this." + name + ".AutoSize = true"))
						foreach (Match size in Regex.Matches(text, @"this\." + name + @"\.Size = new System\.Drawing\.Size\((\d+), (\d+)\)"))
							if (int.Parse(size.Groups[2].Value) < Standard)
								faults.Add(Path.GetFileName(file) + ": " + name + " is " + size.Groups[2].Value + " high.");
				}
			}
			Assert.AreEqual(0, faults.Count, string.Join(Environment.NewLine, faults));
		}

		[TestMethod, TestCategory("ui"), TestCategory("interface")]
		[Description("At 100, 150 and 200 % in both themes no one-line push button, drop-down list, text box or number box on a v4 page is shorter than the standard height, and one that is not stretched is exactly it")]
		public void One_line_controls_stand_the_standard_height()
		{
			var faults = new List<string>();
			foreach (var zoom in new[] { 1f, 1.5f, 2f })
				ButtonIconTest.OnEverySurface(ButtonIconTest.Surfaces, (form, when) =>
				{
					foreach (var control in ButtonIconTest.All(form))
					{
						if (!control.Visible || !IsOneLine(control))
							continue;
						var standard = (int)Math.Round(Standard * control.Font.Height / 15.96);
						var stretched = control.Dock == DockStyle.Fill || control.Dock == DockStyle.Left || control.Dock == DockStyle.Right
							|| (control.Anchor & (AnchorStyles.Top | AnchorStyles.Bottom)) == (AnchorStyles.Top | AnchorStyles.Bottom);
						if (control.Height < standard || (!stretched && control.Height != standard))
							faults.Add(when + " " + ButtonIconTest.Path(control) + " is " + control.Height + " high, not " + standard + ".");
					}
				}, "", false, zoom);
			Assert.AreEqual(0, faults.Count, faults.Count + " control(s) are off:" + Environment.NewLine + string.Join(Environment.NewLine, faults.Take(40)));
		}

		static bool IsOneLine(Control control)
		{
			if (control is TextBox box)
				return !box.Multiline && !(box.Parent is UpDownBase);
			if (control is NumericUpDown)
				return true;
			if (control is ComboBox combo)
				return combo.DropDownStyle != ComboBoxStyle.Simple;
			if (control is Button button)
				return button.Image == null && button.Text.Length > 0 && button.Text.IndexOf((char)10) < 0 && button.TextImageRelation == TextImageRelation.Overlay;
			return false;
		}
	}
}
