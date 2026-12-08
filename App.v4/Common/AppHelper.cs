using SharpDX.DirectInput;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using x360ce.Engine;
using System.Security.AccessControl;
using System.Security.Principal;
using x360ce.Engine.Data;
using SharpDX.XInput;
using JocysCom.ClassLibrary.Win32;
using x360ce.App.ViGEm;
using x360ce.App.DInput;

namespace x360ce.App
{
	public static class AppHelper
	{
		#region DLL Functions

		static void Elevate()
		{
			// If this is Vista/7 and is not elevated then elevate.
			if (WinAPI.IsVista && !WinAPI.IsElevated())
				WinAPI.RunElevated();
		}

		public static bool WriteFile(string resourceName, string destinationFileName)
		{
			var assembly = Assembly.GetExecutingAssembly();
			var sr = assembly.GetManifestResourceStream(resourceName);
			FileStream sw = null;
			try
			{
				sw = new FileStream(destinationFileName, FileMode.Create, FileAccess.Write);
			}
			catch (Exception)
			{
				Elevate();
				return false;
			}
			var buffer = new byte[1024];
			while (true)
			{
				var count = sr.Read(buffer, 0, buffer.Length);
				if (count == 0)
					break;
				sw.Write(buffer, 0, count);
			}
			sr.Close();
			sw.Close();
			return true;
		}

		public static bool CopyFile(string sourceFileName, string destFileName)
		{
			try
			{
				File.Copy(sourceFileName, destFileName, true);
			}
			catch (Exception)
			{
				Elevate();
				return false;
			}
			return true;
		}

		public static DeviceObjectItem[] GetDeviceObjects(Joystick device)
		{
			var items = new List<DeviceObjectItem>();
			if (device == null)
				return items.ToArray();
			var og = typeof(SharpDX.DirectInput.ObjectGuid);
			var guidFileds = og.GetFields().Where(x => x.FieldType == typeof(Guid));
			List<Guid> typeGuids = guidFileds.Select(x => (Guid)x.GetValue(og)).ToList();
			List<string> typeName = guidFileds.Select(x => x.Name).ToList();
			var objects = device.GetObjects(DeviceObjectTypeFlags.All).OrderBy(x => x.ObjectId.Flags).ThenBy(x => x.ObjectId.InstanceNumber).ToArray();
			foreach (var o in objects)
			{
				var item = new DeviceObjectItem()
				{
					Name = o.Name,
					Offset = o.Offset,
					Aspect = o.Aspect,
					Flags = o.ObjectId.Flags,
					ObjectId = (int)o.ObjectId,
					Instance = o.ObjectId.InstanceNumber,
					Type = o.ObjectType,
					DiIndex = o.ObjectId.InstanceNumber - 1,
					UsagePage = (ushort)o.UsagePage,
					Usage = (ushort)o.Usage,
				};
				var isAxis = o.ObjectId.Flags.HasFlag(DeviceObjectTypeFlags.Axis);
				isAxis |= o.ObjectId.Flags.HasFlag(DeviceObjectTypeFlags.AbsoluteAxis);
				isAxis |= o.ObjectId.Flags.HasFlag(DeviceObjectTypeFlags.RelativeAxis);
				if (isAxis)
				{
					try
					{
						var p = device.GetObjectPropertiesById(o.ObjectId);
						if (p != null)
						{
							item.DeadZone = p.DeadZone;
							item.Granularity = p.Granularity;
							item.LogicalRangeMin = p.LogicalRange.Minimum;
							item.LogicalRangeMax = p.LogicalRange.Maximum;
							item.PhysicalRangeMin = p.PhysicalRange.Minimum;
							item.PhysicalRangeMax = p.PhysicalRange.Maximum;
							item.RangeMin = p.Range.Minimum;
							item.RangeMax = p.Range.Maximum;
							item.Saturation = p.Saturation;
						}

					}
					catch (Exception ex)
					{
						_ = ex.Message;
					}
				}
				items.Add(item);
			}
			// Update Button DIndexes.
			var buttons = items.Where(x => x.Type == ObjectGuid.Button || x.Type == ObjectGuid.Key).OrderBy(x => x.Instance).ToArray();
			for (int i = 0; i < buttons.Length; i++)
			{
				buttons[i].DiIndex = i;
			}
			return items.ToArray();
		}


		/// <summary>
		/// Device must be acquired in exclusive mode to get effects.
		/// </summary>
		public static DeviceEffectItem[] GetDeviceEffects(Joystick device)
		{
			var items = new List<DeviceEffectItem>();
			if (device == null)
				return items.ToArray();
			// Check if device supports force feedback.
			var forceFeedback = device.Capabilities.Flags.HasFlag(DeviceFlags.ForceFeedback);
			if (!forceFeedback)
				return items.ToArray();
			lock (Controller.XInputLock)
			{
				// Unload XInput.
				var isLoaded = Controller.IsLoaded;
				if (isLoaded)
				{
					Controller.FreeLibrary();
				}
				IList<EffectInfo> effects = new List<EffectInfo>();
				try
				{
					effects = device.GetEffects(EffectType.All);
				}
				catch (Exception ex)
				{
					JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
				}
				foreach (var eff in effects)
				{
					items.Add(new DeviceEffectItem()
					{
						Name = eff.Name,
						StaticParameters = eff.StaticParameters,
						DynamicParameters = eff.DynamicParameters,
					});
				}
				// If XInput was loaded then...
				if (isLoaded)
				{
					Exception error;
					Controller.ReLoadLibrary(Controller.LibraryName, out error);
				}
			}
			return items.ToArray();
		}

		#endregion

		/// <summary>The help page this version shows, as embedded.</summary>
		public const string HelpV4Resource = "Documents.Help.v4.md";

		/// <summary>The help page version 3 shows, as embedded for the AI skill's references.</summary>
		public const string HelpV3Resource = "Documents.Help.v3.md";

		/// <summary>How plugins work and how to write one, as embedded for the AI skill's references and the plugin kit.</summary>
		public const string HelpPluginsResource = "Documents.Help.Plugins.md";

		/// <summary>How AutoHotkey scripts read and change controllers, as embedded for the AI skill's references.</summary>
		public const string HelpAutoHotkeyResource = "Documents.Help.AutoHotkey.md";
		public const string HelpForceFeedbackResource = "Documents.Help.ForceFeedback.md";

		/// <summary>What HID Hide is for, installing it and choosing what it hides: the HID Hide page's help, and the AI skill's reference.</summary>
		public const string HelpHidHideResource = "Documents.Help.HidHide.md";

		/// <summary>What the program is, where to find it, who made it, and what it carries from other projects: the About page's Program tab.</summary>
		public const string ProgramResource = "Documents.Program.md";

		/// <summary>The text of an embedded document, or empty when the program does not carry it.</summary>
		public static string ReadHelp(string resourceName)
		{
			using (var stream = EngineHelper.GetResourceStream(resourceName))
				return stream == null ? "" : new StreamReader(stream).ReadToEnd();
		}

		/// <summary>What /?, -h and --help print: the program in one line, then its switches as the help describes them.</summary>
		public static string Usage()
		{
			const string heading = "## Command-line switches";
			var help = ReadHelp(HelpV4Resource).Replace("\r\n", "\n");
			var start = help.IndexOf(heading, StringComparison.Ordinal);
			var section = "";
			if (start >= 0)
			{
				var end = help.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
				section = (end < 0 ? help.Substring(start) : help.Substring(start, end - start)).Trim();
			}
			var text = "X360CE " + typeof(AppHelper).Assembly.GetName().Version + ", the Xbox 360 Controller Emulator: maps controllers, wheels and pedals to virtual Xbox 360 controllers that games read.\n\n" + section + "\n";
			return text.Replace("\n", Environment.NewLine);
		}

		public static void LoadHelp(System.Windows.Forms.RichTextBox box, string resourceName)
		{
			var text = ReadHelp(resourceName);
			// A help document that is missing or renamed leaves the box empty. It used to throw
			// from the constructor of whatever control asked for it, which took the whole screen
			// down over text nobody had read yet.
			if (text.Length == 0)
				return;
			// The document is Markdown and there is only one copy of it. It becomes what this box
			// can show here, when it is opened, so nothing has to be generated, committed, or kept
			// in step with anything else.
			ShowHelp(box, text);
		}

		/// <summary>Shows help written in Markdown in a box, in the theme's colours, and again in the new ones whenever the theme changes.</summary>
		/// <remarks>The program's help documents, and the help a plugin gives its device, are shown through here.</remarks>
		public static void ShowHelp(System.Windows.Forms.RichTextBox box, string text)
		{
			// A click on a link opens its address.
			x360ce.Engine.MarkdownRtf.Show(box, text, JocysCom.ClassLibrary.Controls.ControlsHelper.OpenUrl);
			// The colours are written into the document, so it is written again in the new ones, for as
			// long as the box exists: the event outlives it.
			EventHandler reload = (s, e) => x360ce.Engine.MarkdownRtf.Show(box, text, JocysCom.ClassLibrary.Controls.ControlsHelper.OpenUrl);
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged += reload;
			box.Disposed += (s, e) => JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ThemeChanged -= reload;
		}

	
		// Use cache so same image won't processed multiple times.
		public static Dictionary<Bitmap, Bitmap> DisabledImageCache = new Dictionary<Bitmap, Bitmap>();
		static object DisabledImageLock = new object();

		/// <summary>
		/// Generates disabled Image. Images are cached so do not use method for random images.
		/// </summary>
		/// <remarks>
		/// Made faded (<see cref="EngineHelper.Faded"/>) from the original picture, and then scaled to the size of the one
		/// given, so a faded icon is as sharp as the full one.
		/// </remarks>
		public static Bitmap GetDisabledImage(Bitmap image)
		{
			lock (DisabledImageLock)
			{
				if (!DisabledImageCache.ContainsKey(image))
				{
					var original = JocysCom.ClassLibrary.Controls.ControlsHelper.GetOriginal(image);
					var faded = EngineHelper.Faded(original);
					DisabledImageCache.Add(image, (Bitmap)JocysCom.ClassLibrary.Controls.ControlsHelper.ScaleImage(faded, image.Size));
				}
				return DisabledImageCache[image];
			}
		}

		/// <summary>
		/// Remove explicit file rules and leave inherited rules only.
		/// Allow built-in users to write and modify file.
		/// </summary>
		public static bool CheckExplicitAccessRulesAndAllowToModify(string fileName, bool applyFix)
		{
			var fileInfo = new FileInfo(fileName);
			var fileSecurity = fileInfo.GetAccessControl();
			fileSecurity.SetAccessRuleProtection(false, false);
			var identity = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
			// Get explicit file rules of FileSystemAccessRule type.
			var rules = fileSecurity.GetAccessRules(true, true, typeof(NTAccount)).OfType<FileSystemAccessRule>();
			var referenceValue = ((NTAccount)identity.Translate(typeof(NTAccount))).Value;
			// Remove explicit permission.
			var allowsWrite = false;
			var allowsModify = false;
			var rulesChanged = false;
			foreach (var rule in rules)
			{
				if (rule.AccessControlType == AccessControlType.Allow && rule.IdentityReference.Value == referenceValue)
				{
					if (rule.FileSystemRights.HasFlag(FileSystemRights.Write))
					{
						allowsWrite = true;
						continue;
					}
					if (rule.FileSystemRights.HasFlag(FileSystemRights.Modify))
					{
						allowsModify = true;
						continue;
					}
				}
				// If rule is not inherited from parent directory then...
				if (!rule.IsInherited)
				{
					// Remove rules.
					fileSecurity.RemoveAccessRule(rule);
					rulesChanged = true;
				}
			}
			if (applyFix)
			{
				if (!allowsWrite)
				{
					fileSecurity.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.Write, AccessControlType.Allow));
					rulesChanged = true;
				}
				if (!allowsModify)
				{
					fileSecurity.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.Modify, AccessControlType.Allow));
					rulesChanged = true;
				}
				if (rulesChanged)
				{
					fileInfo.SetAccessControl(fileSecurity);
				}
			}
			return rulesChanged;
		}

		/// <summary>
		/// Update (wipe all old records) DataGridView is such way that it won't loose selection.
		/// </summary>
		public static void UpdateList<T>(IList<T> source, IList<T> destination)
		{
			if (source == null)
				source = new List<T>();
			var sCount = source.Count;
			var dCount = destination.Count;
			var length = Math.Min(sCount, dCount);
			for (int i = 0; i < length; i++)
				destination[i] = source[i];
			// Add extra rows.
			if (sCount > dCount)
			{
				for (int i = dCount; i < sCount; i++)
					destination.Add(source[i]);
			}
			else if (dCount > sCount)
			{
				for (int i = dCount - 1; i >= sCount; i--)
					destination.RemoveAt(i);
			}
		}

		public static Engine.Data.UserSetting GetNewSetting(UserDevice device, Engine.Data.UserGame game, MapTo mapTo)
		{
			// Create new setting for game/device.
			var newSetting = new Engine.Data.UserSetting();
			newSetting.InstanceGuid = device.InstanceGuid;
			newSetting.InstanceName = device.InstanceName;
			newSetting.ProductGuid = device.ProductGuid;
			newSetting.ProductName = device.ProductName;
			newSetting.DeviceType = device.CapType;
			newSetting.FileName = game.FileName;
			newSetting.FileProductName = game.FileProductName;
			newSetting.DateCreated = DateTime.Now;
			newSetting.IsEnabled = true;
			newSetting.MapTo = (int)mapTo;
			return newSetting;
		}

		public static MapToMask GetMapFlag(MapTo mapTo)
		{
			switch (mapTo)
			{
				case MapTo.Controller1:
					return MapToMask.Controller1;
				case MapTo.Controller2:
					return MapToMask.Controller2;
				case MapTo.Controller3:
					return MapToMask.Controller3;
				case MapTo.Controller4:
					return MapToMask.Controller4;
				default:
					return MapToMask.None;
			}
		}

		#region HID Guardian

		public static void InitializeHidGuardian()
		{
			// If can't fix and modify registry then return.
			if (!ViGEm.HidGuardianHelper.CanModifyParameters(true))
				return;
			ViGEm.HidGuardianHelper.InsertCurrentProcessToWhiteList();
			ViGEm.HidGuardianHelper.ClearWhiteList(true, true);
		}

		public static void UnInitializeHidGuardian()
		{
			// If can't modify registry then return.
			if (!ViGEm.HidGuardianHelper.CanModifyParameters())
				return;
			ViGEm.HidGuardianHelper.RemoveCurrentProcessFromWhiteList();
		}

		#endregion

		#region HID Hide

		/// <summary>
		/// Shows again the devices this program hid while they were mapped, as it closes, so a game started without it
		/// sees them. Only when it hides devices itself (<see cref="Options.HidHideConfigureAutomatically"/>).
		/// </summary>
		public static void UnInitializeHidHide()
		{
			if (!SettingsManager.Options.HidHideConfigureAutomatically)
				return;
			foreach (var ud in SettingsManager.UserDevices.ItemsToArraySynchronized())
				ud.IsHidden = false;
			SynchronizeToHidHide();
		}

		/// <summary>The devices HID Hide hid that <see cref="ShowHiddenForRawInputStart"/> showed, for <see cref="HideAgainAfterRawInputStart"/> to hide again.</summary>
		static string[] _shownForRawInputStart = new string[0];

		/// <summary>Shows the controllers HID Hide hides from this program's lists, just before the engine starts reading Raw Input. Interface thread.</summary>
		/// <remarks>
		/// Windows opens a controller for Raw Input when a program first asks to read it, and keeps it open. A controller
		/// HID Hide hides at that moment is refused, whatever programs HID Hide allows, and left out of Raw Input until it is
		/// plugged in again, for this program and for every game. One Raw Input has open stays readable while hidden. So the
		/// controllers are shown for as long as the engine takes to start, and hidden again after it
		/// (<see cref="HideAgainAfterRawInputStart"/>).
		///
		/// When this program hides devices itself, all it hides are shown, as when it closes: a run that ended without
		/// showing them, as one that crashed, left them hidden. Otherwise only the controllers HID Hide hides now and this
		/// program lists are shown, and nothing else of HID Hide's settings is changed.
		///
		/// HidHide-RawInput-Workaround: removed when a released HID Hide lets Raw Input's own open through
		/// (nefarius/HidHide pull request 226); `.ai/developer.instructions.md` says how to check.
		/// </remarks>
		public static void ShowHiddenForRawInputStart()
		{
			_shownForRawInputStart = new string[0];
			if (SettingsManager.Options.HidHideConfigureAutomatically)
			{
				UnInitializeHidHide();
				return;
			}
			var candidates = SettingsManager.UserDevices.ItemsToArraySynchronized()
				.Where(x => !x.IsKeyboard && !x.IsMouse)
				.SelectMany(VirtualDriverInstaller.GetHidHidePaths)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToArray();
			if (candidates.Length == 0)
				return;
			var state = VirtualDriverInstaller.GetHidHideState(true);
			if (!state.Installed || !state.Answered || !state.CloakOn)
				return;
			var hidden = candidates
				.Where(state.IsHidden)
				.ToArray();
			if (hidden.Length == 0)
				return;
			if (VirtualDriverInstaller.ChangeHidHide(VirtualDriverInstaller.GetHidHideChanges(state, new string[0], hidden, null)))
				_shownForRawInputStart = hidden;
		}

		/// <summary>Hides again, once the engine reads Raw Input, what <see cref="ShowHiddenForRawInputStart"/> showed. Interface thread.</summary>
		/// <remarks>
		/// When this program hides devices itself, the devices the game uses are hidden and the others shown. Every listed device
		/// is judged, so one no longer used by the game, unticked since the last run among them, is shown again. Otherwise exactly
		/// the controllers that were shown are hidden again, and HID Hide's settings are as they were.
		///
		/// HidHide-RawInput-Workaround: removed with <see cref="ShowHiddenForRawInputStart"/>.
		/// </remarks>
		public static void HideAgainAfterRawInputStart()
		{
			if (SettingsManager.Options.HidHideConfigureAutomatically)
			{
				SettingsManager.AutoHideShowMappedDevices(SettingsManager.ActiveGame);
				SynchronizeToHidHide();
				return;
			}
			var shown = _shownForRawInputStart;
			_shownForRawInputStart = new string[0];
			if (shown.Length == 0)
				return;
			var state = VirtualDriverInstaller.GetHidHideState(true);
			if (state.Installed && state.Answered)
				VirtualDriverInstaller.ChangeHidHide(VirtualDriverInstaller.GetHidHideChanges(state, shown, new string[0], null));
		}

		/// <summary>Makes HID Hide show every device it hides, and clears every device's Hide box.</summary>
		/// <returns>False when HID Hide is not installed or did not accept the change, in which case no box is cleared.</returns>
		public static bool UnhideAllDevices()
		{
			var state = VirtualDriverInstaller.GetHidHideState(true);
			if (!state.Installed || !state.Answered)
				return false;
			var changes = VirtualDriverInstaller.GetHidHideChanges(state, new string[0], state.HiddenDevices, System.Windows.Forms.Application.ExecutablePath);
			if (!VirtualDriverInstaller.ChangeHidHide(changes))
				return false;
			foreach (var ud in SettingsManager.UserDevices.ItemsToArraySynchronized())
				ud.IsHidden = false;
			return true;
		}

		/// <summary>Makes HID Hide hide the devices whose Hide box is ticked and show the others: these devices, or every one listed.</summary>
		/// <remarks>
		/// Asked for every device, HID Hide is read even when none is listed, so a copy in a new folder, which has listed
		/// nothing yet, may see the controllers HID Hide hides (<see cref="VirtualDriverInstaller.GetHidHideChanges"/>).
		/// After a change the devices are read again, as HID Hide sends no device change for it.
		/// </remarks>
		/// <returns>False when HID Hide is not installed or did not accept the change.</returns>
		public static bool SynchronizeToHidHide(params Guid[] instanceGuids)
		{
			var every = instanceGuids == null || instanceGuids.Length == 0;
			UserDevice[] devices;
			lock (SettingsManager.UserDevices.SyncRoot)
			{
				devices = every
					? SettingsManager.UserDevices.Items.ToArray()
					: SettingsManager.UserDevices.Items.Where(x => instanceGuids.Contains(x.InstanceGuid)).ToArray();
			}
			var hide = new List<string>();
			var show = new List<string>();
			foreach (var ud in devices)
			{
				var paths = VirtualDriverInstaller.GetHidHidePaths(ud);
				// A keyboard or a mouse is never hidden: without them nobody could put it right.
				if (ud.IsHidden && !ud.IsKeyboard && !ud.IsMouse)
					hide.AddRange(paths);
				else if (!ud.IsHidden)
					show.AddRange(paths);
			}
			if (!every && hide.Count == 0 && show.Count == 0)
				return true;
			var state = VirtualDriverInstaller.GetHidHideState(true);
			if (!state.Installed || !state.Answered)
				return hide.Count == 0 && show.Count == 0;
			var changes = VirtualDriverInstaller.GetHidHideChanges(state, hide.ToArray(), show.ToArray(), System.Windows.Forms.Application.ExecutablePath);
			if (!VirtualDriverInstaller.ChangeHidHide(changes))
				return false;
			if (changes.Length > 0 && Global.DHelper != null)
				Global.DHelper.UpdateDevicesEnabled = true;
			return true;
		}

		#endregion

		#region Grid cells

		/// <summary>The lamp beside a device: lit while it is plugged in, grey while it is away.</summary>
		/// <param name="online">Whether the device is present.</param>
		/// <summary>What a grid row is showing, or null when the list behind it no longer has it.</summary>
		/// <remarks>
		/// A grid keeps its rows for a moment after the list behind them has shrunk, and goes on
		/// drawing and measuring them in that moment: the row under the pointer is measured on
		/// every mouse move. Asking such a row what it is showing fails, because the binding
		/// counts fewer items than the grid has rows. So the list is asked first.
		/// </remarks>
		public static T BoundItem<T>(System.Windows.Forms.DataGridView grid, int rowIndex) where T : class
		{
			var items = grid.DataSource as IList;
			if (items is null || rowIndex < 0 || rowIndex >= items.Count || rowIndex >= grid.Rows.Count)
				return null;
			return grid.Rows[rowIndex].DataBoundItem as T;
		}

		/// <summary>The source a device is read through, as the Source column of the device lists names it.</summary>
		/// <remarks>Microsoft's names for the two: DirectInput and Raw Input.</remarks>
		public static string GetInputSourceName(Engine.Data.UserDevice device)
		{
			if (device == null)
				return string.Empty;
			return device.InputSource == InputSourceType.RawInput ? "Raw Input" : device.InputSource.ToString();
		}

		/// <summary>
		/// The pale background of a device's row in the device lists and the controller tabs' lists, one for each way the
		/// program reads devices; the plain window for a mapping whose device is not known.
		/// </summary>
		/// <remarks>
		/// Blue for DirectInput, as x360ce 5 colours it, teal for Raw Input, and violet for the devices plugins make. Green and
		/// the warm colours are left out: the status lights use them to say how well something works, and a source is no
		/// verdict. Faint enough for text, and the fainter text of an unavailable row, to read as on the plain window: each
		/// dark tint stands as far above the dark field (BackgroundWhite) in lightness as its light tint stands below white,
		/// in the same hue, with about twice the strength of colour, which keeps the three apart so near black.
		/// </remarks>
		public static Color GetInputSourceTint(Engine.Data.UserDevice device)
		{
			var dark = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.IsDark;
			switch (device?.InputSource)
			{
				case InputSourceType.DirectInput:
					return dark ? Color.FromArgb(0x15, 0x1D, 0x2B) : Color.FromArgb(0xEA, 0xF1, 0xFB);
				case InputSourceType.RawInput:
					return dark ? Color.FromArgb(0x0B, 0x21, 0x1F) : Color.FromArgb(0xE5, 0xF5, 0xF2);
				case InputSourceType.Plugin:
					return dark ? Color.FromArgb(0x21, 0x1A, 0x2E) : Color.FromArgb(0xF1, 0xEB, 0xFA);
				default:
					return SystemColors.Window;
			}
		}

		/// <summary>Every XInput place a game can feel a device through, as it reads in a list.</summary>
		/// <remarks>
		/// There are two ways in, and a device can use both at once.
		///
		/// An Xbox controller is one piece of hardware with two faces, one read through DirectInput and
		/// one through XInput, so it sits in a place of its own and a game reads it there whether this
		/// program is running or not. Nothing else has that second face. Where two of them share the
		/// places left over, neither can be named and neither is - a place stated wrongly is worse than
		/// one left blank, because somebody would map a controller against it.
		///
		/// Everything else reaches a game only through the controller tabs it is mapped to, each of which
		/// has a place of its own. A device mapped to two tabs is felt in two places at once and both are
		/// named: a device left mapped to a tab somebody has forgotten about is still driving it.
		///
		/// Asked here rather than by each list. Three lists show this column and each had its own answer;
		/// the one on the controller tabs asked only about the place the device holds itself, so every
		/// device that was not an Xbox controller read as blank on the very page where it was mapped.
		/// </remarks>
		public static string GetXInputPlaces(Engine.Data.UserDevice device)
		{
			if (device == null)
				return string.Empty;
			var carried = new List<int>();
			var waiting = new List<int>();
			var notKnown = false;
			var helper = Global.DHelper;
			var game = SettingsManager.ActiveGame;
			var fileName = game?.FileName;
			var client = Nefarius.ViGEm.Client.ViGEmClient.Current;
			if (helper != null && fileName != null)
				foreach (var setting in SettingsManager.GetSettings(fileName))
					if (setting.InstanceGuid == device.InstanceGuid
						&& setting.MapTo >= 1 && setting.MapTo <= helper.XiPlaceForPad.Length)
					{
						var place = helper.XiPlaceForPad[setting.MapTo - 1];
						carried.Add(place);
						if (place >= 0 && place <= 3)
							continue;
						// Made, and where XInput put it is not known; or not made, because another controller holds its place.
						if (client != null && client.IsControllerConnected((uint)setting.MapTo))
							notKnown = true;
						else if (DInputHelper.WantsVirtual(game, (uint)setting.MapTo))
							waiting.Add(setting.MapTo);
					}
			var own = XInputPlaces.PlaceFor(device.HidDeviceId, device.DevDeviceId);
			return XInputPlaces.Describe(own,
				XInputPlaces.IsMadeNotPluggedIn(device.HidDeviceId, device.DevDeviceId),
				XInputPlaces.IsOneOfOurs(device.HidDeviceId, device.DevDeviceId),
				carried, waiting, notKnown);
		}

		/// <summary>Which XInput place a controller tab passes force feedback on to, or -1 for none, and the settings which said so.</summary>
		/// <remarks>
		/// An Xbox controller offers its motors through XInput and nowhere else - its DirectInput face
		/// declares no force feedback at all - so a game rumbling an emulated controller reaches nothing
		/// the person is holding. Passing it on is the only way the force arrives.
		///
		/// Where to send it is either said outright or worked out. Said outright is one of the four
		/// places. Worked out means the place the mapped device itself holds, which is the sensible
		/// answer and the only one that stays right when the places move about.
		///
		/// The settings come back with the place because the strengths written on them apply to the
		/// force being passed on, and the caller has no other way of knowing which of a pad's settings
		/// answered. Looking them up a second time would be a second answer, free to disagree.
		///
		/// Asked of the routing the engine passes force by, with the places last read, so the Test sliders
		/// send where a game's rumble goes. The rule itself is <see cref="DeviceRouting.PassThroughPlace"/>.
		/// </remarks>
		public static int GetForcePassThroughPlace(MapTo mapTo, out PadSetting padSetting)
		{
			return DeviceRouting.Current.PassThroughPlace((int)mapTo - 1, XInputPlaces.Current, out padSetting);
		}

		#region Status lights

		/// <summary>The colours a status light is drawn in, as a person would name them.</summary>
		/// <remarks>
		/// Pastel and flat rather than glass. The glass ones spent their height on a near-black rim and a
		/// white highlight, leaving about a third of the icon showing the colour at all, and at arm's
		/// length green and grey were the same dark smudge. Colour is the whole message here, so the
		/// colour is what the icon is mostly made of.
		///
		/// The warm three are a ramp rather than three unrelated warnings: amber, orange, red, in that
		/// order, with less green in each. More red means more wrong, so severity is legible without
		/// reading anything. Grey has no hue at all, so that "nothing here" reads as absence at a glance
		/// rather than as one more colour to tell apart.
		/// </remarks>
		public const string StatusGreen = "#5FBF60";
		public const string StatusRed = "#D95C52";
		public const string StatusAmber = "#EFC94C";
		public const string StatusOrange = "#E08A38";
		public const string StatusBlue = "#6FA8DC";
		public const string StatusGrey = "#BDBDBD";

		/// <summary>Grey in the dark theme: kept close to the dark backgrounds, as the light grey is kept close to the light ones.</summary>
		public const string StatusGreyDark = "#5D5D5D";

		/// <summary>The grey of a light in the window, which follows its theme: nothing set up, or switched off.</summary>
		/// <remarks>The note shown over a game is dark whatever the theme, and keeps <see cref="StatusGrey"/>.</remarks>
		public static string StatusOff
		{
			get { return JocysCom.ClassLibrary.Controls.Themes.FormsTheme.IsDark ? StatusGreyDark : StatusGrey; }
		}

		/// <summary>The warm ramp, mildest first. A light is somewhere along it.</summary>
		static readonly string[] Ramp = { StatusGreen, StatusAmber, StatusOrange, StatusRed };

		/// <summary>The colour for a controller with this much wrong with it.</summary>
		/// <remarks>
		/// Five fixed lights could say which of five states a controller was in, and no more. A controller
		/// can have more than one thing wrong at once, and two faults were shown exactly as one - so the
		/// tab that most needed looking at was indistinguishable from the tab that least did.
		///
		/// So the colour is mixed rather than chosen: none the wrong side of green, everything wrong at
		/// red, and the mixture in between. Somebody can pick the worst tab out of four without reading a
		/// word, which is the one thing colour does better than words.
		/// </remarks>
		/// <param name="severity">Nothing wrong at 0, everything wrong at 1.</param>
		public static string StatusColor(double severity)
		{
			if (severity <= 0)
				return Ramp[0];
			if (severity >= 1)
				return Ramp[Ramp.Length - 1];
			var steps = Ramp.Length - 1;
			var at = severity * steps;
			var step = (int)at;
			var into = at - step;
			var from = ColorTranslator.FromHtml(Ramp[step]);
			var to = ColorTranslator.FromHtml(Ramp[step + 1]);
			var mixed = Color.FromArgb(
				(int)(from.R + (to.R - from.R) * into),
				(int)(from.G + (to.G - from.G) * into),
				(int)(from.B + (to.B - from.B) * into));
			return ColorTranslator.ToHtml(mixed);
		}

		static readonly Dictionary<string, Bitmap> StatusIcons = new Dictionary<string, Bitmap>();

		/// <summary>The rounding of the corners of a box the program draws (a chart, a chip, a switch), in device-independent pixels, as the theme rounds its own controls.</summary>
		public const int CornerRadius = 4;

		/// <summary>The outline of a rectangle with its corners rounded by the radius given, in pixels.</summary>
		public static GraphicsPath RoundedRectangle(Rectangle r, int radius)
		{
			var d = radius * 2;
			var path = new GraphicsPath();
			path.AddArc(r.Left, r.Top, d, d, 180, 90);
			path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
			path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
			path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
			path.CloseFigure();
			return path;
		}

		/// <summary>Puts the check boxes of a list, and the titles over them, at the left of their cells, as the text of the other columns is.</summary>
		public static void AlignCheckBoxColumnsLeft(System.Windows.Forms.DataGridView grid)
		{
			foreach (System.Windows.Forms.DataGridViewColumn column in grid.Columns)
			{
				if (!(column is System.Windows.Forms.DataGridViewCheckBoxColumn))
					continue;
				column.DefaultCellStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleLeft;
				column.HeaderCell.Style.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleLeft;
			}
		}

		#region Chart box

		/// <summary>The room round a chart inside its box, in device-independent pixels.</summary>
		const int ChartPadding = 12;

		/// <summary>The faint grey of a chart's frame and grid lines.</summary>
		public static readonly Color ChartLineColor = Color.FromArgb(32, Color.Gray);

		/// <summary>The red of a chart's curve: the General tab's red, the same in both themes.</summary>
		public static Color ChartCurveColor
		{
			get { return Controls.PadControlImager.LightColor(NavImageType.Record); }
		}

		/// <summary>The green of a virtual XInput value, line and lit name, and of what is on: the General tab's green, the same in both themes.</summary>
		public static Color VirtualOutputColor
		{
			get { return Controls.PadControlImager.LightColor(NavImageType.Active); }
		}

		/// <summary>The blue of a device input value and its line, however the device is read: the General tab's blue, the same in both themes.</summary>
		public static Color DeviceInputColor
		{
			get { return Controls.PadControlImager.LightColor(NavImageType.Normal); }
		}

		/// <summary>
		/// The height a table's rows need: each row as tall as its tallest control with its margins, as the table makes it,
		/// leaving out a control that takes its height from the rows: one that spans several, or stretches to its own.
		/// </summary>
		/// <remarks>
		/// For a control as tall as its rows, which a table that fills it cannot tell it. A control that stretches to its row
		/// is as tall as the row already is, so counting it would keep a row made taller from ever growing shorter.
		/// </remarks>
		public static int RowsHeight(System.Windows.Forms.TableLayoutPanel table)
		{
			return RowsHeight(table, table.DisplayRectangle.Width);
		}

		/// <summary>The height a table's rows need at a width of the table, as <see cref="RowsHeight(System.Windows.Forms.TableLayoutPanel)"/>.</summary>
		public static int RowsHeight(System.Windows.Forms.TableLayoutPanel table, int tableWidth)
		{
			return RowsHeight(table, tableWidth, false);
		}

		/// <summary>The height a table's rows need at a width of the table.</summary>
		/// <param name="content">
		/// True to count a control that stretches to its row by what it holds (<see cref="ContentHeight"/>) and to leave out a
		/// hidden one; false to leave out every control that stretches.
		/// </param>
		static int RowsHeight(System.Windows.Forms.TableLayoutPanel table, int tableWidth, bool content)
		{
			const System.Windows.Forms.AnchorStyles topAndBottom = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom;
			const System.Windows.Forms.AnchorStyles leftAndRight = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
			var rows = 0;
			for (var row = 0; row < table.RowCount; row++)
			{
				var tallest = 0;
				foreach (System.Windows.Forms.Control control in table.Controls)
				{
					if (table.GetRow(control) != row || table.GetRowSpan(control) > 1)
						continue;
					if (content && !JocysCom.ClassLibrary.Controls.ControlsHelper.IsVisible(control))
						continue;
					var stretches = control.Dock == System.Windows.Forms.DockStyle.None
						? (control.Anchor & topAndBottom) == topAndBottom
						: control.Dock != System.Windows.Forms.DockStyle.Top && control.Dock != System.Windows.Forms.DockStyle.Bottom;
					if (stretches)
					{
						if (content)
							tallest = Math.Max(tallest, ContentHeight(control, CellWidth(table, control, tableWidth)) + control.Margin.Vertical);
						continue;
					}
					// As tall as it is at the width the table gives it: a text stretched across its columns wraps at them.
					var across = control.Dock != System.Windows.Forms.DockStyle.None || (control.Anchor & leftAndRight) == leftAndRight;
					var width = control.AutoSize && across ? CellWidth(table, control, tableWidth) : control.Width;
					tallest = Math.Max(tallest, (control.AutoSize ? control.GetPreferredSize(new Size(Math.Max(0, width), 0)).Height : control.Height) + control.Margin.Vertical);
				}
				rows += tallest;
			}
			return rows;
		}

		/// <summary>
		/// The height a control needs to show what it holds whole, at a width: one that sizes itself, the height it asks for; a
		/// table, its rows, a control stretched to its row as tall as it needs in turn; a tab strip, its tabs and its tallest
		/// page; a panel, a page or a control made of others, such as a plugin's page, what is docked in it, one docked to fill
		/// it as tall as it needs; any other, such as a list, a drawing or a control of its own, which takes the room it is
		/// given, its smallest height. What is hidden needs none.
		/// </summary>
		/// <remarks>
		/// For the room pages that share it need, as a tab strip's pages do, read from what they hold rather than from the
		/// height they were given. A page the strip does not show is hidden itself, so the control asked about is measured
		/// whether it is shown or not, and what it holds by whether it is. A tab strip tells the room its tabs take only once
		/// Windows has made it; until then its pages alone are counted, and whoever shows it lays out again once it is made.
		/// </remarks>
		public static int ContentHeight(System.Windows.Forms.Control control, int width)
		{
			if (control.AutoSize)
				return control.GetPreferredSize(new Size(Math.Max(0, width), 0)).Height;
			var table = control as System.Windows.Forms.TableLayoutPanel;
			if (table != null)
				return table.Padding.Vertical + RowsHeight(table, width - table.Padding.Horizontal, true);
			var tabs = control as System.Windows.Forms.TabControl;
			if (tabs != null)
			{
				var display = tabs.IsHandleCreated ? tabs.DisplayRectangle : tabs.ClientRectangle;
				var pages = 0;
				foreach (System.Windows.Forms.TabPage page in tabs.TabPages)
					pages = Math.Max(pages, ContentHeight(page, width - (tabs.Width - display.Width)));
				return tabs.Height - display.Height + pages;
			}
			if (control.GetType() != typeof(System.Windows.Forms.Panel) && !(control is System.Windows.Forms.TabPage)
				&& !(control is System.Windows.Forms.UserControl))
				return control.MinimumSize.Height;
			var inside = width - control.Padding.Horizontal;
			var docked = 0;
			var filled = 0;
			foreach (System.Windows.Forms.Control child in control.Controls)
			{
				if (!JocysCom.ClassLibrary.Controls.ControlsHelper.IsVisible(child))
					continue;
				if (child.Dock == System.Windows.Forms.DockStyle.Top || child.Dock == System.Windows.Forms.DockStyle.Bottom)
					docked += child.AutoSize ? child.GetPreferredSize(new Size(Math.Max(0, inside), 0)).Height : child.Height;
				else if (child.Dock != System.Windows.Forms.DockStyle.None)
					filled = Math.Max(filled, ContentHeight(child, inside));
			}
			return Math.Max(control.MinimumSize.Height, control.Padding.Vertical + docked + filled);
		}

		/// <summary>
		/// The width a control stretched across its columns gets at a width of the table: its columns' widths, and its share of
		/// the room the table gains or loses from the width it was last laid out at, which goes to the columns sized in percent.
		/// </summary>
		/// <remarks>The widths a table holds are those of its last layout.</remarks>
		static int CellWidth(System.Windows.Forms.TableLayoutPanel table, System.Windows.Forms.Control control, int tableWidth)
		{
			var widths = table.GetColumnWidths();
			var first = table.GetColumn(control);
			var last = first + table.GetColumnSpan(control);
			var cell = 0;
			var percent = 0f;
			var spanned = 0f;
			for (var i = 0; i < widths.Length; i++)
			{
				var style = i < table.ColumnStyles.Count ? table.ColumnStyles[i] : null;
				var share = style != null && style.SizeType == System.Windows.Forms.SizeType.Percent ? style.Width : 0f;
				percent += share;
				if (i < first || i >= last)
					continue;
				cell += widths[i];
				spanned += share;
			}
			var room = tableWidth - widths.Sum();
			return cell + (percent > 0 ? (int)(room * spanned / percent) : 0) - control.Margin.Horizontal;
		}

		/// <summary>The room round a control on the window's grid, left and above, at the screen's scale: the designers' (8, 8, 0, 0) for a control made after the window was scaled.</summary>
		public static System.Windows.Forms.Padding ItemMargin { get { return ScaledPadding(8, 8, 0, 0); } }

		/// <summary>The room round the controls of a tab page, right and below, at the screen's scale: the designers' (0, 0, 8, 8) for a page made after the window was scaled.</summary>
		public static System.Windows.Forms.Padding PagePadding { get { return ScaledPadding(0, 0, 8, 8); } }

		/// <summary>
		/// Room given in pixels at 100 %, at the screen's scale, for a control made after Windows Forms has scaled the window
		/// it goes on, which it then does not scale.
		/// </summary>
		public static System.Windows.Forms.Padding ScaledPadding(int left, int top, int right, int bottom)
		{
			var scale = JocysCom.ClassLibrary.Controls.ControlsHelper.DpiScale;
			return new System.Windows.Forms.Padding((int)Math.Round(left * scale), (int)Math.Round(top * scale),
				(int)Math.Round(right * scale), (int)Math.Round(bottom * scale));
		}

		/// <summary>
		/// Widens a window, within its screen's working area, by what its tool bars lack to show every item on themselves
		/// rather than in their overflow menus.
		/// </summary>
		/// <remarks>
		/// Called from the window's own load, when the tool bars' pictures and text are at the screen's scale; the window is
		/// themed first, as it would otherwise be only when it first becomes active, after it is placed. What stands beside a
		/// tool bar is anchored or docked to both sides, so it takes the width. Each tool bar is measured and widened with its
		/// overflow menu off: Windows Forms measures an item in that menu as a menu item, wider than on the bar, and leaves it
		/// there while the bar is narrower than that.
		/// </remarks>
		/// <returns>True when the window was widened, so it is placed again as asked.</returns>
		public static bool WidenToShowToolBars(System.Windows.Forms.Form form)
		{
			JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(form);
			var strips = JocysCom.ClassLibrary.Controls.ControlsHelper.GetAll<System.Windows.Forms.ToolStrip>(form)
				.Where(x => x.CanOverflow && !(x is System.Windows.Forms.StatusStrip)).ToList();
			var lacking = 0;
			foreach (var strip in strips)
			{
				strip.CanOverflow = false;
				strip.PerformLayout();
				lacking = Math.Max(lacking, strip.PreferredSize.Width - strip.Width);
			}
			if (lacking > 0)
				form.Width = Math.Min(form.Width + lacking, System.Windows.Forms.Screen.FromControl(form).WorkingArea.Width);
			foreach (var strip in strips)
				strip.CanOverflow = true;
			return lacking > 0;
		}

		/// <summary>Where a chart stands inside its box: the box less the room round it.</summary>
		public static Rectangle ChartBounds(System.Windows.Forms.Control box)
		{
			var room = (int)Math.Round(ChartPadding * JocysCom.ClassLibrary.Controls.ControlsHelper.DpiScale);
			return new Rectangle(room, room, Math.Max(1, box.Width - room * 2), Math.Max(1, box.Height - room * 2));
		}

		/// <summary>
		/// Paints a chart's box as the WPF version draws it: rounded, without an edge, in the window colour; while disabled, in
		/// the colour of a box that cannot be changed, as the disabled boxes beside it. The box's own background is
		/// transparent, so its corners show the page.
		/// </summary>
		/// <remarks>A disabled chart still shows what it plots, at <see cref="EngineHelper.DisabledOpacity"/>, so the page keeps its look.</remarks>
		public static void PaintChartBox(Graphics g, System.Windows.Forms.Control box)
		{
			var smoothing = g.SmoothingMode;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			var corner = (int)Math.Round(CornerRadius * JocysCom.ClassLibrary.Controls.ControlsHelper.DpiScale);
			using (var face = new SolidBrush(JocysCom.ClassLibrary.Controls.Themes.FormsTheme.FrameFace(box)))
			using (var path = RoundedRectangle(new Rectangle(0, 0, box.Width - 1, box.Height - 1), corner))
				g.FillPath(face, path);
			g.SmoothingMode = smoothing;
		}

		/// <summary>
		/// Rounds the corners of a control that fills its whole area, as the boxes beside it are rounded: what it drew at its
		/// corners is painted over, smoothly, with the colour behind it. Called from the control's Paint event, which comes after
		/// the control has drawn itself.
		/// </summary>
		public static void PaintRoundedCorners(Graphics g, System.Windows.Forms.Control control)
		{
			var smoothing = g.SmoothingMode;
			var offset = g.PixelOffsetMode;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.PixelOffsetMode = PixelOffsetMode.Half;
			var corner = (int)Math.Round(CornerRadius * JocysCom.ClassLibrary.Controls.ControlsHelper.DpiScale);
			var bounds = new Rectangle(0, 0, control.Width, control.Height);
			var behind = ColorBehind(control);
			using (var corners = new GraphicsPath(FillMode.Alternate))
			using (var face = RoundedRectangle(bounds, corner))
			using (var brush = new SolidBrush(behind))
			{
				corners.AddRectangle(bounds);
				corners.AddPath(face, false);
				g.FillPath(brush, corners);
			}
			g.PixelOffsetMode = offset;
			g.SmoothingMode = smoothing;
		}

		/// <summary>The colour a control stands on: the first of the controls round it that has a colour of its own, which a transparent panel does not.</summary>
		public static Color ColorBehind(System.Windows.Forms.Control control)
		{
			for (var c = control.Parent; c != null; c = c.Parent)
				if (c.BackColor.A == 255)
					return c.BackColor;
			return SystemColors.Control;
		}

		#endregion

		/// <summary>A status light in the colour given, as "#RRGGBB".</summary>
		/// <remarks>
		/// Drawn rather than kept as a picture, so a new state costs a colour rather than an image file,
		/// and every light is the same shape by construction instead of by whoever drew them agreeing.
		///
		/// Kept once made. A cell or a tab asks for one many times a second, and a bitmap made for a
		/// single paint is never given back.
		/// </remarks>
		/// <param name="hex">The colour, as "#RRGGBB" or "RRGGBB".</param>
		/// <param name="size">Width and height in pixels; when not given, a small icon's size on this screen.</param>
		public static Bitmap GetStatusIcon(string hex, int size = 0)
		{
			return GetStatusIcon(hex, hex, size);
		}
		
		/// <summary>A light in two colours, left half and right half.</summary>
		/// <remarks>
		/// A controller tab answers two questions at once - is a device of yours connected, and is there
		/// an emulated controller for a game to read - and one colour had to stand for both. So the state
		/// somebody most needs, which half is missing, was the one thing the light could not say, and the
		/// words underneath had to say it instead.
		///
		/// Two halves say it without words: your device on the left, the emulated controller on the right.
		/// Both green and it is working, and looks exactly as a single green light always did.
		/// </remarks>
		public static Bitmap GetStatusIcon(string leftHex, string rightHex, int size = 0)
		{
			// Drawn at the screen's size rather than enlarged after, so a light is as sharp at 150% as at 100%.
			if (size == 0)
				size = System.Windows.Forms.SystemInformation.SmallIconSize.Width;
			var key = leftHex + "|" + rightHex + "@" + size;
			lock (StatusIcons)
			{
				Bitmap kept;
				if (StatusIcons.TryGetValue(key, out kept))
					return kept;
				var made = DrawStatusIcon(leftHex, rightHex, size);
				StatusIcons[key] = made;
				return made;
			}
		}
		static Bitmap DrawStatusIcon(string leftHex, string rightHex, int size)
		{
			var left = ColorTranslator.FromHtml(leftHex.StartsWith("#") ? leftHex : "#" + leftHex);
			var right = ColorTranslator.FromHtml(rightHex.StartsWith("#") ? rightHex : "#" + rightHex);
			var image = new Bitmap(size, size);
			using (var g = Graphics.FromImage(image))
			{
				// A circle fourteen pixels across in the middle of sixteen, flat and without a line round it.
				var inset = Math.Max(1, size / 16);
				var circle = new Rectangle(inset, inset, size - inset * 2, size - inset * 2);
				g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
				g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
				using (var brush = new SolidBrush(right))
					g.FillEllipse(brush, circle);
				if (left != right)
				{
					// The left half is cleared first, so the right colour does not show through its soft edge.
					g.SetClip(new Rectangle(0, 0, size / 2, size));
					g.Clear(Color.Transparent);
					using (var brush = new SolidBrush(left))
						g.FillEllipse(brush, circle);
				}
			}
			return image;
		}

		/// <summary>Puts a picture in an image list under a name, at the list's size, with its soft edge as it was drawn.</summary>
		/// <remarks>
		/// A list given a bitmap copies it through <see cref="Bitmap.GetHbitmap()"/>, which lays every pixel that is only
		/// partly there over light grey. On a dark tab the soft edge of a light then showed as a pale ring, as though the
		/// circle had been cut out of a light picture.
		///
		/// A list given an icon keeps the icon's own see-through edge. <see cref="Bitmap.GetHicon"/> is no help: the
		/// colours it hands over are already darkened by their transparency, Windows darkens them again, and the ring turns
		/// dark instead. So the icon is written from the picture's own pixels (<see cref="ToIcon"/>), and the list draws it
		/// exactly as the picture drawn straight onto the tab, at every size.
		/// </remarks>
		public static void AddListImage(System.Windows.Forms.ImageList list, string key, Image image)
		{
			// The picture itself when it is the list's size already, otherwise a copy kept for next time: neither is let go here.
			var picture = (Bitmap)JocysCom.ClassLibrary.Controls.ControlsHelper.ScaleImage(image, list.ImageSize);
			// A list without a handle keeps the icon to copy later; one with a handle copies it at once, so the icon can go.
			if (!list.HandleCreated)
				_ = list.Handle;
			using (var icon = ToIcon(picture))
				list.Images.Add(key, icon);
		}

		/// <summary>An icon holding the picture's pixels exactly, each with its own transparency.</summary>
		/// <remarks>
		/// Written as an icon file in memory: one 32-bit image with its rows bottom first, then a mask set where a pixel
		/// is not there at all.
		/// </remarks>
		static Icon ToIcon(Bitmap picture)
		{
			var width = picture.Width;
			var height = picture.Height;
			var rows = new byte[height][];
			var data = picture.LockBits(new Rectangle(0, 0, width, height),
				System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			try
			{
				for (var y = 0; y < height; y++)
				{
					rows[y] = new byte[width * 4];
					System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, rows[y], 0, rows[y].Length);
				}
			}
			finally
			{
				picture.UnlockBits(data);
			}
			// A mask row is a whole number of four-byte words.
			var maskStride = (width + 31) / 32 * 4;
			var imageBytes = 40 + width * height * 4 + maskStride * height;
			using (var stream = new MemoryStream())
			using (var writer = new BinaryWriter(stream))
			{
				// The file header and its one entry: an icon, one image of 32 bits, starting after these 22 bytes.
				writer.Write((short)0);
				writer.Write((short)1);
				writer.Write((short)1);
				writer.Write((byte)width);
				writer.Write((byte)height);
				writer.Write((short)0);
				writer.Write((short)1);
				writer.Write((short)32);
				writer.Write(imageBytes);
				writer.Write(6 + 16);
				// The image header, twice the height as the mask follows the colours.
				writer.Write(40);
				writer.Write(width);
				writer.Write(height * 2);
				writer.Write((short)1);
				writer.Write((short)32);
				writer.Write(0);
				writer.Write(imageBytes - 40);
				writer.Write(0);
				writer.Write(0);
				writer.Write(0);
				writer.Write(0);
				for (var y = height - 1; y >= 0; y--)
					writer.Write(rows[y]);
				for (var y = height - 1; y >= 0; y--)
				{
					var mask = new byte[maskStride];
					for (var x = 0; x < width; x++)
						if (rows[y][x * 4 + 3] == 0)
							mask[x / 8] |= (byte)(0x80 >> (x % 8));
					writer.Write(mask);
				}
				writer.Flush();
				stream.Position = 0;
				return new Icon(stream, width, height);
			}
		}

		#endregion

		public static Bitmap GetOnlineIcon(bool online)
		{
			return online
				? GetStatusIcon(StatusGreen)
				: GetStatusIcon(StatusOff);
		}

		/// <summary>The icon of the port a device is attached through, or a blank of the same size.</summary>
		/// <remarks>
		/// One blank is kept and handed out again. A cell is drawn many times a second, and a bitmap made
		/// for a single paint is never given back.
		/// </remarks>
		/// <param name="connectionClass">The device class of the port, or empty when it is not known.</param>
		static readonly Dictionary<Guid, Bitmap> ConnectionClassIcons = new Dictionary<Guid, Bitmap>();

		public static Bitmap GetConnectionClassIcon(Guid connectionClass)
		{
			if (connectionClass == Guid.Empty)
				return BlankIcon;
			lock (ConnectionClassIcons)
			{
				Bitmap kept;
				if (ConnectionClassIcons.TryGetValue(connectionClass, out kept))
					return kept;
				var made = JocysCom.ClassLibrary.IO.DeviceDetector.GetClassIcon(connectionClass, BlankIcon.Width)?.ToBitmap() ?? BlankIcon;
				ConnectionClassIcons[connectionClass] = made;
				return made;
			}
		}

		private static readonly Bitmap BlankIcon = new Bitmap(
			System.Windows.Forms.SystemInformation.SmallIconSize.Width,
			System.Windows.Forms.SystemInformation.SmallIconSize.Height);

		#endregion

	}
}
