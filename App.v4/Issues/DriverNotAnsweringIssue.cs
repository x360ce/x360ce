using JocysCom.ClassLibrary.Controls.IssuesControl;
using System;
using System.Collections.Generic;
using x360ce.Engine;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.App.Issues
{
	/// <summary>A device whose driver does not answer when the program asks it to take or give up its hold.</summary>
	/// <remarks>
	/// The program asks a device's driver on a thread of its own, so a driver that never answers stops its own device and
	/// nothing else: the other controllers keep working. The device is named here from the moment it has not answered for
	/// two seconds until its driver answers. Nothing in the program can wake the driver, so the person is told what can:
	/// plugging the device in again, or closing the program that holds it.
	/// </remarks>
	public class DriverNotAnsweringIssue : IssueItem
	{
		/// <inheritdoc/>
		public override void SetTexts()
		{
			Name = UiLanguage.T("DriverNotAnsweringIssue.DriverNotAnswering", "Driver Not Answering");
			FixName = "";
		}

		public override void CheckTask()
		{
			var lines = new List<string>();
			foreach (var ud in SettingsManager.UserDevices.ItemsToArraySynchronized())
			{
				if (!ud.HoldStuck)
					continue;
				var name = string.IsNullOrEmpty(ud.ProductName) ? ud.InstanceName : ud.ProductName;
				lines.Add(string.Format(
					UiLanguage.T("DriverNotAnsweringIssue.TheDriverOfIsNotAnswering", "The driver of {0} is not answering, so the program leaves it alone and the other controllers keep working. Unplug {0} and plug it in again, or close the program that uses it."),
					name));
			}
			if (lines.Count == 0)
			{
				SetSeverity(IssueSeverity.None);
				return;
			}
			SetSeverity(IssueSeverity.Moderate, 0, string.Join(Environment.NewLine, lines.ToArray()));
		}
	}
}
