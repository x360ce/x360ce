using JocysCom.ClassLibrary.Controls.UiTree;
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace x360ce.App.Controls
{
	public partial class BaseFormWithHeader : Form
	{
		public BaseFormWithHeader()
		{
			InitializeComponent();
			// The Issues list's own information picture, so the header and the list show one icon at one size in each theme.
			HelpPictureBox.Image = (System.Drawing.Image)JocysCom.ClassLibrary.Controls.Themes.ThemeResourceManager.Library
				.GetObject("MessageBoxIcon_Information_64x64");
			if (IsDesignMode)
				return;
			SetHeaderBody(MessageBoxIcon.None);
			// What the header goes back to before anything has set a subject of its own.
			restingSubject = HelpSubjectLabel.Text;
			InitLoadingCircle();
			// The header body's colour is the theme's, so it is taken again in a new one.
			EventHandler themeChanged = (s, e) => ColorHeaderBody();
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged += themeChanged;
			Disposed += (s, e) => JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged -= themeChanged;
			EventHandler languageChanged = (s, e) =>
			{
				if (headerShowsDefaultBody)
					HelpBodyLabel.Text = DefaultBody;
			};
			UiLanguage.Changed += languageChanged;
			Disposed += (s, e) => UiLanguage.Changed -= languageChanged;
		}

		internal bool IsDesignMode => JocysCom.ClassLibrary.Controls.ControlsHelper.IsDesignMode(this);

		protected override void OnLoad(EventArgs e)
		{
			// Images are drawn at the size they were made, so they are enlarged to the screen's scale
			// before the window is first shown.
			if (!IsDesignMode)
				JocysCom.ClassLibrary.Controls.ControlsHelper.ScaleImages(this);
			base.OnLoad(e);
		}

		/// <summary>
		/// Keeps the header as tall as its subject and two lines of its text, so that what it says, in any language, moves
		/// nothing below it until it needs a third line, when the header grows to show it whole. Worked out from the labels'
		/// fonts as the window lays out, so a font, theme or scale change made in any order is in it.
		/// </summary>
		protected override void OnLayout(LayoutEventArgs levent)
		{
			if (!IsDesignMode && HelpBodyLabel != null)
			{
				if (!Equals(HelpSubjectLabel.Font, roomSubjectFont) || !Equals(HelpBodyLabel.Font, roomBodyFont))
				{
					roomSubjectFont = HelpSubjectLabel.Font;
					roomBodyFont = HelpBodyLabel.Font;
					roomText = PreferredHeight(HelpSubjectLabel, "A") + PreferredHeight(HelpBodyLabel, "A" + Environment.NewLine + "A");
				}
				var room = TopPanel.Padding.Vertical + HelpTextTableLayoutPanel.Margin.Vertical + HelpTextTableLayoutPanel.Padding.Vertical
					+ HelpSubjectLabel.Margin.Vertical + HelpBodyLabel.Margin.Vertical + roomText;
				if (TopPanel.MinimumSize.Height != room)
					TopPanel.MinimumSize = new Size(0, room);
			}
			base.OnLayout(levent);
		}

		/// <summary>The fonts <see cref="roomText"/> was measured in.</summary>
		Font roomSubjectFont, roomBodyFont;

		/// <summary>The height of a one-line subject and a two-line text, as their labels size themselves.</summary>
		int roomText;

		/// <summary>The height a label sizes itself to for a text, as Windows Forms measures it: its lines, its padding and its edge.</summary>
		static int PreferredHeight(Label label, string text)
		{
			using (var probe = new Label
			{
				AutoSize = true, Font = label.Font, Padding = label.Padding, BorderStyle = label.BorderStyle, FlatStyle = label.FlatStyle,
				UseCompatibleTextRendering = label.UseCompatibleTextRendering, Text = text,
			})
				return probe.GetPreferredSize(Size.Empty).Height;
		}

		/// <summary>
		/// While the window's edge is dragged nothing on it is laid out, as Windows moves each child window on its own, which
		/// takes longer than the mouse takes between two steps. <see cref="OnResizeEnd"/> lays it out once at the size it was left.
		/// </summary>
		protected override void OnResizeBegin(EventArgs e)
		{
			SuspendLayout();
			base.OnResizeBegin(e);
		}

		/// <summary>Lays the window out at the size the drag left it. A drag that only moved the window lays nothing out.</summary>
		protected override void OnResizeEnd(EventArgs e)
		{
			base.OnResizeEnd(e);
			ResumeLayout();
		}

		#region WebService loading circle

		private void InitLoadingCircle()
		{
			BusyLoadingCircle.Visible = false;
		}

		private readonly object TasksLock = new object();
		private readonly BindingList<TaskName> Tasks = new BindingList<TaskName>();

		/// <summary>Activate busy spinner.</summary>
		public void AddTask(TaskName name)
		{
			lock (TasksLock)
				Tasks.Add(name);
			UpdateIcon();
		}

		/// <summary>Deactivate busy spinner if all tasks are gone.</summary>
		public void RemoveTask(TaskName name)
		{
			lock (TasksLock)
			{
				if (Tasks.Contains(name))
					Tasks.Remove(name);
			}
			UpdateIcon();
		}

		protected override void OnVisibleChanged(EventArgs e)
		{
			base.OnVisibleChanged(e);
			if (!IsDesignMode && BusyLoadingCircle != null && !IsDisposed)
				UpdateIcon();
		}

		protected override void OnResize(EventArgs e)
		{
			base.OnResize(e);
			if (!IsDesignMode && BusyLoadingCircle != null && !IsDisposed)
				UpdateIcon();
		}

		/// <summary>Shows the spinner while any task runs and the window is visible and not minimized.</summary>
		/// <remarks>
		/// From another thread it is posted, never waited for, and outside the lock, so no thread holds the lock while it
		/// waits for the interface thread, which may itself be waiting for the lock.
		/// </remarks>
		private void UpdateIcon()
		{
			// Update interface from the interface thread. Asked of the thread: the form's own InvokeRequired is false
			// while it has no handle.
			if (JocysCom.ClassLibrary.Controls.ControlsHelper.InvokeRequired)
			{
				JocysCom.ClassLibrary.Controls.ControlsHelper.BeginInvoke(UpdateIcon);
				return;
			}
			if (IsDisposed)
				return;
			bool value;
			lock (TasksLock)
				value = Tasks.Count > 0;
			value = value && Visible && WindowState != FormWindowState.Minimized;
			if (value && !BusyLoadingCircle.Active)
			{
				// In pixels, so enlarged with the screen like the box the circle is drawn in.
				BusyLoadingCircle.Color = Color.SteelBlue;
				BusyLoadingCircle.InnerCircleRadius = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Pixels(12);
				BusyLoadingCircle.NumberSpoke = 100;
				BusyLoadingCircle.OuterCircleRadius = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Pixels(18);
				BusyLoadingCircle.RotationSpeed = 10;
				BusyLoadingCircle.SpokeThickness = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Pixels(3);
				BusyLoadingCircle.Active = value;
				BusyLoadingCircle.Visible = value;
			}
			else if (!value && BusyLoadingCircle.Active)
			{
				BusyLoadingCircle.Active = false;
				BusyLoadingCircle.Visible = false;
			}
		}

		#endregion

		#region Help Header

		/// <summary>What the header says when there is nothing else to say, in the language chosen.</summary>
		/// <remarks>
		/// Two lines at most in every language in the narrowest header, Load Presets', so no header grows for it and moves what
		/// is below as the help of a control comes and goes.
		/// </remarks>
		static string DefaultBody
		{
			get { return UiLanguage.T("BaseFormWithHeader.UsefulTip", "Tip: Minimize x360ce while you play. It then stops updating its window and uses less CPU and GPU."); }
		}

		/// <summary>What the header says when the mouse is over nothing in particular.</summary>
		private string restingSubject;

		public void SetHeaderSubject(string text)
		{
			restingSubject = text;
			if (HelpSubjectLabel.Text != text)
				HelpSubjectLabel.Text = text;
		}

		/// <summary>Reports what the mouse is over, without disturbing what it will go back to.</summary>
		/// <remarks>
		/// Separate from SetHeaderInfo, which stamps the time onto what it is given because it
		/// carries status messages. A description of a control is not an event, and dating it
		/// says the control was just now what it has always been.
		/// </remarks>
		public void ShowHelp(string name, string purpose)
		{
			if (!string.IsNullOrEmpty(name) && HelpSubjectLabel.Text != name)
				HelpSubjectLabel.Text = name;
			SetHeaderBody(MessageBoxIcon.None, purpose);
		}

		/// <summary>Puts the header back to what it said before the mouse arrived.</summary>
		public void ClearHelp()
		{
			if (HelpSubjectLabel.Text != restingSubject)
				HelpSubjectLabel.Text = restingSubject ?? "";
			SetHeaderBody(MessageBoxIcon.None);
		}

		public void SetHeaderError(string body, params object[] args)
		{
			// Apply format.
			if (body == null)
				body = DefaultBody;
			else if (args.Length > 0)
				body = string.Format(body, args);
			// Set info with time.
			SetHeaderBody(MessageBoxIcon.Error, $"{DateTime.Now: yyyy-MM-dd HH:mm:ss}: {body}");
		}

		public void SetHeaderInfo(string body, params object[] args)
		{
			// Apply format.
			if (body == null)
				body = DefaultBody;
			else if (args.Length > 0)
				body = string.Format(body, args);
			// Set info with time.
			SetHeaderBody(MessageBoxIcon.Information, $"{DateTime.Now: yyyy-MM-dd HH:mm:ss}: {body}");
		}

		public void SetHeaderBody(MessageBoxIcon icon, string body = null, params object[] args)
		{
			headerShowsDefaultBody = body == null;
			if (body == null)
				body = DefaultBody;
			else if (args.Length > 0)
				body = string.Format(body, args);
			HelpBodyLabel.Text = body;
			headerIcon = icon;
			ColorHeaderBody();
		}

		/// <summary>What the header body says: an error, information, or neither.</summary>
		MessageBoxIcon headerIcon;
		bool headerShowsDefaultBody;

		/// <summary>The header body in the theme's warning colour for an error, its information colour for information, and the text colour otherwise.</summary>
		void ColorHeaderBody()
		{
			if (headerIcon == MessageBoxIcon.Error)
				HelpBodyLabel.ForeColor = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.GetColor("ForegroundWarning");
			else if (headerIcon == MessageBoxIcon.Information)
				HelpBodyLabel.ForeColor = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.GetColor("ForegroundInformation");
			else
				HelpBodyLabel.ForeColor = SystemColors.ControlText;
		}

		#endregion
	}
}
