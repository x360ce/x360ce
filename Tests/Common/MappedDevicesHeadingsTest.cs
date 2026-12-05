// @under-test: App.v4/Controls/PadControl.cs, App.v4/Controls/PadControl.Designer.cs
// @area: mapping   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;

namespace x360ce.Tests
{
	/// <summary>
	/// The list of devices on a controller tab heads its icon columns as the Devices page does, short or blank, while a
	/// screen reader still hears each column's full name, and the details below it name the AHK column's pair, before
	/// Instance ID, while AutoHotkey scripts are allowed.
	/// </summary>
	[TestClass]
	public class MappedDevicesHeadingsTest
	{
		[TestMethod, TestCategory("mapping"), TestCategory("accessibility")]
		[Description("The icon columns show On and no heading, and still give a screen reader Online and Connection")]
		public void Icon_columns_are_short_but_still_named()
		{
			Ui.OnUiThread(() =>
			{
				using (var pad = new PadControl(MapTo.Controller1))
				{
					var grid = pad.MappedDevicesDataGridView;
					var online = grid.Columns[nameof(PadControl.IsOnlineColumn)];
					var connection = grid.Columns[nameof(PadControl.ConnectionClassColumn)];
					Assert.AreEqual("On", online.HeaderText);
					Assert.AreEqual("", connection.HeaderText);
					Assert.AreEqual("Online", online.HeaderCell.AccessibilityObject.Name, "A screen reader does not hear the Online column's name.");
					Assert.AreEqual("Connection", connection.HeaderCell.AccessibilityObject.Name, "A screen reader does not hear the Connection column's name.");
					Assert.AreEqual("Connection", connection.ToolTipText, "The blank heading does not name its column on hover.");
					var copy = (DataGridViewColumnHeaderCell)connection.HeaderCell.Clone();
					Assert.AreEqual("Connection", copy.AccessibilityObject.Name, "A copy of the heading lost the column's name.");
				}
			});
		}

		[TestMethod, TestCategory("mapping"), TestCategory("accessibility")]
		[Description("The list's On column is the device's Enabled box, and still gives a screen reader its full name")]
		public void The_on_column_is_the_enabled_box()
		{
			Ui.OnUiThread(() =>
			{
				using (var pad = new PadControl(MapTo.Controller1))
				{
					var enabled = pad.MappedDevicesDataGridView.Columns["IsEnabledColumn"];
					Assert.IsInstanceOfType(enabled, typeof(DataGridViewCheckBoxColumn));
					Assert.AreEqual("On", enabled.HeaderText);
					Assert.AreEqual("Enabled", enabled.HeaderCell.AccessibilityObject.Name, "A screen reader does not hear the Enabled column's name.");
					Assert.AreEqual("Enabled", enabled.ToolTipText, "The short heading does not name its column on hover.");
				}
			});
		}

		[TestMethod, TestCategory("mapping")]
		[Description("The AHK column sits before Instance ID and stays out of the list; the details name its pair while AutoHotkey scripts are allowed")]
		public void AHK_name_shows_in_the_details_while_scripts_are_allowed()
		{
			Ui.OnUiThread(() =>
			{
				var allowed = SettingsManager.Options.AllowAutoHotkeyScripts;
				try
				{
					SettingsManager.Options.AllowAutoHotkeyScripts = false;
					using (var pad = new PadControl(MapTo.Controller1))
					{
						var grid = pad.MappedDevicesDataGridView;
						var ahk = grid.Columns[nameof(PadControl.ScriptNameColumn)];
						Assert.AreEqual("AHK", ahk.HeaderText);
						Assert.AreEqual(grid.Columns[nameof(PadControl.InstanceIdColumn)].DisplayIndex - 1, ahk.DisplayIndex, "The AHK column is not just before Instance ID.");
						var details = pad.DeviceDetailsDataGridView.Rows.Cast<DataGridViewRow>();
						Assert.IsFalse(ahk.Visible, "The list is too narrow for the AHK column.");
						Assert.IsFalse(details.Any(x => x.Tag == ahk), "The details name the AHK name while scripts are not allowed.");
						SettingsManager.Options.AllowAutoHotkeyScripts = true;
						Assert.IsFalse(ahk.Visible, "Allowing scripts put the AHK column in the narrow list.");
						Assert.IsTrue(details.Any(x => x.Tag == ahk), "Allowing scripts did not add the AHK name to the details.");
						SettingsManager.Options.AllowAutoHotkeyScripts = false;
						Assert.IsFalse(details.Any(x => x.Tag == ahk), "Not allowing scripts did not take the AHK name from the details.");
					}
				}
				finally
				{
					SettingsManager.Options.AllowAutoHotkeyScripts = allowed;
				}
			});
		}
	}
}
