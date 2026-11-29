using JocysCom.ClassLibrary;
using System;
using System.Diagnostics;
using System.Reflection;
using System.Linq;
using x360ce.Engine;
using System.Runtime.CompilerServices;

namespace x360ce.App
{
	/// <summary>
	/// Global class to host all services except interface.
	/// </summary>
	public static partial class Global
	{

		public static CloudClient CloudClient;

		public static void InitializeCloudClient()
		{
			CloudClient = new CloudClient();
			Trace.TraceInformation("{0}", MethodBase.GetCurrentMethod().Name);
		}

		public static void DisposeCloudClient()
		{
			CloudClient.Dispose();
			Trace.TraceInformation("{0}", MethodBase.GetCurrentMethod().Name);
		}

		#region Global Services

		public static Service.RemoteService RemoteServer;
		static Engine.ForegroundWindowHook WindowHook;


		public static void InitializeServices()
		{
			RemoteServer = new Service.RemoteService();
			WindowHook = new ForegroundWindowHook();
			WindowHook.OnActivate += WindowHook_OnActivate;
			Trace.TraceInformation("{0}", MethodBase.GetCurrentMethod().Name);
			StartPlugins();
			// Add event which will start and stop UDP server depending on options.
			SettingsManager.Options.PropertyChanged += Options_PropertyChanged;
			// The door and the tunnel open and close as the AI settings change.
			SettingsManager.AiOptions.PropertyChanged += AiOptions_PropertyChanged;
		}

		/// <summary>Loads the plugins, before the first device list is read, so the devices they add are found online.</summary>
		static void StartPlugins()
		{
			var manager = new Plugins.PluginManager(
				System.IO.Path.Combine(EngineHelper.AppDataPath, Plugins.PluginManager.FolderName),
				CertificateHelper.GetSigner(System.Windows.Forms.Application.ExecutablePath),
				() => SettingsManager.Options.AllowThirdPartyPlugins,
				typeof(Global).Assembly,
				name => SettingsManager.Options.IsPluginEnabled(name));
			Plugins.PluginManager.Current = manager;
			// A plugin found, loaded or switched off changes which devices are online, which the next device refresh says,
			// and what the AI skill's plugin documents say. A plugin device's MCP server opens once its kind is loaded.
			manager.Changed += (s, e) =>
			{
				if (DHelper != null)
					DHelper.UpdateDevicesEnabled = true;
				Plugins.PluginDocs.UpdateReferences(manager);
				Plugins.PluginMcpDoors.Apply();
			};
			manager.Start();
			Plugins.PluginDocs.UpdateReferences(manager);
			Plugins.PluginMcpDoors.Apply();
		}

		private static void WindowHook_OnActivate(object sender, EventArgs<Process> e)
		{
			// The window in front keeps changing while this program shuts down, and each change used
			// to select a game into controls that were already being disposed.
			if (Program.IsClosing)
				return;
			SendWheelRangesAgain();
			if (SettingsManager.Options.AutoDetectForegroundWindow)
				SelectOpenGame(e.Data);
		}

		/// <summary>Asks every wheel the engine drives to send its range again, soon and a little later, after another window comes to the front.</summary>
		/// <remarks>
		/// Logitech's driver puts its own range on the wheel when a game takes it, and x360ce cannot read the wheel's range
		/// back. The devices are read from the engine's own routing, which is replaced whole and never locked.
		/// </remarks>
		static void SendWheelRangesAgain()
		{
			foreach (var ud in DInput.DeviceRouting.Current.MappedDevices)
			{
				var state = ud.FFState;
				if (state == null)
					continue;
				state.SendRangeAgain(ForceFeedbackState.RangeAgainSoonMs);
				state.SendRangeAgain(ForceFeedbackState.RangeAgainLateMs);
			}
		}

		/// <summary>
		/// Chooses the game the engine emulates (<see cref="SettingsManager.ActiveGame"/>), as <see cref="ChooseActiveGame"/>
		/// says. The window shows the game chosen only at the start: afterwards only a pick in the Game list changes what it shows.
		/// </summary>
		/// <param name="activeProcess">The process whose window is in front, as the hook found it; null to look it up.</param>
		public static void SelectOpenGame(Process activeProcess = null)
		{
			var shown = SettingsManager.CurrentGame;
			// Get list of all configured user games.
			var userGames = SettingsManager.UserGames.ItemsToArraySynchronized().ToList();
			var currentApp = userGames.FirstOrDefault(x => x.IsCurrentApp());
			if (currentApp != null)
				userGames.Remove(currentApp);
			// With x360ce the only game listed, no process needs to be read: x360ce is chosen.
			var allPaths = new string[0];
			if (userGames.Count > 0)
			{
				var processes = Process.GetProcesses();
				try
				{
					allPaths = RunningGamePaths(userGames, processes, ForegroundWindowHook.GetProcessFileName);
				}
				finally
				{
					foreach (var process in processes)
						process.Dispose();
				}
			}
			// Select all games which are running (execept current app).
			var runningGames = userGames
				.Where(x => allPaths.Any(a => string.Equals(x.FullPath, a, StringComparison.OrdinalIgnoreCase)))
				.ToArray();
			// The process in front matters only when a listed game runs.
			var activePath = runningGames.Length == 0 ? null : ActivePath(activeProcess);
			var inFront = runningGames
				.FirstOrDefault(x => string.Equals(x.FullPath, activePath, StringComparison.OrdinalIgnoreCase));
			var game = ChooseActiveGame(runningGames, inFront, SettingsManager.ActiveGame, shown, currentApp);
			if (shown == null)
				SettingsManager.UpdateCurrentGame(game);
			else
				SettingsManager.UpdateActiveGame(game);
		}

		/// <summary>
		/// The game to emulate: the listed game in front; with x360ce or another program in front, the one emulated already
		/// while it runs or while the window shows it, as the person may be setting it up; otherwise the first listed game that
		/// runs, otherwise the game the window shows, otherwise x360ce itself.
		/// </summary>
		/// <param name="running">The listed games that run, besides x360ce.</param>
		/// <param name="inFront">The one of them whose window is in front; null for x360ce or another program.</param>
		/// <param name="active">The game emulated now.</param>
		/// <param name="shown">The game the window shows; null before the first choice.</param>
		/// <param name="currentApp">x360ce's own entry in the list.</param>
		internal static Engine.Data.UserGame ChooseActiveGame(Engine.Data.UserGame[] running, Engine.Data.UserGame inFront,
			Engine.Data.UserGame active, Engine.Data.UserGame shown, Engine.Data.UserGame currentApp)
		{
			if (inFront != null)
				return inFront;
			if (active != null && (active == shown || running.Contains(active)))
				return active;
			return running.FirstOrDefault() ?? shown ?? currentApp;
		}

		/// <summary>The full path of the process in front: the one the hook found, or the one in front now, which is let go of after.</summary>
		static string ActivePath(Process activeProcess)
		{
			if (activeProcess != null)
				return ForegroundWindowHook.GetProcessFileName(activeProcess);
			using (var process = ForegroundWindowHook.GetActiveProcess())
				return ForegroundWindowHook.GetProcessFileName(process);
		}

		/// <summary>
		/// The full paths of the running processes that may be listed games. Windows names each process in its list without
		/// opening it, so only a process with a listed game's file name is opened, to read the full path that decides.
		/// </summary>
		/// <param name="games">The listed games, besides x360ce.</param>
		/// <param name="processes">The running processes, as Windows listed them.</param>
		/// <param name="fileName">Opens a process to read its full path.</param>
		public static string[] RunningGamePaths(System.Collections.Generic.IEnumerable<Engine.Data.UserGame> games, Process[] processes, Func<Process, string> fileName)
		{
			var names = new System.Collections.Generic.HashSet<string>(games.Select(x => ProcessNameOf(x.FullPath)).Where(x => x.Length > 0), StringComparer.OrdinalIgnoreCase);
			if (names.Count == 0)
				return new string[0];
			return processes
				.Where(x => names.Contains(x.ProcessName))
				.Select(fileName)
				.Where(x => !string.IsNullOrEmpty(x))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToArray();
		}

		/// <summary>The name Windows gives the process of a program: its file name, without ".exe".</summary>
		static string ProcessNameOf(string path)
		{
			var file = System.IO.Path.GetFileName(path ?? "");
			return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file.Substring(0, file.Length - 4) : file;
		}

		public static void DisposeServices()
		{
			SettingsManager.Options.PropertyChanged -= Options_PropertyChanged;
			SettingsManager.AiOptions.PropertyChanged -= AiOptions_PropertyChanged;
			Trace.TraceInformation("{0}", MethodBase.GetCurrentMethod().Name);
			RemoteServer.StopServer();
			WindowHook.IsEnabled = false;
		}

		#endregion

		/// <summary>
		/// Opens or closes the assistant's door to match the AI settings, then the tunnel that leads to it, then
		/// writes the AI settings file so the switches read the same level and token the window shows, switched off
		/// included. Safe to call again; it restarts the door. The door opens before the file is written, so a folder
		/// that cannot be written leaves the door usable and the Issues tab saying why the switches are not.
		/// </summary>
		public static void ApplyAiAccess()
		{
			var o = SettingsManager.AiOptions;
			JocysCom.ClassLibrary.Mcp.McpListener.Program.Stop();
			if (o.AiAccessEnabled)
			{
				o.EnsureAiAccessToken();
				JocysCom.ClassLibrary.Mcp.McpListener.Program.Start(o.AiAccessAddress, o.AiAccessPort, o.AiAccessToken, o.AiAccessTrustLocal);
			}
			ApplyAiTunnel();
		}

		/// <summary>
		/// Opens or closes the tunnel for ChatGPT on the web to match the AI settings, then writes the AI settings
		/// file. A tunnel already open with the same settings is left open.
		/// </summary>
		public static void ApplyAiTunnel()
		{
			JocysCom.ClassLibrary.Mcp.McpTunnel.Apply(new Mcp.AiAccessSettings());
			try
			{
				SettingsManager.AiOptionsData.Save();
			}
			catch (Exception ex)
			{
				// This runs on the interface thread from the settings-changed event; an exception here
				// would be a crash report for a folder that is read-only, which the Issues tab explains better.
				JocysCom.ClassLibrary.Mcp.McpListener.Program.LastError = "the AI settings file could not be written (" + ex.Message + "). The /Mcp and /Ai switches read the level and token from it.";
			}
		}

		private static void AiOptions_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(AiOptions.AiAccessEnabled):
				case nameof(AiOptions.AiAccess):
				case nameof(AiOptions.AiAccessAddress):
				case nameof(AiOptions.AiAccessTrustLocal):
				case nameof(AiOptions.AiAccessPort):
					ApplyAiAccess();
					break;
				case nameof(AiOptions.TunnelEnabled):
				case nameof(AiOptions.TunnelId):
				case nameof(AiOptions.TunnelOrganization):
				case nameof(AiOptions.TunnelApiKey):
					ApplyAiTunnel();
					break;
			}
		}

		private static void Options_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			var o = SettingsManager.Options;
			switch (e.PropertyName)
			{
				case nameof(Options.RemoteEnabled):
					// If UDP server must be enabled then...
					if (o.RemoteEnabled)
						RemoteServer.StartServer();
					else
						RemoteServer.StopServer();
					break;
				case nameof(Options.AllowThirdPartyPlugins):
					// The plugins waiting for permission load at once. Taking it back takes effect on the next start:
					// a loaded library cannot be unloaded.
					if (o.AllowThirdPartyPlugins && Plugins.PluginManager.Current != null)
						Plugins.PluginManager.Current.Scan();
					break;
				case nameof(Options.PollingRate):
					// Applied here rather than from the options page, because the rate belongs to
					// the device loop and not to the control that happens to set it.
					if (DHelper != null)
						DHelper.Frequency = o.PollingRate;
					break;
				case nameof(Options.AutoDetectForegroundWindow):
					// Raised first as the Options page binds the box, once the settings are read. The hook stays on with the
					// box off, as a change of the window in front sends the wheel ranges again too; the box decides only
					// whether it switches the game.
					WindowHook.IsEnabled = true;
					// Switched off, the game the window shows is the one emulated.
					if (!o.AutoDetectForegroundWindow && SettingsManager.CurrentGame != null)
						SettingsManager.UpdateActiveGame(SettingsManager.CurrentGame);
					break;
				default:
					break;
			}
		}

		#region Dinput Helper

		public static DInput.DInputHelper DHelper;

		public static void InitDHelperHelper()
		{
			// Initialize DInput Helper.
			DHelper = new DInput.DInputHelper();
			// The saved rate is applied here as well as on change: a change raised before the
			// loop exists cannot reach it, so without this the choice is forgotten on restart.
			DHelper.Frequency = SettingsManager.Options.PollingRate;
		}

		#endregion

		#region Public events

		/// <summary>
		/// Called from the main form's interface timer, when the engine has run a pass since the last drawing.
		/// </summary>
		public static void TriggerControlUpdates()
		{
			UpdateControlFromStates?.Invoke(null, null);
		}

		/// <summary>
		/// Update Form or Control from DInput and XInput states.
		/// </summary>
		public static event EventHandler UpdateControlFromStates;

		

		#endregion

	}
}
