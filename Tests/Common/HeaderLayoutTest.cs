// @under-test: App.v4/Forms/BaseFormWithHeader.cs, App.v4/Forms/BaseFormWithHeader.Designer.cs
// @area: ui   @layer: unit
using JocysCom.ClassLibrary.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using x360ce.App.Controls;

namespace x360ce.Tests
{
	/// <summary>
	/// The header at the top of a window is one table row of three columns: the help icon, the text and the program's
	/// icon, each centred vertically, with the text wrapping in the middle column and the header as tall as the text needs.
	/// </summary>
	[TestClass]
	public class HeaderLayoutTest
	{
		public TestContext TestContext { get; set; }

		[TestMethod, TestCategory("ui")]
		[Description("The header's page icon is the size of the Issues list's icons, and the shield on a button there is the size of other small icons")]
		public void The_header_icon_is_the_size_of_the_issue_lists_icons()
		{
			Ui.OnUiThread(() =>
			{
				using (var window = new BaseFormWithHeader { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
				{
					window.Show();
					Application.DoEvents();
					var row = JocysCom.ClassLibrary.Controls.IssuesControl.IssuesUserControl.SeverityImage(JocysCom.ClassLibrary.Controls.IssuesControl.IssueSeverity.Low);
					// The box is given in pixels at 100%, which the main window scales as it is built; the pictures are scaled already.
					Assert.AreEqual((int)Math.Round(row.Width / ControlsHelper.DpiScale), window.HelpPictureBox.Width, "The header icon's box is not the size of the Issues list's icons.");
					Assert.AreEqual(row.Size, window.HelpPictureBox.Image.Size, "The header icon is not the size of the Issues list's icons.");
					var shield = JocysCom.ClassLibrary.Controls.IssuesControl.IssuesUserControl.ShieldBounds(new Rectangle(0, 0, 300, 60), 48);
					Assert.AreEqual(SystemInformation.SmallIconSize.Width, shield.Width, "The shield is not the size of other small icons.");
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("The header is three cells in one row, the icons and the text centred on one line, in order and clear of each other, with all the text shown, for one to three lines, with and without each icon, in both themes, at the screen's scale")]
		public void The_header_is_three_centred_cells_in_one_row()
		{
			var faults = new List<string>();
			var report = new List<string>();
			ButtonIconTest.OnEverySurface(new Func<Control>[] { () => new BaseFormWithHeader { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false } }, (form, when) =>
			{
				var window = (BaseFormWithHeader)form;
				var table = window.TopPanel;
				var left = window.HelpPictureBox;
				var text = window.HelpTextTableLayoutPanel;
				var right = window.HeaderPictureBox;
				var body = window.HelpBodyLabel;
				var sentence = "A tip that goes on for a while, so that it needs more than one line of the header. ";
				var oneLine = "One line of the tip.";
				var twoLines = string.Concat(Enumerable.Repeat(sentence, 6));
				while (body.GetPreferredSize(new Size(body.Width, 0)).Height < 2 * body.Font.Height && twoLines.Length < 4000)
					twoLines += sentence;
				var cases = new[]
				{
					new { Name = "1 line", Body = "" },
					new { Name = "2 lines", Body = oneLine },
					new { Name = "3 lines", Body = twoLines },
				};
				foreach (var icons in new[] { new[] { true, true }, new[] { true, false }, new[] { false, true }, new[] { false, false } })
					foreach (var item in cases)
					{
						left.Visible = icons[0];
						right.Visible = icons[1];
						window.SetHeaderBody(MessageBoxIcon.None, item.Body);
						table.PerformLayout();
						Application.DoEvents();
						var label = string.Format("{0}, {1}, help icon {2}, program icon {3}", when, item.Name, icons[0], icons[1]);
						var line = string.Format("{0}: header {1}, help icon {2}, text {3}, program icon {4}", label, table.Size, left.Bounds, text.Bounds, right.Bounds);
						report.Add(line);
						var cells = new Control[] { left, text, right };
						if (cells.Any(x => x.Parent != table || table.GetRow(x) != 0) || table.GetColumn(left) != 0 || table.GetColumn(text) != 1 || table.GetColumn(right) != 2 || table.RowCount != 1 || table.ColumnCount != 3)
							faults.Add(label + ": the three are not in three columns of one row.");
						var shown = cells.Where(x => x.Visible).ToList();
						var middle = text.Top + text.Height / 2.0;
						foreach (var icon in shown.Where(x => x != text))
							if (Math.Abs(icon.Top + icon.Height / 2.0 - middle) > 1)
								faults.Add(line + ": the icon " + icon.Name + " is centred at " + (icon.Top + icon.Height / 2.0) + ", the text at " + middle + ".");
						if (left.Visible && left.Right > text.Left || right.Visible && text.Right > right.Left || left.Visible && right.Visible && left.Right > right.Left)
							faults.Add(line + ": they are not in order, left to right.");
						for (var i = 0; i < shown.Count; i++)
							for (var j = i + 1; j < shown.Count; j++)
								if (shown[i].Bounds.IntersectsWith(shown[j].Bounds))
									faults.Add(line + ": " + shown[i].Name + " overlaps " + shown[j].Name + ".");
						foreach (var label2 in new[] { window.HelpSubjectLabel, body })
						{
							var needed = label2.GetPreferredSize(new Size(label2.Width, 0)).Height;
							if (label2.Height < needed || label2.Bottom > text.Height || label2.Right > text.Width || text.Bottom > table.Height - table.Padding.Bottom || text.Top < table.Padding.Top)
								faults.Add(line + ": " + label2.Name + " " + label2.Bounds + " is cut: it needs " + needed + " and its table is " + text.Size + ".");
						}
						if (item.Name == "3 lines" && body.Height < 2 * body.Font.Height)
							faults.Add(line + ": the tip did not wrap onto a second line.");
						if (item.Body.Length == 0 && !shown.Contains(text))
							faults.Add(line + ": the text is not shown.");
					}
				left.Visible = right.Visible = true;
			});
			foreach (var line in report)
				TestContext.WriteLine(line);
			TestContext.WriteLine("Screen scale: " + ControlsHelper.DpiScale);
			Assert.IsTrue(report.Count >= 24, "Only " + report.Count + " headers were looked at.");
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults.Distinct()));
		}
	}
}
