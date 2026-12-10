#nullable disable

using JocysCom.ClassLibrary.ComponentModel;
using JocysCom.ClassLibrary.Controls.Themes;
using JocysCom.ClassLibrary.Controls.UiTree;
using JocysCom.ClassLibrary.Threading;
using System;
using System.Collections;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JocysCom.ClassLibrary.Controls.IssuesControl
{
	public partial class IssuesUserControl : UserControl
	{
		public IssuesUserControl()
		{
			InitializeComponent();
			var icons = ThemeResourceManager.Library;
			IgnoreAllButton.Image = (System.Drawing.Image)icons.GetObject("ignore_32x32");
			IgnoreButton.Image = (System.Drawing.Image)icons.GetObject("ignore_32x32");
			ExceptionInfoButton.Image = (System.Drawing.Image)icons.GetObject("exception_32x32");
			if (IsDesignMode)
				return;
			// Set tool strip to the same font.
			Controls.OfType<ToolStrip>().ToList().ForEach(x => x.Font = this.Font);
			NoIssuesPanel.Visible = false;
			LinePanel.Visible = false;
			ExceptionInfoButton.Visible = false;
			// "All OK" is in the theme's success colour, taken again in a new theme.
			NoIssuesLabel.ForeColor = FormsTheme.GetColor("ForegroundSuccess");
			EventHandler themeChanged = (s, e) => NoIssuesLabel.ForeColor = FormsTheme.GetColor("ForegroundSuccess");
			FormsTheme.ThemeChanged += themeChanged;
			Disposed += (s, e) => FormsTheme.ThemeChanged -= themeChanged;
			// List which contains all issues.
			var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
			IssueList = new BindingListInvoked<IssueItem>();
			// It stays pressed to say that issues are being ignored, rather than doing something and
			// springing back, which a bar cannot tell apart on its own.
			IgnoreAllButton.AccessibleRole = AccessibleRole.CheckButton;
			UpdateIgnoreAllButton();
			// List which is bound to the grid and displays issues, which needs user attention.
			Warnings = new BindingListInvoked<IssueItem>();
			Warnings.SynchronizingObject = scheduler;
			// Configure data grid.
			ControlsHelper.ApplyBorderStyle(WarningsDataGridView);
			WarningsDataGridView.CellPainting += WarningsDataGridView_CellPainting;
			WarningsDataGridView.AutoGenerateColumns = false;
			WarningsDataGridView.DataSource = Warnings;
			// Ctrl+C and the menu copy each issue as readable text; the grid's own copy would give "More..." for the link.
			WarningsDataGridView.ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable;
			WarningsDataGridView.KeyDown += WarningsDataGridView_KeyDown;
			WarningsDataGridView.CellMouseDown += WarningsDataGridView_CellMouseDown;
			var copyMenu = new ContextMenuStrip();
			var copyItem = new ToolStripMenuItem(UiLanguage.T("IssuesUserControl.Copy", "&Copy"), null, (s, e) => CopySelectedIssues());
			// What each issue says, and the name of its fix, are made again in the language chosen.
			EventHandler languageChanged = (s, e) =>
			{
				copyItem.Text = UiLanguage.T("IssuesUserControl.Copy", "&Copy");
				foreach (var issue in IssueList.ToArray())
					issue.SetTexts();
				WarningsDataGridView.Invalidate();
				TasksTimer.DoActionNow();
			};
			UiLanguage.Changed += languageChanged;
			Disposed += (s, e) => UiLanguage.Changed -= languageChanged;
			copyItem.ShortcutKeyDisplayString = "Ctrl+C";
			copyMenu.Items.Add(copyItem);
			WarningsDataGridView.ContextMenuStrip = copyMenu;
			UpdateIgnoreButton();
			// Timer which checks for the issues.
			var ai = new JocysCom.ClassLibrary.Configuration.AssemblyInfo();
			var title = ai.GetTitle(true, true, true, true, false) + " - Issues";
			Text = title;
			TasksTimer = new QueueTimer<object>(0, 0);
			TasksTimer.DoWork += queueTimer_DoWork;
			TasksTimer.Queue.ListChanged += Data_ListChanged;
			// Monitor the tasks queue only while the page is shown.
			VisibleChanged += (sender, e) =>
			{
				QueueMonitorTimer.Enabled = Visible;
				if (Visible)
					QueueMonitorTimer_Tick(this, EventArgs.Empty);
			};
		}

		void UpdateNoIssuesPanel()
		{
			var items = IssueList.Where(x => x.IsEnabled).ToArray();
			var noIssues =
				// List contains enabled issues.
				items.Length > 0 &&
				// There are no unchecked issues or issues with the problem.
				!items.Any(x => !x.Severity.HasValue || x.Severity.Value != IssueSeverity.None);
			// Panel is visible only if all tests are complete and no issues were found.
			ControlsHelper.SetVisible(NoIssuesPanel, noIssues);
			ControlsHelper.SetVisible(LinePanel, noIssues);
		}

		public JocysCom.ClassLibrary.Threading.QueueTimer<object> TasksTimer;

		private void Data_ListChanged(object sender, ListChangedEventArgs e)
		{
			if (e.ListChangedType == ListChangedType.ItemAdded || e.ListChangedType == ListChangedType.ItemDeleted)
			{
				var count = TasksTimer.Queue.Count;
				//ControlsHelper.SetText(f.CloudMessagesLabel, "M: {0}", count);
			}
		}

		/// <summary>
		/// This function will run on different thread than UI. Make sure to use Invoke for interface update.
		/// </summary>
		/// <param name="sender">The source of the event.</param>
		/// <param name="e">The event arguments.</param>
		void queueTimer_DoWork(object sender, QueueTimerEventArgs e)
		{
			if (!_checksEnabled || IsSuspended())
				return;
			CheckAll();
			// UpdateDisplayedList() writes to the Warnings list bound to the grid and to
			// the status controls, therefore run it on the same thread as the interface.
			ControlsHelper.Invoke(() => UpdateDisplayedList());
		}

		private void UpdateDisplayedList()
		{
			var list = IssueList.ToArray();
			foreach (var item in list)
			{
				// If issue is unchecked or no longer a problem then...
				if (Warnings.Contains(item) && (!item.IsEnabled || !item.Severity.HasValue || item.Severity == IssueSeverity.None))
					// Remove from warnings list.
					Warnings.Remove(item);
				// If issue not found and problem found then...
				else if (!Warnings.Contains(item) && item.IsEnabled && item.Severity.HasValue && item.Severity.Value != IssueSeverity.None)
					// Add to warnings list.
					Warnings.Add(item);
			}
			// Get issues in progress.
			list = list.Where(x => x.Status != IssueStatus.Idle).ToArray();
			var sb = new StringBuilder();
			foreach (var item in list)
			{
				if (sb.Length > 0)
					sb.Append(", ");
				sb.AppendFormat("{0}/{1} {2}: {3}", IssueList.IndexOf(item), IssueList.Count, item.GetType().Name, item.Status);
			}
			StatusLabel.Text = sb.ToString();
			UpdateIgnoreAllButton();
			UpdateNoIssuesPanel();
		}

		internal bool IsDesignMode { get { return ControlsHelper.IsDesignMode(this); } }

		void CheckAll()
		{
			// Make sure that issues are checked in correct order.
			var issues = IssueList.OrderBy(x => x.OrderId).ToArray();
			foreach (var issue in issues)
			{
				if (IsDisposing)
					return;
				if (issue.IsDue())
					issue.Check();
				if (IsDisposing)
					return;
				// If issue is critical then...
				if (issue.IsEnabled && issue.Severity.HasValue && issue.Severity.Value >= IssueSeverity.Critical)
					// Skip checking other issues.
					break;
			}
			// Assign result to property, because results will be read on a different i.e. main Thread.
			CriticalIssuesCount = IssueList.Count(x => x.IsEnabled && x.Severity.HasValue && x.Severity.Value >= IssueSeverity.Critical);
			ModerateIssuesCount = IssueList.Count(x => x.IsEnabled && x.Severity.HasValue && x.Severity.Value >= IssueSeverity.Moderate);
			var ev = CheckCompleted;
			if (ev != null)
				CheckCompleted(this, new EventArgs());
		}


		public Func<bool> IsSuspended;

		/// <summary>Whether the round of checks runs: <see cref="ChecksButton"/> pressed. Off, no check runs and Next Run says so.</summary>
		/// <remarks>Kept apart from the button because the checks' own thread reads it. The host sets the button from its settings.</remarks>
		public bool ChecksEnabled { get { return _checksEnabled; } }
		volatile bool _checksEnabled = true;

		private void ChecksButton_CheckedChanged(object sender, EventArgs e)
		{
			_checksEnabled = ChecksButton.Checked;
			// Switched on, the checks run at once rather than at the next wake.
			if (_checksEnabled && TasksTimer != null)
				TasksTimer.DoActionNow();
		}

		// List of warnings to show.
		public BindingListInvoked<IssueItem> Warnings;
		object checkTimerLock = new object();

		BindingListInvoked<IssueItem> IssueList;
		object IssueListLock = new object();

		public void AddIssues(params IssueItem[] items)
		{
			for (int i = 0; i < items.Length; i++)
			{
				IssueList.Add(items[i]);
				// Assign run order of the issue.
				items[i].OrderId = i;
				items[i].Checking += Item_Checking;
				items[i].Checked += Item_Checked;
				items[i].Fixing += Item_Fixing;
				items[i].Fixed += Item_Fixed;
			}
		}

		public int? CriticalIssuesCount;
		public int? ModerateIssuesCount;

		public event EventHandler CheckCompleted;

		public Exception LastException;

		private void Item_Checking(object sender, EventArgs e)
		{

		}

		private void Item_Checked(object sender, EventArgs e)
		{
			ShowException(((IssueItem)sender).LastException);
		}

		/// <summary>Offers the exception a check or a fix threw, on the interface thread.</summary>
		/// <remarks>Checks and fixes run on the worker; a control changed from there races the window drawing it.</remarks>
		void ShowException(Exception ex)
		{
			if (ex == null)
				return;
			ControlsHelper.BeginInvoke(() =>
			{
				LastException = ex;
				ExceptionInfoButton.Visible = true;
			});
		}

		private void Item_Fixed(object sender, EventArgs e)
		{
			ShowException(((IssueItem)sender).LastException);
			TasksTimer.DoActionNow();
			TasksTimer.SleepTimerStart();
		}
		private void Item_Fixing(object sender, EventArgs e)
		{
			TasksTimer.SleepTimerStop();
		}

		public bool IsDisposing;

		/// <summary>
		/// Clean up any resources being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				IsDisposing = true;
				if (TasksTimer != null)
					TasksTimer.Dispose();
				// Clear list.
				var items = IssueList?.ToArray();
				if (items != null)
				{
					IssueList.Clear();
					// Remove events.
					foreach (var item in items)
					{
						item.Checking -= Item_Checking;
						item.Checked -= Item_Checked;
						item.Fixing -= Item_Fixing;
						item.Fixed -= Item_Fixed;
					}
				}
				if (components != null)
					components.Dispose();
			}
			base.Dispose(disposing);
		}

		/// <summary>The issue a row shows, or null when the list no longer has it.</summary>
		/// <remarks>
		/// The grid paints and measures from the row count it last knew, and by then the list can be
		/// shorter: an issue fixed or ignored while the rows are drawn. The row's own bound item goes
		/// through the binding, which fails for a row past the list's end and ends the program mid-paint,
		/// so the list is asked directly, as <c>ControlsHelper</c> does for every other grid.
		/// </remarks>
		static IssueItem ItemAt(DataGridView grid, int rowIndex)
		{
			if (rowIndex < 0 || rowIndex >= grid.Rows.Count)
				return null;
			var list = grid.DataSource as IList;
			if (list is null)
				return grid.Rows[rowIndex].DataBoundItem as IssueItem;
			return rowIndex < list.Count ? list[rowIndex] as IssueItem : null;
		}

		private void WarningsDataGridView_CellContentClick(object sender, DataGridViewCellEventArgs e)
		{
			if (e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			var column = grid.Columns[e.ColumnIndex];
			var item = ItemAt(grid, e.RowIndex);
			if (item is null)
				return;
			if (column == SolutionColumn)
			{
				Task.Factory.StartNew(new Action(() =>
				{
					item.Fix();
				}));
			}
			if (column == MoreColumn)
			{
				if (item.MoreInfo != null)
					ControlsHelper.OpenUrl(item.MoreInfo.AbsoluteUri);
			}
		}

		private void IgnoreAllButton_Click(object sender, EventArgs e)
		{
			var ignoreAll = IsIgnoreAll();
			var items = IssueList.ToArray();
			foreach (var item in items)
				item.IsEnabled = ignoreAll;
			TasksTimer.DoActionNow();
		}

		private void IgnoreButton_Click(object sender, EventArgs e)
		{
			var viewRows = WarningsDataGridView.SelectedRows.Cast<DataGridViewRow>();
			var items = viewRows.Select(x => (IssueItem)x.DataBoundItem).ToArray();
			foreach (var item in items)
				item.IsEnabled = false;
			TasksTimer.DoActionNow();
		}

		/// <summary>Side of the shield: that of other small icons at the screen's scale.</summary>
		static int ShieldSize => SystemInformation.SmallIconSize.Width;

		/// <summary>Space between the shield and the label it belongs to.</summary>
		const int ShieldGap = 3;

		/// <summary>Where the shield goes on a button: the shield and its label stand side by side, centred together.</summary>
		/// <remarks>
		/// Worked out from where the label actually lands, not from the edge of the cell: the label is drawn
		/// <see cref="ShieldTextShift"/> to the right of the middle, so the shield is always immediately beside it
		/// and never under it, whatever the label's length or the column's width.
		///
		/// Empty when the label leaves no room. Losing the warning in a column too narrow to hold it is
		/// better than drawing it over the word it is warning about.
		/// </remarks>
		/// <param name="cell">The cell being drawn.</param>
		/// <param name="textWidth">Width of the label, as it will be drawn.</param>
		public static System.Drawing.Rectangle ShieldBounds(System.Drawing.Rectangle cell, int textWidth)
		{
			var left = cell.Left + (cell.Width - textWidth - ShieldSize - ShieldGap) / 2;
			if (left < cell.Left + ShieldGap)
				return System.Drawing.Rectangle.Empty;
			return new System.Drawing.Rectangle(
				left,
				cell.Top + (cell.Height - ShieldSize) / 2,
				ShieldSize, ShieldSize);
		}

		/// <summary>How far to the right of the middle the label of a button with a shield is drawn, so the shield and the label are centred together.</summary>
		public static int ShieldTextShift(System.Drawing.Rectangle cell, int textWidth)
		{
			var shield = ShieldBounds(cell, textWidth);
			return shield.IsEmpty ? 0 : shield.Left + ShieldSize + ShieldGap - (cell.Left + (cell.Width - textWidth) / 2);
		}

		/// <summary>Puts the Windows shield on a fix that will ask for Administrator.</summary>
		/// <remarks>
		/// Drawn rather than described, because this is the one mark Windows uses everywhere for the
		/// same thing, and a person reads it without being taught. Without it the prompt arrives after
		/// the press, which reads as something having gone wrong rather than as the expected question.
		/// The theme's button is painted first, so the shield lies on it and not under it.
		/// </remarks>
		private void WarningsDataGridView_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			if (grid.Columns[e.ColumnIndex] != SolutionColumn)
				return;
			var item = ItemAt(grid, e.RowIndex);
			if (item is null || !item.FixNeedsAdmin || item.Severity == IssueSeverity.None)
				return;
			var text = e.FormattedValue as string ?? string.Empty;
			var width = TextRenderer.MeasureText(text, e.CellStyle.Font).Width;
			var bounds = ShieldBounds(e.CellBounds, width);
			if (bounds.IsEmpty)
				return;
			FormsTheme.PaintButtonCell(grid, e, ShieldTextShift(e.CellBounds, width));
			e.Graphics.DrawIcon(System.Drawing.SystemIcons.Shield, bounds);
		}

		/// <summary>The icon of the theme in use for a severity, at the screen's size; null for none.</summary>
		/// <remarks>The library hands out the same image every time it is asked, and a cell asks on every paint.</remarks>
		public static System.Drawing.Image SeverityImage(IssueSeverity? severity)
		{
			var name = SeverityName(severity);
			return name == null ? null : (System.Drawing.Image)ThemeResourceManager.Library.GetObject("MessageBoxIcon_" + name + "_64x64");
		}

		/// <summary>The word for a severity, as its icon shows it; null for none.</summary>
		static string SeverityName(IssueSeverity? severity)
		{
			switch (severity)
			{
				case IssueSeverity.Low:
					return "Information";
				case IssueSeverity.Important:
				case IssueSeverity.Moderate:
					return "Warning";
				case IssueSeverity.Critical:
					return "Error";
				default:
					return null;
			}
		}

		/// <summary>The issues as text to paste into a message or a bug report: each one's severity, name, description, fix and link.</summary>
		public static string IssuesToText(System.Collections.Generic.IEnumerable<IssueItem> items)
		{
			var sb = new StringBuilder();
			foreach (var item in items)
			{
				if (sb.Length > 0)
					sb.AppendLine();
				sb.AppendFormat("{0}: {1}", SeverityName(item.Severity) ?? "None", item.Name).AppendLine();
				if (!string.IsNullOrEmpty(item.Description))
					sb.AppendLine(item.Description);
				if (!string.IsNullOrEmpty(item.FixName))
					sb.AppendLine("Solution: " + item.FixName);
				if (item.MoreInfo != null)
					sb.AppendLine("More: " + item.MoreInfo.AbsoluteUri);
			}
			return sb.ToString();
		}

		/// <summary>Copies the selected issues, in the order the list shows them.</summary>
		void CopySelectedIssues()
		{
			var items = WarningsDataGridView.SelectedRows.Cast<DataGridViewRow>()
				.OrderBy(x => x.Index)
				.Select(x => ItemAt(WarningsDataGridView, x.Index))
				.Where(x => x != null)
				.ToArray();
			if (items.Length > 0)
				ControlsHelper.CopyToClipboardOrWarn(IssuesToText(items));
		}

		private void WarningsDataGridView_KeyDown(object sender, KeyEventArgs e)
		{
			if (e.Control && e.KeyCode == Keys.C)
			{
				CopySelectedIssues();
				e.Handled = true;
			}
		}

		/// <summary>Selects the row a right click lands on, so the menu's Copy takes that issue.</summary>
		private void WarningsDataGridView_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
		{
			if (e.Button != MouseButtons.Right || e.RowIndex < 0)
				return;
			var row = WarningsDataGridView.Rows[e.RowIndex];
			if (!row.Selected)
			{
				WarningsDataGridView.ClearSelection();
				row.Selected = true;
			}
		}

		private void WarningsDataGridView_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
		{
			if (e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			var column = grid.Columns[e.ColumnIndex];
			var item = ItemAt(grid, e.RowIndex);
			if (item is null)
				return;
			if (column == SeverityColumn)
			{
				e.Value = SeverityImage(item.Severity);
			}
			else if (column == SolutionColumn)
			{
				e.Value = item.Status == IssueStatus.Fixing ? UiLanguage.T("IssuesUserControl.PleaseWait", "Please Wait...") : item.FixName;
			}
			else if (column == MoreColumn)
			{
				e.Value = item.MoreInfo is null ? "" : UiLanguage.T("IssuesUserControl.More", "More...");
			}
		}

		#region Queue Monitor

		private void QueueMonitorTimer_Tick(object sender, EventArgs e)
		{
			// Nobody reads these while the page is not shown, and each new text lays out the tool bar and the page.
			if (!Visible)
				return;
			var nextRunTime = TasksTimer.NextRunTime;
			TimeSpan remains = new TimeSpan();
			if (nextRunTime.Ticks > 0)
				remains = nextRunTime.Subtract(DateTime.Now);
			var nextRun = _checksEnabled
				? string.Format(UiLanguage.T("IssuesUserControl.NextRunIn", "Next Run: {0:00}:{1:00}"), remains.Minutes, remains.Seconds + (remains.Milliseconds / 1000m))
				: UiLanguage.T("IssuesUserControl.NextRunOff", "Next Run: off");
			ControlsHelper.SetText(NextRunLabel, nextRun);
			var state = TasksTimer.IsRunning ? "↑" : " ";
			ControlsHelper.SetText(RunStateLabel, state);
		}

		#endregion

		private void ExceptionInfoButton_Click(object sender, EventArgs e)
		{
			var message = JocysCom.ClassLibrary.Runtime.LogHelper.ExceptionToText(LastException);
			MessageBox.Show(message, LastException.Message, MessageBoxButtons.OK, MessageBoxIcon.Error);
		}

		private void WarningsDataGridView_SelectionChanged(object sender, EventArgs e)
		{
			UpdateIgnoreButton();
		}

		void UpdateIgnoreButton()
		{
			var enabled = WarningsDataGridView.SelectedRows.Count > 0;
			ControlsHelper.SetEnabled(IgnoreButton, enabled);
		}

		bool IsIgnoreAll()
		{
			// If no enabled issues found.
			var ignoreAllChecked = IssueList.Count > 0 && !IssueList.Any(x => x.IsEnabled);
			return ignoreAllChecked;
		}

		void UpdateIgnoreAllButton()
		{
			// If no enabled issues found.
			ControlsHelper.SetChecked(IgnoreAllButton, IsIgnoreAll());
		}

	}
}
