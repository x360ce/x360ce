using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using x360ce.App.DInput;

namespace x360ce.Tests
{
	/// <summary>Windows' XInput replaced, for the length of a test, by one that answers as the test sets.</summary>
	/// <remarks>
	/// The places reader calls XInputGetState for the four places in order. Here that call waits as the test sets and
	/// then says whether each place is taken, so a test can make XInput silent, slow, or show a controller in any place,
	/// without a controller or a driver on the machine. The product and version number of each place are the ones the test
	/// sets in <see cref="Products"/> and <see cref="Versions"/>, so the controllers on the machine running the test say
	/// nothing. Used with a <see cref="FakeDriver"/>.
	/// </remarks>
	internal static class StandInXInputFixtures
	{
		/// <summary>What XInput answers for a place with no controller: ERROR_DEVICE_NOT_CONNECTED.</summary>
		public const int NotConnected = 1167;

		/// <summary>Where Windows puts the stand-in controller: XInput 3, another tab's place.</summary>
		public const int GivenPlace = 2;

		/// <summary>The places the stand-in XInput reports taken, one bit each.</summary>
		public static int Taken;

		/// <summary><see cref="Environment.TickCount"/> until which the stand-in XInput does not answer.</summary>
		public static int SilentUntil;

		/// <summary>How long each read of the four places takes, in milliseconds.</summary>
		public static int ReadTakes;

		/// <summary>The stand-in controller for Controller 1, shown in <see cref="GivenTo"/> while it is there; or null.</summary>
		public static volatile FakePad Plugged;

		/// <summary>Where Windows puts the stand-in controller: <see cref="GivenPlace"/> unless a test says otherwise, and nowhere while below zero.</summary>
		public static int GivenTo = GivenPlace;

		/// <summary>Whether the stand-in XInput says nothing while the stand-in controller is there.</summary>
		public static volatile bool SilentWhilePlugged;

		/// <summary>The product number the stand-in XInput reports for each place; 0 reports none, as a library that cannot say.</summary>
		public static readonly ushort[] Products = new ushort[4];

		/// <summary>The version number the stand-in XInput reports for each place that reports a product.</summary>
		public static readonly ushort[] Versions = new ushort[4];

		/// <summary>Stands in for XInputGetCapabilitiesEx: the numbers set for the place, or no answer.</summary>
		static int AnswerIdentity(int one, int place, int flags, out SystemXInput.RawCapabilitiesEx capabilities)
		{
			capabilities = new SystemXInput.RawCapabilitiesEx { ProductId = Products[place], VersionNumber = Versions[place] };
			return capabilities.ProductId != 0 ? 0 : NotConnected;
		}

		/// <summary>Stands in for XInputGetState: waits as the test sets, then says whether the place is taken.</summary>
		public static int Answer(int place)
		{
			// Once per read: the reader asks for the four places in order.
			if (place == 0)
			{
				var silent = unchecked(Volatile.Read(ref SilentUntil) - Environment.TickCount);
				if (silent > 0)
					Thread.Sleep(silent);
				var takes = Volatile.Read(ref ReadTakes);
				if (takes > 0)
					Thread.Sleep(takes);
				// Windows builds the controller for as long as it is there, and XInput waits for it.
				for (var waited = 0; waited < 15000; waited += 10)
				{
					var building = Plugged;
					if (!SilentWhilePlugged || building == null || !building.IsAttached)
						break;
					Thread.Sleep(10);
				}
			}
			var taken = Volatile.Read(ref Taken);
			var pad = Plugged;
			var given = Volatile.Read(ref GivenTo);
			if (pad != null && pad.IsAttached && given >= 0)
				taken |= 1 << given;
			return (taken & (1 << place)) != 0 ? 0 : NotConnected;
		}

		/// <summary>A driver whose controllers the stand-in XInput shows in the lowest free place, as Windows does with a new one, until they go.</summary>
		/// <param name="temporaryAt">Where temporary ones are put instead, or -1.</param>
		public static FakeDriver LowestFree(int temporaryAt = -1)
		{
			return new FakeDriver
			{
				Plugged = pad =>
				{
					var taken = Volatile.Read(ref Taken);
					pad.Place = pad.Number == 0 && temporaryAt >= 0 ? temporaryAt : Enumerable.Range(0, 4).First(i => (taken & (1 << i)) == 0);
					Volatile.Write(ref Taken, taken | (1 << pad.Place));
					pad.Gone = () => Volatile.Write(ref Taken, Volatile.Read(ref Taken) & ~(1 << pad.Place));
				}
			};
		}

		/// <summary>Runs the action with Windows' XInput replaced by <see cref="Answer"/>, and puts it back after.</summary>
		public static void WithStandInXInput(Action action)
		{
			Assert.IsNotNull(DInputHelper.OccupiedPlaces(), "XInput does not answer before the test.");
			var field = typeof(SystemXInput).GetField(nameof(SystemXInput._GetState), BindingFlags.NonPublic | BindingFlags.Static);
			var parameters = field.FieldType.GetMethod("Invoke").GetParameters().Select(x => Expression.Parameter(x.ParameterType)).ToArray();
			var standIn = Expression.Lambda(field.FieldType,
				Expression.Call(typeof(StandInXInputFixtures).GetMethod(nameof(Answer)), parameters[0]), parameters).Compile();
			var capabilitiesField = typeof(SystemXInput).GetField(nameof(SystemXInput._GetCapabilitiesEx), BindingFlags.NonPublic | BindingFlags.Static);
			SystemXInput.GetCapabilitiesExDelegate capabilities = AnswerIdentity;
			var loadLock = XInputPlacesNotAnsweringTest.LoadLock();
			object loaded;
			object loadedCapabilities;
			// The reader holds the load lock for each read, so the library is never swapped under one.
			lock (loadLock)
			{
				loaded = field.GetValue(null);
				field.SetValue(null, standIn);
				loadedCapabilities = capabilitiesField.GetValue(null);
				capabilitiesField.SetValue(null, capabilities);
			}
			try
			{
				action();
			}
			finally
			{
				Volatile.Write(ref SilentUntil, Environment.TickCount);
				Volatile.Write(ref ReadTakes, 0);
				Volatile.Write(ref Taken, 0);
				Volatile.Write(ref GivenTo, GivenPlace);
				SilentWhilePlugged = false;
				Plugged = null;
				Array.Clear(Products, 0, Products.Length);
				Array.Clear(Versions, 0, Versions.Length);
				lock (loadLock)
				{
					if (ReferenceEquals(field.GetValue(null), standIn))
						field.SetValue(null, loaded);
					if (ReferenceEquals(capabilitiesField.GetValue(null), capabilities))
						capabilitiesField.SetValue(null, loadedCapabilities);
				}
			}
			Assert.IsNotNull(DInputHelper.OccupiedPlaces(), "XInput does not answer after the test.");
		}
	}
}
