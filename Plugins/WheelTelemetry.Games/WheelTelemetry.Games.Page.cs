using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace x360ce.Plugins.Samples
{
	/// <summary>
	/// A game's page on the Games tab, made from its catalogue entry alone: across the top, Open game folder, Download for a
	/// game with mods, Install and Remove for a game the plugin installs files into, and the port; on the left the game and
	/// the telemetry it sends, each mod it needs with whether it is installed or downloaded and its official page, the
	/// installed files, and what x360ce must have on to read the game; on the right its warnings, then the numbered steps.
	/// </summary>
	/// <remarks>
	/// One layout for every game: nothing here is about one game. x360ce makes it with the plugin's instance for the game
	/// selected. The port starts as the one the installed files send to, or the Wheel Telemetry plugin's; a change is shown in
	/// the steps and written into files already installed. The game's files move only when the person presses a button:
	/// Download fetches each mod into x360ce's copy for the game's folder, on a thread of its own; Install copies that copy
	/// and the game's files into the game's folder; Remove takes them out again. The page reads the game's folder and
	/// x360ce's copy once a second, so a change made outside x360ce shows at once, and draws only what changed.
	///
	/// Tables of a caption, its value, and the action for it. Drawn in the system colours, so x360ce's theme applies, and
	/// laid out by the table and automatic sizes, with the room between controls taken from the font, so it follows the font
	/// and the zoom. Every control is named, so the AI door reaches it, and a control that cannot be used now is greyed, never
	/// hidden.
	/// </remarks>
	public class WheelTelemetryGamesPage : UserControl
	{
		public WheelTelemetryGamesPage(WheelTelemetryGames plugin)
		{
			_gamePath = plugin.GamePath ?? "";
			_folder = Path.GetDirectoryName(_gamePath) ?? "";
			_data = plugin.TelemetryData;
			_game = GameData.Find(_data, _gamePath);
			_store = ModStore.Folder(plugin.DataFolder, _folder);
			_port = _game == null ? GameData.DefaultPort : GameInstaller.ReadPort(_data, _game, _folder);
			Name = "WheelTelemetryGamesPage";
			// The page's name on the plugin's tab: the game's.
			AccessibleName = _game == null ? "Game" : _game.GameName;
			_texts.Add(() => Text = _game == null ? PluginText.T("WheelTelemetry.Games.Game", "Game") : _game.GameName);
			AccessibleDescription = "What to do so the game sends its telemetry to x360ce’s Wheel Telemetry plugin.";
			// As tall as x360ce's own page of the game: what does not fit scrolls.
			AutoScroll = true;
			SuspendLayout();
			Build();
			ResumeLayout(false);
			PerformLayout();
			_timer = new Timer { Interval = 1000 };
			_timer.Tick += (s, e) => ShowState();
			_timer.Start();
			ShowState();
			EventHandler languageChanged = (s, e) =>
			{
				ApplyTexts();
				ShowState();
			};
			PluginText.Changed += languageChanged;
			Disposed += (s, e) => PluginText.Changed -= languageChanged;
		}

		readonly string _gamePath;
		readonly string _folder;
		readonly IPluginTelemetryData _data;
		readonly ITelemetryGame _game;
		ITelemetryGameStep[] _stepRows = new ITelemetryGameStep[0];
		ITelemetryGameFile[] _files = new ITelemetryGameFile[0];
		ITelemetryGameMod[] _modRows = new ITelemetryGameMod[0];
		readonly Timer _timer;
		int _port;

		/// <summary>x360ce's copy of the game's mods, see <see cref="ModStore.Folder"/>; null when x360ce gave the plugin no folder.</summary>
		readonly string _store;

		/// <summary>True while Download runs.</summary>
		bool _downloading;

		/// <summary>What Download, Install or Remove last said went wrong, shown in place of the files' state until the next press.</summary>
		string _problem;

		/// <summary>True while the page sets its own controls, which must not write the files again.</summary>
		bool _showing;

		#region Controls

		internal TableLayoutPanel MainTableLayoutPanel;
		internal FlowLayoutPanel ActionsFlowLayoutPanel;
		internal TableLayoutPanel GameTableLayoutPanel;
		internal TableLayoutPanel StepsTableLayoutPanel;
		internal TableLayoutPanel WarningsTableLayoutPanel;
		internal Label GameValueLabel;
		internal Button OpenFolderButton;
		internal Label FormatValueLabel;
		internal NumericUpDown PortUpDown;
		internal Label FilesValueLabel;
		internal Button DownloadButton;
		internal Button InstallButton;
		internal Button RemoveButton;
		internal Button PlayButton;
		internal Label WheelTelemetryNoteLabel;
		ToolTip _toolTip;
		readonly List<Label> _steps = new List<Label>();
		readonly List<Label> _mods = new List<Label>();

		/// <summary>Gives each control its room from the font: run again when the font changes.</summary>
		readonly List<Action<int>> _spacing = new List<Action<int>>();

		/// <summary>Puts each text the page sets once in the language chosen: run again when the language changes.</summary>
		readonly List<Action> _texts = new List<Action>();

		/// <summary>
		/// The actions across the top, as on x360ce's own pages; under them, on the left, the game and what it needs, each with
		/// whether it is there, and on the right the warnings and the steps.
		/// </summary>
		void Build()
		{
			MainTableLayoutPanel = NewTable(nameof(MainTableLayoutPanel), 2);
			MainTableLayoutPanel.Dock = DockStyle.Top;
			// Two halves: the game's state and the steps side by side.
			MainTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
			MainTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
			_spacing.Add(g => MainTableLayoutPanel.Padding = new Padding(g, g, g, 0));
			Controls.Add(MainTableLayoutPanel);
			if (_game == null)
			{
				var file = Path.GetFileName(_gamePath);
				var missing = NewValue("MissingLabel", "No entry", "x360ce’s telemetry data has no game for " + file + ".");
				_texts.Add(() => missing.Text = string.Format(PluginText.T("WheelTelemetry.Games.NoEntry", "x360ce’s telemetry data has no game for {0}."), file));
				AddWide(MainTableLayoutPanel, missing, 2);
				ApplyFont();
				ApplyTexts();
				return;
			}

			// The actions: what the page does to the game's folder, and the port the game sends to.
			ActionsFlowLayoutPanel = new FlowLayoutPanel
			{
				Name = nameof(ActionsFlowLayoutPanel),
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				Anchor = AnchorStyles.Left,
				WrapContents = true,
			};
			OpenFolderButton = NewButton(nameof(OpenFolderButton), () => PluginText.T("WheelTelemetry.Games.OpenGameFolder", "Open game folder"),
				"Open game folder", "Opens the game’s folder, which Install copies the files into.");
			OpenFolderButton.Click += (s, e) => Process.Start(new ProcessStartInfo(_folder) { UseShellExecute = true });
			ActionsFlowLayoutPanel.Controls.Add(OpenFolderButton);
			_files = GameData.Files(_data, _game);
			_modRows = GameData.Mods(_data, _game);
			var mods = _modRows;
			var paths = string.Join(" and ", _files.Select(x => x.TargetPath));
			if (mods.Length > 0)
			{
				DownloadButton = NewButton(nameof(DownloadButton), () => PluginText.T("WheelTelemetry.Games.Download", "Download"),
					"Download", "Downloads the latest release of each mod the game needs from its official source, and keeps the files the game needs in x360ce’s own folder, not in the game’s.");
				DownloadButton.Click += (s, e) => Download();
				ActionsFlowLayoutPanel.Controls.Add(DownloadButton);
			}
			if (_files.Length > 0)
			{
				InstallButton = NewButton(nameof(InstallButton), () => PluginText.T("WheelTelemetry.Games.Install", "Install"),
					"Install", (mods.Length > 0 ? "Copies x360ce’s copy of each mod and writes " : "Writes ") + paths + " into the game’s folder, and nothing else.");
				InstallButton.Click += (s, e) => Change(() => GameInstaller.Install(_data, _game, _gamePath, _port, _store));
				RemoveButton = NewButton(nameof(RemoveButton), () => PluginText.T("WheelTelemetry.Games.Remove", "Remove"),
					"Remove", "Deletes " + paths + (mods.Length > 0 ? " and the mods’ files" : "") + " from the game’s folder, and nothing else."
					+ (mods.Length > 0 ? " x360ce keeps its copy of the mods, and moves into it a mod file it has no copy of." : ""));
				RemoveButton.Click += (s, e) => Change(() => GameInstaller.Remove(_data, _game, _gamePath, _store));
				ActionsFlowLayoutPanel.Controls.Add(InstallButton);
				ActionsFlowLayoutPanel.Controls.Add(RemoveButton);
			}
			if (GameLauncher.HasCustomLaunch(_game))
			{
				var initial = GameLauncher.GetLaunch(_game, _gamePath);
				PlayButton = NewButton(nameof(PlayButton), () => GameLauncher.GetLaunch(_game, _gamePath).Label,
					GameLauncher.EnglishLabel(_game), initial == null ? "" : initial.Description);
				PlayButton.Click += (s, e) => Change(() => GameLauncher.Start(GameLauncher.GetLaunch(_game, _gamePath)));
				ActionsFlowLayoutPanel.Controls.Add(PlayButton);
				_toolTip = new ToolTip();
			}
			var portLabel = new Label { Name = "PortLabel", AutoSize = true, Anchor = AnchorStyles.Left };
			_texts.Add(() => portLabel.Text = PluginText.T("WheelTelemetry.Games.Port", "Port"));
			PortUpDown = NewNumber(nameof(PortUpDown), "Port", "The UDP port on this computer the game sends to: x360ce’s Wheel Telemetry plugin listens on 37150.", 1, 65535);
			PortUpDown.ValueChanged += (s, e) => SetPort((int)PortUpDown.Value);
			ActionsFlowLayoutPanel.Controls.Add(portLabel);
			ActionsFlowLayoutPanel.Controls.Add(PortUpDown);
			_spacing.Add(g =>
			{
				foreach (Control control in ActionsFlowLayoutPanel.Controls)
					control.Margin = new Padding(0, 0, g, 0);
				PortUpDown.Margin = Padding.Empty;
			});
			AddWide(MainTableLayoutPanel, ActionsFlowLayoutPanel, 2);

			// Left: the game, the telemetry it sends, the mods it needs and the files the plugin installs, each as it is now.
			GameTableLayoutPanel = NewTable(nameof(GameTableLayoutPanel), 3);
			// Captions as wide as the widest; values take the rest; links as wide as they are.
			GameTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			GameTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			GameTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			_spacing.Add(g => GameTableLayoutPanel.Margin = new Padding(0, 0, g, 0));
			GameValueLabel = NewValue(nameof(GameValueLabel), "Game", "The game, its file, and the telemetry it sends.");
			AddRow(GameTableLayoutPanel, "Game", () => PluginText.T("WheelTelemetry.Games.Game", "Game"), GameValueLabel, null);
			// The telemetry it sends, named and linked from x360ce's list of formats.
			var format = GameData.Format(_data, _game);
			var spec = GameData.Spec(_data, _game);
			FormatValueLabel = NewValue(nameof(FormatValueLabel), "Telemetry", "The telemetry the game sends, which x360ce’s Wheel Telemetry plugin reads.");
			_texts.Add(() => FormatValueLabel.Text = format == null
				? _game.TelemetryFormatId + "."
				: string.IsNullOrEmpty(format.Publisher)
					? format.Name + "."
					: string.Format(PluginText.T("WheelTelemetry.Games.FormatFrom", "{0}, from {1}."), format.Name, format.Publisher));
			AddRow(GameTableLayoutPanel, "Format", () => PluginText.T("WheelTelemetry.Games.Telemetry", "Telemetry"), FormatValueLabel,
				spec == null ? null : NewLink("FormatLinkLabel", "Specification", () => PluginText.T("WheelTelemetry.Games.Specification", "Specification"), spec.Url));
			for (var i = 0; i < mods.Length; i++)
			{
				var key = "Mod" + (i + 1);
				var name = mods[i].Name;
				var state = NewValue(key + "ValueLabel", name, "Whether " + name + " is in the game’s folder, " + mods[i].DetectFile + ", or downloaded into x360ce’s copy, and its release.");
				state.Tag = mods[i];
				_mods.Add(state);
				AddRow(GameTableLayoutPanel, key, () => name, state,
					NewLink(key + "LinkLabel", "Official page", () => PluginText.T("WheelTelemetry.Games.OfficialPage", "Official page"), mods[i].Url));
			}
			if (_files.Length > 0)
			{
				FilesValueLabel = NewValue(nameof(FilesValueLabel), "Installed files", "Whether " + paths + ", which Install writes, are in the game’s folder, or what Download, Install or Remove last said went wrong.");
				AddRow(GameTableLayoutPanel, "Files", () => PluginText.T("WheelTelemetry.Games.Files", "Files"), FilesValueLabel, null);
			}
			WheelTelemetryNoteLabel = NewValue(nameof(WheelTelemetryNoteLabel), "Wheel Telemetry", "What x360ce must have on to read the game’s telemetry.");
			_texts.Add(() => WheelTelemetryNoteLabel.Text = PluginText.T("WheelTelemetry.Games.WheelTelemetryNote", "x360ce reads it on the wheel’s controller tab: Game Telemetry, Enable live game telemetry ticked and Listen port the same as Port here; Wheel, Centering spring ticked."));
			AddWide(GameTableLayoutPanel, WheelTelemetryNoteLabel, 3);

			// Right: the warnings, together in the colours of a tip, then the numbered steps.
			StepsTableLayoutPanel = NewTable(nameof(StepsTableLayoutPanel), 2);
			StepsTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			StepsTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
			var warnings = GameData.Warnings(_data, _game);
			if (warnings.Length > 0)
			{
				WarningsTableLayoutPanel = NewTable(nameof(WarningsTableLayoutPanel), 1);
				WarningsTableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
				WarningsTableLayoutPanel.BackColor = SystemColors.Info;
				WarningsTableLayoutPanel.ForeColor = SystemColors.InfoText;
				_spacing.Add(g => WarningsTableLayoutPanel.Padding = new Padding(g / 2));
				for (var i = 0; i < warnings.Length; i++)
				{
					var warning = NewValue("Warning" + (i + 1) + "Label", "Warning", warnings[i].Text);
					warning.Text = warnings[i].Text;
					warning.Margin = Padding.Empty;
					WarningsTableLayoutPanel.RowStyles.Add(new RowStyle());
					WarningsTableLayoutPanel.RowCount = i + 1;
					WarningsTableLayoutPanel.Controls.Add(warning, 0, i);
				}
				AddWide(StepsTableLayoutPanel, WarningsTableLayoutPanel, 2);
			}
			_stepRows = GameData.Steps(_data, _game);
			for (var i = 0; i < _stepRows.Length; i++)
			{
				var step = NewValue("Step" + (i + 1) + "Label", "Step " + (i + 1), "Step " + (i + 1) + " of what to do.");
				_steps.Add(step);
				var number = (i + 1).ToString(CultureInfo.CurrentCulture) + ".";
				AddRow(StepsTableLayoutPanel, "Step" + (i + 1) + "Number", () => number, step, null);
			}

			MainTableLayoutPanel.RowStyles.Add(new RowStyle());
			MainTableLayoutPanel.RowCount = MainTableLayoutPanel.RowStyles.Count;
			MainTableLayoutPanel.Controls.Add(GameTableLayoutPanel, 0, MainTableLayoutPanel.RowStyles.Count - 1);
			MainTableLayoutPanel.Controls.Add(StepsTableLayoutPanel, 1, MainTableLayoutPanel.RowStyles.Count - 1);
			ApplyFont();
			ApplyTexts();
		}

		/// <summary>A table as tall as its rows and as wide as its column gives it.</summary>
		static TableLayoutPanel NewTable(string name, int columns)
		{
			return new TableLayoutPanel
			{
				Name = name,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
				ColumnCount = columns,
				Margin = Padding.Empty,
			};
		}

		/// <summary>Adds a row: its caption, in the language chosen, its value and its action, each with the room the font gives after it.</summary>
		/// <remarks>A value without an action spans the columns after it.</remarks>
		void AddRow(TableLayoutPanel table, string key, Func<string> caption, Control value, Control action)
		{
			var label = new Label { Name = key + "Label", AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top };
			_texts.Add(() => label.Text = caption());
			_spacing.Add(g =>
			{
				label.Margin = new Padding(0, 0, g, g);
				value.Margin = new Padding(0, 0, action == null ? 0 : g, g);
				if (action != null)
					action.Margin = new Padding(0, 0, 0, g);
			});
			var row = table.RowStyles.Count;
			table.RowStyles.Add(new RowStyle());
			table.RowCount = row + 1;
			table.Controls.Add(label, 0, row);
			table.Controls.Add(value, 1, row);
			if (action != null)
				table.Controls.Add(action, 2, row);
			else if (table.ColumnCount > 2)
				table.SetColumnSpan(value, table.ColumnCount - 1);
		}

		/// <summary>Adds a row of one control across a table.</summary>
		void AddWide(TableLayoutPanel table, Control control, int columns)
		{
			_spacing.Add(g => control.Margin = new Padding(0, 0, 0, g));
			var row = table.RowStyles.Count;
			table.RowStyles.Add(new RowStyle());
			table.RowCount = row + 1;
			table.Controls.Add(control, 0, row);
			table.SetColumnSpan(control, columns);
		}

		[System.ComponentModel.Localizable(false)]
		static Label NewValue(string name, string accessibleName, string description)
		{
			return new Label
			{
				Name = name,
				AutoSize = true,
				Anchor = AnchorStyles.Left | AnchorStyles.Right,
				AccessibleName = accessibleName,
				AccessibleDescription = description,
			};
		}

		/// <summary>A button with its words in the language chosen and its purpose in English, which the header shows under the mouse.</summary>
		[System.ComponentModel.Localizable(false)]
		Button NewButton(string name, Func<string> text, string accessibleName, string description)
		{
			var button = new Button
			{
				Name = name,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				Anchor = AnchorStyles.Left,
				UseVisualStyleBackColor = true,
				AccessibleName = accessibleName,
				AccessibleDescription = description,
			};
			_texts.Add(() => button.Text = text());
			_spacing.Add(g => button.Padding = new Padding(g / 2, 0, g / 2, 0));
			return button;
		}

		/// <summary>A link with its words in the language chosen, and its English name, which the AI door and screen readers read.</summary>
		[System.ComponentModel.Localizable(false)]
		LinkLabel NewLink(string name, string accessibleName, Func<string> text, string address)
		{
			var link = new LinkLabel
			{
				Name = name,
				AutoSize = true,
				Anchor = AnchorStyles.Left,
				AccessibleName = accessibleName,
				AccessibleDescription = "Opens " + address + " in the browser.",
			};
			_texts.Add(() => link.Text = text());
			link.Links[0].LinkData = address;
			link.LinkClicked += (s, e) => Process.Start(new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true });
			return link;
		}

		[System.ComponentModel.Localizable(false)]
		NumericUpDown NewNumber(string name, string accessibleName, string description, int minimum, int maximum)
		{
			var number = new NumericUpDown
			{
				Name = name,
				Minimum = minimum,
				Maximum = maximum,
				Anchor = AnchorStyles.Left,
				AccessibleName = accessibleName,
				AccessibleDescription = description,
			};
			// As wide as its largest number and its arrows, in the font's units.
			_spacing.Add(g => number.Width = TextRenderer.MeasureText(maximum.ToString(CultureInfo.CurrentCulture) + "0", Font).Width + SystemInformation.VerticalScrollBarWidth + g);
			return number;
		}

		/// <summary>Applies the page's captions and buttons in the selected language.</summary>
		void ApplyTexts()
		{
			foreach (var text in _texts)
				text();
		}

		/// <summary>Gives the controls their room from the page's font, which follows x360ce's font and zoom.</summary>
		void ApplyFont()
		{
			// Half a line, 8 pixels at 100 % in x360ce's font.
			var gap = Math.Max(1, (Font.Height + 1) / 2);
			foreach (var space in _spacing)
				space(gap);
		}

		protected override void OnFontChanged(EventArgs e)
		{
			base.OnFontChanged(e);
			if (MainTableLayoutPanel != null)
				ApplyFont();
		}

		#endregion

		#region What the page shows

		void ShowState()
		{
			if (IsDisposed || _game == null)
				return;
			_showing = true;
			try
			{
				var found = GameInstaller.IsGame(_game, _gamePath);
				SetText(GameValueLabel, found
					? string.Format(PluginText.T("WheelTelemetry.Games.GameAndFile", "{0}, {1}."),
						_game.GameName + (_game.Edition.Length == 0 ? "" : " " + _game.Edition), Path.GetFileName(_gamePath))
					: string.Format(PluginText.T("WheelTelemetry.Games.GameFileMissing", "The game’s file is not at {0}."), _gamePath));
				OpenFolderButton.Enabled = found;
				var port = _port.ToString(CultureInfo.InvariantCulture);
				for (var i = 0; i < _steps.Count; i++)
					SetText(_steps[i], _stepRows[i].Text.Replace(GameData.PortText, port));
				foreach (var mod in _mods)
					SetText(mod, !found ? PluginText.T("WheelTelemetry.Games.NoGameFolder", "No game folder.")
						: _downloading ? PluginText.T("WheelTelemetry.Games.Downloading", "Downloading…")
						: GameData.ModState((ITelemetryGameMod)mod.Tag, _folder, _store));
				SetNumber(PortUpDown, _port);
				if (DownloadButton != null)
					DownloadButton.Enabled = found && _store != null && !_downloading;
				if (FilesValueLabel != null)
				{
					var installed = found ? GameInstaller.Installed(_data, _game, _folder) : 0;
					SetText(FilesValueLabel, _problem ?? (!found ? PluginText.T("WheelTelemetry.Games.NoGameFolder", "No game folder.")
						: installed == 0 ? PluginText.T("WheelTelemetry.Games.NotInstalled", "Not installed.")
						: installed == _files.Length ? string.Format(PluginText.T("WheelTelemetry.Games.Installed", "Installed: {0}. They send to port {1}."), string.Join(", ", _files.Select(x => x.TargetPath)), port)
						: PluginText.T("WheelTelemetry.Games.PartlyInstalled", "Partly installed. Press Install again.")));
					// Greyed while Download writes x360ce's copy, which Install copies and Remove compares with.
					InstallButton.Enabled = found && !_downloading && GameInstaller.Missing(_modRows, _folder, _store) == null;
					RemoveButton.Enabled = found && !_downloading && installed + GameInstaller.ModFiles(_modRows, _folder) > 0;
				}
				if (PlayButton != null)
				{
					var launch = GameLauncher.GetLaunch(_game, _gamePath);
					PlayButton.Enabled = launch != null && launch.Enabled && !_downloading;
					if (launch != null)
					{
						SetText(PlayButton, launch.Label);
						PlayButton.AccessibleDescription = launch.Description ?? "";
						if (_toolTip != null && _toolTip.GetToolTip(PlayButton) != launch.Description)
							_toolTip.SetToolTip(PlayButton, launch.Description);
					}
				}
			}
			finally
			{
				_showing = false;
			}
		}

		static void SetText(Control control, string text)
		{
			if (control.Text != text)
				control.Text = text;
		}

		static void SetNumber(NumericUpDown number, int value)
		{
			var clamped = Math.Max(number.Minimum, Math.Min(number.Maximum, value));
			if (number.Value != clamped)
				number.Value = clamped;
		}

		#endregion

		#region What the page does

		/// <summary>Installs or removes, and says why Windows refused when it does: x360ce never asks for administrator rights by itself.</summary>
		void Change(Func<string> change)
		{
			try
			{
				_problem = change();
			}
			catch (UnauthorizedAccessException)
			{
				_problem = string.Format(PluginText.T("WheelTelemetry.Games.NeedsAdministrator",
					"Windows did not let x360ce write in {0}. That folder needs administrator rights: run x360ce as administrator and press the button again."), _folder);
			}
			catch (IOException ex)
			{
				_problem = string.Format(PluginText.T("WheelTelemetry.Games.CouldNotChange", "x360ce could not change the game’s folder: {0}"), ex.Message);
			}
			catch (System.ComponentModel.Win32Exception ex)
			{
				_problem = string.Format(PluginText.T("WheelTelemetry.Games.CouldNotStart", "x360ce could not start the game: {0}"), ex.Message);
			}
			ShowState();
		}

		/// <summary>
		/// Downloads every mod into x360ce's copy on a thread of its own, the button greyed and each mod's line saying so until
		/// it is done; what went wrong is shown where Install's problems are.
		/// </summary>
		/// <remarks>
		/// The download outlives the page, which another game selected disposes: what it wrote shows on the next page, which
		/// reads x360ce's copy.
		/// </remarks>
		void Download()
		{
			if (_downloading)
				return;
			_problem = null;
			_downloading = true;
			var store = _store;
			// x360ce's rows are read on the interface thread: the download gets copies.
			var mods = _modRows.Select(GameData.Copy).ToArray();
			ShowState();
			var thread = new System.Threading.Thread(() =>
			{
				var problems = mods.Select(x => ModDownloader.Download(x, store)).Where(x => x != null).ToArray();
				try
				{
					BeginInvoke((Action)(() =>
					{
						_downloading = false;
						_problem = problems.Length == 0 ? null : string.Join(" ", problems);
						ShowState();
					}));
				}
				catch (InvalidOperationException)
				{
					// The page was closed meanwhile.
				}
			})
			{
				IsBackground = true,
				Name = nameof(WheelTelemetryGamesPage) + "." + nameof(Download),
			};
			thread.Start();
		}

		/// <summary>Takes the port: the steps show it, and files already installed are written again with it.</summary>
		void SetPort(int port)
		{
			if (_showing)
				return;
			_port = port;
			if (_files.Length > 0 && GameInstaller.IsGame(_game, _gamePath) && GameInstaller.Installed(_data, _game, _folder) > 0)
				Change(() => GameInstaller.WritePort(_data, _game, _gamePath, _port));
			else
				ShowState();
		}

		#endregion

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				if (_timer != null)
					_timer.Dispose();
				if (_toolTip != null)
					_toolTip.Dispose();
			}
			base.Dispose(disposing);
		}
	}
}
