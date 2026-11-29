// @under-test: Plugins/WheelTelemetry.Games/WheelTelemetry.Games.cs, Plugins/WheelTelemetry.Games/WheelTelemetry.Games.Data.cs, Plugins/WheelTelemetry.Games/WheelTelemetry.Games.Page.cs, Plugins/WheelTelemetry.Games/WheelTelemetry.Games.Help.cs, Plugins/WheelTelemetry.Games/Resources/x360ce.Telemetry.3.cs, PluginApi/IPluginGame.cs, PluginApi/IPluginGameStart.cs, PluginApi/IPluginGameLaunch.cs, PluginApi/IPluginTelemetryData.cs, App.v4/Plugins/PluginManager.cs, App.v4/Plugins/PluginTelemetryData.cs, App.v4/Common/SettingsManager.cs, App.v4/Controls/PadTabPages/GamesControl.cs, App.v4/MainControl.cs, App.v4/Resources/x360ce.Telemetry*.xml, Data/Change Scripts/20261122-01-Telemetry.sql, Data/Change Scripts/20261127-01-TelemetryGameLaunchArguments.sql, Data/Change Scripts/20261128-01-TelemetryGameModDownload.sql, Data/Change Scripts/20261129-01-TelemetryGameCustomLaunch.sql, App.v4/MainForm.cs, docs/Help.Plugins.md
// @area: plugins   @layer: unit
using JocysCom.ClassLibrary.ComponentModel;
using JocysCom.ClassLibrary.Runtime;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Xml.Serialization;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.Plugins;
using x360ce.Engine;
using x360ce.Engine.Data;
using x360ce.Plugins;

namespace x360ce.Tests
{
	/// <summary>
	/// The Wheel Telemetry Games plugin, embedded in x360ce: a game plugin, whose tab on
	/// the Games tab shows, after x360ce's own settings of the game, for each game x360ce's telemetry data names, and whose
	/// page is made from that game's rows alone; the data itself, x360ce's TelemetryFormats and TelemetryGames settings,
	/// made from the [x360ce] tables; and GTA V's game script, which ScriptHookVDotNet compiles in the game, and which sends
	/// Forza Motorsport 7 "Data Out" packets in Turn 10's "Dash" layout, only in story mode, to the Wheel Telemetry plugin.
	/// </summary>
	/// <remarks>
	/// The script is compiled here as ScriptHookVDotNet 3.6.0 and Enhanced compile it, with CodeDom's C# compiler, against
	/// <see cref="ScriptHookVDotNetStub"/>, the part of the scripting API both flavours have. The stub's bodies are a small
	/// game the tests set, and the script's packets are read from a UDP socket of the test's, so no game is needed.
	/// </remarks>
	[TestClass]
	public class WheelTelemetryGamesTest
	{
		const string PluginName = "WheelTelemetry.Games";
		const string ScriptFileName = "x360ce.Telemetry.3.cs";
		const string SettingsFileName = "x360ce.Telemetry.ini";
		const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

		#region x360ce's telemetry data

		/// <summary>The six settings lists, filled from the data x360ce carries, as a first start fills them.</summary>
		/// <remarks>The program's own lists, so the plugin reads them through the host as it does in the program; the person's files are not read.</remarks>
		static void LoadDefaults()
		{
			Fill(SettingsManager.TelemetryFormats, "TelemetryFormats.xml");
			Fill(SettingsManager.TelemetryFormatSpecs, "TelemetryFormatSpecs.xml");
			Fill(SettingsManager.TelemetryGames, "TelemetryGames.xml");
			Fill(SettingsManager.TelemetryGameSteps, "TelemetryGameSteps.xml");
			Fill(SettingsManager.TelemetryGameMods, "TelemetryGameMods.xml");
			Fill(SettingsManager.TelemetryGameFiles, "TelemetryGameFiles.xml");
		}

		static void Fill<T>(XSettingsData<T> data, string file)
		{
			var items = Defaults(data, file);
			data.Items.Clear();
			foreach (var item in items)
				data.Items.Add(item);
		}

		/// <summary>The rows x360ce carries for a settings file, read as the settings read them.</summary>
		static IList<T> Defaults<T>(XSettingsData<T> data, string file)
		{
			var assembly = typeof(Global).Assembly;
			var name = assembly.GetManifestResourceNames().SingleOrDefault(x => x.EndsWith(".x360ce." + file, StringComparison.Ordinal));
			Assert.IsNotNull(name, "x360ce does not carry x360ce." + file + ".");
			byte[] bytes;
			using (var stream = assembly.GetManifestResourceStream(name))
			using (var memory = new MemoryStream())
			{
				stream.CopyTo(memory);
				bytes = memory.ToArray();
			}
			var items = data.DeserializeData(bytes, false).Items;
			Assert.IsTrue(items.Count > 0, file + " holds no rows.");
			return items;
		}

		/// <summary>The receiver's ids for the formats it reads: its UDP protocols and its decoders, by their names.</summary>
		static string[] ReceiverIds()
		{
			var telemetryType = TestControllerDevice.Manager.TelemetryTypes.SingleOrDefault(x => x.Name == "Wheel Telemetry");
			Assert.IsNotNull(telemetryType, "The Wheel Telemetry plugin is not embedded in x360ce.");
			var type = telemetryType.Type;
			var protocols = type.GetNestedType("UdpProtocol", Any);
			Assert.IsNotNull(protocols, "The Wheel Telemetry plugin has no UdpProtocol any more: its ids are read from it.");
			var decoders = type.GetMethods(Any).Select(x => x.Name)
				.Where(x => x.StartsWith("TryDecode", StringComparison.Ordinal) && x != "TryDecodeLocked")
				.Select(x => x.Substring("TryDecode".Length));
			return Enum.GetNames(protocols).Where(x => x != "None").Concat(decoders).Distinct().OrderBy(x => x).ToArray();
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Every telemetry settings file x360ce carries reads and writes back through XSettingsData to the same rows")]
		public void The_telemetry_data_round_trips_through_the_settings_files()
		{
			RoundTrip(SettingsManager.TelemetryFormats, "TelemetryFormats.xml", x => x.TelemetryFormatId + "|" + x.Name + "|" + x.MapName + "|" + x.DefaultPort);
			RoundTrip(SettingsManager.TelemetryFormatSpecs, "TelemetryFormatSpecs.xml", x => x.TelemetryFormatSpecId + "|" + x.Url + "|" + x.SpecDate);
			RoundTrip(SettingsManager.TelemetryGames, "TelemetryGames.xml", x => x.TelemetryGameId + "|" + x.FileName + "|" + x.FileProductName + "|" + x.TelemetryFormatId + "|" + x.LaunchFileName + "|" + x.LaunchArguments + "|" + x.LaunchLabel);
			RoundTrip(SettingsManager.TelemetryGameSteps, "TelemetryGameSteps.xml", x => x.TelemetryGameStepId + "|" + x.TelemetryGameId + "|" + x.IsWarning + "|" + x.StepOrder + "|" + x.Text);
			RoundTrip(SettingsManager.TelemetryGameMods, "TelemetryGameMods.xml", x => x.TelemetryGameModId + "|" + x.DetectFile + "|" + x.DetectProduct + "|" + x.Url + "|" + x.DownloadFile + "|" + x.InstallFiles);
			RoundTrip(SettingsManager.TelemetryGameFiles, "TelemetryGameFiles.xml", x => x.TelemetryGameFileId + "|" + x.ResourceName + "|" + x.TargetPath);
		}

		static void RoundTrip<T>(XSettingsData<T> data, string file, Func<T, string> key)
		{
			var rows = Defaults(data, file);
			var written = new XSettingsData<T> { Items = new SortableBindingList<T>() };
			foreach (var row in rows)
				written.Items.Add(row);
			var read = written.DeserializeData(Serializer.SerializeToXmlBytes(written, Encoding.UTF8, true), false).Items;
			CollectionAssert.AreEqual(rows.Select(key).ToArray(), read.Select(key).ToArray(), file + " does not read back as written.");
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Every format the Wheel Telemetry plugin reads has a TelemetryFormats row and no row names a format it does not read; every game names one of them")]
		public void Every_format_the_receiver_reads_has_a_row_and_every_game_names_one()
		{
			var ids = ReceiverIds();
			var formats = Defaults(SettingsManager.TelemetryFormats, "TelemetryFormats.xml").Select(x => x.TelemetryFormatId).OrderBy(x => x).ToArray();
			CollectionAssert.AreEqual(ids, formats, "The formats x360ce lists are not the ones its Wheel Telemetry plugin reads.");
			foreach (var game in Defaults(SettingsManager.TelemetryGames, "TelemetryGames.xml"))
				CollectionAssert.Contains(formats, game.TelemetryFormatId, game.FileName + " names a format x360ce does not list.");
			foreach (var spec in Defaults(SettingsManager.TelemetryFormatSpecs, "TelemetryFormatSpecs.xml"))
			{
				CollectionAssert.Contains(formats, spec.TelemetryFormatId, "A specification of a format x360ce does not list.");
				if (spec.Url.Length == 0)
					Assert.IsTrue(spec.Note.Length > 0, spec.TelemetryFormatId + ": a specification with no page says why.");
				else
					Assert.IsTrue(spec.Url.StartsWith("https://") || spec.Url.StartsWith("http://"), spec.Url);
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Every game row has a program file and a unique key, every child row points to a game, every mod names its official source over HTTPS, a regular expression for its zip and the files Install copies, and every file the plugin installs is one it carries and stays in the game's folder")]
		public void Every_game_row_is_valid()
		{
			var games = Defaults(SettingsManager.TelemetryGames, "TelemetryGames.xml");
			var ids = games.Select(x => x.TelemetryGameId).ToArray();
			Assert.AreEqual(ids.Length, ids.Distinct().Count(), "Two games share a key.");
			Assert.AreEqual(games.Count, games.Select(x => x.FileName.ToLowerInvariant() + "|" + x.FileProductName).Distinct().Count(),
				"Two games share a program file and product name, the unique index of the table.");
			foreach (var game in games)
			{
				StringAssert.EndsWith(game.FileName.ToLowerInvariant(), ".exe", game.FileName);
				Assert.IsTrue(game.GameName.Length > 0, game.FileName + " has no name.");
				if (!string.IsNullOrEmpty(game.LaunchFileName))
				{
					Assert.IsFalse(Path.IsPathRooted(game.LaunchFileName) || game.LaunchFileName.Contains(".."), game.LaunchFileName + " leaves the game's folder.");
					StringAssert.EndsWith(game.LaunchFileName.ToLowerInvariant(), ".exe", game.LaunchFileName);
				}
			}
			var steps = Defaults(SettingsManager.TelemetryGameSteps, "TelemetryGameSteps.xml");
			foreach (var step in steps)
				CollectionAssert.Contains(ids, step.TelemetryGameId, "A step of no game: " + step.Text);
			Assert.AreEqual(steps.Count, steps.Select(x => x.TelemetryGameId + "|" + x.IsWarning + "|" + x.StepOrder).Distinct().Count(), "Two steps share a place.");
			foreach (var game in games)
				Assert.IsTrue(steps.Any(x => x.TelemetryGameId == game.TelemetryGameId && !x.IsWarning), game.FileName + " has no steps.");
			var mods = Defaults(SettingsManager.TelemetryGameMods, "TelemetryGameMods.xml");
			foreach (var mod in mods)
			{
				CollectionAssert.Contains(ids, mod.TelemetryGameId, "A mod of no game: " + mod.Name);
				Assert.IsTrue(mod.Url.StartsWith("https://"), mod.Name + ": " + mod.Url);
				Assert.IsFalse(Path.IsPathRooted(mod.DetectFile), mod.DetectFile);
				Assert.IsTrue(mod.DownloadFile.Length > 0, mod.Name + " names no zip.");
				// Throws for a DownloadFile that is not a regular expression.
				new System.Text.RegularExpressions.Regex(mod.DownloadFile);
				var installFiles = mod.InstallFiles.Split(';').Where(x => x.Trim().Length > 0).ToArray();
				Assert.IsTrue(installFiles.Length > 0, mod.Name + " has no files to install.");
				CollectionAssert.Contains(installFiles.Select(x => Path.GetFileName(x.Replace('/', '\\'))).ToArray(), mod.DetectFile,
					mod.Name + ": the file that shows the mod is installed is not one Install copies.");
			}
			var resources = Type().Type.Assembly.GetManifestResourceNames();
			foreach (var file in Defaults(SettingsManager.TelemetryGameFiles, "TelemetryGameFiles.xml"))
			{
				CollectionAssert.Contains(ids, file.TelemetryGameId, "A file of no game: " + file.TargetPath);
				Assert.IsTrue(resources.Any(x => x.EndsWith(".Resources." + file.ResourceName, StringComparison.Ordinal)), "The plugin does not carry " + file.ResourceName + ".");
				Assert.IsFalse(Path.IsPathRooted(file.TargetPath) || file.TargetPath.Contains(".."), file.TargetPath + " leaves the game's folder.");
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("The change scripts that make the [x360ce] tables and add their columns run twice, in order, against the local x360ce database without an error")]
		public void The_change_script_runs_twice()
		{
			var scripts = new[] { "20261122-01-Telemetry.sql", "20261127-01-TelemetryGameLaunchArguments.sql", "20261128-01-TelemetryGameModDownload.sql", "20261129-01-TelemetryGameCustomLaunch.sql" }
				.Select(x => Path.Combine(Ui.RepoRoot.FullName, "Data", "Change Scripts", x)).ToArray();
			foreach (var script in scripts)
				Assert.IsTrue(File.Exists(script), script);
			foreach (var script in scripts.Concat(scripts))
			{
				var i = Path.GetFileName(script);
				var start = new ProcessStartInfo("sqlcmd", "-S localhost -E -C -f 65001 -d x360ce -b -l 5 -i \"" + script + "\"")
				{
					UseShellExecute = false,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					CreateNoWindow = true,
				};
				Process process;
				try
				{
					process = Process.Start(start);
				}
				catch (System.ComponentModel.Win32Exception)
				{
					Assert.Inconclusive("sqlcmd is not installed here.");
					return;
				}
				using (process)
				{
					var error = process.StandardError.ReadToEndAsync();
					var text = process.StandardOutput.ReadToEnd() + error.Result;
					process.WaitForExit();
					if (process.ExitCode != 0 && text.Contains("Login timeout expired"))
						Assert.Inconclusive("No SQL Server with an x360ce database on this computer: " + text);
					Assert.AreEqual(0, process.ExitCode, "Run " + i + ": " + text);
				}
			}
		}

		#endregion

		#region The plugin and its script

		static PluginGameType Type()
		{
			LoadDefaults();
			var manager = TestControllerDevice.Manager;
			// A test before this one may have left the plugin unticked in the manager.
			if (!manager.GameTypes.Any(x => x.File.Name == PluginName))
				manager.SetEnabled(PluginName, true);
			var type = manager.GameTypes.SingleOrDefault(x => x.File.Name == PluginName);
			Assert.IsNotNull(type, "The Wheel Telemetry Games plugin is not embedded in x360ce.");
			Assert.IsFalse(type.Faulted, type.FaultReason);
			return type;
		}

		/// <summary>A type of the plugin that x360ce does not see, by its name.</summary>
		static System.Type Internal(string name)
		{
			return Type().Type.Assembly.GetType("x360ce.Plugins.Samples." + name, true);
		}

		/// <summary>The game script the plugin installs into GTA V, as it carries it.</summary>
		static string ScriptSource()
		{
			var assembly = Type().Type.Assembly;
			var name = assembly.GetManifestResourceNames().SingleOrDefault(x => x.EndsWith(".Resources." + ScriptFileName, StringComparison.Ordinal));
			Assert.IsNotNull(name, "The plugin does not carry " + ScriptFileName + ".");
			using (var stream = assembly.GetManifestResourceStream(name))
			using (var reader = new StreamReader(stream))
				return reader.ReadToEnd();
		}

		static readonly object CompileLock = new object();
		static Assembly _stub;
		static Assembly _script;

		/// <summary>The stub API, compiled once.</summary>
		static Assembly Stub()
		{
			Script();
			return _stub;
		}

		/// <summary>The game script compiled against the stub API, as ScriptHookVDotNet compiles it in the game, once.</summary>
		static Assembly Script()
		{
			lock (CompileLock)
			{
				if (_script != null)
					return _script;
				var folder = Path.Combine(Path.GetTempPath(), "x360ce.WheelTelemetryGamesTest." + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(folder);
				var stubPath = Path.Combine(folder, ScriptHookVDotNetStub.AssemblyName + ".dll");
				var stub = Compile(ScriptHookVDotNetStub.Source, stubPath, false);
				Assert.IsFalse(stub.Errors.HasErrors, "The stub API does not compile: " + Messages(stub));
				_stub = Assembly.Load(File.ReadAllBytes(stubPath));
				AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
					new AssemblyName(e.Name).Name == ScriptHookVDotNetStub.AssemblyName ? _stub : null;
				var script = Compile(ScriptSource(), Path.Combine(folder, "x360ce.Telemetry.dll"), true, stubPath);
				Assert.IsFalse(script.Errors.HasErrors, ScriptFileName + " does not compile against the API both ScriptHookVDotNet flavours share: " + Messages(script));
				Assert.AreEqual(0, script.Errors.Count, ScriptFileName + " compiles with warnings: " + Messages(script));
				_script = script.CompiledAssembly;
				return _script;
			}
		}

		/// <summary>Compiles C# with CodeDom, with the options and references ScriptHookVDotNet 3.6.0 and Enhanced give a script.</summary>
		static CompilerResults Compile(string source, string output, bool inMemory, params string[] references)
		{
			using (var compiler = new Microsoft.CSharp.CSharpCodeProvider())
			{
				var options = new CompilerParameters
				{
					CompilerOptions = "/optimize /unsafe",
					GenerateInMemory = inMemory,
					OutputAssembly = output,
				};
				options.ReferencedAssemblies.AddRange(new[] { "System.dll", "System.Core.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.XML.dll", "System.XML.Linq.dll" });
				options.ReferencedAssemblies.AddRange(references);
				return compiler.CompileAssemblyFromSource(options, source);
			}
		}

		static string Messages(CompilerResults results)
		{
			return string.Join(Environment.NewLine, results.Errors.Cast<CompilerError>().Select(x => "line " + x.Line + ": " + x.ErrorNumber + " " + x.ErrorText));
		}

		static System.Type StubType(string name) { return Stub().GetType(name, true); }
		static System.Type ScriptType(string name) { return Script().GetType("X360ce.GtaV." + name, true); }
		static System.Type Harness { get { return StubType("ShvdnStub.Harness"); } }

		static object Vector(float x, float y, float z)
		{
			return Activator.CreateInstance(StubType("GTA.Math.Vector3"), x, y, z);
		}

		/// <summary>The body of the player's ped or of the vehicle it is in, which the stub's entities read.</summary>
		static object Body(string entity)
		{
			var instance = Harness.GetField(entity).GetValue(null);
			return instance.GetType().GetField("Body", Any).GetValue(instance);
		}

		static void Set(object target, string field, object value)
		{
			target.GetType().GetField(field).SetValue(target, value);
		}

		static void SetHarness(string field, object value)
		{
			Harness.GetField(field).SetValue(null, value);
		}

		static void SetFlag(string native, bool value)
		{
			var flags = (IDictionary)Harness.GetField("Flags").GetValue(null);
			flags[Enum.Parse(StubType("GTA.Native.Hash"), native)] = value;
		}

		static void SetControl(int control, float value)
		{
			var controls = (IDictionary)Harness.GetField("Controls").GetValue(null);
			controls[control] = value;
		}

		/// <summary>The script running in the stub's game, sending to a socket of its own.</summary>
		sealed class ScriptRun : IDisposable
		{
			public ScriptRun()
			{
				Folder = Path.Combine(Path.GetTempPath(), "x360ce.WheelTelemetryGamesRun." + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(Folder);
				Client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
				var port = ((IPEndPoint)Client.Client.LocalEndPoint).Port;
				File.WriteAllText(Path.Combine(Folder, SettingsFileName), "Port=" + port + "\r\nRate=60\r\n");
				Harness.GetMethod("Reset").Invoke(null, null);
				SetHarness("ScriptFile", Path.Combine(Folder, ScriptFileName));
			}

			public readonly string Folder;
			public readonly UdpClient Client;
			public object Instance;

			public void Tick()
			{
				if (Instance == null)
					Instance = Activator.CreateInstance(ScriptType("TelemetryScript"));
				Harness.GetMethod("Tick").Invoke(null, new[] { Instance });
			}

			/// <summary>The next packet the script sent, or null when none comes within the time given.</summary>
			public byte[] Packet(int milliseconds = 2000)
			{
				Client.Client.ReceiveTimeout = milliseconds;
				var from = new IPEndPoint(IPAddress.Any, 0);
				try
				{
					return Client.Receive(ref from);
				}
				catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut)
				{
					return null;
				}
			}

			public void Dispose()
			{
				if (Instance != null)
					Harness.GetMethod("Abort").Invoke(null, new[] { Instance });
				Client.Close();
				Directory.Delete(Folder, true);
			}
		}

		/// <summary>The byte a field of Turn 10's Dash layout starts at.</summary>
		static readonly Dictionary<string, int> Dash = new Dictionary<string, int>
		{
			{ "IsRaceOn", 0 }, { "EngineMaxRpm", 8 }, { "EngineIdleRpm", 12 }, { "CurrentEngineRpm", 16 }, { "AccelerationX", 20 },
			{ "VelocityZ", 40 }, { "AngularVelocityY", 48 }, { "Yaw", 56 }, { "Pitch", 60 }, { "Roll", 64 }, { "CarOrdinal", 212 },
			{ "PositionX", 232 }, { "PositionY", 236 }, { "PositionZ", 240 }, { "Speed", 244 }, { "Accel", 303 }, { "Brake", 304 },
			{ "Gear", 307 }, { "Steer", 308 },
		};

		static float Float(byte[] packet, string name) { return BitConverter.ToSingle(packet, Dash[name]); }
		static int Int32(byte[] packet, string name) { return BitConverter.ToInt32(packet, Dash[name]); }

		/// <summary>The packets given, in turn, to the Wheel Telemetry plugin's decoder, and what it reads from them; null when it takes none.</summary>
		static WheelTelemetry? Decode(params byte[][] packets)
		{
			var telemetryType = TestControllerDevice.Manager.TelemetryTypes.Single(x => x.Name == "Wheel Telemetry");
			// Without its worker, as WheelTelemetryTest makes it: packets are given to it, and it opens no socket.
			var provider = (IPluginWheelTelemetry)Activator.CreateInstance(telemetryType.Type, Any, null, new object[] { false }, null);
			try
			{
				var take = provider.GetType().GetMethod("TakeUdp");
				var taken = false;
				for (var i = 0; i < packets.Length; i++)
					taken = (bool)take.Invoke(provider, new object[] { 37150, packets[i], packets[i].Length, 5000L + i * 16 });
				var sample = WheelTelemetry.Neutral;
				if (!taken || !provider.TryReadTelemetry(ref sample))
					return null;
				return sample;
			}
			finally
			{
				((IDisposable)provider).Dispose();
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("GTA V's game script compiles with ScriptHookVDotNet's C# compiler against the part of the version 3 API that ScriptHookVDotNet 3 and ScriptHookVDotNet Enhanced share, with no warnings, and its packets are Turn 10's 311-byte Dash")]
		public void The_game_script_compiles_against_the_api_both_scripthookvdotnet_flavours_share()
		{
			var script = Script();
			var scriptType = ScriptType("TelemetryScript");
			Assert.IsTrue(StubType("GTA.Script").IsAssignableFrom(scriptType), "The script's class is not a ScriptHookVDotNet script.");
			Assert.IsNotNull(scriptType.GetConstructor(System.Type.EmptyTypes), "ScriptHookVDotNet makes a script with a public constructor without parameters.");
			Assert.AreEqual(1, script.GetExportedTypes().Count(x => StubType("GTA.Script").IsAssignableFrom(x)), "ScriptHookVDotNet runs every script class it finds: one is wanted.");
			Assert.AreEqual(311, (int)ScriptType("ForzaDash").GetField("Length").GetValue(null), "Turn 10's Dash layout is 311 bytes.");
		}

		[TestMethod, TestCategory("plugins")]
		[Description("On foot the script sends the race on, the player's speed and position, as pitch the ground's slope along the way the player moves, and the red line, so x360ce's decoder takes the packet; the rest stays neutral")]
		public void On_foot_the_pitch_is_the_ground_slope_and_x360ces_decoder_takes_the_packet()
		{
			using (var run = new ScriptRun())
			{
				// Walking north at 5 m/s up a 10 % slope; GTA's world has X east, Y north and Z up.
				var ped = Body("Ped");
				Set(ped, "Position", Vector(100f, 200f, 30f));
				Set(ped, "Velocity", Vector(0f, 5f, 0f));
				Set(ped, "Speed", 5f);
				SetHarness("Ground", new Func<float, float, float>((x, y) => 30f + (y - 200f) * 0.1f));
				var packets = new List<byte[]>();
				// A frame apart, as the game runs the script: the decoder takes Forza packets once their timestamps advance.
				for (var i = 0; i < 4; i++)
				{
					if (i > 0)
						System.Threading.Thread.Sleep(40);
					run.Tick();
					var next = run.Packet();
					Assert.IsNotNull(next, "The script sent nothing.");
					packets.Add(next);
				}
				var packet = packets[0];
				Assert.AreEqual(311, packet.Length);
				Assert.AreEqual(1, Int32(packet, "IsRaceOn"));
				Assert.AreEqual(5f, Float(packet, "Speed"), 0.0001f);
				Assert.AreEqual(5f, Float(packet, "VelocityZ"), 0.0001f, "Velocity is in the player's own axes: Z forward.");
				Assert.AreEqual((float)Math.Atan(0.1), Float(packet, "Pitch"), 0.0001f, "Pitch is the slope of the ground ahead of and behind the player.");
				Assert.AreEqual(100f, Float(packet, "PositionX"), 0.0001f);
				Assert.AreEqual(30f, Float(packet, "PositionY"), 0.0001f, "Position has Y up, as Forza's axes do.");
				Assert.AreEqual(200f, Float(packet, "PositionZ"), 0.0001f);
				Assert.AreEqual(7000f, Float(packet, "EngineMaxRpm"), 0.001f, "On foot the packet carries the red line a vehicle's does.");
				Assert.AreEqual(1400f, Float(packet, "EngineIdleRpm"), 0.001f);
				foreach (var neutral in new[] { "CurrentEngineRpm", "AccelerationX", "AngularVelocityY", "Yaw", "Roll" })
					Assert.AreEqual(0f, Float(packet, neutral), neutral + " is neutral on foot.");
				Assert.AreEqual(0, packet[Dash["Accel"]]);
				Assert.AreEqual(0, packet[Dash["Gear"]]);

				var sample = Decode(packets.ToArray());
				Assert.IsTrue(sample.HasValue, "x360ce's Forza decoder drops the packets sent on foot.");
				Assert.AreEqual(18f, sample.Value.SpeedKmh, 0.001f, "5 m/s is 18 km/h.");
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("In a vehicle the pitch is the road's slope rather than the body's, which dives under braking; engine, gear and pedals come from the vehicle, and x360ce's decoder reads its speed")]
		public void In_a_vehicle_the_pitch_is_the_road_slope_rather_than_the_body_pitch()
		{
			using (var run = new ScriptRun())
			{
				SetHarness("InVehicle", true);
				SetHarness("Rpm", 0.5f);
				SetHarness("Gear", 3);
				SetControl(71, 1f);
				SetControl(72, 0.25f);
				SetControl(59, -0.5f);
				var car = Body("Vehicle");
				Set(car, "Position", Vector(10f, 20f, 5f));
				Set(car, "Velocity", Vector(0f, 20f, 0f));
				Set(car, "Speed", 20f);
				// Nose down 5 degrees under braking, on a flat road.
				Set(car, "Rotation", Vector(-5f, 0f, 0f));
				SetHarness("Ground", new Func<float, float, float>((x, y) => 4f));
				var packets = new List<byte[]>();
				// A frame apart, as the game runs the script: the decoder takes Forza packets once their timestamps advance.
				for (var i = 0; i < 4; i++)
				{
					if (i > 0)
						System.Threading.Thread.Sleep(40);
					run.Tick();
					var next = run.Packet();
					Assert.IsNotNull(next, "The script sent nothing.");
					packets.Add(next);
				}
				var packet = packets[0];
				Assert.AreEqual(1, Int32(packet, "IsRaceOn"));
				Assert.AreEqual(0f, Float(packet, "Pitch"), 0.0001f, "The road is flat, whatever the body does.");
				Assert.AreEqual(20f, Float(packet, "Speed"), 0.0001f);
				Assert.AreEqual(7000f, Float(packet, "EngineMaxRpm"), 0.001f);
				Assert.AreEqual(1400f, Float(packet, "EngineIdleRpm"), 0.001f, "GTA idles at a fifth of the red line.");
				Assert.AreEqual(3500f, Float(packet, "CurrentEngineRpm"), 0.001f);
				Assert.AreEqual(3, packet[Dash["Gear"]]);
				Assert.AreEqual(255, packet[Dash["Accel"]]);
				Assert.AreEqual(64, packet[Dash["Brake"]]);
				Assert.AreEqual(-64, (sbyte)packet[Dash["Steer"]]);
				Assert.AreEqual(0, Int32(packet, "CarOrdinal"));
				var sample = Decode(packets.ToArray());
				Assert.IsTrue(sample.HasValue, "x360ce's Forza decoder does not take the packets sent in a vehicle.");
				Assert.AreEqual("Forza Data Out", sample.Value.Source);
				Assert.AreEqual(72f, sample.Value.SpeedKmh, 0.001f, "20 m/s is 72 km/h.");
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Paused, loading, in a cutscene, dead or online, the script sends only race off packets, nothing else of the game, one a second")]
		public void Paused_or_online_sends_only_race_off_once_a_second()
		{
			foreach (var native in new[] { "IS_PAUSE_MENU_ACTIVE", "GET_IS_LOADING_SCREEN_ACTIVE", "IS_CUTSCENE_ACTIVE", "IS_PLAYER_SWITCH_IN_PROGRESS", "NETWORK_IS_SESSION_STARTED", "NETWORK_IS_IN_SESSION", "dead" })
			{
				using (var run = new ScriptRun())
				{
					SetHarness("InVehicle", true);
					SetHarness("Rpm", 0.5f);
					var car = Body("Vehicle");
					Set(car, "Velocity", Vector(0f, 20f, 0f));
					Set(car, "Speed", 20f);
					if (native == "dead")
						SetHarness("PlayerDead", true);
					else
						SetFlag(native, true);
					run.Tick();
					var packet = run.Packet();
					Assert.IsNotNull(packet, native + ": the script sent nothing.");
					Assert.AreEqual(0, Int32(packet, "IsRaceOn"), native + ": the race is not off.");
					Assert.IsTrue(packet.Skip(Dash["EngineMaxRpm"]).All(x => x == 0), native + ": a race off packet carries something of the game.");
					run.Tick();
					Assert.IsNull(run.Packet(300), native + ": a second race off packet within a second.");
				}
			}
		}

		#endregion

		#region The installer

		/// <summary>A folder of the test's own, holding a pretend file of each name given.</summary>
		static string NewGameFolder(params string[] files)
		{
			var folder = Path.Combine(Path.GetTempPath(), "x360ce.WheelTelemetryGame." + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(folder);
			foreach (var file in files)
				File.WriteAllBytes(Path.Combine(folder, file), new byte[0]);
			return folder;
		}

		static string[] Files(string folder)
		{
			return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
		}

		/// <summary>A game's row, as the plugin finds it in the data x360ce gives it.</summary>
		static ITelemetryGame Find(string gamePath)
		{
			return (ITelemetryGame)Internal("GameData").GetMethod("Find", Any).Invoke(null, new object[] { PluginTelemetryData.Current, gamePath });
		}

		static string Installer(string method, string gamePath, params object[] more)
		{
			var arguments = new object[] { PluginTelemetryData.Current, Find(gamePath), gamePath }.Concat(more).ToArray();
			return (string)Internal("GameInstaller").GetMethod(method, Any).Invoke(null, arguments);
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Install writes only the files the game's rows name, with the port put into its settings, and Remove deletes only those; with no copy of x360ce's, mods the person put in the game's folder stay; a game without such rows has none written")]
		public void Install_and_remove_touch_only_the_games_files()
		{
			Type();
			var game = NewGameFolder("GTA5_Enhanced.exe", "ForzaHorizon6.exe", "ScriptHookV.dll", "ScriptHookVDotNet.asi");
			try
			{
				Directory.CreateDirectory(Path.Combine(game, "scripts"));
				File.WriteAllText(Path.Combine(game, "scripts", "Other.cs"), "// another mod");
				var exe = Path.Combine(game, "GTA5_Enhanced.exe");
				var before = Files(game);
				Assert.IsNull(Installer("Install", exe, 5300, (string)null), "The files were not installed.");
				var script = Path.Combine(game, "scripts", ScriptFileName);
				var settings = Path.Combine(game, "scripts", SettingsFileName);
				CollectionAssert.AreEquivalent(before.Concat(new[] { script, settings }).ToArray(), Files(game), "Only the script and its settings are written.");
				Assert.AreEqual(ScriptSource(), File.ReadAllText(script), "The script installed is the one the plugin carries.");
				CollectionAssert.AreEqual(new[] { "Port=5300", "Rate=60" }, File.ReadAllLines(settings).Where(x => !x.StartsWith(";")).ToArray(),
					"The settings are the port and the rate, the keys the script reads.");
				Assert.AreEqual(5300, (int)Internal("GameInstaller").GetMethod("ReadPort", Any).Invoke(null, new object[] { PluginTelemetryData.Current, Find(exe), game }),
					"The page reads the port back from the installed settings.");
				Assert.IsNull(Installer("WritePort", exe, 5301), "The port was not written.");
				Assert.AreEqual(5301, (int)Internal("GameInstaller").GetMethod("ReadPort", Any).Invoke(null, new object[] { PluginTelemetryData.Current, Find(exe), game }),
					"A port changed on the page is not written into the installed settings.");
				Assert.IsNull(Installer("Remove", exe, (string)null), "The files were not removed.");
				CollectionAssert.AreEquivalent(before, Files(game), "Remove takes away the game's files, and nothing else: without x360ce's copy, the mods stay.");

				// Forza Horizon 6 is set in its own menus: nothing to write.
				Assert.IsNull(Installer("Install", Path.Combine(game, "ForzaHorizon6.exe"), 37150, (string)null));
				CollectionAssert.AreEquivalent(before, Files(game), "Something was written for a game whose rows name no file.");
				// A file the Games tab says is there, but is not, is refused.
				Assert.IsNotNull(Installer("Install", Path.Combine(game, "GTA5.exe"), 37150, (string)null), "A game file that is not there was taken.");
				CollectionAssert.AreEquivalent(before, Files(game));
			}
			finally
			{
				Directory.Delete(game, true);
			}
		}

		static System.Type Downloader { get { return Internal("ModDownloader"); } }

		/// <summary>A mod of the game with this program file, by its place in the game's list.</summary>
		static ITelemetryGameMod Mod(string gamePath, int order)
		{
			var game = Find(gamePath);
			return PluginTelemetryData.Current.GameMods.Single(x => x.TelemetryGameId == game.TelemetryGameId && x.ModOrder == order);
		}

		/// <summary>A field of one of the plugin's objects, by its name.</summary>
		static object Field(object target, string name)
		{
			return target.GetType().GetField(name, Any).GetValue(target);
		}

		/// <summary>A zip made in the test, each entry holding "zip " and its own path.</summary>
		static byte[] Zip(params string[] entries)
		{
			using (var memory = new MemoryStream())
			{
				using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
				{
					foreach (var entry in entries)
						using (var writer = new StreamWriter(archive.CreateEntry(entry).Open()))
							writer.Write("zip " + entry);
				}
				return memory.ToArray();
			}
		}

		static string Extract(byte[] zip, ITelemetryGameMod mod, string store)
		{
			return (string)Downloader.GetMethod("Extract", Any).Invoke(null, new object[] { zip, mod, store, "test release", "https://www.example.com/test.zip" });
		}

		static string ModState(ITelemetryGameMod mod, string folder, string store)
		{
			return (string)Internal("GameData").GetMethod("ModState", Any).Invoke(null, new object[] { mod, folder, store });
		}

		static string ModStoreFolder(string dataFolder, string gameFolder)
		{
			return (string)Internal("ModStore").GetMethod("Folder", Any).Invoke(null, new object[] { dataFolder, gameFolder });
		}

		static string[] ModStoreFiles(ITelemetryGameMod mod)
		{
			return (string[])Internal("ModStore").GetMethod("Files", Any).Invoke(null, new object[] { mod });
		}

		static string NewTempFolderPath(string name)
		{
			return Path.Combine(Path.GetTempPath(), "x360ce." + name + "." + Guid.NewGuid().ToString("N"));
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Download reads GitHub's latest release, its tag, the asset whose name the mod's DownloadFile matches and its SHA-256 digest, and on a publisher's page the first link whose file name matches, made absolute: Script Hook V's zip, never its SDK")]
		public void Download_reads_the_release_from_github_and_the_link_from_the_page()
		{
			Type();
			var enhanced = Mod("GTA5_Enhanced.exe", 2);
			const string debug = "https://github.com/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases/download/v1.1.0.6/ScriptHookVDotNetEnhanced-v1.1.0.6-Debug.zip";
			const string zip = "https://github.com/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases/download/v1.1.0.6/ScriptHookVDotNetEnhanced-v1.1.0.6.zip";
			// As GitHub answers, with members the download does not read.
			var json = "{\"url\":\"https://api.github.com/repos/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases/1\",\"tag_name\":\"v1.1.0.6\",\"name\":\"v1.1.0.6\",\"draft\":false,\"assets\":["
				+ "{\"id\":1,\"name\":\"ScriptHookVDotNetEnhanced-v1.1.0.6-Debug.zip\",\"label\":null,\"uploader\":{\"login\":\"Chiheb-Bacha\",\"id\":185803421},\"size\":10,\"digest\":\"sha256:0000\",\"browser_download_url\":\"" + debug + "\"},"
				+ "{\"id\":2,\"name\":\"ScriptHookVDotNetEnhanced-v1.1.0.6.zip\",\"label\":null,\"size\":20,\"digest\":\"sha256:f10da8819fa6814fb0a04553567d2516934eac96b16af06ad8f315f0da00473a\",\"browser_download_url\":\"" + zip + "\"}],"
				+ "\"body\":\"Changes\\r\\n- one\"}";
			var parse = Downloader.GetMethod("ParseRelease", Any);
			var download = parse.Invoke(null, new object[] { json, enhanced.DownloadFile });
			Assert.IsNotNull(download, "No asset found for " + enhanced.DownloadFile + ".");
			Assert.AreEqual("v1.1.0.6", Field(download, "Release"), "The release is the tag.");
			Assert.AreEqual(zip, Field(download, "Url"), "The asset taken is the zip the mod's DownloadFile names, not the first one.");
			Assert.AreEqual("f10da8819fa6814fb0a04553567d2516934eac96b16af06ad8f315f0da00473a", Field(download, "Digest"), "The digest is the SHA-256 GitHub publishes.");
			Assert.IsNull(Field(download, "Referer"), "A GitHub download needs no page as its Referer.");
			// An asset uploaded before GitHub published digests has none.
			var community = parse.Invoke(null, new object[] { "{\"tag_name\":\"v3.6.0\",\"assets\":[{\"name\":\"ScriptHookVDotNet.zip\",\"digest\":null,"
				+ "\"browser_download_url\":\"https://github.com/scripthookvdotnet/scripthookvdotnet/releases/download/v3.6.0/ScriptHookVDotNet.zip\"}]}", Mod("GTA5.exe", 2).DownloadFile });
			Assert.IsNotNull(community, "No asset found for Community Script Hook V .NET.");
			Assert.AreEqual("v3.6.0", Field(community, "Release"));
			Assert.IsNull(Field(community, "Digest"), "A digest was made up for an asset that has none.");
			Assert.IsNull(parse.Invoke(null, new object[] { json, "^Other\\.zip$" }), "An asset of another name was taken.");
			// What a server sends never throws past the download's own handling: the JSON null, an asset that is not on the web,
			// and JSON that is no release, whose SerializationException the download words as "Could not download".
			Assert.IsNull(parse.Invoke(null, new object[] { "null", enhanced.DownloadFile }), "The JSON null read as a release.");
			Assert.IsNull(parse.Invoke(null, new object[] { json.Replace(zip, "file:///C:/ScriptHookVDotNetEnhanced-v1.1.0.6.zip"), enhanced.DownloadFile }),
				"An asset whose address is not an http or https one was taken.");
			// An answer that is not a release is either refused by the JSON reader, which the download turns into its words, or
			// read with no assets: never taken as a release.
			foreach (var notRelease in new[] { "<html>rate limit</html>", "[1,2]", "{\"assets\":\"none\"}" })
			{
				object read;
				try
				{
					read = parse.Invoke(null, new object[] { notRelease, enhanced.DownloadFile });
				}
				catch (TargetInvocationException thrown)
				{
					Assert.IsInstanceOfType(thrown.InnerException, typeof(System.Runtime.Serialization.SerializationException),
						notRelease + ": not the exception the download turns into its words.");
					continue;
				}
				Assert.IsNull(read, notRelease + ": read as a release.");
			}

			// dev-c.com's table, the SDK linked first here so that only the mod's DownloadFile keeps it out.
			var hook = Mod("GTA5_Enhanced.exe", 1);
			const string page = "https://www.dev-c.com/gtav/scripthookv/";
			var html = "<table border=\"1\" class=\"tftablew\" id=\"tfhover\"><tbody>"
				+ "<tr><th>Version</th><td>v3889.0 / 1158.13</td></tr>"
				+ "<tr><th>For developers</th><td><a href=\"/files/ScriptHookV_SDK_1.0.617.1a.zip\" target=\"_blank\">Download SDK</a></td></tr>"
				+ "<tr><th>Download</th><td><a href='/files/ScriptHookV_3889.0_1158.13.zip' target=\"_blank\">Download</a></td></tr>"
				+ "<tr><th>International support</th><td><a href=\"http://gtaforums.com/topic/932648-script-hook-v/\" rel=\"nofollow\">Topic on gtaforums</a></td></tr>"
				+ "</tbody></table>";
			var find = Downloader.GetMethod("FindLink", Any);
			Assert.AreEqual("https://www.dev-c.com/files/ScriptHookV_3889.0_1158.13.zip", find.Invoke(null, new object[] { html, page, hook.DownloadFile }),
				"Not Script Hook V's zip, made absolute against its page.");
			Assert.IsNull(find.Invoke(null, new object[] { html.Replace("ScriptHookV_3889.0_1158.13.zip", "other.zip"), page, hook.DownloadFile }),
				"The SDK, or another file, was taken for Script Hook V.");
			// Links that are no web address, though their names match, are passed over, and the page's own zip is still found.
			var odd = "<a href=\"http://[bad/ScriptHookV_1.0_1.0.zip\">x</a><a href=\"file:///C:/ScriptHookV_1.0_1.0.zip\">x</a>"
				+ "<a href=\"javascript:get('ScriptHookV_1.0_1.0.zip')\">x</a><a href=\"mailto:ScriptHookV_1.0_1.0.zip\">x</a>"
				+ "<a href=\"\">x</a>";
			Assert.IsNull(find.Invoke(null, new object[] { odd, page, hook.DownloadFile }), "A link that is no web address was taken.");
			Assert.AreEqual("https://www.dev-c.com/files/ScriptHookV_3889.0_1158.13.zip", find.Invoke(null, new object[] { odd + html, page, hook.DownloadFile }),
				"Script Hook V's zip is not found after links that are no web address.");
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Extract writes into x360ce's copy only the files the mod's InstallFiles lists, each by its file name, whichever way the zip separates its folders and whatever case it uses, and records the release; a zip that lacks one, or is not a zip, writes nothing")]
		public void Extract_takes_only_the_listed_files_and_refuses_a_zip_without_them()
		{
			Type();
			var hook = Mod("GTA5_Enhanced.exe", 1);
			var store = NewTempFolderPath("WheelTelemetryStore");
			var refused = NewTempFolderPath("WheelTelemetryStore");
			try
			{
				var zip = Zip("bin/ScriptHookV.dll", "bin\\xinput1_4.dll", "BIN/args.txt", "bin/dinput8.dll", "bin/NativeTrainer.asi", "readme.txt");
				Assert.IsNull(Extract(zip, hook, store), "The zip was refused.");
				CollectionAssert.AreEquivalent(new[] { "ScriptHookV.dll", "xinput1_4.dll", "args.txt", hook.Name + ".txt" },
					Directory.GetFiles(store).Select(Path.GetFileName).ToArray(), "Only the listed files and the record are written: no trainer, no other edition's loader.");
				Assert.AreEqual("zip bin\\xinput1_4.dll", File.ReadAllText(Path.Combine(store, "xinput1_4.dll")), "The file was not written whole.");
				Assert.AreEqual("zip BIN/args.txt", File.ReadAllText(Path.Combine(store, "args.txt")));
				var record = File.ReadAllLines(Path.Combine(store, hook.Name + ".txt"));
				CollectionAssert.AreEqual(new[] { "Release=test release", "Url=https://www.example.com/test.zip", "SHA256=" + Downloader.GetMethod("Sha256", Any).Invoke(null, new object[] { zip }) },
					record, "The record names the release, the zip's address and its SHA-256.");
				Assert.AreEqual("Downloaded test release. Press Install.", ModState(hook, NewTempFolderPath("WheelTelemetryGame"), store), "The mod's line names the release downloaded.");

				var problem = Extract(Zip("bin/ScriptHookV.dll", "bin/xinput1_4.dll"), hook, refused);
				StringAssert.Contains(problem, "bin/args.txt", "The refusal does not name the file the zip lacks.");
				Assert.IsFalse(Directory.Exists(refused), "A zip without every listed file had something written.");
				StringAssert.Contains(Extract(Encoding.UTF8.GetBytes("<html>Download</html>"), hook, refused), "not a zip");
				Assert.IsFalse(Directory.Exists(refused), "A page sent in place of the zip had something written.");
				// A download cut short ends before the zip's directory, and no bytes at all are no zip either.
				StringAssert.Contains(Extract(zip.Take(zip.Length / 2).ToArray(), hook, refused), "not a zip");
				StringAssert.Contains(Extract(new byte[0], hook, refused), "not a zip");
				Assert.IsFalse(Directory.Exists(refused), "A zip cut short had something written.");
			}
			finally
			{
				foreach (var folder in new[] { store, refused })
					if (Directory.Exists(folder))
						Directory.Delete(folder, true);
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("Install copies x360ce's copy of the mods, args.txt included, and the script into the game's folder, and is refused before anything is downloaded; x360ce's start moves nothing; Remove leaves the game's folder as it was, moves a mod the person put there into x360ce's copy rather than delete it, and Install puts everything back without a new download")]
		public void Install_and_remove_round_trip_keeps_x360ces_copy()
		{
			Type();
			var game = NewGameFolder("GTA5_Enhanced.exe");
			var data = NewTempFolderPath("WheelTelemetryData");
			try
			{
				var exe = Path.Combine(game, "GTA5_Enhanced.exe");
				var store = ModStoreFolder(data, game);
				StringAssert.StartsWith(store, Path.Combine(data, "Mods") + "\\", "x360ce's copy is not in the plugin's own folder.");
				var hook = Mod(exe, 1);
				var net = Mod(exe, 2);
				var empty = Files(game);
				Assert.AreEqual("Not downloaded.", ModState(hook, game, store));
				Assert.AreEqual("Press Download first: Script Hook V is not downloaded.", Installer("Install", exe, 37150, store));
				CollectionAssert.AreEquivalent(empty, Files(game), "A refused Install wrote something.");

				// Script Hook V downloaded; Script Hook V .NET Enhanced unzipped into the game's folder by hand.
				Assert.IsNull(Extract(Zip("bin/ScriptHookV.dll", "bin/xinput1_4.dll", "bin/dinput8.dll", "bin/args.txt", "bin/NativeTrainer.asi"), hook, store));
				var byHand = ModStoreFiles(net);
				foreach (var file in byHand)
					File.WriteAllText(Path.Combine(game, file), "hand " + file);
				var before = Files(game);
				Assert.IsNull(Installer("Install", exe, 37150, store), "Install was refused.");
				var installed = before.Concat(new[] { "ScriptHookV.dll", "xinput1_4.dll", "args.txt", "scripts\\" + ScriptFileName, "scripts\\" + SettingsFileName }
					.Select(x => Path.Combine(game, x))).ToArray();
				CollectionAssert.AreEquivalent(installed, Files(game), "Install copies Script Hook V's files, args.txt included, and the script: no trainer, no other edition's loader.");
				Assert.AreEqual("zip bin/args.txt", File.ReadAllText(Path.Combine(game, "args.txt")), "args.txt, which switches BattlEye off, is Script Hook V's.");
				StringAssert.StartsWith(ModState(hook, game, store), "Installed: ScriptHookV.dll");
				StringAssert.Contains(ModState(hook, game, store), "xinput1_4.dll", "ModState must show the xinput1_4.dll loader.");
				// Deleting the loader while ScriptHookV.dll stays must show it as missing, not fully installed.
				var loaderPath = Path.Combine(game, "xinput1_4.dll");
				var loaderContent = File.ReadAllText(loaderPath);
				File.Delete(loaderPath);
				StringAssert.Contains(ModState(hook, game, store), "Missing: xinput1_4.dll", "Missing xinput1_4.dll loader must be reported.");
				File.WriteAllText(loaderPath, loaderContent);

				// Nothing moves by itself: x360ce's start leaves the game's folder as Install left it.
				var plugin = Type().NewInstance();
				((IPluginGameStart)plugin).DataFolder = data;
				plugin.GamePath = exe;
				((IPluginGameStart)plugin).Start();
				CollectionAssert.AreEquivalent(installed, Files(game), "x360ce's start moved the game's files.");

				Assert.IsNull(Installer("Remove", exe, store), "Remove was refused.");
				CollectionAssert.AreEquivalent(empty, Files(game), "Remove left x360ce's files, or the mod put there by hand.");
				foreach (var file in byHand)
					Assert.AreEqual("hand " + file, File.ReadAllText(Path.Combine(store, file)), file + ", of which x360ce had no copy, was lost.");
				foreach (var file in new[] { "ScriptHookV.dll", "xinput1_4.dll", "args.txt" })
					Assert.IsTrue(File.Exists(Path.Combine(store, file)), "x360ce's copy lost " + file + ".");
				StringAssert.StartsWith(ModState(net, game, store), "Downloaded ScriptHookVDotNet.asi", "A mod Remove moved into x360ce's copy is not shown as kept there.");

				// Install again puts everything back, with no new download.
				Assert.IsNull(Installer("Install", exe, 37150, store));
				foreach (var file in byHand)
					Assert.AreEqual("hand " + file, File.ReadAllText(Path.Combine(game, file)), file + " did not come back.");
				Assert.IsNull(Installer("Remove", exe, store));
				CollectionAssert.AreEquivalent(empty, Files(game));
			}
			finally
			{
				Directory.Delete(game, true);
				if (Directory.Exists(data))
					Directory.Delete(data, true);
			}
		}

		[TestMethod, TestCategory("plugins"), TestCategory("internet")]
		[Description("Download gets Script Hook V from dev-c.com, Community Script Hook V .NET and Script Hook V .NET Enhanced from GitHub, each into x360ce's copy with every file Install copies; the Enhanced zip's SHA-256 is the digest GitHub publishes")]
		public void Download_gets_the_mods_from_their_official_sources()
		{
			Type();
			var legacy = NewTempFolderPath("WheelTelemetryStore");
			var enhanced = NewTempFolderPath("WheelTelemetryStore");
			try
			{
				// Two stores, as two game folders have: both Script Hook V .NETs name their files alike.
				var downloads = new[]
				{
					Tuple.Create(Mod("GTA5.exe", 1), legacy),
					Tuple.Create(Mod("GTA5.exe", 2), legacy),
					Tuple.Create(Mod("GTA5_Enhanced.exe", 2), enhanced),
				};
				var release = Internal("ModStore").GetMethod("Release", Any);
				foreach (var download in downloads)
				{
					var mod = download.Item1;
					var problem = (string)Downloader.GetMethod("Download", Any).Invoke(null, new object[] { mod, download.Item2 });
					Assert.IsNull(problem, problem);
					foreach (var file in ModStoreFiles(mod))
						Assert.IsTrue(File.Exists(Path.Combine(download.Item2, file)), mod.Name + ": " + file + " was not downloaded.");
					var name = (string)release.Invoke(null, new object[] { download.Item2, mod });
					Assert.IsFalse(string.IsNullOrEmpty(name), mod.Name + ": no release recorded.");
					Console.WriteLine(mod.Name + ": release " + name + ", " + File.ReadAllLines(Path.Combine(download.Item2, mod.Name + ".txt"))[1]);
				}

				var net = downloads[2].Item1;
				var answer = (byte[])Downloader.GetMethod("Get", Any).Invoke(null, new object[] { "https://api.github.com/repos/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases/latest", null, "application/vnd.github+json" });
				var published = Downloader.GetMethod("ParseRelease", Any).Invoke(null, new object[] { Encoding.UTF8.GetString(answer), net.DownloadFile });
				var digest = (string)Field(published, "Digest");
				Assert.IsNotNull(digest, "GitHub publishes no digest for " + net.Name + "'s zip any more.");
				var sha256 = File.ReadAllLines(Path.Combine(enhanced, net.Name + ".txt")).Single(x => x.StartsWith("SHA256="));
				Assert.AreEqual("SHA256=" + digest, sha256, "The zip downloaded is not the one GitHub publishes.");
				Console.WriteLine(net.Name + ": GitHub's digest sha256:" + digest + " matches the zip downloaded.");
			}
			finally
			{
				foreach (var folder in new[] { legacy, enhanced })
					if (Directory.Exists(folder))
						Directory.Delete(folder, true);
			}
		}

		#endregion

		#region The plugin in x360ce

		[TestMethod, TestCategory("plugins"), TestCategory("critical")]
		[Description("A fresh options file loads the Wheel Telemetry Games plugin enabled, as every built-in plugin, its games from x360ce's data; unticking it unloads it, and the choice is kept")]
		public void A_fresh_options_file_loads_the_plugin_enabled()
		{
			LoadDefaults();
			var options = new Options();
			var app = typeof(PluginManager).Assembly;
			using (var manager = new PluginManager(null, null, () => false, app, options.IsPluginEnabled))
			{
				manager.LoadEmbedded();
				var file = manager.Files.Single(x => x.Name == PluginName);
				Assert.IsTrue(file.Enabled, "The plugin starts unticked.");
				Assert.AreEqual(PluginFileState.Loaded, file.State, file.Reason);
				Assert.IsNull(file.Reason, "A game plugin is something the plugin offers.");
				Assert.IsTrue(manager.Files.All(x => x.Enabled && x.State == PluginFileState.Loaded),
					"The built-in plugins load by default.");
				Assert.IsFalse(PluginManager.IsOffByDefault(PluginName), "The plugin is off by default.");
				var type = manager.GameTypes.Single(x => x.File == file);
				Assert.AreEqual("Wheel Telemetry Games", type.Name);
				CollectionAssert.AreEquivalent(SettingsManager.TelemetryGames.Items.Select(x => x.FileName).ToArray(), type.FileNames,
					"The games are x360ce's, from its TelemetryGames data.");
				Assert.IsNotNull(type.ControlType, "The plugin has no page.");

				options.SetPluginEnabled(PluginName, false);
				manager.SetEnabled(PluginName, false);
				Assert.IsFalse(file.Enabled, "Unticking left the plugin ticked.");
				Assert.AreEqual(PluginFileState.Disabled, file.State, file.Reason);
				Assert.IsFalse(manager.GameTypes.Any(x => x.File == file), "An unticked plugin offers its Games tab page.");
			}
			var serializer = new XmlSerializer(typeof(Options));
			var text = new StringWriter();
			serializer.Serialize(text, options);
			var saved = (Options)serializer.Deserialize(new StringReader(text.ToString()));
			using (var restarted = new PluginManager(null, null, () => false, app, saved.IsPluginEnabled))
			{
				restarted.LoadEmbedded();
				Assert.AreEqual(PluginFileState.Disabled, restarted.Files.Single(x => x.Name == PluginName).State, "The choice to untick it was not kept.");
			}
		}

		[TestMethod, TestCategory("plugins"), TestCategory("games"), TestCategory("ui")]
		[Description("The Games tab shows x360ce's own settings on its first page for every game, and the Wheel Telemetry Games tab, with the game's page and Help, only for a game x360ce's telemetry data names; the settings page still binds to the game selected")]
		public void The_games_tab_shows_the_plugin_tab_only_for_its_games()
		{
			Type();
			var names = new[] { "GTA5.exe", "GTA5_Enhanced.exe", "ForzaHorizon6.exe", "F1_25.exe", "other.exe" };
			var folder = NewGameFolder(names);
			try
			{
				Ui.OnUiThread(() =>
				{
					using (var form = new Form())
					using (var panel = new GamesGridUserControl { Dock = DockStyle.Fill })
					{
						form.Controls.Add(panel);
						form.Show();
						var grid = panel.GamesDataGridView;
						var games = new SortableBindingList<UserGame>();
						foreach (var name in names)
							games.Add(new UserGame { FileName = name, FullPath = Path.Combine(folder, name), IsEnabled = true });
						// The list's own columns only: nothing under it may make the list's window, and bind its games, before
						// the list is told to make no columns of its own.
						Assert.AreEqual(8, grid.Columns.Count, "The games list made columns of its own.");
						grid.DataSource = games;
						Application.DoEvents();
						var tabs = panel.GameTabControl;
						Func<string[]> shown = () => tabs.TabPages.Cast<TabPage>().Select(x => x.Text).ToArray();
						Action<string> select = name =>
						{
							var row = grid.Rows.Cast<DataGridViewRow>().Single(x => ((UserGame)x.DataBoundItem).FileName == name);
							grid.ClearSelection();
							row.Selected = true;
							Application.DoEvents();
						};
						foreach (var name in names.Take(4))
						{
							select(name);
							CollectionAssert.AreEqual(new[] { "x360ce", "Wheel Telemetry Games" }, shown(), name + ": the tabs.");
							Assert.AreSame(panel.GameSettingsTabPage, tabs.TabPages[0], "x360ce's own settings come first.");
							var inner = tabs.TabPages[1].Controls.OfType<TabControl>().Single();
							var gameName = SettingsManager.TelemetryGames.Items.Single(x => x.FileName == name).GameName;
							CollectionAssert.AreEqual(new[] { gameName, "Help" }, inner.TabPages.Cast<TabPage>().Select(x => x.Text).ToArray(),
								name + ": the plugin's tab holds the game's page, then its help.");
							Assert.AreEqual(Type().ControlType, inner.TabPages[0].Controls.Cast<Control>().Single().GetType(), name + ": the plugin's page.");
						}
						select("other.exe");
						CollectionAssert.AreEqual(new[] { "x360ce" }, shown(), "A game x360ce's data does not name has no plugin tab.");

						// The settings page shows and changes the game selected, as before.
						var other = games.Single(x => x.FileName == "other.exe");
						Assert.AreSame(other, panel.GameDetailsControl.CurrentItem);
						Assert.AreSame(panel.GameSettingsTabPage, panel.GameDetailsControl.Parent, "The game's settings are on the x360ce page.");
						var box = (CheckBox)panel.GameDetailsControl.Controls.Find(nameof(GameDetailsUserControl.HookCOMCheckBox), true).Single();
						var mask = other.HookMask;
						box.Checked = !box.Checked;
						Assert.AreEqual((int)HookMask.HookCOM, (other.HookMask ^ mask) & (int)HookMask.HookCOM, "Ticking a hook on the x360ce page does not reach the game.");
					}
				});
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod, TestCategory("plugins"), TestCategory("ui")]
		[Description("One page made from a game's rows: the actions and the port across the top; GTA V puts its warnings before its steps and shows the mods each edition needs, installed or not downloaded, with Download, Install and Remove, Install greyed until every mod is downloaded or in the game's folder; Forza Horizon 6 shows its steps with the port and no Download or Install; every control is named and none hidden")]
		public void The_page_is_made_from_the_games_rows()
		{
			Type();
			var folder = NewGameFolder(
				"GTA5.exe", "GTA5_Enhanced.exe", "PlayGTAV.exe", "ForzaHorizon6.exe",
				"ScriptHookV.dll", "dinput8.dll", "xinput1_4.dll", "args.txt",
				"ScriptHookVDotNet.asi", "ScriptHookVDotNet.ini", "ScriptHookVDotNet2.dll", "ScriptHookVDotNet3.dll", "MinHook.x64.dll");
			var empty = NewGameFolder("GTA5_Enhanced.exe");
			var data = NewTempFolderPath("WheelTelemetryData");
			try
			{
				Ui.OnUiThread(() =>
				{
					foreach (var path in new[] { "GTA5.exe", "GTA5_Enhanced.exe", "ForzaHorizon6.exe" }.Select(x => Path.Combine(folder, x)).Concat(new[] { Path.Combine(empty, "GTA5_Enhanced.exe") }))
					{
						var exe = Path.GetFileName(path);
						var game = Type().NewInstance();
						((IPluginGameStart)game).DataFolder = data;
						game.GamePath = path;
						using (var form = new Form())
						using (var page = (Control)Activator.CreateInstance(Type().ControlType, game))
						{
							page.Dock = DockStyle.Fill;
							form.Controls.Add(page);
							form.Show();
							Application.DoEvents();
							var controls = Descendants(page).ToArray();
							foreach (var control in controls)
							{
								Assert.IsFalse(string.IsNullOrEmpty(control.Name), exe + ": " + control.GetType().Name + " \"" + control.Text + "\" has no name.");
								Assert.IsTrue(control.Visible, exe + ": " + control.Name + " is hidden.");
							}
							Func<string, Control> named = name => controls.SingleOrDefault(x => x.Name == name);
							Func<string, string> link = name => (string)((LinkLabel)named(name)).Links[0].LinkData;
							var table = (TableLayoutPanel)named("MainTableLayoutPanel");
							var actions = named("ActionsFlowLayoutPanel");
							Assert.AreEqual(0, table.GetRow(actions), exe + ": the actions come first, across the top.");
							var portBox = (NumericUpDown)named("PortUpDown");
							Assert.AreSame(actions, portBox.Parent, exe + ": the port is beside the actions.");
							Assert.AreSame(actions, named("OpenFolderButton").Parent, exe + ": Open game folder is with the actions.");
							Assert.AreEqual(37150, (int)portBox.Value, exe + ": the game sends to the Wheel Telemetry plugin's port.");
							Assert.IsNotNull(named("OpenFolderButton"), exe + ": no Open game folder.");
							Assert.AreEqual("Forza Data Out, from Turn 10 Studios and Playground Games.", named("FormatValueLabel").Text, exe + ": the format, from x360ce's list.");
							StringAssert.StartsWith(link("FormatLinkLabel"), "https://support.forza.net/", exe + ": the format's specification.");
							if (exe == "ForzaHorizon6.exe")
							{
								Assert.AreEqual("Forza Horizon 6", page.Text);
								Assert.IsNull(named("Warning1Label"), "Forza Horizon 6 has no warnings.");
								Assert.IsNull(named("InstallButton"), "Install shows only for a game whose rows name files.");
								Assert.IsNull(named("Mod1ValueLabel"), "Forza Horizon 6 needs no mods.");
								Assert.IsNull(named("DownloadButton"), "Download shows only for a game with mods.");
								Assert.IsNull(named("PlayButton"), "Play shows only for a game with custom launch.");
								Assert.AreEqual("Set Data Out IP Port to 37150.", named("Step4Label").Text, "A step shows the port on the page.");
								portBox.Value = 5301;
								Application.DoEvents();
								Assert.AreEqual("Set Data Out IP Port to 5301.", named("Step4Label").Text, "A step follows the port.");
								continue;
							}
							Assert.AreEqual("GTA V", page.Text);
							var steps = (TableLayoutPanel)named("StepsTableLayoutPanel");
							Assert.AreEqual(0, steps.GetRow(named("WarningsTableLayoutPanel")), exe + ": the warnings come before the steps.");
							Assert.AreSame(actions, named("InstallButton").Parent, exe + ": Install is with the actions.");
							var warnings = string.Join(" ", controls.Where(x => x.Name.StartsWith("Warning")).Select(x => x.Text));
							foreach (var words in new[] { "Story mode only", "BattlEye", "GTA Online", "ban" })
								StringAssert.Contains(warnings, words);
							Assert.AreEqual("https://www.dev-c.com/gtav/scripthookv/", link("Mod1LinkLabel"));
							Assert.IsNull(named("Mod3ValueLabel"), exe + ": two mods, Script Hook V and a Script Hook V .NET.");
							Assert.IsNull(named("StoryModeValueLabel"), exe + ": no story mode row.");
							var download = named("DownloadButton");
							Assert.AreSame(actions, download.Parent, exe + ": Download is with the actions.");
							Assert.IsTrue(download.Enabled, exe + ": Download greyed.");
							var play = named("PlayButton");
							Assert.IsNotNull(play, exe + ": custom launch button missing on page.");
							Assert.AreSame(actions, play.Parent, exe + ": PlayButton is with the actions.");
							Assert.AreEqual("Play Story Mode (no BattlEye)", play.Text, exe + ": PlayButton text.");
							Assert.AreEqual(exe == "GTA5.exe"
								? "https://github.com/scripthookvdotnet/scripthookvdotnet/releases"
								: "https://github.com/Chiheb-Bacha/ScriptHookVDotNetEnhanced/releases", link("Mod2LinkLabel"));
							if (path.StartsWith(empty))
							{
								Assert.AreEqual("Not downloaded.", named("Mod1ValueLabel").Text);
								Assert.AreEqual("Not downloaded.", named("Mod2ValueLabel").Text);
								Assert.IsFalse(named("InstallButton").Enabled, "Install before the mods are downloaded.");
								Assert.IsFalse(named("RemoveButton").Enabled, "Remove with nothing in the game's folder.");
								Assert.IsFalse(play.Enabled, "PlayButton must be disabled when PlayGTAV.exe is missing.");
								continue;
							}
							Assert.IsTrue(play.Enabled, exe + ": PlayButton greyed, even though PlayGTAV.exe is in the folder.");
							Assert.IsTrue(named("InstallButton").Enabled, exe + ": Install greyed, with every mod in the game's folder.");
							Assert.IsTrue(named("RemoveButton").Enabled, exe + ": Remove greyed, with the mods' files in the game's folder.");
							StringAssert.StartsWith(named("Mod1ValueLabel").Text, "Installed: ScriptHookV.dll");
							StringAssert.Contains(named("Mod1ValueLabel").Text, exe == "GTA5.exe" ? "dinput8.dll" : "xinput1_4.dll",
								exe + ": Script Hook V status must show the loader DLL.");
							if (exe == "GTA5.exe")
								StringAssert.StartsWith(named("Mod2ValueLabel").Text, "Installed: ScriptHookVDotNet3.dll");
							else
								StringAssert.Contains(named("Mod2ValueLabel").Text, "which is not Script Hook V .NET Enhanced",
									"A Script Hook V .NET that does not name itself Enhanced is the wrong one for GTA V Enhanced.");
						}
					}
				});
			}
			finally
			{
				Directory.Delete(folder, true);
				Directory.Delete(empty, true);
				if (Directory.Exists(data))
					Directory.Delete(data, true);
			}
		}

		[TestMethod, TestCategory("plugins"), TestCategory("ui"), TestCategory("languages")]
		[Description("GTA V custom launch targets PlayGTAV.exe in the same folder with -nobattleye, and MainControl shows the launch button right after the Game dropdown and before Add Game... cleanly in every language")]
		public void Custom_launch_targets_PlayGTAV_and_shows_on_game_bar_before_Add_Game()
		{
			var type = Type();
			var manager = TestControllerDevice.Manager;
			var withLauncher = NewGameFolder("GTA5_Enhanced.exe", "GTA5.exe", "PlayGTAV.exe", "ForzaHorizon6.exe", "F1_25.exe");
			var withoutLauncher = NewGameFolder("GTA5_Enhanced.exe");
			var oldManager = PluginManager.Current;
			var oldCloud = Global.CloudClient;
			var oldTheme = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Theme;
			var oldLook = JocysCom.ClassLibrary.Controls.ControlsHelper.LookFromTheme;
			try
			{
				// 1. Contract & target resolution: PlayGTAV.exe in the same folder, NOT GTA5_Enhanced.exe.
				foreach (var exeName in new[] { "GTA5_Enhanced.exe", "GTA5.exe" })
				{
					var exePath = Path.Combine(withLauncher, exeName);
					var launch = manager.GetGameLaunch(exePath);
					Assert.IsNotNull(launch, exeName + " should offer custom launch.");
					Assert.AreEqual(Path.Combine(withLauncher, "PlayGTAV.exe"), launch.FilePath, exeName + " must launch PlayGTAV.exe in the same folder.");
					Assert.AreEqual("-nobattleye", launch.Arguments, exeName + " must pass -nobattleye.");
					Assert.AreEqual(withLauncher, launch.WorkingDirectory, exeName + " working directory must be the game folder.");
					Assert.AreEqual("Play Story Mode (no BattlEye)", launch.Label);
					Assert.IsTrue(launch.Enabled, exeName + " launch should be enabled when PlayGTAV.exe exists.");
				}
				var missingLaunch = manager.GetGameLaunch(Path.Combine(withoutLauncher, "GTA5_Enhanced.exe"));
				Assert.IsNotNull(missingLaunch, "Missing PlayGTAV.exe still declares the launch button.");
				Assert.IsFalse(missingLaunch.Enabled, "Missing PlayGTAV.exe must disable the button.");
				StringAssert.Contains(missingLaunch.Description, "PlayGTAV.exe");

				Assert.IsNull(manager.GetGameLaunch(Path.Combine(withLauncher, "ForzaHorizon6.exe")), "Forza Horizon 6 needs no custom launch.");
				Assert.IsNull(manager.GetGameLaunch(Path.Combine(withLauncher, "F1_25.exe")), "F1 25 needs no custom launch.");

				// 2. Host Game bar placement, visibility, and layout across all 11 languages.
				Ui.OnUiThread(() =>
				{
					if (Global.CloudClient == null)
						Global.CloudClient = new CloudClient();
					PluginManager.Current = manager;
					JocysCom.ClassLibrary.Controls.Themes.FormsTheme.SetTheme(JocysCom.ClassLibrary.Controls.Themes.ThemeType.Light);
					var problems = new List<string>();
					using (var form = new BaseFormWithHeader())
					using (var main = new MainControl { Dock = DockStyle.Fill })
					{
						form.Size = PadPageShortWindowTest.MinimumWindowSize();
						form.Controls.Add(main);
						form.Controls.SetChildIndex(main, 0);
						var x360ceGame = new UserGame { FileName = "x360ce.exe", FileProductName = "X360CE", FullPath = Path.Combine(withLauncher, "x360ce.exe") };
						var gtaGame = new UserGame { FileName = "GTA5_Enhanced.exe", FileProductName = "Grand Theft Auto V Enhanced", FullPath = Path.Combine(withLauncher, "GTA5_Enhanced.exe") };
						var forzaGame = new UserGame { FileName = "ForzaHorizon6.exe", FileProductName = "Forza Horizon 6", FullPath = Path.Combine(withLauncher, "ForzaHorizon6.exe") };
						main.GameToCustomizeComboBox.ComboBox.DisplayMember = nameof(UserGame.DisplayName);
						main.GameToCustomizeComboBox.Items.Add(x360ceGame);
						main.GameToCustomizeComboBox.Items.Add(gtaGame);
						main.GameToCustomizeComboBox.Items.Add(forzaGame);
						JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Apply(form);
						JocysCom.ClassLibrary.Controls.UiTree.UiLanguage.Register(main);
						form.Show();
						Application.DoEvents();

						main.UpdateGameLaunchButton(x360ceGame);
						Assert.IsFalse(main.LaunchGameButton.Visible, "x360ce.exe must not show LaunchGameButton.");

						main.UpdateGameLaunchButton(forzaGame);
						Assert.IsFalse(main.LaunchGameButton.Visible, "ForzaHorizon6.exe must not show LaunchGameButton.");

						main.GameToCustomizeComboBox.SelectedItem = gtaGame;
						main.UpdateGameLaunchButton(gtaGame);
						Application.DoEvents();
						Assert.IsTrue(main.LaunchGameButton.Visible, "GTA5_Enhanced.exe must show LaunchGameButton.");
						Assert.IsTrue(main.LaunchGameButton.Enabled, "GTA5_Enhanced.exe LaunchGameButton must be enabled when PlayGTAV.exe exists.");
						Assert.AreEqual("Play Story Mode (no BattlEye)", main.LaunchGameButton.Text);
						Assert.IsTrue(main.LaunchGameButton.Bounds.Left >= main.GameToCustomizeComboBox.Bounds.Right,
							"LaunchGameButton must sit to the right of GameToCustomizeComboBox.");
						Assert.IsTrue(main.LaunchGameButton.Bounds.Right <= main.AddGameButton.Bounds.Left,
							"LaunchGameButton must sit before AddGameButton.");

						var bar = main.GamesToolStrip;
						foreach (var language in AppLanguages.All)
						{
							AppLanguages.Use(language);
							Application.DoEvents();
							var visible = bar.Items.Cast<ToolStripItem>().Where(x => x.Available).ToList();
							ToolStripItem prev = null;
							foreach (var item in visible)
							{
								if (item.Placement != ToolStripItemPlacement.Main)
									problems.Add(language.Culture + ": " + item.Name + " pushed off bar");
								else if (item.Bounds.Width <= 0 || item.Bounds.Right > bar.ClientSize.Width + 1)
									problems.Add(language.Culture + ": " + item.Name + " outside bar " + item.Bounds + " vs " + bar.ClientSize);
								if (item != main.GameToCustomizeComboBox)
								{
									var preferred = item.GetPreferredSize(System.Drawing.Size.Empty).Width;
									if (item.Bounds.Width < preferred - 1)
										problems.Add(language.Culture + ": " + item.Name + " clipped (" + item.Bounds.Width + " < " + preferred + ")");
								}
								if (prev != null && item.Bounds.Left < prev.Bounds.Right)
									problems.Add(language.Culture + ": " + item.Name + " overlaps " + prev.Name);
								prev = item;
							}
							if (main.GameToCustomizeComboBox.Bounds.Width < 100)
								problems.Add(language.Culture + ": GameToCustomizeComboBox too narrow (" + main.GameToCustomizeComboBox.Bounds.Width + "px)");
						}
						AppLanguages.Use(AppLanguages.All[0]);

						// Disabling the plugin hides the launch button immediately.
						manager.SetEnabled(PluginName, false);
						Application.DoEvents();
						Assert.IsFalse(main.LaunchGameButton.Visible, "Disabling the plugin must hide LaunchGameButton.");
						manager.SetEnabled(PluginName, true);
						Application.DoEvents();
						Assert.IsTrue(main.LaunchGameButton.Visible, "Re-enabling the plugin must restore LaunchGameButton.");
					}
					Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems));
				});
			}
			finally
			{
				AppLanguages.Use(AppLanguages.All[0]);
				if (!manager.GameTypes.Any(x => x.File.Name == PluginName))
					manager.SetEnabled(PluginName, true);
				PluginManager.Current = oldManager;
				JocysCom.ClassLibrary.Controls.Themes.FormsTheme.SetTheme(oldTheme);
				JocysCom.ClassLibrary.Controls.ControlsHelper.LookFromTheme = oldLook;
				Global.CloudClient = oldCloud;
				Directory.Delete(withLauncher, true);
				Directory.Delete(withoutLauncher, true);
			}
		}

		[TestMethod, TestCategory("plugins")]
		[Description("The plugin's help names every game of x360ce's telemetry data, and the plugins help carries the same text")]
		public void The_help_names_every_game_and_the_plugins_help_carries_it()
		{
			var help = Type().Description;
			Assert.IsNotNull(help, "The plugin has no help.");
			foreach (var name in SettingsManager.TelemetryGames.Items.Select(x => x.GameName).Distinct())
				StringAssert.Contains(help, name, "The help does not name " + name + ".");
			var plugins = AppHelper.ReadHelp(AppHelper.HelpPluginsResource).Replace("\r\n", "\n");
			StringAssert.Contains(plugins, help.Replace("\r\n", "\n"), "docs/Help.Plugins.md does not carry the plugin's help as the plugin gives it.");
		}

		/// <summary>The page's controls at any depth, but for the parts Windows Forms makes inside a number box.</summary>
		static IEnumerable<Control> Descendants(Control parent)
		{
			foreach (Control child in parent.Controls)
			{
				yield return child;
				if (child is UpDownBase)
					continue;
				foreach (var grandChild in Descendants(child))
					yield return grandChild;
			}
		}

		#endregion
	}
}
