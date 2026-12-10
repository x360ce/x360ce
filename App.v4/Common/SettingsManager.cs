using SharpDX.DirectInput;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.App
{
	public partial class SettingsManager
	{

		// Products  - DInput Devices.
		// Programs  - Games of all Users.
		// Settings  - Links Product, Game and PadSettings.
		// Summaries - Summary of Settings of all Users.
		// UserControllers - Detail information about user Controllers.
		//
		//            [Vendor]    
		//             ↓
		//            [Product]   (export) → [Summaries]
		//                   ↓     ↑
		//  [PadSetting] ←  [Setting] → [Games] → (export) → [Programs]
		//

		/// <summary>The game the window shows and sets up: the one picked in the Game list, which every controller page shows.</summary>
		/// <remarks>Changed only by a pick, and at the start (<see cref="Global.SelectOpenGame"/>); the engine emulates <see cref="ActiveGame"/>.</remarks>
		public static UserGame CurrentGame;
		public static object CurrentGameLock = new object();

		internal static object OptionsLock = new object();

		public static event PropertyChangedEventHandler CurrentGame_PropertyChanged;

		/// <summary>
		/// The game the engine emulates now: the game in front, as another window comes to the front, or the one picked in the
		/// Game list (<see cref="Global.SelectOpenGame"/>). The list marks it "(Active)".
		/// </summary>
		public static UserGame ActiveGame { get { return _ActiveGame; } }
		static volatile UserGame _ActiveGame;

		/// <summary>Raised with no arguments when another game is emulated, and with its own when a property of the game emulated changes.</summary>
		public static event PropertyChangedEventHandler ActiveGame_PropertyChanged;

		/// <summary>Emulates a game: the engine reads its mappings from its next pass. Interface thread.</summary>
		public static void UpdateActiveGame(UserGame game)
		{
			lock (CurrentGameLock)
			{
				var old = _ActiveGame;
				if (Equals(game, old))
					return;
				if (old != null)
					old.PropertyChanged -= ActiveGameItem_PropertyChanged;
				if (game != null)
					game.PropertyChanged += ActiveGameItem_PropertyChanged;
				_ActiveGame = game;
				DInput.DeviceRouting.Refresh();
				ActiveGame_PropertyChanged?.Invoke(null, null);
			}
		}

		static void ActiveGameItem_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			ActiveGame_PropertyChanged?.Invoke(sender, e);
		}

		/// <summary>Shows a game in the window and emulates it, as a pick in the Game list does: until another window comes to the front.</summary>
		public static void UpdateCurrentGame(UserGame game)
		{
			lock (CurrentGameLock)
			{
				// The game being set up is the one tried out on the controller pages.
				UpdateActiveGame(game);
				// If nothing changed then...
				if (Equals(game, CurrentGame))
					return;
				// Detach event from old game.
				if (CurrentGame != null)
					CurrentGame.PropertyChanged -= CurrentGame_PropertyChanged;
				// Attach event to new game.
				if (game != null)
					game.PropertyChanged += CurrentGame_PropertyChanged;
				// Assing new game.
				CurrentGame = game;
				// Nobody may be listening: the main window lets go of this event while it closes, and
				// the foreground window keeps changing after that.
				CurrentGame_PropertyChanged?.Invoke(null, null);
				//// If pad controls not initializes yet then return.
				//if (PadControls == null)
				//	return;
				//// Update PAD Control.
				//foreach (var ps in PadControls)
				//{
				//	if (ps != null)
				//		ps.UpdateFromCurrentGame();
				//}
			}
		}

		/// <summary>x360ce Options</summary>
		/// <remarks>
		/// The engine reads options several times on every pass. Once they are loaded, reading them is one field
		/// read and takes no lock, so the engine never waits for the interface. The lock guards only the first
		/// load, and the options are published only once loaded, so nothing reads them half made.
		/// </remarks>
		public static XSettingsData<Options> OptionsData
		{
			get
			{
				var data = _OptionsData;
				if (data != null)
					return data;
				lock (OptionsLock)
				{
					if (_OptionsData == null)
					{
						data = new XSettingsData<Options>("Options.xml", "x360ce Options");
						data.Load();
						if (data.Items.Count == 0)
						{
							var o = new Options();
							data.Items.Add(o);
						}
						data.Items[0].InitDefaults();
						_OptionsData = data;
					}
					return _OptionsData;
				}
			}
		}
		public static volatile XSettingsData<Options> _OptionsData;

		public static Options Options { get { return OptionsData.Items[0]; } }

		internal static object AiOptionsLock = new object();

		/// <summary>The AI settings, in their own file: AI assistant access and the tunnel for ChatGPT on the web.</summary>
		public static XSettingsData<AiOptions> AiOptionsData
		{
			get
			{
				var data = _AiOptionsData;
				if (data != null)
					return data;
				lock (AiOptionsLock)
				{
					if (_AiOptionsData == null)
					{
						data = new XSettingsData<AiOptions>("AI.xml", "x360ce AI settings: AI assistant access, and the tunnel for ChatGPT on the web.");
						data.Load();
						if (data.Items.Count == 0)
							data.Items.Add(new AiOptions());
						_AiOptionsData = data;
					}
					return _AiOptionsData;
				}
			}
		}
		static volatile XSettingsData<AiOptions> _AiOptionsData;

		public static AiOptions AiOptions { get { return AiOptionsData.Items[0]; } }

		// Global settings.

		/// <summary>Programs - Default settings for most popular Games.</summary>
		/// <remarks>Used to create PDB file.</remarks>
		public static XSettingsData<Engine.Data.Program> Programs = new XSettingsData<Engine.Data.Program>("Programs.xml", "Default settings for most popular Games.");

		/// <summary>Summaries - Default PadSettings for most popular Game, Device and Controller combination.</summary>
		public static XSettingsData<Engine.Data.Summary> Summaries = new XSettingsData<Engine.Data.Summary>("Summaries.xml", "Default PadSettings for most popular Game, Device and Controller combination.");

		/// <summary>Presets - Default PadSettings for most popular Devices (Products).</summary>
		/// <remarks>The Most Popular list, filled from x360ce's controller database when it is shown; never stored (<see cref="X360ceDatabase.Presets"/>).</remarks>
		public static XSettingsData<Preset> Presets = new XSettingsData<Preset>("Presets.xml", "Default PadSettings for most popular Devices (Products).");

		/// <summary>MapNames - Most popular layouts for Games.</summary>
		public static XSettingsData<Layout> Layouts = new XSettingsData<Layout>("Layouts.xml", "Most popular layouts for Games.");

		/// <summary>Telemetry formats x360ce reads, and their official specifications.</summary>
		public static XSettingsData<Engine.Data.TelemetryFormat> TelemetryFormats = new XSettingsData<Engine.Data.TelemetryFormat>("TelemetryFormats.xml", "Telemetry formats x360ce reads.");
		public static XSettingsData<Engine.Data.TelemetryFormatSpec> TelemetryFormatSpecs = new XSettingsData<Engine.Data.TelemetryFormatSpec>("TelemetryFormatSpecs.xml", "Each telemetry format's official specifications.");

		/// <summary>Games x360ce helps send telemetry to its Wheel Telemetry plugin: each game's warnings and steps, the mods it needs and the files a plugin installs.</summary>
		public static XSettingsData<Engine.Data.TelemetryGame> TelemetryGames = new XSettingsData<Engine.Data.TelemetryGame>("TelemetryGames.xml", "Games x360ce helps send telemetry to its Wheel Telemetry plugin.");
		public static XSettingsData<Engine.Data.TelemetryGameStep> TelemetryGameSteps = new XSettingsData<Engine.Data.TelemetryGameStep>("TelemetryGameSteps.xml", "The warnings and the steps on each game's page. {Port} is the port on the page.");
		public static XSettingsData<Engine.Data.TelemetryGameMod> TelemetryGameMods = new XSettingsData<Engine.Data.TelemetryGameMod>("TelemetryGameMods.xml", "The mods each game needs, which x360ce downloads from their official sources and copies into the game's folder.");
		public static XSettingsData<Engine.Data.TelemetryGameFile> TelemetryGameFiles = new XSettingsData<Engine.Data.TelemetryGameFile>("TelemetryGameFiles.xml", "The files the Wheel Telemetry Games plugin installs into a game's folder. {Port} in a file is the port on the page.");

		// User settings.

		/// <summary>User Games.</summary>
		public static XSettingsData<Engine.Data.UserGame> UserGames = new XSettingsData<Engine.Data.UserGame>("UserGames.xml", "User Games.");

		/// <summary>User Devices. Contains hardware details about Direct Input Instances (Devices).</summary>
		public static XSettingsData<Engine.Data.UserDevice> UserDevices = new XSettingsData<Engine.Data.UserDevice>("UserDevices.xml", "User Devices (Direct Input).");


		/// <summary>User Instances. Map different Instance IDs to a single physical controller.</summary>
		public static XSettingsData<Engine.Data.UserInstance> UserInstances = new XSettingsData<Engine.Data.UserInstance>("UserInstances.xml", "User Controller Instances. Maps same device to multiple instance GUIDs it has on multiple PCs.");

		/// <summary>User Settings. Contains link between Game, DInput Device Instance, PadSetting and XInput Controller Index.</summary>
		public static XSettingsData<Engine.Data.UserSetting> UserSettings = new XSettingsData<Engine.Data.UserSetting>("UserSettings.xml", "User Settings.");

		// Property below is shared between User and Global settings:

		/// <summary>Contains PadSettings for Summaries, Presets and Settings.</summary>
		public static XSettingsData<Engine.Data.PadSetting> PadSettings = new XSettingsData<Engine.Data.PadSetting>("PadSettings.xml", "User and Preset PadSettings.");

		/// <summary>
		/// Update IsOnline value on the setting from the state for DirectInput Device.
		/// IsOnline will be set to "True" if device is connected, otherwise to "False".
		/// </summary>
		public static void RefreshDeviceIsOnlineValueOnSettings(params UserSetting[] settings)
		{
			foreach (var item in settings)
			{
				var device = GetDevice(item.InstanceGuid);
				var isOnline = device == null ? false : device.IsOnline;
				if (item.IsOnline != isOnline)
					item.IsOnline = isOnline;
			}
		}

		public static Engine.Data.UserSetting GetSetting(Guid instanceGuid, string fileName)
		{
			// Read a snapshot. Locking here would not exclude a change arriving through
			// the list itself, and holding a lock across a query puts the interface behind
			// the device thread.
			return UserSettings.ItemsToArraySynchronized().FirstOrDefault(x =>
					x.InstanceGuid.Equals(instanceGuid) &&
					string.Compare(x.FileName, fileName, true) == 0
				);
		}

		/// <summary>The devices a game uses: on a row of the game mapped to a controller, ticked in the tab's list and on the Devices page.</summary>
		/// <remarks>A device unticked in either list takes part in nothing, so it is not hidden from games either.</remarks>
		public static UserDevice[] GetMappedDevices(string fileName, bool includeOffline = false)
		{
			// Get all mapped user instances.
			var instanceGuids = UserSettings.ItemsToArraySynchronized()
				// Filter by game.
				.Where(x => string.Compare(x.FileName, fileName, true) == 0)
				// Include only mapped devices, on rows ticked in the tab's list.
				.Where(x => x.MapTo > (int)MapTo.None && x.IsEnabled)
				// Select device instances only.
				.Select(x => x.InstanceGuid)
				.ToArray();
			// Get all connected devices.
			var userDevices = UserDevices.ItemsToArraySynchronized()
				// Filter by instance, ticked on the Devices page.
				.Where(x => instanceGuids.Contains(x.InstanceGuid) && x.IsEnabled)
				// Include only currently connected devices.
				.Where(x => includeOffline || x.IsOnline)
				.ToArray();
			return userDevices;
		}

		/// <summary>
		/// Get settings by file name and optionally filter by mapped to XInput controller.
		/// </summary>
		public static List<UserSetting> GetSettings(string fileName, MapTo? mapTo = null)
		{
			return UserSettings.ItemsToArraySynchronized()
				// Filter by game.
				.Where(x => string.Compare(x.FileName, fileName, true) == 0)
				// Filter by map.
				.Where(x => !mapTo.HasValue || x.MapTo == (int)mapTo.Value)
				.ToList();
		}

		public static UserDevice GetDevice(Guid instanceGuid)
		{
			return UserDevices.ItemsToArraySynchronized().FirstOrDefault(x =>
				x.InstanceGuid.Equals(instanceGuid));
		}

		/// <summary>The settings stored with this checksum, else x360ce's controller database's; null when neither has them.</summary>
		/// <remarks>The database's settings are not stored until a controller uses one: the Most Popular list reads them from it.</remarks>
		public static PadSetting GetPadSetting(Guid padSettingChecksum)
		{
			// Convert to array in order to prevent selection while modified.
			return PadSettings.ItemsToArraySynchronized()
				.FirstOrDefault(x => x.PadSettingChecksum.Equals(padSettingChecksum))
				?? X360ceDatabase.GetSetting(padSettingChecksum);
		}

		public static List<UserDevice> GetDevices(string fileName, MapTo mapTo)
		{
			var settings = GetSettings(fileName);
			// Get all mapped to specific index.
			var instances = settings
				.Where(x => x.MapTo == (int)mapTo)
				.Select(x => x.InstanceGuid).ToArray();
			var devices = UserDevices.ItemsToArraySynchronized()
				.Where(x => instances.Contains(x.InstanceGuid))
				.ToList();
			// Return available devices.
			return devices;
		}

		static object saveReadFileLock = new object();

		#region Load and Validate Data

		public static void Load(TaskScheduler so = null)
		{
			// Make sure that all GridViews are updated on the same thread as MainForm when data changes.
			// For example User devices will be removed and added on separate thread.
			UserSettings.Items.SynchronizingObject = so;
			Summaries.Items.SynchronizingObject = so;
			UserDevices.Items.SynchronizingObject = so;
			UserGames.Items.SynchronizingObject = so;
			UserInstances.Items.SynchronizingObject = so;
			Layouts.Items.SynchronizingObject = so;
			Programs.Items.SynchronizingObject = so;
			Presets.Items.SynchronizingObject = so;
			PadSettings.Items.SynchronizingObject = so;
			//SettingsManager.Current.NotifySettingsChange = NotifySettingsChange;
			UserSettings.ValidateData = UserSettings_ValidateData;
			UserSettings.Load();
			Summaries.Load();
			// Make sure that data will be filtered before loading.
			// Note: Make sure to load Programs before Games.
			Programs.ValidateData = Programs_ValidateData;
			Programs.Load();
			// Make sure that data will be filtered before loading.
			UserGames.ValidateData = Games_ValidateData;
			UserGames.Load();
			// Make sure that data will be filtered before loading.
			Layouts.ValidateData = Layouts_ValidateData;
			Layouts.Load();
			// x360ce's own data, which no one edits: read from the copy this program carries each time, so a new version's games,
			// steps and columns reach a person who ran an older one, whose settings folder may hold an older copy.
			TelemetryFormats.ResetToDefault();
			TelemetryFormatSpecs.ResetToDefault();
			TelemetryGames.ResetToDefault();
			TelemetryGameSteps.ResetToDefault();
			TelemetryGameMods.ResetToDefault();
			TelemetryGameFiles.ResetToDefault();
			PadSettings.ValidateData = PadSettings_ValidateData;
			PadSettings.Load();
			UserDevices.Load();
			// Update DataGrids asynchronously in order not to freeze interface during device detection/update.
			UserDevices.Items.AsynchronousInvoke = true;
			UserInstances.Load();
			OptionsData.Items.SynchronizingObject = so;
			// From here on the engine's routing follows the mappings and the settings they point at.
			DInput.DeviceRouting.Watch();
		}

		static IList<Engine.Data.UserSetting> UserSettings_ValidateData(IList<Engine.Data.UserSetting> items)
		{
			for (int i = 0; i < items.Count; i++)
			{
				var item = items[i];
				// If setting is not set then...
				if (item.SettingId == Guid.Empty)
					// Assign unique id because it must be linked with other records.
					item.SettingId = Guid.NewGuid();
			}
			return items;
		}

		static IList<PadSetting> PadSettings_ValidateData(IList<PadSetting> items)
		{
			UpdateOldDefaultMotorPeriods(items, UserSettings.Items);
			return items;
		}

		/// <summary>The motor periods versions before 4.23 gave a new mapping.</summary>
		public const string OldDefaultLeftMotorPeriod = "60";
		public const string OldDefaultRightMotorPeriod = "120";

		/// <summary>Gives the settings a person's own mappings use the current default motor periods, where they still carry the old ones.</summary>
		/// <remarks>
		/// The left motor is the low-frequency one and the right the high-frequency one, so the left
		/// period is the longer. The form writes the defaults into every mapping it saves, so changing
		/// the defaults alone would reach nobody who already had a controller set up. The exact old
		/// pair is what somebody who never touched the sliders has, and nobody chooses that pair on
		/// purpose; it becomes the current pair, and anything else is left as it was set.
		///
		/// Only settings a mapping of this person's points at are updated, and the mapping is given
		/// them as a copy with the new pair, under the copy's own checksum. The settings it points at
		/// stay as they are: a mapping loaded from a preset points at the preset's own settings, and
		/// the Load Preset lists find those by the checksum the server knows them by.
		/// </remarks>
		/// <param name="padSettings">The stored settings; the copies are added to it.</param>
		/// <param name="settings">The person's mappings.</param>
		/// <returns>How many settings were updated.</returns>
		public static int UpdateOldDefaultMotorPeriods(IList<PadSetting> padSettings, IList<UserSetting> settings)
		{
			var updated = 0;
			foreach (var ps in padSettings.ToArray())
			{
				if (ps.LeftMotorPeriod != OldDefaultLeftMotorPeriod || ps.RightMotorPeriod != OldDefaultRightMotorPeriod)
					continue;
				var was = ps.PadSettingChecksum;
				var users = settings.Where(x => x.PadSettingChecksum == was).ToList();
				if (users.Count == 0)
					continue;
				var copy = new PadSetting();
				JocysCom.ClassLibrary.Runtime.RuntimeHelper.CopyDataMembers(ps, copy);
				copy.LeftMotorPeriod = SettingName.DefaultLeftMotorPeriod;
				copy.RightMotorPeriod = SettingName.DefaultRightMotorPeriod;
				copy.PadSettingChecksum = copy.CleanAndGetCheckSum();
				if (!padSettings.Any(x => x.PadSettingChecksum == copy.PadSettingChecksum))
					padSettings.Add(copy);
				foreach (var user in users)
					user.PadSettingChecksum = copy.PadSettingChecksum;
				updated++;
			}
			return updated;
		}

		static IList<Engine.Data.Program> Programs_ValidateData(IList<Engine.Data.Program> items)
		{
			// Make sure default settings have unique by file name.
			var distinctItems = items
				.GroupBy(p => p.FileName.ToLower())
				.Select(g => g.First())
				.ToList();
			return distinctItems;
		}

		static IList<Engine.Data.Layout> Layouts_ValidateData(IList<Engine.Data.Layout> items)
		{
			var def = Guid.Empty;
			var defaultItem = items.FirstOrDefault(x => x.Id == def);
			// If default item was not found then...
			if (defaultItem == null)
			{
				var item = new Layout();
				item.Id = def;
				item.Name = "Default";
				item.ButtonA = "A Button";
				item.ButtonB = "B Button";
				item.ButtonBack = "Back";
				item.ButtonGuide = "Guide";
				item.ButtonStart = "Start";
				item.ButtonX = "X Button";
				item.ButtonY = "Y Button";
				item.DPad = "D-Pad";
				item.DPadDown = "D-Pad Down";
				item.DPadLeft = "D-Pad Left";
				item.DPadRight = "D-Pad Right";
				item.DPadUp = "D-Pad Up";
				item.LeftShoulder = "Bumper";
				item.LeftThumbAxisX = "Stick Axis X";
				item.LeftThumbAxisY = "Stick Axis Y";
				item.LeftThumbButton = "Stick Button";
				item.LeftThumbDown = "Stick Down";
				item.LeftThumbLeft = "Stick Left";
				item.LeftThumbRight = "Stick Right";
				item.LeftThumbUp = "Stick Up";
				item.LeftTrigger = "Trigger";
				item.RightShoulder = "Bumper";
				item.RightThumbAxisX = "Stick Axis X";
				item.RightThumbAxisY = "Stick Axis Y";
				item.RightThumbButton = "Stick Button";
				item.RightThumbDown = "Stick Down";
				item.RightThumbLeft = "Stick Left";
				item.RightThumbRight = "Stick Right";
				item.RightThumbUp = "Stick Up";
				item.RightTrigger = "Trigger";
				items.Add(item);
			}
			return items;
		}

		static IList<Engine.Data.UserGame> Games_ValidateData(IList<Engine.Data.UserGame> items)
		{
			// Make sure default settings have unique by file name.
			var distinctItems = items
				.GroupBy(p => p.FileName.ToLower())
				.Select(g => g.First())
				.ToList();

			// Check if current application doesn't exist in the list then...
			var appFile = new FileInfo(Application.ExecutablePath);
			var appItem = distinctItems.FirstOrDefault(x => string.Compare(x.FileName, appFile.Name, true) == 0);
			if (appItem == null)
			{
				// Add x360ce.exe
				var scanner = new XInputMaskScanner();
				var item = scanner.FromDisk(appFile.FullName);
				var program = Programs.Items.FirstOrDefault(x => string.Compare(x.FileName, appFile.Name, true) == 0);
				item.LoadDefault(program);
				// Append to top.
				distinctItems.Insert(0, item);
			}
			else
			{
				appItem.FullPath = appFile.FullName;
				// Make sure it is on top.
				if (distinctItems.IndexOf(appItem) > 0)
				{
					distinctItems.Remove(appItem);
					distinctItems.Insert(0, appItem);
				}
			}
			for (int i = 0; i < distinctItems.Count; i++)
			{
				var item = distinctItems[i];
				// If emulation is enabled but type is not set, then set to virtual (one which can be done by this app).
				if (item.EnableMask > 0 && item.EmulationType == (int)EmulationType.None)
					item.EmulationType = (int)EmulationType.Virtual;
			}
			return distinctItems;
		}

		#endregion

		/// <summary>Writes the program and game lists, and says so when it cannot rather than ending the program.</summary>
		public static void Save()
		{
			SaveOrAsk(() =>
			{
				lock (saveReadFileLock)
				{
					Programs.Save();
					UserGames.Save();
				}
			});
		}

		/// <summary>
		/// Runs a save, and when a file cannot be written asks whether to try again, save into this
		/// user's own folder, or leave it, rather than ending the program.
		/// </summary>
		/// <remarks>
		/// Saving fails for reasons that have nothing to do with this program: the file
		/// is open in something else for a moment, or it belongs to another Windows
		/// account. The second one is not rare. C:\ProgramData lets anybody create a
		/// file and only its creator change it afterwards, so on a machine where an
		/// installer or another account wrote the settings first, every later user can
		/// read them and none can save. Users reported that as a crash, which is the
		/// worst of both: the setting is lost and so is everything else unsaved.
		///
		/// Retry comes first because a file held for a moment is the cheaper
		/// explanation, and trying again costs nothing.
		/// </remarks>
		public static void SaveOrAsk(Action save)
		{
			while (true)
			{
				try
				{
					save();
					return;
				}
				catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
				{
					var answer = AskAfterFailedSave(ex);
					if (answer == DialogResult.Retry)
						continue;
					if (answer == DialogResult.Yes && MoveSettingsToUserFolder())
						continue;
					return;
				}
			}
		}

		/// <summary>Asks what to do about a save that failed: Retry, Yes to use this user's own folder, or anything else to leave it. A test replaces it, since the real one opens a window.</summary>
		public static Func<Exception, DialogResult> AskAfterFailedSave = AskAboutFailedSave;

		/// <summary>Tells the person what stopped the save, and what can be done now.</summary>
		private static DialogResult AskAboutFailedSave(Exception ex)
		{
			var current = EngineHelper.AppDataPath;
			var mine = SettingsLocation.User();
			var text = "Your settings could not be saved." + Environment.NewLine + Environment.NewLine +
				ex.Message + Environment.NewLine + Environment.NewLine +
				"They are kept in:" + Environment.NewLine + current + Environment.NewLine + Environment.NewLine +
				"A file there can belong to another Windows account, which Windows will not " +
				"let this one change. Your own folder is never closed to you:" + Environment.NewLine +
				mine.Path;
			var form = new JocysCom.ClassLibrary.Controls.MessageBoxForm();
			form.StartPosition = FormStartPosition.CenterParent;
			JocysCom.ClassLibrary.Controls.ControlsHelper.CheckTopMost(form);
			var answer = form.ShowForm(text, "Settings not saved",
				MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning,
				MessageBoxDefaultButton.Button1,
				new[] { "&Try again", "&Use my own folder", "&Not now" });
			form.Dispose();
			return answer == DialogResult.No ? DialogResult.Yes : answer;
		}

		/// <summary>Carries the settings into this user's own folder and saves there from now on.</summary>
		private static bool MoveSettingsToUserFolder()
		{
			var mine = SettingsLocation.User();
			var result = SettingsTransfer.Run(
				System.IO.Path.Combine(EngineHelper.AppDataPath, "Settings"),
				System.IO.Path.Combine(mine.Path, "Settings"),
				SettingsTransferMode.Copy);
			if (!result.Success)
			{
				JocysCom.ClassLibrary.Controls.MessageBoxForm.Show(
					"The settings could not be carried over, so nothing was changed." +
					Environment.NewLine + Environment.NewLine + result.Problem,
					"Settings not moved", MessageBoxButtons.OK, MessageBoxIcon.Error);
				return false;
			}
			// Copied rather than moved: the originals stay where an older version of the
			// program still looks for them, and this account writes its own from now on.
			SettingsLocation.Preference = mine.Key;
			EngineHelper.AppDataPath = mine.Path;
			ReloadSettingsFiles();
			return true;
		}

		/// <summary>Points every settings file at the folder now in use.</summary>
		/// <remarks>
		/// Each file worked its path out when it was created, from the folder chosen at
		/// startup. Moving the settings without telling them all would leave the ones
		/// nobody remembered still writing to the folder that refused the save.
		/// </remarks>
		internal static void ReloadSettingsFiles()
		{
			OptionsData.Rebase();
			AiOptionsData.Rebase();
			Programs.Rebase();
			Summaries.Rebase();
			Presets.Rebase();
			Layouts.Rebase();
			UserGames.Rebase();
			UserDevices.Rebase();
			UserInstances.Rebase();
			UserSettings.Rebase();
			PadSettings.Rebase();
			Plugins.PluginSettings.Current.Rebase();
			// The AI assistant access log lives beside the settings, so it moves with them.
			JocysCom.ClassLibrary.Mcp.McpLog.Folder = EngineHelper.AppDataPath;
		}

		/// <summary>The listed game a file added by hand would take over, when that game's own file is still in place elsewhere.</summary>
		/// <remarks>
		/// One entry per file name is the rule: every copy of a program on the machine shares one
		/// configuration, and the scanner, the program's own entry and a moved game all rely on it.
		/// A second entry under the same name is made only on request, and the request is only worth
		/// asking for when it can mean something: the file already listed under that name is still
		/// there, in another folder. An entry whose file is gone is the same game moved, and is taken
		/// over without a question. Null means there is nothing to ask.
		/// </remarks>
		public static UserGame OtherGameWithSameName(string fullPath)
		{
			var fi = new FileInfo(fullPath);
			return UserGames.ItemsToArraySynchronized().FirstOrDefault(x =>
				string.Equals(x.FileName, fi.Name, StringComparison.OrdinalIgnoreCase)
				&& !string.Equals(x.FullPath, fi.FullName, StringComparison.OrdinalIgnoreCase)
				&& File.Exists(x.FullPath));
		}

		/// <summary>The name a game is listed under; the folder is added only where another entry reads the same.</summary>
		public static string DisplayNameInList(UserGame game)
		{
			var name = game.DisplayName;
			var twin = UserGames.ItemsToArraySynchronized()
				.Any(x => !ReferenceEquals(x, game) && string.Equals(x.DisplayName, name, StringComparison.OrdinalIgnoreCase));
			if (!twin || string.IsNullOrEmpty(game.FullPath))
				return name;
			var folder = Path.GetFileName(Path.GetDirectoryName(game.FullPath));
			return string.IsNullOrEmpty(folder) ? name : name + " (" + folder + ")";
		}

		public static UserGame ProcessExecutable(string filePath)
		{
			var fi = new FileInfo(filePath);
			if (!fi.Exists)
				return null;
			// Check if item already exists.
			var game = UserGames.Items.FirstOrDefault(x => x.FileName.ToLower() == fi.Name.ToLower());
			if (game == null)
			{
				var scanner = new XInputMaskScanner();
				game = scanner.FromDisk(fi.FullName);
				// Load default settings.
				var program = Programs.Items.FirstOrDefault(x => x.FileName.ToLower() == game.FileName.ToLower());
				game.LoadDefault(program);
				UserGames.Items.Add(game);
			}
			else
			{
				game.FullPath = fi.FullName;
			}
			Save();
			return game;
		}

		#region Static Version

		#region Constants

		public const string MappingsSection = "Mappings";

		#endregion // Constants

		#region Member Variables
		static SettingsManager _current;
		#endregion // Member Variables

		#region Public Methods

		/// <summary>
		/// The stored value a slider at 100 stands for, for the settings a slider shows as a percentage
		/// of their range; 0 where the slider shows the value itself.
		/// </summary>
		/// <remarks>Motor periods are 4 ms a step, so every motor period preset lands on a step.</remarks>
		public static int TrackBarFullScale(string key)
		{
			if (key == SettingName.AxisToDPadDeadZone || key == SettingName.AxisToDPadOffset || key == SettingName.LeftTriggerDeadZone || key == SettingName.RightTriggerDeadZone)
				return 256;
			if (key == SettingName.LeftMotorPeriod || key == SettingName.RightMotorPeriod)
				return 400;
			if (key == SettingName.LeftThumbDeadZoneX || key == SettingName.LeftThumbDeadZoneY || key == SettingName.RightThumbDeadZoneX || key == SettingName.RightThumbDeadZoneY)
				return Int16.MaxValue;
			return 0;
		}

		/// <summary>
		/// Adds an entry in the control-setting map, generates a tool-tip for the setting.
		/// </summary>
		/// <param name="setting">The name of the setting.</param>
		/// <param name="control">The control used to edit the setting.</param>
		static public void AddMap<T>(Expression<Func<T, object>> setting, Control control)
		{
			// Get the member expression
			var me = setting.Body as MemberExpression ?? ((UnaryExpression)setting.Body).Operand as MemberExpression;
			// Get the property
			var prop = (PropertyInfo)me.Member;
			// Get the setting name by reading the property
			//var keyName = prop.Name;
			// Get the description attribute
			var descAttr = GetCustomAttribute<DescriptionAttribute>(prop);
			var desc = descAttr?.Description ?? string.Empty;
			// Get the default value attribute
			var dvalAttr = GetCustomAttribute<DefaultValueAttribute>(prop);
			// The setting says what it is for; that belongs on the control itself, where a screen
			// reader, the header help and the exported navigation tree all read it from one place.
			// Anything named deliberately elsewhere keeps its own words.
			if (string.IsNullOrEmpty(control.AccessibleDescription))
				control.AccessibleDescription = desc;
			var item = new SettingsMapItem();
			//item.IniSection = sectionName;
			//item.MapTo = mapTo;
			//item.IniKey = keyName;
			item.Control = control;
			item.PropertyName = prop.Name;
			item.DefaultValue = dvalAttr?.Value;
			item.Property = prop;
			// Add to the map
			Current.SettingsMap.Add(item);
		}

		static public SettingsMapItem AddMap<T>(string sectionName, Expression<Func<T>> setting, Control control, MapTo mapTo = MapTo.None, MapCode code = default)
		{
			// Get the member expression
			var me = (MemberExpression)setting.Body;
			// Get the property
			var prop = (PropertyInfo)me.Member;
			// Get the setting name by reading the property
			var keyName = (string)prop.GetValue(null, null);
			if (string.IsNullOrEmpty(keyName))
			{
				keyName = prop.Name;
			}
			// Get the description attribute
			var descAttr = GetCustomAttribute<DescriptionAttribute>(prop);
			var desc = descAttr != null ? descAttr.Description : string.Empty;
			// Get the default value attribute
			var dvalAttr = GetCustomAttribute<DefaultValueAttribute>(prop);
			var dval = (string)(descAttr != null ? dvalAttr.Value : null);
			// A slider that shows the setting as a percentage says so. Otherwise its 0 to 100 reads as
			// the setting's own range, and a value taken from the description, such as 160 ms, is refused.
			var fullScale = control is TrackBar ? TrackBarFullScale(keyName) : 0;
			if (fullScale > 0)
				desc = (desc + " The slider shows it as a percentage: 100 is " + fullScale + ".").Trim();
			// The setting says what it is for; that belongs on the control itself, where a screen
			// reader, the header help and the exported navigation tree all read it from one place.
			// Anything named deliberately elsewhere keeps its own words.
			if (string.IsNullOrEmpty(control.AccessibleDescription))
				control.AccessibleDescription = desc;
			var item = new SettingsMapItem();
			item.IniSection = sectionName;
			item.IniKey = keyName;
			item.Code = code;
			item.Control = control;
			item.MapTo = mapTo;
			item.PropertyName = prop.Name;
			item.DefaultValue = dval;
			item.Property = prop;
			// Add to the map
			Current.SettingsMap.Add(item);
			return item;
		}

		#endregion // Public Methods

		#region Public Properties
		/// <summary>
		/// Gets the SettingManager singleton instance.
		/// </summary>
		public static SettingsManager Current
		{
			get { return _current = _current ?? new SettingsManager(); }
		}
		#endregion // Public Properties
		#endregion // Static Version
		#region Instance Version

		public SettingsManager()
		{
		}

		public int saveCount = 0;
		public int loadCount = 0;

		public event EventHandler<SettingEventArgs> ConfigLoaded;

		/// <summary>
		/// Link control with INI key. Value/Text of control will be automatically tracked and INI file updated.
		/// </summary>
		object settingsMapLock = new object();

		List<SettingsMapItem> _SettingsMap;
		public List<SettingsMapItem> SettingsMap
		{
			get
			{
				lock (settingsMapLock)
				{
					if (_SettingsMap == null)
					{
						_SettingsMap = new List<SettingsMapItem>();
					}
					return _SettingsMap;
				}
			}
		}



		static private T GetCustomAttribute<T>(PropertyInfo prop)
		{
			if (prop == null)
			{
				return default(T);
			}

			return (T)prop.GetCustomAttributes(typeof(T), false).FirstOrDefault();
		}

		public void SetComboBoxValue(ComboBox cbx, string text)
		{
			// While a box is holding an expression, a control name is written into it at the cursor
			// rather than replacing what is there. Both the list and the recorder arrive here, so both
			// keep working while an expression is being typed, and neither needed changing.
			if (Controls.MapExpressionToggle.InsertControlName(cbx, text))
				return;
			// Remove value from other box.
			var controls = SettingsMap.Select(x => x.Control).ToArray();
			foreach (Control control in controls)
			{
				if (
					// Control is ComboBox.
					control is ComboBox
					// controls belong to same parent.
					&& cbx.Parent == control.Parent
					// This is not same control.
					&& control != cbx
					// Text value is same.
					&& control.Text == text
					// Text value is not empty.
					&& !string.IsNullOrEmpty(text))
				{
					((ComboBox)control).SelectedIndex = -1;
					((ComboBox)control).Items.Clear();
					//SaveSettings(control);
				}
			}
			ShowComboBoxValue(cbx, text);
		}

		/// <summary>Shows a mapping in its box and leaves every other box as it is.</summary>
		/// <remarks>
		/// Taking a control off the other boxes is for a control chosen by hand. A loaded preset is
		/// shown as it was saved: it may map one control twice, and clearing a box here emptied a
		/// mapping the preset holds.
		/// </remarks>
		internal static void ShowComboBoxValue(ComboBox cbx, string text)
		{
			// Filled again, the box reports a change to everything watching it, a dead zone among them.
			if (cbx.SelectedIndex == 0 && cbx.Items.Count == 1 && cbx.Items[0] as string == text)
				return;
			cbx.Items.Clear();
			cbx.Items.Add(text);
			cbx.SelectedIndex = 0;
		}

		#region Load Settings

		/// <summary>
		/// Read setting from INI file into windows form control.
		/// </summary>
		public void LoadSetting(Control control, string key = null, string value = null)
		{
			if (key != null && (
				key == SettingName.HookMode ||
				key.EndsWith(SettingName.GamePadType) ||
				key.EndsWith(SettingName.ForceType) ||
				key.EndsWith(SettingName.LeftMotorDirection) ||
				key.EndsWith(SettingName.RightMotorDirection) ||
				key.EndsWith(SettingName.PassThroughIndex) ||
				key.EndsWith(SettingName.CombinedIndex) ||
				key.EndsWith(SettingName.WheelRange) ||
				SettingName.IsMouseChoice(key)
				)
			)
			{
				var cbx = (ComboBox)control;
				// The Mouse page's Button list holds a keyboard key, or a device's button past the mouse's, as one item added to it.
				if (SettingName.IsMouseChoice(key) && Controls.MouseStickUserControl.ShowOther(cbx, value))
					return;
				for (int i = 0; i < cbx.Items.Count; i++)
				{
					if (cbx.Items[i] is KeyValuePair)
					{
						var kv = (KeyValuePair)cbx.Items[i];
						if (kv.Value == value)
						{
							cbx.SelectedIndex = i;
							break;
						}
					}
					else
					{
						var kv = System.Convert.ToInt32(cbx.Items[i]);
						if (kv.ToString() == value)
						{
							cbx.SelectedIndex = i;
							break;
						}
					}
				}
			}
			// If DI menu strip attached.
			else if (control is ComboBox)
			{
				var cbx = (ComboBox)control;
				// A stored expression puts its row into expression mode, so what a person sees matches
				// what is saved. Without this, a mapping written as a function would open showing an
				// empty dropdown and the next save would replace it with nothing.
				if (Controls.MapExpressionToggle.ShowExpression(cbx, value))
					return;
				var map = SettingsMap.FirstOrDefault(x => x.Control == control);
				if (map != null && map.Code != default)
				{
					var text = SettingsConverter.FromIniValue(value, map.Code);
					ShowComboBoxValue(cbx, text);
				}
				else
				{
					control.Text = value;
				}
			}
			else if (control is TextBox)
			{
				// if setting is read-only.
				if (key == SettingName.ProductName)
					return;
				if (key == SettingName.ProductGuid)
					return;
				if (key == SettingName.InstanceGuid)
					return;
				control.Text = value;
			}
			else if (control is NumericUpDown)
			{
				var nud = (NumericUpDown)control;
				decimal n = 0;
				decimal.TryParse(value, out n);
				if (n < nud.Minimum)
					n = nud.Minimum;
				if (n > nud.Maximum)
					n = nud.Maximum;
				nud.Value = n;
			}
			else if (control is TrackBar)
			{
				TrackBar tc = (TrackBar)control;
				int n = 0;
				int.TryParse(value, out n);
				if (key == SettingName.AxisToDPadDeadZone && value == "")
					n = 256;
				var fullScale = TrackBarFullScale(key);
				if (fullScale > 0)
					n = System.Convert.ToInt32((float)n / fullScale * 100F);
				if (n < tc.Minimum)
					n = tc.Minimum;
				if (n > tc.Maximum)
					n = tc.Maximum;
				tc.Value = n;
			}
			else if (control is CheckBox)
			{
				CheckBox tc = (CheckBox)control;
				int n = 0;
				int.TryParse(value, out n);
				tc.Checked = n != 0;
			}
		}

		#endregion

		#region Save Settings

		public string GetSettingValue(Control control)
		{
			return GetSettingValue(SettingsMap.First(x => x.Control == control));
		}

		/// <summary>The value a mapped box holds, as its setting stores it.</summary>
		/// <remarks>Given the box's map, so a page read box by box does not look each one up in the whole map.</remarks>
		public string GetSettingValue(SettingsMapItem item)
		{
			var control = item.Control;
			string key = item.IniPath.Split('\\')[1];
			string v = string.Empty;
			if (key == SettingName.HookMode ||
				key.EndsWith(SettingName.GamePadType) ||
				key.EndsWith(SettingName.ForceType) ||
				key.EndsWith(SettingName.LeftMotorDirection) ||
				key.EndsWith(SettingName.RightMotorDirection) ||
				key.EndsWith(SettingName.PassThroughIndex) ||
				key.EndsWith(SettingName.CombinedIndex) ||
				key.EndsWith(SettingName.WheelRange) ||
				SettingName.IsMouseChoice(key))
			{
				var v1 = ((ComboBox)control).SelectedItem;
				if (v1 == null)
				{ v = "0"; }
				else if (v1 is KeyValuePair)
				{ v = ((KeyValuePair)v1).Value; }
				else
				{ v = System.Convert.ToInt32(v1).ToString(); }
			}
			// If DI menu strip attached.
			else if (control is ComboBox)
			{
				if (item.Code != default)
				{
					// A formula is stored exactly as it was typed. What follows translates the name of
					// one control into how that control is stored, and a formula is not the name of a
					// control, so putting it through that turns it into nothing and the row silently
					// reverts to whatever it was mapped to before.
					if (MapExpression.IsExpression(control.Text))
						return control.Text.Trim();
					v = SettingsConverter.ToIniValue(control.Text, item.Code);
					// make sure that disabled button value is "0".
					if (SettingName.IsButton(key) && string.IsNullOrEmpty(v))
						v = "0";
				}
				else
				{
					v = control.Text;
				}
			}
			else if (control is TextBox)
			{
				// if setting is read-only.
				if (key == SettingName.InstanceGuid || key == SettingName.ProductGuid)
				{
					v = string.IsNullOrEmpty(control.Text) ? Guid.Empty.ToString("D") : control.Text;
				}
				else
					v = control.Text;
			}
			else if (control is NumericUpDown)
			{
				NumericUpDown nud = (NumericUpDown)control;
				v = nud.Value.ToString();
			}
			else if (control is TrackBar)
			{
				TrackBar tc = (TrackBar)control;
				var fullScale = TrackBarFullScale(key);
				v = fullScale > 0
					? System.Convert.ToInt32((float)tc.Value / 100F * fullScale).ToString()
					: tc.Value.ToString();
			}
			else if (control is CheckBox)
			{
				CheckBox tc = (CheckBox)control;
				v = tc.Checked ? "1" : "0";
			}
			else if (control is DataGridView)
			{
				var grid = (DataGridView)control;
				if (grid.Enabled)
				{
					var data = grid.Rows.Cast<DataGridViewRow>().Where(x => x.Visible).Select(x => x.DataBoundItem as UserSetting)
						// Make sure that only enabled controllers are added.
						.Where(x => x != null && x.IsEnabled).ToArray();
					data = FilterSettings(data);
					var sections = data.Select(x => GetInstanceSection(x.InstanceGuid)).ToArray();
					// x360ce.dll must combine devices separated by comma.
					//v = string.Join(",", sections);
					// Use backwards compatible mode (one device at the time).
					v = sections.FirstOrDefault() ?? "";
					// Note: Must code device combine workaround.
				}
				else
				{
					v = "AUTO";
				}
			}
			return v;
		}

		public static UserSetting[] FilterSettings(UserSetting[] settings)
		{
			// Make sure that non-supported keyboard, mouse and plugin devices are excluded: the library reads DirectInput only.
			var exludeTypes = new[]
			{
				(int)SharpDX.DirectInput.DeviceType.Mouse,
				(int)SharpDX.DirectInput.DeviceType.Keyboard,
			};
			return settings
				.Where(x => !exludeTypes.Contains(x.DeviceType) && !IsPluginDevice(x.InstanceGuid))
				.ToArray();
		}

		/// <summary>Whether the device of this instance is one a plugin adds.</summary>
		static bool IsPluginDevice(Guid instanceGuid)
		{
			var device = GetDevice(instanceGuid);
			return device != null && device.InputSourceType == (int)InputSourceType.Plugin;
		}

		#endregion

		static Guid GetInstanceGuid(MapTo mapTo)
		{
			var guidString = Current.SettingsMap.First(x => x.MapTo == mapTo && x.IniKey == SettingName.InstanceGuid).Control.Text;
			// If instanceGuid value is not a GUID then exit.
			if (!EngineHelper.IsGuid(guidString))
				return Guid.Empty;
			Guid ig = new Guid(guidString);
			return ig;
		}

		static string GetInstanceSection(MapTo mapTo)
		{
			var ig = GetInstanceGuid(mapTo);
			// If InstanceGuid value is empty then exit.
			if (ig.Equals(Guid.Empty))
				return null;
			// Save settings to unique Instance section.
			return Current.GetInstanceSection(ig);
		}

		public string GetInstanceSection(Guid instanceGuid)
		{
			return string.Format("IG_{0:N}", instanceGuid).ToUpper();
		}

		#endregion // Instance Version

		public void FillSearchParameterWithInstances(List<SearchParameter> sp)
		{
			// Select user devices as parameters to search.
			var userDevices = UserSettings.ItemsToArraySynchronized()
				.Select(x => x.InstanceGuid).Distinct()
				// Do not add empty records.
				.Where(x => x != Guid.Empty)
				.Select(x => new SearchParameter() { InstanceGuid = x })
				.ToArray();
			sp.AddRange(userDevices);
		}

		public void FillSearchParameterWithFiles(List<SearchParameter> sp)
		{
			// Select enabled user game/device as parameters to search.
			var settings = UserSettings.ItemsToArraySynchronized()
				.Where(x => x.MapTo > 0).ToArray();
			foreach (var setting in settings)
			{
				var fileName = Path.GetFileName(setting.FileName);
				// Do not add empty records.
				if (string.IsNullOrEmpty(fileName))
					continue;
				var fileTitle = EngineHelper.FixName(setting.ProductName, setting.FileName);
				// If search doesn't contain game then...
				if (!sp.Any(x => x.FileName == fileName && x.FileProductName == fileTitle))
				{
					// Add it to search parameters.
					var p = new SearchParameter();
					p.FileName = fileName;
					p.FileProductName = fileTitle;
					sp.Add(p);
				}
			}
		}

		/// <summary>Puts devices on a controller tab of the game.</summary>
		/// <param name="game">The game the tab belongs to.</param>
		/// <param name="mappedTo">The tab.</param>
		/// <param name="devices">The devices to put on it.</param>
		/// <param name="configureHidHide">Whether to hide and show devices through HID Hide to match.</param>
		/// <param name="keep">
		/// For a device already on another tab of the game: true leaves it there as well, on a second row that
		/// starts with the same settings, force feedback included; false moves it here.
		/// </param>
		/// <remarks>
		/// A device already on this tab stays on every tab it is on, and is ticked. A tab that gets a device is
		/// switched on, with Show XInput State, and a tab a move leaves with no device is switched off, so the game is not
		/// offered a controller nothing drives. Two rows of one device keep their settings apart: settings are stored
		/// by checksum, and a change on one tab gives that tab's row a new checksum.
		///
		/// A device new to the game starts with the settings of its twin on this tab (<see cref="GetTwinSetting"/>),
		/// or with an automatic preset. The twin stays: if both are ticked, both drive the controller.
		/// </remarks>
		public static void MapGamePadDevices(UserGame game, MapTo mappedTo, UserDevice[] devices, bool configureHidHide, bool keep)
		{
			// The tabs a device moved away from.
			var left = new List<MapTo>();
			foreach (var ud in devices)
			{
				// Every row of this device for the game, and the ones on another tab, lowest tab first.
				var rows = GetSettings(game.FileName).Where(x => x.InstanceGuid.Equals(ud.InstanceGuid)).ToArray();
				var here = rows.FirstOrDefault(x => x.MapTo == (int)mappedTo);
				var elsewhere = rows
					.Where(x => x.MapTo >= (int)MapTo.Controller1 && x.MapTo <= (int)MapTo.Controller4 && x.MapTo != (int)mappedTo)
					.OrderBy(x => x.MapTo)
					.ToArray();
				var elsewhereTabs = elsewhere.Select(x => (MapTo)x.MapTo).ToArray();
				if (here != null)
				{
					// Enable if not enabled.
					if (!here.IsEnabled)
						here.IsEnabled = true;
					continue;
				}
				if (keep && elsewhere.Length > 0)
				{
					// A row of the device left on no tab by an earlier move is reused before a new one is made.
					var spare = rows.FirstOrDefault(x => x.MapTo < (int)MapTo.Controller1);
					var copy = spare ?? AppHelper.GetNewSetting(ud, game, mappedTo);
					if (!copy.IsEnabled)
						copy.IsEnabled = true;
					copy.MapTo = (int)mappedTo;
					copy.PadSettingChecksum = elsewhere[0].PadSettingChecksum;
					copy.Completion = elsewhere[0].Completion;
					RefreshDeviceIsOnlineValueOnSettings(copy);
					if (spare == null)
						UserSettings.Add(copy);
					continue;
				}
				// A row on another tab moves here with its settings; failing that, a row kept from before.
				var setting = elsewhere.FirstOrDefault() ?? rows.FirstOrDefault();
				// If device setting for the game was not found then.
				if (setting == null)
				{
					// Create new setting.
					setting = AppHelper.GetNewSetting(ud, game, mappedTo);
					// The settings of its twin on this tab, the same controller read through its other source, which puts
					// each control in the same place; failing that, an auto-configured pad setting.
					var twin = GetTwinSetting(game, mappedTo, ud);
					var ps = twin == null ? null : GetPadSetting(twin.PadSettingChecksum);
					if (ps != null)
						setting.Completion = twin.Completion;
					else
						ps = AutoMapHelper.GetAutoPreset(ud);
					// The page is not loaded here: it belongs to the row selected on the tab, which is still the
					// device that was there before, and the next change would save this one's settings into it.
					// Selecting the new row loads its page.
					Current.LoadPadSettingAndCleanup(setting, ps, true);
					// Refresh online status
					RefreshDeviceIsOnlineValueOnSettings(setting);
					// Load created setting.
					//SettingsManager.Current.LoadPadSettings(MappedTo, ps);
				}
				else
				{
					// Enable if not enabled.
					if (!setting.IsEnabled)
						setting.IsEnabled = true;
					// Map setting to current pad.
					setting.MapTo = (int)mappedTo;
				}
				// Moved: off every other tab it was on.
				foreach (var other in elsewhere)
					if (other != setting)
						other.MapTo = (int)MapTo.Disabled;
				left.AddRange(elsewhereTabs);
			}
			// A device put on a controller is meant to work it: the controller is switched on for the game, and the General page
			// shows what the game reads, so the person sees at once that the device reaches it.
			if (devices.Length > 0)
			{
				if ((game.EnableMask & (int)AppHelper.GetMapFlag(mappedTo)) == 0)
					SetTabEnabled(game, mappedTo, true);
				if (!Options.GetXInputStates)
					Options.GetXInputStates = true;
			}
			SwitchOffEmptyTabs(game, left);
			if (configureHidHide)
				HideMappedDevices(game, devices.Select(x => x.InstanceGuid).ToArray());
		}

		/// <summary>Hides through HID Hide those of these devices the game uses, and shows the others, as <see cref="AutoHideShowMappedDevices"/> judges them.</summary>
		/// <remarks>Called when a device is put on a tab or taken off it, and when its tick in a tab's list or on the Devices page changes.</remarks>
		/// <param name="game">The game.</param>
		/// <param name="instanceGuids">The devices whose hiding may have changed.</param>
		public static void HideMappedDevices(UserGame game, params Guid[] instanceGuids)
		{
			if (AutoHideShowMappedDevices(game, instanceGuids))
				AppHelper.SynchronizeToHidHide(instanceGuids);
		}

		/// <summary>The row of the device's twin on a controller tab of the game, or null when its twin is not on that tab.</summary>
		/// <remarks>The twin is the same controller read through another source (<see cref="UserDevice.IsTwinOf"/>).</remarks>
		public static UserSetting GetTwinSetting(UserGame game, MapTo mappedTo, UserDevice ud)
		{
			var devices = UserDevices.ItemsToArraySynchronized();
			return GetSettings(game.FileName, mappedTo)
				.FirstOrDefault(x => ud.IsTwinOf(devices.FirstOrDefault(d => d.InstanceGuid.Equals(x.InstanceGuid))));
		}

		/// <summary>The controller tabs of a game a device is on, lowest first.</summary>
		public static MapTo[] GetDeviceTabs(string fileName, Guid instanceGuid)
		{
			return GetSettings(fileName)
				.Where(x => x.InstanceGuid.Equals(instanceGuid)
					&& x.MapTo >= (int)MapTo.Controller1 && x.MapTo <= (int)MapTo.Controller4)
				.Select(x => (MapTo)x.MapTo)
				.Distinct()
				.OrderBy(x => x)
				.ToArray();
		}

		/// <summary>Turns a controller tab's switch on or off for a game.</summary>
		/// <remarks>
		/// The first switch turned on puts the game on virtual emulation, and the last one turned off takes
		/// it off again.
		/// </remarks>
		public static void SetTabEnabled(UserGame game, MapTo mapTo, bool enabled)
		{
			var flag = AppHelper.GetMapFlag(mapTo);
			var value = (MapToMask)game.EnableMask;
			var type = game.EmulationType;
			var enableMask = enabled
				? (int)(value | flag)
				: (int)(value & ~flag);
			// Update emulation type.
			EmulationType? newType = null;
			// If emulation enabled and game is not using virual type then...
			if (enableMask > 0 && type != (int)EmulationType.Virtual)
				newType = EmulationType.Virtual;
			// If emulation disabled, but game use virtual emulation then...
			if (enableMask == 0 && type == (int)EmulationType.Virtual)
				newType = EmulationType.None;
			// Set values.
			game.EnableMask = enableMask;
			if (newType.HasValue)
				game.EmulationType = (int)newType.Value;
		}

		/// <summary>Switches off each of these tabs that is on and has no device of the game left on it.</summary>
		public static void SwitchOffEmptyTabs(UserGame game, IEnumerable<MapTo> tabs)
		{
			foreach (var tab in tabs.Distinct())
			{
				var on = (game.EnableMask & (int)AppHelper.GetMapFlag(tab)) != 0;
				if (on && GetSettings(game.FileName, tab).Count == 0)
					SetTabEnabled(game, tab, false);
			}
		}

		/// <summary>Takes a device's row off its controller tab of the game.</summary>
		/// <remarks>
		/// A tab left with no device is switched off, so the game is not offered a controller nothing
		/// drives, and the last tab switched off takes the game off virtual emulation.
		/// </remarks>
		public static void UnMapGamePadDevices(UserGame game, UserSetting setting, bool configureHidHide)
		{
			var tab = setting == null ? MapTo.None : (MapTo)setting.MapTo;
			// Disable map.
			if (setting != null)
				setting.MapTo = (int)MapTo.Disabled;
			SwitchOffEmptyTabs(game, new[] { tab });
			// Unhide device if no longer mapped.
			if (configureHidHide)
				HideMappedDevices(game, setting.InstanceGuid);
		}

		/// <summary>
		/// Hide devices if they are mapped to the game, unhide devices if they are not mapped.
		/// A device unticked in a tab's list or on the Devices page counts as not mapped (<see cref="GetMappedDevices"/>).
		/// </summary>
		/// <returns>True if device hide/show state changed.</returns>
		public static bool AutoHideShowMappedDevices(UserGame game, Guid[] instanceGuids = null)
		{
			var changed = false;
			// Get affected devices.
			UserDevice[] devices;
			lock (UserDevices.SyncRoot)
				devices = instanceGuids == null
					? UserDevices.Items.ToArray()
					: UserDevices.Items.Where(x => instanceGuids.Contains(x.InstanceGuid)).ToArray();
			// Get devices instances mapped to the game.
			var mappedInstanceGuids = GetMappedDevices(game?.FileName, true)
				.Select(x => x.InstanceGuid).ToArray();
			for (int i = 0; i < devices.Length; i++)
			{
				var ud = devices[i];
				// Skip Keyboards and mice.
				if (ud.IsKeyboard || ud.IsMouse)
					continue;
				// Mapped devices must be hidden.
				var isHidden = mappedInstanceGuids.Contains(ud.InstanceGuid);
				// If value is different then change.
				if (ud.IsHidden != isHidden)
				{
					ud.IsHidden = isHidden;
					changed = true;
				}
			}
			return changed;
		}

	}
}
