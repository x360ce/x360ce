#nullable disable

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

#if NETFRAMEWORK // .NET Framework
using System.Data.Objects.DataClasses;
#endif

namespace JocysCom.ClassLibrary.Controls
{
	public static partial class ControlsHelper
	{

		#region IsDesignMode

		private static bool? _IsDesignMode;

		public static bool IsDesignMode(Component component)
		{
			if (!_IsDesignMode.HasValue)
				_IsDesignMode = IsDesignMode1(component);
			return _IsDesignMode.Value;
		}

		/// <summary>True when this code is being run by a designer rather than by the application.</summary>
		/// <remarks>
		/// Asked of the process, because none of the other three questions can be answered from inside a
		/// constructor, which is where a guard has to be written.
		///
		/// UsageMode is Designtime only while the designer builds the one type it was asked to open, and
		/// Runtime for every control that type then creates. Site stays null until the designer has
		/// finished adding a component, so it is always null in a constructor. Parent is null there too.
		/// A guard in a nested control's constructor therefore asked all three, was told "running" every
		/// time, and did the work anyway, which is what brings a form down while it is being opened.
		///
		/// Which process is hosting the code has no such gap. The designer for this framework loads into
		/// Visual Studio itself, and the newer out of process designer into its own server. Neither is
		/// ever the application, and the answer cannot change while the process lives, so it is asked once.
		/// </remarks>
		public static bool IsDesignerProcess
		{
			get
			{
				if (!_IsDesignerProcess.HasValue)
				{
					string name;
					try { name = Process.GetCurrentProcess().ProcessName; }
					catch (Exception) { name = string.Empty; }
					_IsDesignerProcess =
						string.Equals(name, "devenv", StringComparison.OrdinalIgnoreCase) ||
						string.Equals(name, "DesignToolsServer", StringComparison.OrdinalIgnoreCase);
				}
				return _IsDesignerProcess.Value;
			}
		}

		private static bool? _IsDesignerProcess;

		private static bool IsDesignMode2(IComponent component, IComponent parent)
		{
			// Check 0. The only one which answers for a control nested inside the designed type.
			if (IsDesignerProcess)
				return true;
			// Check 1.
			if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
				return true;
			if (component is null)
				throw new ArgumentNullException(nameof(component));
			// Check 2 (DesignMode).
			var site = component.Site;
			if (site != null && site.DesignMode)
				return true;
			if (parent != null && parent.GetType().FullName.Contains("VisualStudio"))
				return true;
			// Not design mode.
			return false;
		}

		private static bool IsDesignMode1(Component component)
		{
			var form = component as Form;
			if (form != null)
				return IsDesignMode2(form, form.ParentForm ?? form.Owner);
			var control = component as Control;
			if (control != null)
				return IsDesignMode2(control, control.Parent);
			return IsDesignMode2(component, null);
		}

		#endregion

		/// <summary>
		/// Raise event on same thread as the target of delegate.
		/// </summary>
		/// <param name="theEvent"></param>
		/// <param name="e"></param>
		//[Obsolete("Use ControlsHelper.BeginInvoke to raise events on main User Interface (UI) Thread.")]
		public static void RaiseEventOnTargetThread(Delegate theEvent, object sender, EventArgs e)
		{
			if (theEvent is null)
				return;
			foreach (var d in theEvent.GetInvocationList())
			{
				var scheduler = d.Target as TaskScheduler;
				var args = new object[] { sender, e };
				if (scheduler != null)
				{
					Task.Factory.StartNew(
						() => { d.DynamicInvoke(args); },
						CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler);
					continue;
				}
				var invoker = d.Target as System.ComponentModel.ISynchronizeInvoke;
				if (invoker != null)
				{
					var c = d.Target as System.Windows.Forms.Control;
					if (c != null && (c.Disposing || c.IsDisposed || !c.IsHandleCreated))
						continue;
					c.BeginInvoke(d, args);
					continue;
				}
				d.DynamicInvoke(args);
			}
		}


		internal class NativeMethods
		{
		/// <summary>
		/// Retrieves a handle to the window that contains the specified point. 
		/// </summary>
		/// <param name="point">The point to be checked. </param>
		/// <returns>
		/// The return value is a handle to the window that contains the point.
		/// If no window exists at the given point, the return value is NULL.
		/// If the point is over a static text control, the return value is a handle to the window under the static text control. </returns>
		[DllImport("user32.dll", SetLastError = true)]
		public static extern IntPtr WindowFromPoint(System.Windows.Point point);
		}

		private const int WM_SETREDRAW = 0x000B;

		public static void SuspendDrawing(Control control)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var msgSuspendUpdate = Message.Create(control.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
			var window = NativeWindow.FromHandle(control.Handle);
			window.DefWndProc(ref msgSuspendUpdate);
		}

		/// <summary>Lets a control draw again, and draws it again whole: its edge and every control on it, which changed unseen.</summary>
		public static void ResumeDrawing(Control control)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var wparam = new IntPtr(1);
			var msgResumeUpdate = Message.Create(control.Handle, WM_SETREDRAW, wparam, IntPtr.Zero);
			var window = NativeWindow.FromHandle(control.Handle);
			window.DefWndProc(ref msgResumeUpdate);
			RedrawWindow(control.Handle, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_FRAME);
		}

		/// <summary>
		/// Makes a change to what the windows show unseen, then lays out each panel of the open windows once and draws each
		/// shown window again once, whole, rather than control by control as each changes, which is seen as the window
		/// flickering and its controls moving, and costs a layout of every panel round a control at each change.
		/// </summary>
		/// <remarks>
		/// What is on each window is held, not the window itself: Windows stops drawing a window by taking away its
		/// visibility. The panels are let go innermost first, so each takes the sizes of the panels inside it as they end.
		/// </remarks>
		public static void ChangeUnseen(Action change)
		{
			var forms = Application.OpenForms.Cast<Form>().ToArray();
			var shown = forms.Where(x => x.IsHandleCreated && x.Visible).ToArray();
			var held = shown.SelectMany(x => x.Controls.Cast<Control>()).Where(x => x.IsHandleCreated && x.Visible).ToArray();
			var panels = new List<Control>();
			foreach (var form in forms)
				AddPanels(form, panels);
			foreach (var control in held)
				SuspendDrawing(control);
			foreach (var panel in panels)
				panel.SuspendLayout();
			try
			{
				change();
			}
			finally
			{
				for (var i = panels.Count - 1; i >= 0; i--)
					if (!panels[i].IsDisposed)
						panels[i].ResumeLayout();
				foreach (var control in held)
					ResumeDrawing(control);
				foreach (var form in shown)
					form.Invalidate(false);
			}
		}

		/// <summary>Adds a control and every control inside it that lays others out, each before those inside it.</summary>
		static void AddPanels(Control control, List<Control> panels)
		{
			if (control.Controls.Count == 0 && !(control is ToolStrip))
				return;
			panels.Add(control);
			foreach (Control child in control.Controls)
				AddPanels(child, panels);
		}

		private const int RDW_INVALIDATE = 0x0001;
		private const int RDW_ERASE = 0x0004;
		private const int RDW_ALLCHILDREN = 0x0080;
		private const int RDW_FRAME = 0x0400;

		[DllImport("user32.dll")]
		private static extern bool RedrawWindow(IntPtr hWnd, IntPtr rect, IntPtr region, int flags);

		#region Data Grid Functions

		public static void RebindGrid<T>(DataGridView grid, object data, string keyPropertyName = null, bool selectFirst = true, List<T> selection = null)
		{
			if (grid is null)
				throw new ArgumentNullException(nameof(grid));
			var rowIndex = 0;
			if (grid.Rows.Count > 0)
			{
				var firsCell = grid.FirstDisplayedCell;
				if (firsCell != null)
					rowIndex = firsCell.RowIndex;
			}
			var sel = (selection is null)
				? GetSelection<T>(grid, keyPropertyName)
				: selection;
			grid.DataSource = data;
			if (rowIndex != 0 && rowIndex < grid.Rows.Count)
				grid.FirstDisplayedScrollingRowIndex = rowIndex;
			RestoreSelection(grid, keyPropertyName, sel, selectFirst);
		}

#if NETFRAMEWORK // .NET Framework
		/// <summary>Name of the entity's primary key property.</summary>
		/// <param name="eo">Entity to inspect.</param>
		/// <returns>The key property name, or null when the entity declares none.</returns>
		public static string GetPrimaryKey(EntityObject eo)
		{
			if (eo is null)
				throw new ArgumentNullException(nameof(eo));
			// Try to select primary key name.
			if (eo.EntityKey != null && eo.EntityKey.EntityKeyValues.Length > 0)
				return eo.EntityKey.EntityKeyValues[0].Key;
			// Try to find primary key by [EdmScalarPropertyAttribute] attribute.
			var properties = eo.GetType().GetProperties();
			foreach (var pi in properties)
			{
				var attributes = pi.GetCustomAttributes(true);
				foreach (var attribute in attributes)
				{
					var ea = attribute as EdmScalarPropertyAttribute;
					if (ea != null && ea.EntityKeyProperty)
						return pi.Name;
				}
			}
			return null;
		}
#endif

		/// <summary>
		/// Get list of primary keys of items selected in the grid.
		/// </summary>
		/// <typeparam name="T">Type of Primary key.</typeparam>
		/// <param name="grid">Grid for getting selection</param>
		/// <param name="keyPropertyName">Primary key name.</param>
		public static List<T> GetSelection<T>(DataGridView grid, string keyPropertyName = null)
		{
			if (grid is null)
				throw new ArgumentNullException(nameof(grid));
			var list = new List<T>();
			var rows = grid.SelectedRows.Cast<DataGridViewRow>().ToArray();
			// If nothing selected then try to get rows from cells.
			if (rows.Length == 0)
				rows = grid.SelectedCells.Cast<DataGridViewCell>().Select(x => x.OwningRow).Distinct().ToArray();
			// If nothing selected then return.
			if (rows.Length == 0)
				return list;
			var pi = GetPropertyInfo(keyPropertyName, rows[0].DataBoundItem);
			for (var i = 0; i < rows.Length; i++)
			{
				var value = GetValue<T>(rows[i].DataBoundItem, keyPropertyName, pi);
				list.Add(value);
			}
			return list;
		}

		public static void RestoreSelection<T>(DataGridView grid, string keyPropertyName, List<T> list, bool selectFirst = true)
		{
			if (grid is null)
				throw new ArgumentNullException(nameof(grid));
			if (list is null)
				throw new ArgumentNullException(nameof(list));
			var rows = grid.Rows.Cast<DataGridViewRow>().ToArray();
			// Return if grid is empty.
			if (rows.Length == 0)
				return;
			// If something to restore then...
			if (list.Count > 0)
			{
				var pi = GetPropertyInfo(keyPropertyName, rows[0].DataBoundItem);
				DataGridViewRow firstVisibleRow = null;
				for (var i = 0; i < rows.Length; i++)
				{
					var row = rows[i];
					if (firstVisibleRow is null && row.Visible)
						firstVisibleRow = row;
					var item = row.DataBoundItem;
					// A grid keeps its rows for a moment after the list behind them has shrunk.
					// Such a row is showing nothing, so it has no value to match a selection
					// against, and asking it for one ended the program.
					if (item is null)
						continue;
					var val = GetValue<T>(item, keyPropertyName, pi);
					if (list.Contains(val) != row.Selected)
					{
						var selected = list.Contains(val);
						// Select visible rows only, because invisible rows can't be selected or they will throw exception:
						// Row associated with the currency manager's position cannot be made invisible.'
						row.Selected = selected && row.Visible;
					}
				}
			}
			// If must select first row and nothing is selected then...
			if (selectFirst && grid.SelectedRows.Count == 0)
			{
				var firstVisibleRow = rows.FirstOrDefault(x => x.Visible);
				// Select first visible row.
				if (firstVisibleRow != null)
					firstVisibleRow.Selected = true;
			}
		}

		#endregion

		/// <summary>
		/// Set form TopMost if one of the application forms is top most.
		/// </summary>
		/// <param name="form"></param>
		public static void CheckTopMost(Form form)
		{
			// If this form is not set as TopMost but one of the application forms is on TopMost then...
			// Make this dialog form TopMost too or user won't be able to access it.
			if (!form.TopMost && Application.OpenForms.Cast<Form>().Any(x => x.TopMost))
				form.TopMost = true;
		}

		#region Clipboard

		/// <summary>
		/// Put text on the clipboard. Returns false when Windows refused, and shows nothing.
		/// </summary>
		/// <remarks>
		/// Only one process owns the clipboard at a time, and Windows refuses the operation while
		/// another program holds it. Remote desktop clients, clipboard managers and office suites
		/// all take it briefly and often, so the refusal is ordinary rather than exceptional. The
		/// framework already retries for about a second before giving up; what it then does is
		/// throw, and a copy that did not happen is no reason to lose the program along with
		/// everything unsaved in it.
		///
		/// This says whether it worked and nothing more, so it can be called from anywhere,
		/// including a thread with no window to be modal to. Telling the user is the caller's
		/// business.
		/// </remarks>
		public static bool CopyToClipboard(string text)
		{
			try
			{
				// SetText refuses an empty string, and clearing is what an empty copy means.
				if (string.IsNullOrEmpty(text))
					Clipboard.Clear();
				else
					Clipboard.SetText(text);
				return true;
			}
			catch (ExternalException)
			{
				return false;
			}
		}

#if NETFRAMEWORK // .NET Framework
		/// <summary>
		/// Put text on the clipboard for somebody who pressed a button, and say so when it failed.
		/// </summary>
		/// <remarks>
		/// A copy that quietly does nothing is worse than one that fails loudly: the reader walks
		/// away believing they have the text. Every copy button goes through here, so what a busy
		/// clipboard looks like is decided once rather than at each button.
		/// </remarks>
		public static bool CopyToClipboardOrWarn(string text)
		{
			if (CopyToClipboard(text))
				return true;
			var form = new MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			CheckTopMost(form);
			form.ShowForm(
				"Windows would not hand over the clipboard, because another program is holding it." +
				Environment.NewLine + Environment.NewLine +
				"Nothing was copied. Try again in a moment.",
				"Clipboard is busy",
				MessageBoxButtons.OK, MessageBoxIcon.Warning);
			form.Dispose();
			return false;
		}
#endif

		#endregion

		#region UserControl is Visible

		public static bool IsControlVisibleOnForm(Control control)
		{
			if (control is null)
				return false;
			if (!control.IsHandleCreated)
				return false;
			if (control.Parent is null)
				return false;
			var pointsToCheck = GetPoints(control, true);
			foreach (var p in pointsToCheck)
			{
				var child = control.Parent.GetChildAtPoint(new Point((int)p.X, (int)p.Y));
				if (child is null)
					continue;
				if (control == child || control.Contains(child))
					return true;
			}
			return false;
		}

		public static System.Windows.Point[] GetPoints(Control control, bool relative = false)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var pos = relative
				? Point.Empty
				// Get control position on the screen
				: control.PointToScreen(System.Drawing.Point.Empty);
			var pointsToCheck =
				new Point[]
					{
						// Top-Left.
						pos,
						// Top-Right.
						new Point(pos.X + control.Width - 1, pos.Y),
						// Bottom-Left.
						new Point(pos.X, pos.Y + control.Height - 1),
						// Bottom-Right.
						new Point(pos.X + control.Width - 1, pos.Y + control.Height - 1),
						// Middle-Centre.
						new Point(pos.X + control.Width/2, pos.Y + control.Height/2)
					};
			return pointsToCheck.Select(x => new System.Windows.Point(x.X, x.Y)).ToArray();
		}

		public static bool IsControlVisibleToUser(Control control)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (!control.IsHandleCreated)
				return false;
			var pointsToCheck = GetPoints(control);
			foreach (var p in pointsToCheck)
			{
				var hwnd = NativeMethods.WindowFromPoint(p);
				var other = Control.FromChildHandle(hwnd);
				if (other is null)
					continue;
				if (GetAll(control, null, true).Contains(other))
					return true;
			}
			return false;
		}

		/// <summary>
		/// Get parent control of specific type.
		/// </summary>
		public static T GetParent<T>(Control control, bool includeTop = false) where T : class
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var parent = control;
			while (parent != null)
			{
				if (parent is T && (includeTop || parent != control))
					return (T)(object)parent;
				parent = parent.Parent;
			}
			return null;
		}

		/// <summary>
		/// Get all child controls.
		/// </summary>
		public static IEnumerable<Control> GetAll(Control control, Type type = null, bool includeTop = false)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			// Create new list.
			var controls = new List<Control>();
			// Add top control if required.
			if (includeTop && !controls.Contains(control))
				controls.Add(control);
			// If control contains children then...
			if (control.HasChildren)
			{
				foreach (var child in control.Controls.Cast<Control>())
				{
					var children = GetAll(child, null, true);
					controls.AddRange(children.Except(controls));
				}
			}
			// If type filter is not set then...
			return (type is null)
				? controls
				: controls.Where(x => type.IsInterface ? x.GetType().GetInterfaces().Contains(type) : type.IsAssignableFrom(x.GetType()));
		}

		/// <summary>
		/// Get all child controls.
		/// </summary>
		public static T[] GetAll<T>(Control control, bool includeTop = false)
		{
			if (control is null)
				return new T[0];
			return GetAll(control, typeof(T), includeTop).Cast<T>().ToArray();
		}

		public static void GetActiveControl(Control control, out Control activeControl, out string activePath)
		{
			// Return current control by default.
			activePath = string.Format("/{0}", control.Name);
			activeControl = control;
			// If control can contains active controls.
			var container = control as ContainerControl;
			while (container != null)
			{
				control = container.ActiveControl;
				if (control is null)
					break;
				activePath += string.Format("/{0}", control.Name);
				activeControl = control;
				container = control as ContainerControl;
			}
		}

		#endregion

		#region Set Visible, Enabled and Text

		internal const int STATE_VISIBLE = 0x00000002;
		internal const int STATE_ENABLED = 0x00000004;
		private static readonly Func<Control, int, bool> _GetControlState =
			(Func<Control, int, bool>)Delegate.CreateDelegate(
				typeof(Func<Control, int, bool>),
				typeof(Control).GetMethod("GetState", BindingFlags.Instance | BindingFlags.NonPublic));

		// Check control.Visible state.
		public static bool IsVisible(Control control)
		{
			// Can't check property directly, because it will return false if parent is not visible.
			return _GetControlState(control, STATE_VISIBLE);
		}

		public static void SetVisible(Control control, bool visible)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var stateValue = IsVisible(control);
			if (stateValue != visible)
				control.Visible = visible;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetEnabled(ToolStripItem control, bool enabled)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (control.Enabled != enabled)
				control.Enabled = enabled;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetEnabled(Control control, bool enabled)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			// Can't check property directly, because it will return false if parent is not enabled.
			var stateValue = _GetControlState(control, STATE_ENABLED);
			if (stateValue != enabled)
				control.Enabled = enabled;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetText(Control control, string text)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (control.Text != text)
				control.Text = text;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetText(Control control, string format, params object[] args)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var text = (args is null || args.Length == 0)
				? format
				: string.Format(format, args);
			if (control.Text != text)
				control.Text = text;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetText(ToolStripItem control, string text)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (control.Text != text)
				control.Text = text;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetText(ToolStripItem control, string format, params object[] args)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var text = (args is null || args.Length == 0)
				? format
				: string.Format(format, args);
			if (control.Text != text)
				control.Text = text;
		}

		public static void SetTextFromResource(RichTextBox box, string resourceName)
		{
			var rtf = Helper.FindResource<string>(resourceName, Assembly.GetEntryAssembly());
			box.Rtf = rtf;
			box.SelectAll();
			box.SelectionIndent = 8;
			box.SelectionRightIndent = 8;
			box.DeselectAll();
			box.LinkClicked += (object sender, System.Windows.Forms.LinkClickedEventArgs e) =>
				OpenUrl(e.LinkText);
		}

		public static void SetReadOnly(Control control, bool readOnly)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var p = control.GetType().GetProperty("ReadOnly");
			if (p is null || !p.CanWrite)
				return;
			var value = (bool)p.GetValue(control, null);
			if (value != readOnly)
			{
				p.SetValue(control, readOnly, null);
			}
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetChecked(CheckBox control, bool check)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (control.Checked != check)
				control.Checked = check;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetChecked(ToolStripButton control, bool check)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (control.Checked != check)
				control.Checked = check;
		}

		/// <summary>
		/// Change value if it is different only.
		/// This helps not to trigger control events when doing frequent events.
		/// </summary>
		public static void SetSelectedItem<T>(ComboBox control, T value)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (typeof(T).IsEnum && !Enum.IsDefined(typeof(T), value))
				value = default(T);
			if (!Equals(control.SelectedItem, value))
				control.SelectedItem = value;
		}

		/// <summary>
		/// Select item on DataGridView control.
		/// Select item first to make sure that no items are unselected.
		/// </summary>
		/// <param name="control">DataGridView, Control</param>
		/// <param name="items">Data bound objects to select</param>
		public static void SetSelectedItem<T>(DataGridView control, params T[] items)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			// Select rows first.
			foreach (DataGridViewRow row in control.Rows)
				if (items.Any(x => row.DataBoundItem.Equals(x)) && !row.Selected)
					row.Selected = true;
			// Unselect rows.
			foreach (DataGridViewRow row in control.Rows)
				if (!items.Any(x => row.DataBoundItem.Equals(x)) && row.Selected)
					row.Selected = false;
		}

		#endregion

		#region Add Grip to SplitContainer 

		public static void ApplySplitterStyle(SplitContainer control)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			// Paint 3 dots on the splitter.
			control.Paint += SplitContainer_Paint;
			// Remove focus from splitter after it moved.
			control.SplitterMoved += SplitContainer_SplitterMoved;
		}

		private static void SplitContainer_SplitterMoved(object sender, SplitterEventArgs e)
		{
			var s = sender as Control;
			if (s.CanFocus)
			{
				while (true)
				{
					s = s.Parent;
					if (s is null)
						return;
					if (s.CanFocus)
						s.Focus();
				}
			}
		}

		private static void SplitContainer_Paint(object sender, PaintEventArgs e)
		{
			// base.OnPaint(e);
			var s = sender as SplitContainer;
			// Paint the three dots.
			var points = new Point[3];
			var w = s.Width;
			var h = s.Height;
			var d = s.SplitterDistance;
			var sW = s.SplitterWidth;
			int x;
			int y;
			var spacing = 10;
			// Calculate the position of the points.
			if (s.Orientation == Orientation.Horizontal)
			{
				x = (w / 2);
				y = d + (sW / 2);
				points[0] = new Point(x, y);
				points[1] = new Point(x - spacing, y);
				points[2] = new Point(x + spacing, y);
			}
			else
			{
				x = d + (sW / 2);
				y = (h / 2);
				points[0] = new Point(x, y);
				points[1] = new Point(x, y - spacing);
				points[2] = new Point(x, y + spacing);
			}
			foreach (var p in points)
			{
				p.Offset(-2, -2);
				e.Graphics.FillEllipse(SystemBrushes.ControlDark, new Rectangle(p, new Size(3, 3)));
				p.Offset(1, 1);
				e.Graphics.FillEllipse(SystemBrushes.ControlLight, new Rectangle(p, new Size(3, 3)));
			}
		}

		#endregion

		#region Apply Grid Border Style

		/// <summary>
		/// True while a shared theme gives every control of the program its look, which the theme sets as it is installed: the
		/// helpers here then leave the look to it.
		/// </summary>
		public static bool LookFromTheme { get; set; }

		/// <summary>The text colour of a grid row whose item is unavailable (<see cref="IsItemAvailable"/>).</summary>
		/// <remarks>
		/// A shared theme sets its own grey for such rows each time its colours change, fainter than secondary text so an
		/// unplugged device stands apart from a present one; while it is empty the rows take Windows' grey text.
		/// </remarks>
		public static Color UnavailableForeColor
		{
			get { return _UnavailableForeColor.IsEmpty ? SystemColors.GrayText : _UnavailableForeColor; }
			set { _UnavailableForeColor = value; }
		}
		static Color _UnavailableForeColor;

		/// <summary>
		/// Gives a grid its look, without an edge and with plain headers, and its behaviour: sized for the screen, unusable
		/// rows greyed out, no dialog for a row that is going away, and an Enabled column changed with a click when asked.
		/// </summary>
		/// <remarks>In a program the shared theme is in charge of, the grid's look is the theme's, as every other grid's is.</remarks>
		public static void ApplyBorderStyle(DataGridView grid, bool updateEnabledProperty = false)
		{
			if (grid is null)
				throw new ArgumentNullException(nameof(grid));
			if (!LookFromTheme)
			{
				grid.BackgroundColor = SystemColors.Window;
				grid.BorderStyle = BorderStyle.None;
				grid.EnableHeadersVisualStyles = false;
				grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
				grid.ColumnHeadersDefaultCellStyle.BackColor = SystemColors.Control;
				grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
				grid.RowHeadersDefaultCellStyle.BackColor = SystemColors.Control;
				grid.BackColor = SystemColors.Window;
				grid.DefaultCellStyle.BackColor = SystemColors.Window;
				grid.CellPainting += Grid_CellPainting;
			}
			grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
			ScaleGrid(grid);
			grid.SelectionChanged += Grid_SelectionChanged;
			grid.CellFormatting += Grid_CellFormatting;
			grid.DataError += Grid_DataError;
			if (updateEnabledProperty)
				grid.CellClick += Grid_CellClick;
		}

		/// <summary>Enlarges what a grid keeps in pixels at 100%: fixed column widths, and the margin of new rows.</summary>
		/// <remarks>
		/// Windows Forms scales a grid's size and font with the screen, but leaves a column of fixed width as
		/// it is: on a screen set to 150% a check box no longer fits the column made for it, and the grid
		/// leaves the cell empty. A new row is as tall as the font and a 9-pixel margin, and the margin
		/// stays 9, so the rows close in on their text: the margin is 4 above and below the text, which are
		/// enlarged, and the 1-pixel line between rows, which is not. Nothing is enlarged twice.
		/// </remarks>
		public static void ScaleGrid(DataGridView grid)
		{
			if (grid is null || DpiScale == 1f || ScaledControls.TryGetValue(grid, out _))
				return;
			ScaledControls.Add(grid, null);
			var line = Math.Max(1, (int)Math.Floor(DpiScale));
			grid.RowTemplate.Height = Math.Max(grid.RowTemplate.Height, Control.DefaultFont.Height + (int)Math.Round(4 * DpiScale) * 2 + line);
			foreach (DataGridViewColumn column in grid.Columns)
			{
				// The width before the minimum: a larger minimum widens the column, which would then be enlarged again.
				if (column.InheritedAutoSizeMode == DataGridViewAutoSizeColumnMode.None)
					column.Width = (int)Math.Round(column.Width * DpiScale);
				column.MinimumWidth = (int)Math.Round(column.MinimumWidth * DpiScale);
			}
		}

		/// <summary>Lets a grid finish painting a row whose item the list no longer has.</summary>
		/// <remarks>
		/// The grid reads the value of every cell it paints, and for the moment between a change to
		/// the list and the notice of it, it still paints rows the list has lost. Reading those is
		/// reported here, and left unhandled it is shown as a dialog and then thrown out of the
		/// paint. Nothing is wrong: the notice is on its way and the row goes with it. Any other
		/// data error is still an error.
		/// </remarks>
		private static void Grid_DataError(object sender, DataGridViewDataErrorEventArgs e)
		{
			var grid = (DataGridView)sender;
			var list = grid.DataSource as IList;
			if (list != null && e.RowIndex >= list.Count)
				e.ThrowException = false;
		}

		private static void Grid_CellClick(object sender, DataGridViewCellEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex < 0)
				return;
			var grid = (DataGridView)sender;
			// If add new record row.
			if (grid.AllowUserToAddRows && e.RowIndex + 1 == grid.Rows.Count)
				return;
			var column = grid.Columns[e.ColumnIndex];
			var item = grid.Rows[e.RowIndex].DataBoundItem;
			if (column.DataPropertyName == "Enabled" || column.DataPropertyName == "IsEnabled")
			{
				SetEnabled(item, !GetEnabled(item));
				grid.Invalidate();
			}
		}

		/// <summary>True when the row's item is switched on and its hardware is present.</summary>
		/// <remarks>
		/// Two reasons a row is not usable, answered in one place so a list cannot show one of them
		/// and miss the other. An item which says nothing about either is taken to be usable, so a
		/// list of something other than devices is unaffected.
		/// </remarks>
		public static bool IsItemAvailable(object item)
		{
			return item is null || (GetEnabled(item) && GetOnline(item));
		}

		/// <summary>Dims every cell of a row while its item is unavailable, and undims it after.</summary>
		/// <remarks>
		/// Called once per cell, as each is formatted, and it writes only when the colour actually
		/// differs. That matters more than it looks: writing a style outside a write of this kind asks
		/// the grid to paint the row again, and a write on every paint is a repaint that never ends.
		/// Holding the colour on the row rather than its cells reads better and does exactly that -
		/// measured at an eighth of the device polling rate, because the device thread hands its list
		/// changes to this thread and waits for them.
		/// </remarks>
		private static void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
		{
			var grid = (DataGridView)sender;
			// Against the grid's own count as well as the list's. The grid paints and measures from what
			// it last knew: a row under the pointer is measured on every mouse move, and by then the
			// list can be shorter - a game or device removed while the rows are being drawn. Asking
			// the grid for a row it no longer has, or the binding for an item the list no longer has,
			// ends the program mid-paint.
			if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.RowIndex >= grid.Rows.Count)
				return;
			// If add new record row.
			if (grid.AllowUserToAddRows && e.RowIndex + 1 == grid.Rows.Count)
				return;
			var row = grid.Rows[e.RowIndex];
			// The list is asked directly where there is one, because the row's own bound item goes
			// through the binding, which counts the list as it is now and fails for a row past its end.
			var list = grid.DataSource as IList;
			var item = list is null
				? row.DataBoundItem
				: e.RowIndex < list.Count ? list[e.RowIndex] : null;
			var available = IsItemAvailable(item);
			var fore = available ? grid.DefaultCellStyle.ForeColor : UnavailableForeColor;
			// Selected, the darker grey, which the selected text reads on in both themes.
			var selectedBack = available ? grid.DefaultCellStyle.SelectionBackColor : SystemColors.ControlDarkDark;
			// Apply style to row header.
			if (row.HeaderCell.Style.ForeColor != fore)
				row.HeaderCell.Style.ForeColor = fore;
			if (row.HeaderCell.Style.SelectionBackColor != selectedBack)
				row.HeaderCell.Style.SelectionBackColor = selectedBack;
			// Apply style to cell.
			var cell = row.Cells[e.ColumnIndex];
			if (cell.Style.ForeColor != fore)
				cell.Style.ForeColor = fore;
			if (cell.Style.SelectionBackColor != selectedBack)
				cell.Style.SelectionBackColor = selectedBack;
		}

		private static void Grid_SelectionChanged(object sender, EventArgs e)
		{
			// Sort issue with paint artifcats.
			var grid = (DataGridView)sender;
			grid.Invalidate();
		}

		/// <summary>The two properties a row's item may use to say it is not usable.</summary>
		/// <remarks>
		/// Read once per type and kept. These are asked for every cell of every row on every paint, and
		/// the device thread hands its list changes to this thread and waits for them, so reading a
		/// type's whole property list here is paid for in device polling rate: adding one such read
		/// took the measured rate from a thousand a second to a hundred and thirty.
		/// </remarks>
		private class ItemStateProperties
		{
			public PropertyInfo Enabled;
			public PropertyInfo Online;
		}

		private static readonly Dictionary<Type, ItemStateProperties> ItemStateByType = new Dictionary<Type, ItemStateProperties>();

		private static ItemStateProperties GetItemState(object item)
		{
			var type = item.GetType();
			lock (ItemStateByType)
			{
				ItemStateProperties state;
				if (!ItemStateByType.TryGetValue(type, out state))
				{
					var all = type.GetProperties();
					state = new ItemStateProperties
					{
						Enabled = all.FirstOrDefault(x => x.Name == "Enabled" || x.Name == "IsEnabled"),
						Online = all.FirstOrDefault(x => x.Name == "IsOnline" || x.Name == "Online"),
					};
					ItemStateByType.Add(type, state);
				}
				return state;
			}
		}

		private static void SetEnabled(object item, bool enabled)
		{
			var enabledProperty = GetItemState(item).Enabled;
			if (enabledProperty != null)
			{
				enabledProperty.SetValue(item, enabled, null);
			}
		}

		private static bool GetEnabled(object item)
		{
			var enabledProperty = GetItemState(item).Enabled;
			var enabled = enabledProperty is null ? true : (bool)enabledProperty.GetValue(item, null);
			return enabled;
		}

		/// <summary>Items without the property are always treated as present.</summary>
		private static bool GetOnline(object item)
		{
			var onlineProperty = GetItemState(item).Online;
			var online = onlineProperty is null ? true : (bool)onlineProperty.GetValue(item, null);
			return online;
		}

		private static void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
		{
			// Header and cell borders must be set to "Single" style.
			var grid = (DataGridView)sender;
			var firstVisibleColumn = grid.Columns.Cast<DataGridViewColumn>().Where(x => x.Displayed).Min(x => x.Index);
			var lastVisibleColumn = grid.Columns.Cast<DataGridViewColumn>().Where(x => x.Displayed).Max(x => x.Index);
			var selected = e.RowIndex > -1 ? grid.Rows[e.RowIndex].Selected : false;
			e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.Border);
			var bounds = e.CellBounds;
			var tl = new Point(bounds.X, bounds.Y);
			var tr = new Point(bounds.X + bounds.Width - 1, bounds.Y);
			var bl = new Point(bounds.X, bounds.Y + bounds.Height - 1);
			var br = new Point(bounds.X + bounds.Width - 1, bounds.Y + bounds.Height - 1);
			Color backColor;
			// If top left corner and column header then...
			if (e.RowIndex == -1)
			{
				backColor = selected
					? grid.ColumnHeadersDefaultCellStyle.SelectionBackColor
					: grid.ColumnHeadersDefaultCellStyle.BackColor;
			}
			// If row header then...
			else if (e.ColumnIndex == -1 && e.RowIndex > -1)
			{
				var row = grid.Rows[e.RowIndex];
				backColor = selected
					? row.HeaderCell.Style.SelectionBackColor
					: grid.RowHeadersDefaultCellStyle.BackColor;
			}
			// If normal cell then...
			else
			{
				var row = grid.Rows[e.RowIndex];
				var cell = row.Cells[e.ColumnIndex];
				backColor = selected
					? cell.InheritedStyle.SelectionBackColor
					: cell.InheritedStyle.BackColor;
			}
			// Cell background colour.
			var back = new Pen(backColor, 1);
			// Border colour.
			var border = new Pen(SystemColors.Control, 1);
			// Do not draw borders for selected device.
			Pen c;
			// Top
			e.Graphics.DrawLine(back, tl, tr);
			// Left (only if not first)
			c = !selected && e.ColumnIndex > firstVisibleColumn ? border : back;
			e.Graphics.DrawLine(c, bl, tl);
			// Right (always)
			c = back;
			e.Graphics.DrawLine(c, tr, br);
			// Bottom (always)
			c = border;
			e.Graphics.DrawLine(c, bl, br);
			back.Dispose();
			border.Dispose();
			e.Handled = true;
		}

		#endregion

		#region  Apply ToolStrip Border Style

		/// <summary>Draws a tool bar without an edge; in a program the shared theme is in charge of, the tool bar's look is the theme's.</summary>
		public static void ApplyBorderStyle(ToolStrip control)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (!LookFromTheme)
				control.Renderer = new ToolStripBorderlessRenderer();
		}

		#endregion


		#region Apply TabControl Image Style

		private const string ApplyImageStyleDisabledSuffix = "_DisabledStyle";

		public static void ApplyImageStyle(TabControl control)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			var list = control.ImageList;
			var keys = list.Images.Keys.Cast<string>().ToArray();
			for (var i = 0; i < keys.Length; i++)
			{
				var key = keys[i];
				var image = (Bitmap)list.Images[key];
				var disabledImage = (Bitmap)image.Clone();
				MakeImageTransparent(disabledImage, 128);
				list.Images.Add(key + ApplyImageStyleDisabledSuffix, disabledImage);
			}
			// Once only, however often a list filled again is styled again.
			control.SelectedIndexChanged -= ApplyImageStyle_TabControl_SelectedIndexChanged;
			control.SelectedIndexChanged += ApplyImageStyle_TabControl_SelectedIndexChanged;
			ApplyImageStyle_TabControl_SelectedIndexChanged(control, new EventArgs());
		}

		/// <summary>Make bitmap transparent.</summary>
		/// <param name="b"></param>
		/// <param name="alpha">256 max</param>
		private static void MakeImageTransparent(Bitmap b, int alpha)
		{
			var w = b.Width;
			var h = b.Height;
			int a;
			Color p;
			for (var y = 0; y < h; y++)
			{
				for (var x = 0; x < w; x++)
				{
					p = b.GetPixel(x, y);
					a = (int)(p.A * (float)alpha / byte.MaxValue);
					if (a >= byte.MaxValue)
						a = byte.MaxValue;
					if (a <= byte.MinValue)
						a = byte.MinValue;
					b.SetPixel(x, y, Color.FromArgb(a, p.R, p.G, p.B));
				}
			}
		}

		private static void ApplyImageStyle_TabControl_SelectedIndexChanged(object sender, EventArgs e)
		{
			var control = (TabControl)sender;
			var list = control.ImageList;
			foreach (TabPage item in control.TabPages)
			{
				var en = item == control.SelectedTab;
				var key = item.ImageKey.Replace(ApplyImageStyleDisabledSuffix, "");
				if (!en)
					key += ApplyImageStyleDisabledSuffix;
				item.ImageKey = key;
			}
		}

		#endregion

		#region Binding

		public static Binding AddDataBinding<TD, TDp>(
			IBindableComponent control,
			TD data, Expression<Func<TD, TDp>> dataProperty)
		{
			if (control is null)
				throw new ArgumentNullException(nameof(control));
			if (dataProperty is null)
				throw new ArgumentNullException(nameof(dataProperty));
			var dataMemberBody = (MemberExpression)dataProperty.Body;
			var dataMemberName = dataMemberBody.Member.Name;
			string name = null;
			// Add TextBox.
			var textBox = control as TextBox;
			if (textBox != null)
				name = nameof(textBox.Text);
			// Add ComboBox.
			var comboBox = control as ComboBox;
			if (comboBox != null)
			{
				name = string.IsNullOrEmpty(comboBox.ValueMember)
					? nameof(comboBox.SelectedItem)
					: nameof(comboBox.SelectedValue);
			}
			// Add CheckBox.
			var checkBox = control as CheckBox;
			if (checkBox != null)
				name = nameof(checkBox.Checked);
			// Add NumericUpDown.
			var upDown = control as NumericUpDown;
			if (upDown != null)
				name = nameof(upDown.Value);
			// If type is missing then throw error.
			if (string.IsNullOrEmpty(name))
				throw new Exception(string.Format("Add control Type '{0}' to ControlsHelper.AddDataBinding(control, data, dataProperty) method!", control.GetType()));
			// Add data binding.
			return control.DataBindings.Add(name, data, dataMemberName,
				false,
				DataSourceUpdateMode.OnPropertyChanged,
				null,
				null,
				null);
		}

		/// <summary>
		/// To avoid validation problems, make sure to add DataBindings inside "Load" event and not inside Constructor.
		/// </summary>
		public static Binding AddDataBinding<TC, TCp, TD, TDp>(
				TC control, Expression<Func<TC, TCp>> controlProperty,
				TD data, Expression<Func<TD, TDp>> dataProperty,
				bool formattingEnabled = false,
				DataSourceUpdateMode updateMode = DataSourceUpdateMode.OnPropertyChanged,
				object nullValue = null,
				string formatString = null,
				IFormatProvider formatInfo = null
			) where TC : IBindableComponent
		{
			if (controlProperty is null)
				throw new ArgumentNullException(nameof(controlProperty));
			if (dataProperty is null)
				throw new ArgumentNullException(nameof(dataProperty));
			var propertyBody = (MemberExpression)controlProperty.Body;
			var propertyName = propertyBody.Member.Name;
			var dataMemberBody = (MemberExpression)dataProperty.Body;
			var dataMemberName = dataMemberBody.Member.Name;
			return control.DataBindings.Add(propertyName, data, dataMemberName,
				formattingEnabled,
				updateMode,
				nullValue,
				formatString,
				formatInfo);
		}

		/// <summary>
		/// Bing Enum to ComboBox.
		/// </summary>
		/// <typeparam name="TE">enum</typeparam>
		/// <param name="box">Combo box control</param>
		/// <param name="format">{0} - name, {1} - numeric value, {2} - description attribute.</param>
		/// <param name="addEmpty"></param>
		public static void BindEnum<TE>(System.Windows.Forms.ComboBox box, string format = null, bool addEmpty = false, bool sort = false, TE? selected = null, TE[] exclude = null)
			// Declare TE as same as Enum.
			where TE : struct, IComparable, IFormattable, IConvertible
		{
			if (box is null)
				throw new ArgumentNullException(nameof(box));
			var list = new List<DictionaryEntry>();
			if (string.IsNullOrEmpty(format))
				format = "{0}";
			string display;
			foreach (var value in (TE[])Enum.GetValues(typeof(TE)))
			{
				if (exclude != null && exclude.Contains(value))
					continue;
				display = string.Format(format, value, System.Convert.ToInt64(value), Runtime.Attributes.GetDescription(value));
				list.Add(new DictionaryEntry(display, value));
			}
			if (sort)
				list = list.OrderBy(x => x.Key).ToList();
			if (addEmpty && !list.Any(x => string.IsNullOrEmpty((string)x.Key)))
				list.Insert(0, new DictionaryEntry("", null));
			// Make sure sorted is disabled, because it is not allowed when using DataSource.
			if (box.Sorted)
				box.Sorted = false;
			box.DataSource = list;
			box.DisplayMember = nameof(DictionaryEntry.Key);
			box.ValueMember = nameof(DictionaryEntry.Value);
			if (selected.HasValue)
				SelectEnumValue(box, selected.Value);
		}

		public static void SelectEnumValue<TE>(ComboBox box, TE value)
			// Declare TE as same as Enum.
			where TE : struct, IComparable, IFormattable, IConvertible
		{
			if (box is null)
				throw new ArgumentNullException(nameof(box));
			for (var i = 0; i < box.Items.Count; i++)
			{
				var val = ((DictionaryEntry)box.Items[i]).Value;
				if (Equals(val, value))
				{
					box.SelectedIndex = i;
					return;
				}
			}
		}

		#endregion

		#region Scaling

		/// <summary>How much Windows Forms enlarges this program's windows, as a multiple of 96 dots to the inch.</summary>
		/// <remarks>
		/// A program that tells Windows it knows the screen's scale is scaled once, at start, to the scale
		/// of the main screen, and this is that scale. A program that does not is drawn at 100% and
		/// stretched by Windows, and for it this is 1.
		/// </remarks>
		public static float DpiScale
		{
			get
			{
				if (_DpiScale == 0f)
				{
					using (var g = Graphics.FromHwnd(IntPtr.Zero))
						_DpiScale = g.DpiX / 96f;
				}
				return _DpiScale;
			}
		}
		private static float _DpiScale;

		/// <summary>The original of every copy made here, so a copy is never enlarged again.</summary>
		private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, Image> Originals =
			new System.Runtime.CompilerServices.ConditionalWeakTable<Image, Image>();

		/// <summary>The copies made of each original, by size, so each is made once.</summary>
		private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, Dictionary<Size, Image>> Copies =
			new System.Runtime.CompilerServices.ConditionalWeakTable<Image, Dictionary<Size, Image>>();

		/// <summary>Tool strips and grids whose pixel sizes were enlarged already.</summary>
		private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> ScaledControls =
			new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

		/// <summary>A picture made at twice the size it shows at 100%, at the size it shows at on this screen.</summary>
		/// <remarks>
		/// Twice a size that divides by four brings whole pixels at 100%, 125%, 150%, 175% and 200%, and a picture is
		/// only ever brought down. Given a copy made here, the size is taken from its original.
		/// </remarks>
		public static Image ScalePicture(Image picture)
		{
			if (picture is null)
				return null;
			var original = GetOriginal(picture);
			return ScaleImage(original, new Size(
				(int)Math.Round(original.Width * DpiScale / 2),
				(int)Math.Round(original.Height * DpiScale / 2)));
		}

		/// <summary>An image drawn by the program at its size at 100%, at <see cref="DpiScale"/> times that.</summary>
		/// <remarks>At 100% the image itself is returned, and so is a copy made here, which already has its size.</remarks>
		public static Image ScaleImage(Image image)
		{
			if (image is null || DpiScale == 1f || Originals.TryGetValue(image, out _))
				return image;
			return ScaleImage(image, new Size(
				(int)Math.Round(image.Width * DpiScale),
				(int)Math.Round(image.Height * DpiScale)));
		}

		/// <summary>The image a copy made by <see cref="ScaleImage(Image, Size)"/> was made from, or the image itself.</summary>
		/// <remarks>
		/// For anything made from an enlarged image, such as a grey version of it: made from the original
		/// and then enlarged, it is known as a copy and is never enlarged a second time.
		/// </remarks>
		public static Image GetOriginal(Image image)
		{
			Image original;
			return image != null && Originals.TryGetValue(image, out original) ? original : image;
		}

		/// <summary>An image at the size given, made once from its original with the smoothest filter.</summary>
		/// <remarks>A copy is always made from the original, never from another copy, and keeps the original's size in inches.</remarks>
		public static Image ScaleImage(Image image, Size size)
		{
			if (image is null)
				return null;
			var original = GetOriginal(image);
			if (original.Size == size)
			{
				// Known as shown at its own size, so it is not scaled again.
				Originals.GetValue(original, x => x);
				return original;
			}
			var copies = Copies.GetOrCreateValue(original);
			lock (copies)
			{
				Image copy;
				if (copies.TryGetValue(size, out copy))
					return copy;
				var bitmap = new Bitmap(size.Width, size.Height);
				bitmap.SetResolution(
					original.HorizontalResolution * size.Width / original.Width,
					original.VerticalResolution * size.Height / original.Height);
				using (var g = Graphics.FromImage(bitmap))
				using (var attributes = new System.Drawing.Imaging.ImageAttributes())
				{
					g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
					g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
					// The filter reads past the edge; mirrored there, the edge pixels are not mixed with nothing.
					attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
					g.DrawImage(original, new Rectangle(0, 0, size.Width, size.Height),
						0, 0, original.Width, original.Height, GraphicsUnit.Pixel, attributes);
				}
				copies.Add(size, bitmap);
				Originals.Add(bitmap, original);
				return bitmap;
			}
		}

		/// <summary>Gives a tool strip item an image at the size the item shows it.</summary>
		/// <remarks>
		/// An item that fits its image to the strip shows it at the strip's image size, which
		/// <see cref="ScaleImages(ToolStrip)"/> enlarges with the screen; any other shows it at
		/// <see cref="DpiScale"/> times its own size. Made at that size, the image is drawn as it is
		/// rather than stretched by the strip. At 100% the image is given as it is.
		/// </remarks>
		public static void SetImage(ToolStripItem item, Image image)
		{
			if (item is null)
				throw new ArgumentNullException(nameof(item));
			var owner = item.Owner;
			item.Image = DpiScale == 1f || image is null
				? image
				: item.ImageScaling == ToolStripItemImageScaling.SizeToFit && owner != null
					? ScaleImage(image, owner.ImageScalingSize)
					: ScaleImage(image);
		}

		/// <summary>Enlarges the images on a control, and on everything on it, by <see cref="DpiScale"/>.</summary>
		/// <remarks>
		/// Windows Forms scales the size and place of every control to the screen, but draws each image at
		/// the size it was made, so at 150% a 16-pixel icon fills two thirds of the space it was given.
		/// Buttons, labels and pictures that show an image at its own size get an enlarged copy, and tool
		/// strips are enlarged with their images, menus included. Images shown from an image list are left
		/// to the list. Call it once a window or control is built; nothing is enlarged twice, so calling it
		/// again for the parts added since changes nothing else.
		/// </remarks>
		public static void ScaleImages(Control control)
		{
			if (control is null || DpiScale == 1f)
				return;
			foreach (var c in GetAll(control, null, true))
			{
				if (c is ToolStrip strip)
					ScaleImages(strip);
				if (c.ContextMenuStrip != null)
					ScaleImages(c.ContextMenuStrip);
				if (c is ButtonBase button && button.ImageList is null)
					button.Image = ScaleImage(button.Image);
				else if (c is Label label && label.ImageList is null)
					label.Image = ScaleImage(label.Image);
				else if (c is PictureBox picture && picture.SizeMode != PictureBoxSizeMode.StretchImage && picture.SizeMode != PictureBoxSizeMode.Zoom)
					picture.Image = ScaleImage(picture.Image);
			}
		}

		/// <summary>Enlarges the size a tool strip fits images to, and its items' images with it, drop-downs included.</summary>
		public static void ScaleImages(ToolStrip strip)
		{
			if (strip is null || DpiScale == 1f)
				return;
			var resized = !ScaledControls.TryGetValue(strip, out _);
			// Laid out once, rather than again for each item given its image.
			strip.SuspendLayout();
			if (resized)
			{
				ScaledControls.Add(strip, null);
				var size = strip.ImageScalingSize;
				strip.ImageScalingSize = new Size((int)Math.Round(size.Width * DpiScale), (int)Math.Round(size.Height * DpiScale));
			}
			foreach (ToolStripItem item in strip.Items)
			{
				// An image taken from the strip's image list belongs to the list.
				if (item.ImageIndex < 0 && string.IsNullOrEmpty(item.ImageKey) && item.Image != null)
				{
					var image = item.Image;
					// An item measures itself again only when a property of its own changes, and the strip's
					// image size is not one: an item given back the image it had would keep the old size.
					if (resized)
						item.Image = null;
					SetImage(item, image);
				}
				if (item is ToolStripDropDownItem dropDownItem && dropDownItem.HasDropDownItems)
					ScaleImages(dropDownItem.DropDown);
			}
			strip.ResumeLayout();
		}

		/// <summary>Puts other images in place of the ones on a control and on everything on it.</summary>
		/// <param name="control">The control, a window for one.</param>
		/// <param name="replace">Takes an image and gives the one to show instead, or the same image to keep it.</param>
		/// <remarks>
		/// Reaches what <see cref="ScaleImages(Control)"/> reaches: tool strips and menus with their drop-downs,
		/// buttons, labels and pictures, and the background image of every control. Images shown from an image
		/// list belong to the list and are left to it.
		/// </remarks>
		public static void ReplaceImages(Control control, Func<Image, Image> replace)
		{
			if (control is null || replace is null)
				return;
			foreach (var c in GetAll(control, null, true))
			{
				if (c is ToolStrip strip)
					ReplaceImages(strip, replace);
				if (c.ContextMenuStrip != null)
					ReplaceImages(c.ContextMenuStrip, replace);
				Image image;
				if (Replaced(c.BackgroundImage, replace, out image))
					c.BackgroundImage = image;
				if (c is ButtonBase button && button.ImageList is null && Replaced(button.Image, replace, out image))
					button.Image = image;
				else if (c is Label label && label.ImageList is null && Replaced(label.Image, replace, out image))
					label.Image = image;
				else if (c is PictureBox picture && Replaced(picture.Image, replace, out image))
					picture.Image = image;
			}
		}

		/// <summary>Puts other images in place of the ones on a tool strip's items, drop-downs included.</summary>
		public static void ReplaceImages(ToolStrip strip, Func<Image, Image> replace)
		{
			if (strip is null || replace is null)
				return;
			foreach (ToolStripItem item in strip.Items)
			{
				Image image;
				// An image taken from the strip's image list belongs to the list.
				if (item.ImageIndex < 0 && string.IsNullOrEmpty(item.ImageKey) && Replaced(item.Image, replace, out image))
					item.Image = image;
				if (item is ToolStripDropDownItem dropDownItem && dropDownItem.HasDropDownItems)
					ReplaceImages(dropDownItem.DropDown, replace);
			}
		}

		/// <summary>True when there is an image and the replacement differs from it: setting the same one lays out again for nothing.</summary>
		static bool Replaced(Image image, Func<Image, Image> replace, out Image replacement)
		{
			replacement = image is null ? null : replace(image);
			return replacement != null && !ReferenceEquals(replacement, image);
		}

		#endregion

		#region Drawing and Text

		/// <summary>
		/// Draw an image at a given opacity.
		/// </summary>
		/// <param name="g">Surface to draw on.</param>
		/// <param name="image">Image to draw.</param>
		/// <param name="bounds">Destination rectangle.</param>
		/// <param name="opacity">0 is invisible, 1 is fully opaque.</param>
		/// <remarks>
		/// Scales the alpha channel through a colour matrix, which is the only way GDI+ applies
		/// opacity while drawing. The image itself is left untouched, so one master bitmap serves
		/// every state a control needs to show.
		/// </remarks>
		public static void DrawImageWithOpacity(Graphics g, Image image, Rectangle bounds, float opacity)
		{
			if (g is null || image is null)
				return;
			if (opacity <= 0f)
				return;
			if (opacity > 1f)
				opacity = 1f;
			var matrix = new System.Drawing.Imaging.ColorMatrix();
			matrix.Matrix33 = opacity;
			using (var attributes = new System.Drawing.Imaging.ImageAttributes())
			{
				attributes.SetColorMatrix(matrix);
				// The glyphs are scaled down from a master several times their drawn size, so the
				// interpolation quality is what keeps their edges smooth.
				var oldMode = g.InterpolationMode;
				g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
				g.DrawImage(image, bounds, 0, 0, image.Width, image.Height,
					GraphicsUnit.Pixel, attributes);
				g.InterpolationMode = oldMode;
			}
		}

		/// <summary>
		/// Convert any mix of line endings to the carriage return and line feed pair.
		/// </summary>
		/// <remarks>
		/// A multiline TextBox only breaks the line on a carriage return and line feed pair. Text
		/// saved with Unix or classic Mac endings arrives as one unbroken run, which is how a
		/// change log full of separate entries can render as a single paragraph.
		/// </remarks>
		public static string NormalizeLineBreaks(string text)
		{
			if (string.IsNullOrEmpty(text))
				return text;
			// Reduce every form to a lone line feed first so that existing pairs are not doubled.
			var lines = text.Replace("\r\n", "\n").Replace('\r', '\n');
			return lines.Replace("\n", "\r\n");
		}

		#endregion

	}
}
