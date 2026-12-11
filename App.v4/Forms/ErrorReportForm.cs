using JocysCom.ClassLibrary.Controls.Themes;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace x360ce.App.Forms
{
	/// <summary>
	/// Dialog wrapper around the shared error report control.
	/// </summary>
	public partial class ErrorReportForm : Form
	{
		public ErrorReportForm()
		{
			InitializeComponent();
			ErrorReportPanel.SupportEmail = "support@x360ce.com";
		}

		/// <summary>Fits the window inside the one that opened it, and puts it over that window's middle.</summary>
		/// <remarks>Done once the window has been scaled to the screen, so that both sizes are in screen pixels.</remarks>
		protected override void OnLoad(EventArgs e)
		{
			base.OnLoad(e);
			var owner = Owner;
			// A minimised window has no size to fit.
			if (owner == null || owner.WindowState == FormWindowState.Minimized)
				return;
			var margin = FormsTheme.Pixels(32);
			Size = new Size(owner.Width - margin, Math.Min(Height, owner.Height - margin));
			CenterToParent();
		}
	}
}
