using JocysCom.ClassLibrary.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using x360ce.App.VirtualPads;

namespace x360ce.App.DInput
{
	/// <summary>What has to happen, in order, to put controllers in the places somebody asked for.</summary>
	/// <remarks>
	/// XInput cannot be asked for a place. It gives one out when a device arrives, and which of the free
	/// ones is not the same everywhere. Measured: always the lowest, with both drivers. On another PC,
	/// with a real Xbox One controller switched off, four virtual ones of ViGEmBus were given XInput 2,
	/// 3, 4 and 1. An order planned for one of these puts every controller in a wrong place where the
	/// other holds, and XInput shows them all alike.
	///
	/// So none is relied on. Everything that holds a place is taken away first, and temporary controllers
	/// take all four. Each place is then freed just before the controller meant for it arrives, which has
	/// no other to be given. With only real controllers nothing makes temporary ones, and they arrive in
	/// the order of their places: measured, each is given the first free one.
	///
	/// The plan is worked out before anything is touched, so it can be shown to somebody and refused
	/// before a controller is switched off rather than after.
	/// </remarks>
	public class XInputReorderPlan
	{
		public enum StepKind
		{
			/// <summary>Take away a controller this program made. Costs nothing and asks nobody.</summary>
			RemoveVirtual,
			/// <summary>Switch off a real controller. Needs Administrator, and the person sees it go.</summary>
			DisableReal,
			/// <summary>Make temporary controllers until every place is held.</summary>
			HoldPlaces,
			/// <summary>Make a controller, in the place freed for it.</summary>
			CreateVirtual,
			/// <summary>Switch a real controller back on, with its place freed for it.</summary>
			EnableReal,
			/// <summary>Take away the temporary controllers that are left, in places nobody asked for.</summary>
			FreePlaces,
		}

		public class Step
		{
			public StepKind Kind;
			/// <summary>The hardware this step acts on.</summary>
			public string HardwareId;
			/// <summary>What it is called, for saying what is happening.</summary>
			public string Name;
			/// <summary>The place it should hold once the step is done, or -1 when going away.</summary>
			public int ExpectedPlace = -1;
			/// <summary>The controller tab this acts on, one to four, or zero when it is not ours.</summary>
			public int Pad;

			/// <summary>What this acts on, in words: the tab and what is mapped to it for a virtual controller of ours.</summary>
			/// <remarks>
			/// All virtual controllers of a driver have the same name, so its own name made every
			/// step about one read like every other, and a report about one could not be told from a
			/// report about the next.
			/// </remarks>
			string Subject
			{
				get
				{
					if ((Kind != StepKind.RemoveVirtual && Kind != StepKind.CreateVirtual) || Pad < 1 || Pad > 4)
						return Name;
					var names = ProductNames(Pad);
					return string.Format("the virtual controller of Controller {0}{1}", Pad,
						names.Length == 0 ? "" : " (" + names + ")");
				}
			}

			public override string ToString()
			{
				switch (Kind)
				{
					case StepKind.RemoveVirtual: return string.Format("Take away {0}", Subject);
					case StepKind.DisableReal: return string.Format("Switch off {0}", Name);
					case StepKind.CreateVirtual: return string.Format("Make {0}, expecting XInput {1}", Subject, ExpectedPlace + 1);
					case StepKind.HoldPlaces: return "Make temporary controllers that hold every XInput place";
					case StepKind.FreePlaces: return "Take away the temporary controllers";
					default: return ExpectedPlace < 0
						? string.Format("Switch on {0}, which gets no XInput place while four are taken", Name)
						: string.Format("Switch on {0}, expecting XInput {1}", Name, ExpectedPlace + 1);
				}
			}
		}

		/// <summary>One controller, as the person sees it in the list.</summary>
		/// <summary>One row per controller on the machine, in the order XInput has them, unplaced ones last.</summary>
		/// <remarks>
		/// Reads the device tree, so it runs on a worker or the device thread, never on the interface.
		/// One row per piece of hardware, not per face: a controller is several devices and a person
		/// thinks of it as one thing. None for a controller that <see cref="Entry.TakesNoPart"/>.
		/// </remarks>
		public static List<Entry> ReadEntries()
		{
			var entries = new List<Entry>();
			var all = XInputPlaces.ReadMachine();
			var byId = all.ToDictionary(x => x.DeviceId, x => x, StringComparer.OrdinalIgnoreCase);
			var places = XInputPlaces.Resolve(all, byId);
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var device in all.Where(XInputPlaces.IsXInputCapable))
			{
				var hardware = XInputPlaces.HardwareOf(device, byId);
				if (!seen.Add(hardware))
					continue;
				int place;
				if (places == null || !places.TryGetValue(hardware, out place))
					place = XInputPlaces.Unknown;
				DeviceInfo hardwareInfo;
				var name = byId.TryGetValue(hardware, out hardwareInfo) && !string.IsNullOrEmpty(hardwareInfo.Description)
					? hardwareInfo.Description
					: device.Description;
				var driver = VirtualDriverInstaller.DriverOf(device, byId);
				var isOurs = VirtualDriverInstaller.IsOneOfOurs(device, byId);
				var pad = PadHolding(place);
				var entry = new Entry
				{
					HardwareId = hardware,
					// Windows calls one of x360ce’s own driver a “Virtual HID Framework (VHF) HID device”.
					Name = driver == null ? name : driver.ControllerName,
					IsVirtual = VirtualDriverInstaller.IsVirtualPad(device, byId),
					IsOurs = isOurs,
					Driver = isOurs && pad > 0 ? DriverFor(pad) : driver,
					Pad = pad,
					Place = place,
				};
				if (!entry.TakesNoPart)
					entries.Add(entry);
			}
			// The order XInput has them is the order a game sees, which is the order worth arguing with.
			entries.Sort((a, b) =>
			{
				var pa = a.Place < 0 ? int.MaxValue : a.Place;
				var pb = b.Place < 0 ? int.MaxValue : b.Place;
				return pa != pb ? pa.CompareTo(pb) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
			});
			// A tab set to have a virtual controller that has none yet, because its place is taken, is
			// listed too. Without a row it could not be ordered, and nothing could be moved past it.
			var game = SettingsManager.ActiveGame;
			for (var pad = 1; pad <= 4; pad++)
				if (DInputHelper.WantsVirtual(game, (uint)pad) && !entries.Any(x => x.IsOurs && x.Pad == pad))
				{
					var driver = DriverFor(pad);
					entries.Add(new Entry
					{
						HardwareId = "Controller " + pad,
						Name = driver == null ? "" : driver.ControllerName,
						IsVirtual = true,
						IsOurs = true,
						Driver = driver,
						Pad = pad,
						Waiting = true,
					});
				}
			return entries;
		}

		/// <summary>The driver that makes this tab’s controller the next time, or null when none is installed.</summary>
		static IVirtualDriver DriverFor(int pad)
		{
			return VirtualDrivers.For(SettingsManager.Options.GetVirtualDriver(pad - 1));
		}

		/// <summary>The product names of the devices mapped to this controller tab for the current game.</summary>
		/// <remarks>
		/// Named from the mapping, which keeps the names, so a mapped device that is not connected is still
		/// named - and said to be not connected - rather than the tab being shown with nothing mapped.
		/// </remarks>
		public static string ProductNames(int pad)
		{
			var names = SettingsManager.GetSettings(SettingsManager.ActiveGame?.FileName, (Engine.MapTo)pad)
				.Select(setting =>
				{
					var device = SettingsManager.GetDevice(setting.InstanceGuid);
					var name = device != null && !string.IsNullOrEmpty(device.ProductName)
						? device.ProductName
						: !string.IsNullOrEmpty(setting.ProductName) ? setting.ProductName : setting.InstanceName;
					return device != null && device.IsOnline ? name : name + " (not connected)";
				})
				.ToArray();
			return string.Join(", ", names);
		}

		/// <summary>Which controller tab has its controller in this place, or zero.</summary>
		/// <remarks>
		/// Asked of what was watched rather than worked out from the number: the place a tab's controller
		/// is in is not the tab's own number, which is the whole reason the Virtual Device page exists.
		/// </remarks>
		static int PadHolding(int place)
		{
			var helper = Global.DHelper;
			if (helper == null || place < 0)
				return 0;
			for (var pad = 0; pad < helper.XiPlaceForPad.Length; pad++)
				if (helper.XiPlaceForPad[pad] == place)
					return pad + 1;
			return 0;
		}

		public class Entry
		{
			public string HardwareId;
			public string Name;
			public bool IsVirtual;
			/// <summary>Whether this program made it and can take it away again.</summary>
			/// <remarks>
			/// A virtual controller left behind by an earlier run is virtual and is not ours. Letting go of
			/// it does nothing, because this program is not holding it.
			/// </remarks>
			public bool IsOurs;
			/// <summary>The driver that made it, or for one of ours the driver that makes it the next time. Null for a real controller, and when there is none.</summary>
			public IVirtualDriver Driver;
			/// <summary>Which controller tab made it, one to four, or zero when it is not ours.</summary>
			/// <remarks>
			/// A controller of ours belongs to a tab, and that is what carries its mappings. Which place it
			/// is in is a separate fact and changes; the tab it belongs to does not. Working the tab out from
			/// the place - as this did - meant that reordering handed each tab whichever place came next,
			/// leaving every tab pointing at another tab's controller.
			/// </remarks>
			public int Pad;
			/// <summary>Where it is now, or -1 when unknown or nowhere.</summary>
			public int Place = -1;
			/// <summary>A virtual controller a tab is set to have, not made yet because its place is taken.</summary>
			public bool Waiting;

			/// <summary>A place kept free, held by no controller: a tab that makes none, with nothing else to put there.</summary>
			/// <remarks>
			/// Without it, the tabs after it would each be asked for the place before their own, which they never take.
			/// <see cref="Place"/> is the place it keeps free.
			/// </remarks>
			public bool Free;

			/// <summary>A row for a place kept free.</summary>
			/// <param name="place">The place, counting from zero.</param>
			public static Entry FreePlace(int place)
			{
				return new Entry { HardwareId = XInputPlaces.FreePlace(place), Name = "", Place = place, Free = true };
			}

			/// <summary>The controller tab whose place this holds, one to four, or zero when it holds none.</summary>
			/// <remarks>
			/// XInput N belongs to Controller N, so a real controller in the first place sits in
			/// Controller 1's place. A waiting virtual controller names the tab it waits for.
			/// </remarks>
			public int Controller
			{
				get { return Place >= 0 && Place < 4 ? Place + 1 : Waiting ? Pad : 0; }
			}

			/// <summary>Whether it takes no part in the order: a virtual controller this program did not make, holding no place.</summary>
			/// <remarks>
			/// Nothing here can move it: letting go of it does nothing, and a controller made in its stead would not be it.
			/// Holding no place, it is in nobody's way either. Given a position, it would be given a step to make it, which
			/// fails at once and stops the order part way, and every controller after it would be expected one place further
			/// along than it gets. So it is not listed, and a plan leaves it out; the Issues tab lists it for removal.
			/// </remarks>
			public bool TakesNoPart
			{
				get { return IsVirtual && !IsOurs && Place < 0; }
			}
		}

		public List<Step> Steps = new List<Step>();

		/// <summary>Why the plan cannot be carried out, or null when it can.</summary>
		public string Refusal;

		/// <summary>The driver that makes the temporary controllers: that of the first virtual controller. Null when there is none, and so no temporary controller.</summary>
		public IVirtualDriver TemporaryDriver;

		/// <summary>Whether anything in the plan needs Administrator.</summary>
		public bool NeedsElevation
		{
			get { return Steps.Any(x => x.Kind == StepKind.DisableReal || x.Kind == StepKind.EnableReal); }
		}

		/// <summary>Works out the steps that would put <paramref name="wanted"/> in places one upward.</summary>
		/// <param name="wanted">
		/// The controllers in the order somebody asked for, first taking XInput place one.
		/// </param>
		public static XInputReorderPlan For(IList<Entry> wanted)
		{
			var plan = new XInputReorderPlan();
			// Left out before positions are counted, so the controllers after one are expected in the places they get.
			if (wanted != null)
				wanted = wanted.Where(x => !x.TakesNoPart).ToList();
			if (wanted == null || wanted.Count == 0)
			{
				plan.Refusal = "Nothing was asked for.";
				return plan;
			}
			if (wanted.Select(x => x.HardwareId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != wanted.Count)
			{
				plan.Refusal = "The same controller was asked for twice.";
				return plan;
			}
			// Controller N's virtual controller is only ever kept in XInput N: measured, any other order of the
			// controllers comes out in the places a game started later is given as another one, so it is refused
			// now, before a real controller is switched off for an order that cannot be made.
			for (var i = 0; i < wanted.Count; i++)
			{
				var entry = wanted[i];
				if (entry.IsVirtual && entry.IsOurs && entry.Pad >= 1 && entry.Pad <= 4 && entry.Pad != i + 1)
				{
					plan.Refusal = string.Format(
						"The virtual controller of Controller {0} can only take XInput {0}, and this order puts "
						+ "it in XInput {1}. Use Auto-Order.", entry.Pad, i + 1);
					return plan;
				}
			}

			// Already right, so nothing to do. Saying so beats switching a controller off to arrive at
			// where it already was. A place kept free is right while nothing else is in it.
			var already = wanted.Select((e, i) => e.Free
				? !wanted.Any(x => !x.Free && x.Place >= 0 && x.Place == PlaceFor(i))
				: e.Place == PlaceFor(i)).All(x => x);
			if (already)
				return plan;

			// Everything that has a place has to give it up, because a place is only handed out on
			// arrival. Ours go first: they cost nothing, and every one taken away is a real controller
			// that may not need switching off.
			// A virtual controller this program did not make cannot be let go of - it is held by whatever
			// made it, or by nothing at all if that has since stopped. Saying so beats switching real
			// controllers off to arrive at an order that was never reachable.
			var strays = wanted.Where(x => x.IsVirtual && !x.IsOurs && x.Place >= 0).ToArray();
			if (strays.Length > 0)
			{
				plan.Refusal = string.Format(
					"{0} is a virtual controller this program did not make, so it cannot be moved out of "
					+ "the way. {1}, then try again.", strays[0].Name,
					// One of x360ce’s own driver is never left behind.
					strays[0].Driver != null && strays[0].Driver == VirtualDrivers.X360ce
						? "Close the program that made it"
						: "Remove it with Remove Leftover Pads on the Devices page");
				return plan;
			}
			// Said before a real controller is switched off for one that nothing can make.
			var undriven = wanted.FirstOrDefault(x => x.IsVirtual && x.IsOurs && x.Driver == null);
			if (undriven != null)
			{
				plan.Refusal = string.Format(
					"No driver is installed that can make the virtual controller of Controller {0}. "
					+ "Install it on the Issues tab, then try again.", undriven.Pad);
				return plan;
			}
			plan.TemporaryDriver = wanted.Select(x => x.Driver).FirstOrDefault(x => x != null);
			foreach (var entry in wanted.Where(x => x.IsVirtual && x.Place >= 0))
				plan.Steps.Add(new Step { Kind = StepKind.RemoveVirtual, HardwareId = entry.HardwareId, Name = entry.Name, Pad = entry.Pad });
			// Every real one, including one holding no place: switching on what is already on changes
			// nothing, and off and on again is what gets it a place.
			foreach (var entry in wanted.Where(x => !x.IsVirtual && !x.Free))
				plan.Steps.Add(new Step { Kind = StepKind.DisableReal, HardwareId = entry.HardwareId, Name = entry.Name, Pad = entry.Pad });

			// Then back, one at a time, each to the only place that is free. Past the fourth there is none left to give.
			if (plan.TemporaryDriver != null)
				plan.Steps.Add(new Step { Kind = StepKind.HoldPlaces });
			for (var i = 0; i < wanted.Count; i++)
			{
				var entry = wanted[i];
				if (!entry.Free)
					plan.Steps.Add(new Step
					{
						Kind = entry.IsVirtual ? StepKind.CreateVirtual : StepKind.EnableReal,
						HardwareId = entry.HardwareId,
						Name = entry.Name,
						ExpectedPlace = PlaceFor(i),
						Pad = entry.Pad,
					});
			}
			if (plan.TemporaryDriver != null && Enumerable.Range(0, PlaceCount).Any(i => i >= wanted.Count || wanted[i].Free))
				plan.Steps.Add(new Step { Kind = StepKind.FreePlaces });
			return plan;
		}

		const int PlaceCount = 4;

		/// <summary>The place the controller at this position in the list gets: none past the fourth.</summary>
		static int PlaceFor(int position)
		{
			return position < PlaceCount ? position : -1;
		}

		/// <summary>The order that gives each controller tab the place of its own number.</summary>
		/// <remarks>
		/// Controller N's virtual controller goes to place N, because a game reading place N gets what is
		/// mapped on Controller N only then. Everything else fills the places no tab needs, first free
		/// first, in the order it is in now. So a real controller that arrived first and took place one
		/// moves out of the way instead of pushing every tab's controller one place along. A tab's place
		/// that nothing fills is kept free (<see cref="Entry.Free"/>). A controller that
		/// <see cref="Entry.TakesNoPart"/> is left out.
		/// </remarks>
		/// <param name="entries">The controllers on the machine, as <see cref="ReadEntries"/> reads them.</param>
		public static List<Entry> ByController(IList<Entry> entries)
		{
			entries = entries.Where(x => !x.TakesNoPart).ToList();
			var byPad = entries.Where(x => x.IsVirtual && x.IsOurs && x.Pad >= 1 && x.Pad <= 4)
				.GroupBy(x => x.Pad).ToDictionary(x => x.Key, x => x.First());
			var rest = new Queue<Entry>(entries.Where(x => !byPad.Values.Contains(x)));
			var ordered = new List<Entry>();
			var last = byPad.Count == 0 ? 0 : byPad.Keys.Max();
			for (var pad = 1; pad <= last; pad++)
			{
				Entry entry;
				if (byPad.TryGetValue(pad, out entry))
					ordered.Add(entry);
				else if (rest.Count > 0)
					ordered.Add(rest.Dequeue());
				else
					// Nothing to put in this tab's place, so it is kept free, and every tab after it keeps its own.
					ordered.Add(Entry.FreePlace(pad - 1));
			}
			ordered.AddRange(rest);
			return ordered;
		}

		/// <summary>The plan in words, for showing before anything is done.</summary>
		public override string ToString()
		{
			if (Refusal != null)
				return Refusal;
			if (Steps.Count == 0)
				return "The controllers are already in that order.";
			var lines = Steps.Select((s, i) => string.Format("{0}. {1}", i + 1, s)).ToArray();
			var text = string.Join(Environment.NewLine, lines);
			if (Steps.Any(x => x.Kind == StepKind.HoldPlaces))
				text += Environment.NewLine + Environment.NewLine
					+ "A temporary controller only holds a place until the controller meant for it arrives. None is "
					+ "left when the order is done.";
			if (NeedsElevation)
				text += Environment.NewLine + Environment.NewLine
					+ "Windows will ask for Administrator once, before the first real controller is switched "
					+ "off. This program is not restarted: a copy of it switches controllers off and on and "
					+ "closes when the order is done.";
			return text;
		}
	}
}
