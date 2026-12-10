// @under-test: App.v3/Controls/PadControl.cs, App.v3/Common/SettingManager.cs
// @area: mapping   @layer: ui
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// Version 3's mapping boxes can always be opened and changed, and what is chosen in them is saved, for a controller
	/// mapped from the controller databases as for any other.
	/// </summary>
	/// <remarks>
	/// Version 3 ticks Map from controller databases by itself for every controller the databases know, so a box that the tick
	/// switches off is switched off for most people, and the tick is on another tab.
	///
	/// The controller page runs in an application domain of its own, as <see cref="V3DirectInputLayoutTest"/> explains, with
	/// x360ce.ini in that domain's folder. No controller is needed.
	/// </remarks>
	[TestClass]
	public class V3MappingBoxesTest
	{
		public TestContext TestContext { get; set; }

		[TestMethod, TestCategory("mapping"), TestCategory("critical"), Timeout(180000)]
		[Description("In version 3, every mapping box of a controller mapped from the controller databases can be used")]
		public void Every_mapping_box_can_be_used()
		{
			Run(nameof(V3Mapping.BoxesSwitchedOff));
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical"), Timeout(180000)]
		[Description("In version 3, a mapping chosen by hand is saved and stays when the settings are read again")]
		public void A_mapping_chosen_by_hand_is_kept()
		{
			Run(nameof(V3Mapping.ChosenByHand));
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical"), Timeout(180000)]
		[Description("In version 3, ticking Map from controller databases lets go of the controller's own mapping and stays ticked")]
		public void Ticking_map_from_controller_databases_holds()
		{
			Run(nameof(V3Mapping.TickedAgain));
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical"), Timeout(180000)]
		[Description("In version 3, a preset loaded for a controller mapped from the controller databases keeps its mapping")]
		public void A_loaded_preset_keeps_its_mapping()
		{
			Run(nameof(V3Mapping.PresetLoaded));
		}

		/// <summary>Runs one check in version 3's domain and fails with what it found wrong.</summary>
		void Run(string check)
		{
			var build = V3DirectInputLayoutTest.V3Build();
			if (build == null)
				Assert.Inconclusive("Version 3 is not built for a " + (Environment.Is64BitProcess ? "64" : "32") + "-bit process.");
			var copy = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "x360ce-tests", "v3-mapping-" + Guid.NewGuid().ToString("N")));
			var current = Environment.CurrentDirectory;
			AppDomain domain = null;
			string[] faults;
			try
			{
				V3DirectInputLayoutTest.CopyV3Build(build, copy.FullName);
				// Version 3 reads and writes x360ce.ini in the current folder, which the whole process shares.
				Environment.CurrentDirectory = copy.FullName;
				domain = AppDomain.CreateDomain("V3MappingBoxesTest", null, new AppDomainSetup
				{
					ApplicationBase = copy.FullName,
					ConfigurationFile = Path.Combine(copy.FullName, "x360ce.exe.config"),
				});
				var page = (V3Mapping)domain.CreateInstanceFromAndUnwrap(typeof(V3Mapping).Assembly.Location, typeof(V3Mapping).FullName);
				faults = page.Check(check, copy.FullName);
			}
			finally
			{
				if (domain != null)
					AppDomain.Unload(domain);
				Environment.CurrentDirectory = current;
				try { copy.Delete(true); }
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
			}
			Assert.AreEqual(0, faults.Length, string.Join(Environment.NewLine, faults));
		}

		/// <summary>Runs in version 3's domain: its controller page and its settings, joined as its main window joins them.</summary>
		public sealed class V3Mapping : MarshalByRefObject
		{
			const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
			const string IniFile = "x360ce.ini";
			static readonly Guid Instance = new Guid("11111111-2222-3333-4444-555555555555");
			static readonly string Section = "IG_" + Instance.ToString("N");

			object _manager;
			Type _managerType;
			Dictionary<string, Control> _map;
			bool _loading;

			public string[] Check(string check, string folder)
			{
				string[] faults = null;
				Exception failure = null;
				var ui = new Thread(() =>
				{
					try
					{
						Open(folder);
						faults = (string[])GetType().GetMethod(check).Invoke(this, null);
					}
					catch (Exception ex) { failure = ex; }
				});
				ui.SetApartmentState(ApartmentState.STA);
				ui.Start();
				if (!ui.Join(TimeSpan.FromSeconds(120)))
					return new[] { "The page did not answer within two minutes." };
				return failure != null ? new[] { failure.ToString() } : faults;
			}

			/// <summary>Makes the page of controller 1, for a device whose section is mapped from the controller databases.</summary>
			void Open(string folder)
			{
				EngineHelper.AppDataPath = Path.Combine(folder, "AppData");
				Application.EnableVisualStyles();
				Application.SetCompatibleTextRenderingDefault(false);
				var ini = new Ini(IniFile);
				ini.SetValue(Section, SettingName.ProductName, "Test Pad");
				ini.SetValue(Section, SettingName.InstanceGuid, Instance.ToString("D"));
				ini.SetValue(Section, SettingName.AutoMap, "1");
				var app = Assembly.Load("x360ce");
				_managerType = app.GetType("x360ce.App.SettingManager", true);
				_manager = _managerType.GetProperty("Current", Any).GetValue(null, null);
				var padType = app.GetType("x360ce.App.Controls.PadControl", true);
				var pad = (Control)Activator.CreateInstance(padType, 0);
				padType.GetMethod("InitPadControl", Any).Invoke(pad, null);
				// Never disposed: the domain's unloading ends it, as in V3DirectInputLayoutTest.
				var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-5000, -5000) };
				form.Controls.Add(pad);
				form.Show();
				_map = (Dictionary<string, Control>)padType.GetProperty("SettingsMap", Any).GetValue(pad, null);
				var all = (IDictionary)_managerType.GetProperty("SettingsMap", Any).GetValue(_manager, null);
				// The mapping and what decides where it comes from. The force feedback settings drive the main window's devices.
				foreach (var pair in _map.Where(x => IsTested(x.Key.Substring("PAD1\\".Length))))
					all.Add(pair.Key, pair.Value);
				// The device's page names its instance, which is the section its settings are kept in.
				Box(SettingName.InstanceGuid).Text = Instance.ToString("D");
				// Each change saved as it is made, except while settings are read, as the main window does.
				foreach (var control in _map.Values)
				{
					if (control is ComboBox)
						((ComboBox)control).SelectedIndexChanged += Changed;
					if (control is CheckBox)
						((CheckBox)control).CheckedChanged += Changed;
				}
				Read();
				Application.DoEvents();
			}

			static bool IsTested(string key)
			{
				return SettingName.IsMapping(key) || key == SettingName.AutoMap || key == SettingName.InstanceGuid;
			}

			void Changed(object sender, EventArgs e)
			{
				if (!_loading)
					_managerType.GetMethod("SaveSetting", new[] { typeof(Control) }).Invoke(_manager, new[] { sender });
			}

			void Read()
			{
				_loading = true;
				_managerType.GetMethod("ReadPadSettings", Any).Invoke(_manager, new object[] { IniFile, Section, 0 });
				_loading = false;
			}

			/// <summary>Picks a control for a mapping box, as a click in its menu does.</summary>
			void Choose(string key, string text)
			{
				_managerType.GetMethod("SetComboBoxValue", Any).Invoke(_manager, new object[] { Box(key), text });
			}

			Control Box(string key)
			{
				return _map["PAD1\\" + key];
			}

			bool Ticked
			{
				get { return ((CheckBox)Box(SettingName.AutoMap)).Checked; }
				set { ((CheckBox)Box(SettingName.AutoMap)).Checked = value; }
			}

			static string Saved(string key)
			{
				return new Ini(IniFile).GetValue(Section, key);
			}

			static void Expect(List<string> faults, string what, object expected, object actual)
			{
				if (!Equals(expected, actual))
					faults.Add(string.Format("{0}: expected '{1}', got '{2}'.", what, expected, actual));
			}

			public string[] BoxesSwitchedOff()
			{
				var faults = new List<string>();
				Expect(faults, "Map from controller databases ticked", true, Ticked);
				var boxes = _map.Where(x => SettingName.IsMapping(x.Key.Substring("PAD1\\".Length))).ToArray();
				if (boxes.Length < 20)
					faults.Add("Only " + boxes.Length + " mapping boxes were found.");
				faults.AddRange(boxes.Where(x => !x.Value.Enabled).Select(x => x.Key + " is switched off."));
				return faults.ToArray();
			}

			public string[] ChosenByHand()
			{
				var faults = new List<string>();
				Choose(SettingName.ButtonA, "Button 5");
				Choose(SettingName.ButtonB, "Button 6");
				Expect(faults, "A saved", "5", Saved(SettingName.ButtonA));
				Expect(faults, "B saved", "6", Saved(SettingName.ButtonB));
				Expect(faults, "AutoMap saved", "0", Saved(SettingName.AutoMap));
				Expect(faults, "Map from controller databases ticked", false, Ticked);
				Read();
				Expect(faults, "A shown once read again", "Button 5", Box(SettingName.ButtonA).Text);
				Expect(faults, "B shown once read again", "Button 6", Box(SettingName.ButtonB).Text);
				return faults.ToArray();
			}

			public string[] TickedAgain()
			{
				var faults = new List<string>();
				Ticked = false;
				Choose(SettingName.ButtonA, "Button 5");
				Expect(faults, "A saved", "5", Saved(SettingName.ButtonA));
				Ticked = true;
				Expect(faults, "Map from controller databases ticked", true, Ticked);
				Expect(faults, "AutoMap saved", "1", Saved(SettingName.AutoMap));
				Expect(faults, "A saved once ticked", "", Saved(SettingName.ButtonA));
				return faults.ToArray();
			}

			public string[] PresetLoaded()
			{
				var faults = new List<string>();
				var preset = new PadSetting { ButtonA = "7", ButtonB = "8" };
				_managerType.GetMethod("SetPadSetting", new[] { typeof(string), typeof(PadSetting) })
					.Invoke(_manager, new object[] { Section, preset });
				Read();
				Expect(faults, "A shown", "Button 7", Box(SettingName.ButtonA).Text);
				// Every setting is saved again on close.
				_managerType.GetMethod("SavePadSettings", Any).Invoke(_manager, new object[] { 0, IniFile });
				Expect(faults, "A saved", "7", Saved(SettingName.ButtonA));
				Expect(faults, "B saved", "8", Saved(SettingName.ButtonB));
				return faults.ToArray();
			}
		}
	}
}
