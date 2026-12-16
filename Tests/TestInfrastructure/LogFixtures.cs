using JocysCom.ClassLibrary.Runtime;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace x360ce.Tests
{
	/// <summary>What an action writes to the log, which goes nowhere else meanwhile.</summary>
	internal static class LogFixtures
	{
		/// <summary>Runs the action and returns every log line it wrote.</summary>
		public static List<KeyValuePair<string, TraceLevel>> Logged(Action action)
		{
			var lines = new List<KeyValuePair<string, TraceLevel>>();
			var log = LogHelper.Current;
			var custom = log.WriteLogCustom;
			var console = log.WriteLogConsole;
			var file = log.WriteLogFile;
			log.WriteLogCustom = (message, type) => lines.Add(new KeyValuePair<string, TraceLevel>(message, type));
			log.WriteLogConsole = null;
			log.WriteLogFile = null;
			try
			{
				action();
			}
			finally
			{
				log.WriteLogCustom = custom;
				log.WriteLogConsole = console;
				log.WriteLogFile = file;
			}
			return lines;
		}

		/// <summary>Runs the action and returns every exception it wrote.</summary>
		public static List<Exception> Faults(Action action)
		{
			var faults = new List<Exception>();
			EventHandler<LogHelperEventArgs> keep = (sender, e) =>
			{
				faults.Add(e.Exception);
				e.Cancel = true;
			};
			var log = LogHelper.Current;
			log.WritingException += keep;
			try
			{
				action();
			}
			finally
			{
				log.WritingException -= keep;
			}
			return faults;
		}
	}
}
