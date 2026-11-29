namespace x360ce.Plugins
{
	/// <summary>A game plugin that offers a custom way to start a game, shown as a button beside the Game list at the top of x360ce.</summary>
	/// <remarks>
	/// Optional: a class that implements <see cref="IPluginGame"/> implements this too. Whenever the selected game in x360ce's
	/// Game list changes, x360ce makes an instance for each loaded game plugin for that game, sets
	/// <see cref="IPluginGame.GamePath"/>, and calls <see cref="GetLaunch"/> on the interface thread. When it returns a
	/// <see cref="PluginGameLaunch"/>, x360ce shows a button beside the Game list, before Add Game..., and starts
	/// <see cref="PluginGameLaunch.FilePath"/> with <see cref="PluginGameLaunch.Arguments"/> when the person presses it.
	/// </remarks>
	public interface IPluginGameLaunch
	{
		/// <summary>The custom launch button for the game at <see cref="IPluginGame.GamePath"/>, or null when the game needs no custom launch.</summary>
		PluginGameLaunch GetLaunch();
	}

	/// <summary>What x360ce shows on a game plugin's custom launch button on the Game bar, and what pressing it starts.</summary>
	public sealed class PluginGameLaunch
	{
		/// <summary>The button's text, in the language chosen (see <see cref="PluginText.T"/>), such as "Play Story Mode (no BattlEye)".</summary>
		public string Label { get; set; }

		/// <summary>The button's English name for screen readers and the AI door; defaults to <see cref="Label"/> when empty.</summary>
		public string AccessibleName { get; set; }

		/// <summary>What the button does, or why it is disabled, shown in the header help and tooltip.</summary>
		public string Description { get; set; }

		/// <summary>The full path of the program file to start, such as C:\Games\GTAV\PlayGTAV.exe.</summary>
		public string FilePath { get; set; }

		/// <summary>The command-line arguments passed to <see cref="FilePath"/>, such as "-nobattleye".</summary>
		public string Arguments { get; set; }

		/// <summary>The working folder for the started process; defaults to the folder of <see cref="FilePath"/> when empty.</summary>
		public string WorkingDirectory { get; set; }

		/// <summary>True when the button can be pressed now; false greys it out and shows <see cref="Description"/>.</summary>
		public bool Enabled { get; set; } = true;
	}
}
