// @under-test: App.v4/Issues/DriverNotAnsweringIssue.cs
// @area: devices   @layer: unit
using JocysCom.ClassLibrary.Controls.IssuesControl;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using x360ce.App;
using x360ce.App.Issues;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>The Issues tab names a device whose driver does not answer, and says nothing about one that does.</summary>
	[TestClass]
	public class DriverNotAnsweringIssueTest
	{
		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A device with a driver that does not answer is named on the Issues tab with what to do, until its driver answers")]
		public void The_Issues_tab_names_a_device_whose_driver_does_not_answer()
		{
			var name = "Stuck wheel " + Guid.NewGuid().ToString("N");
			var other = "Working wheel " + Guid.NewGuid().ToString("N");
			var stuck = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = name };
			var working = new UserDevice { InstanceGuid = Guid.NewGuid(), ProductName = other };
			var issue = new DriverNotAnsweringIssue();
			try
			{
				SettingsManager.UserDevices.Items.Add(stuck);
				SettingsManager.UserDevices.Items.Add(working);
				issue.Check();
				Assert.IsNull(issue.LastException, "The check failed: " + issue.LastException);
				Assert.IsFalse((issue.Description ?? "").Contains(name), "A device whose driver answers is named.");
				stuck.HoldStuck = true;
				issue.Check();
				Assert.IsNull(issue.LastException, "The check failed: " + issue.LastException);
				Assert.AreEqual(IssueSeverity.Moderate, issue.Severity);
				var lines = issue.Description.Split(new[] { Environment.NewLine }, StringSplitOptions.None).Where(x => x.Contains(name)).ToArray();
				Assert.AreEqual(1, lines.Length, "The device is not named once: " + issue.Description);
				StringAssert.Contains(lines[0], "plug it in again");
				StringAssert.Contains(lines[0], "close the program");
				Assert.IsFalse(issue.Description.Contains(other), "A device whose driver answers is named beside the one that does not.");
				Assert.AreEqual("", issue.FixName, "The issue offers a fix, and there is none.");
				stuck.HoldStuck = false;
				issue.Check();
				Assert.AreEqual(IssueSeverity.None, issue.Severity, "A device whose driver answered is still named.");
			}
			finally
			{
				SettingsManager.UserDevices.Items.Remove(stuck);
				SettingsManager.UserDevices.Items.Remove(working);
			}
		}
	}
}
