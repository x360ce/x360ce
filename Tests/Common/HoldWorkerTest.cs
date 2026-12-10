using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using x360ce.App.DInput;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>The hold worker: a driver that does not answer holds up its own device and nothing else, and every outcome reaches the engine thread.</summary>
	// @under-test: App.v4/Common/DInput/HoldWorker.cs
	// @area: engine   @layer: unit
	[TestClass]
	public class HoldWorkerTest
	{
		static bool Reaches(UserDevice ud, int state)
		{
			return SpinWait.SpinUntil(() => ud.HoldState == state, 10000);
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A driver that never answers marks only its device stuck, and the devices after it are held by a new worker")]
		public void A_driver_that_does_not_answer_holds_up_its_own_device_only()
		{
			var stuckDevice = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var other = new UserDevice { InstanceGuid = Guid.NewGuid() };
			using (var block = new ManualResetEventSlim(false))
			{
				var worker = new HoldWorker((ud, kind, window) =>
				{
					if (ReferenceEquals(ud, stuckDevice))
						block.Wait();
				});
				worker.Post(stuckDevice, HoldWorker.Exclusive, true, IntPtr.Zero, null);
				Assert.IsTrue(Reaches(stuckDevice, HoldWorker.Running));
				bool stuck;
				Assert.IsTrue(HoldWorker.IsOut(stuckDevice, Environment.TickCount, out stuck));
				Assert.IsFalse(stuck, "A change that has just begun is called stuck.");
				var later = unchecked(Environment.TickCount + HoldWorker.StuckMs + 1);
				Assert.IsTrue(HoldWorker.IsOut(stuckDevice, later, out stuck));
				Assert.IsTrue(stuck, "A change that ran past the limit is not called stuck.");
				Assert.IsTrue(HoldWorker.IsOut(stuckDevice, later, out stuck));
				Assert.IsFalse(stuck, "A device is called stuck more than once.");
				// The engine replaces the worker, and the device after it is held by the new one.
				worker = worker.Replace();
				worker.Post(other, HoldWorker.NonExclusive, null, IntPtr.Zero, null);
				Assert.IsTrue(Reaches(other, HoldWorker.Done), "A device waits for a driver that is not its own.");
				Assert.AreEqual(HoldWorker.Running, stuckDevice.HoldState);
				// A driver that answers late is taken in as any other.
				block.Set();
				Assert.IsTrue(Reaches(stuckDevice, HoldWorker.Done));
				HoldWorker.Take(stuckDevice);
				HoldWorker.Take(other);
				Assert.AreEqual(HoldWorker.Idle, stuckDevice.HoldState);
				Assert.IsFalse(stuckDevice.HoldStuck, "A device whose driver answered is still called stuck.");
				worker.Stop();
			}
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A failure of a hold change is thrown again where the change is taken in, as the engine thread's own call would have thrown it")]
		public void A_failure_reaches_the_thread_that_takes_the_change_in()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var worker = new HoldWorker((device, kind, window) => { throw new InvalidOperationException("driver"); });
			worker.Post(ud, HoldWorker.Exclusive, null, IntPtr.Zero, null);
			Assert.IsTrue(Reaches(ud, HoldWorker.Done));
			try
			{
				HoldWorker.Take(ud);
				Assert.Fail("The failure was lost.");
			}
			catch (InvalidOperationException ex)
			{
				Assert.AreEqual("driver", ex.Message);
			}
			Assert.AreEqual(HoldWorker.Idle, ud.HoldState, "A device whose change failed is not handed back.");
			worker.Stop();
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A release asked for while a change runs is made when it ends, and nothing is left for the engine to take in")]
		public void A_release_asked_for_during_a_change_follows_it()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var kinds = new List<int>();
			using (var block = new ManualResetEventSlim(false))
			{
				var worker = new HoldWorker((device, kind, window) =>
				{
					lock (kinds)
						kinds.Add(kind);
					if (kind == HoldWorker.Exclusive)
						block.Wait();
				});
				worker.Post(ud, HoldWorker.Exclusive, true, IntPtr.Zero, null);
				Assert.IsTrue(Reaches(ud, HoldWorker.Running));
				worker.RequestRelease(ud, IntPtr.Zero, null);
				block.Set();
				Assert.IsTrue(Reaches(ud, HoldWorker.Idle), "A device the game stopped using stays held.");
				lock (kinds)
					CollectionAssert.AreEqual(new[] { HoldWorker.Exclusive, HoldWorker.Release }, kinds);
				worker.Stop();
			}
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A release of an idle device ends idle, so a device nothing visits again is not left waiting to be taken in")]
		public void A_release_of_an_idle_device_ends_idle()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var kinds = new List<int>();
			var worker = new HoldWorker((device, kind, window) => { lock (kinds) kinds.Add(kind); });
			worker.RequestRelease(ud, IntPtr.Zero, null);
			Assert.IsTrue(Reaches(ud, HoldWorker.Idle));
			Assert.IsTrue(SpinWait.SpinUntil(() => { lock (kinds) return kinds.Count == 1; }, 10000));
			Assert.AreEqual(HoldWorker.Release, kinds[0]);
			worker.Stop();
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("The engine's pass makes no call into a device's driver to take or give up its hold")]
		public void The_engine_pass_makes_no_hold_call()
		{
			var step2 = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Common", "DInput", "DInputHelper.Step2.UpdateDiStates.cs"));
			Assert.IsFalse(step2.Contains(".Unacquire("), "The engine thread calls Unacquire, which a driver may never return from.");
			Assert.IsFalse(step2.Contains(".Acquire("), "The engine thread calls Acquire, which a driver may never return from.");
			Assert.IsFalse(step2.Contains(".SetCooperativeLevel("), "The engine thread sets a cooperative level, which a driver may never return from.");
			StringAssert.Contains(step2, "Hold.Post(ud, HoldWorker.Exclusive,");
			StringAssert.Contains(step2, "Hold.Post(ud, HoldWorker.NonExclusive,");
			StringAssert.Contains(step2, "Hold.Post(ud, HoldWorker.LiveAutoCenter,");
		}

		/// <summary>Runs one live change of the device's own centering on a worker whose driver answers as told, and takes the answer in.</summary>
		static bool LiveChange(UserDevice ud, bool wanted, bool driverTakes)
		{
			var worker = new HoldWorker((device, kind, window) =>
			{
				Assert.AreEqual(HoldWorker.LiveAutoCenter, kind);
				device.HoldTaken = driverTakes;
			});
			worker.Post(ud, HoldWorker.LiveAutoCenter, wanted, IntPtr.Zero, null);
			Assert.IsTrue(Reaches(ud, HoldWorker.Done));
			HoldWorker.Take(ud);
			worker.Stop();
			return DInputHelper.TakeLiveAutoCenter(ud, wanted);
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A driver that takes a live change of its own centering has it recorded, and the device is not held again")]
		public void A_live_change_the_driver_takes_is_recorded()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid(), AutoCenter = true, AutoCenterSet = true };
			Assert.IsFalse(LiveChange(ud, false, true), "A change the driver took holds the device again.");
			Assert.IsFalse(ud.AutoCenter);
			Assert.IsNull(ud.AutoCenterPending);
			Assert.IsFalse(LiveChange(ud, true, true));
			Assert.IsTrue(ud.AutoCenter);
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A driver that refuses the centering turned off, for the spring, has the device held again, because its own centering would fight the spring")]
		public void A_refused_change_that_turns_it_off_holds_the_device_again()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid(), AutoCenter = true, AutoCenterSet = true };
			Assert.IsTrue(LiveChange(ud, false, false));
			Assert.IsTrue(ud.AutoCenter, "A change the driver refused is recorded as made.");
			Assert.IsNull(ud.AutoCenterPending);
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A driver that refuses the centering turned on keeps it pending, is not asked again, and gives it back when the device is let go of")]
		public void A_refused_change_that_turns_it_on_waits_for_the_next_let_go()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid(), AutoCenter = false, AutoCenterSet = true, AutoCenterBefore = true };
			Assert.IsFalse(LiveChange(ud, true, false), "The device is held again for a centering that only has to come back.");
			Assert.IsFalse(ud.AutoCenter, "A change the driver refused is recorded as made.");
			Assert.AreEqual(true, ud.AutoCenterPending, "The refusal is forgotten, so the driver is asked on every pass.");
			// The next let-go clears it, and the device's own centering is as its driver had it.
			ud.AutoCenter = true;
			DInputHelper.RestoreAutoCenter(ud, null);
			Assert.IsNull(ud.AutoCenterPending);
			Assert.IsFalse(ud.AutoCenterSet);
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("Ticking or unticking the spring asks the driver on the worker with the device held, and never lets go of the device unless the driver refuses")]
		public void The_spring_changes_the_centering_without_letting_go()
		{
			var step2 = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Common", "DInput", "DInputHelper.Step2.UpdateDiStates.cs"));
			var live = step2.IndexOf("Hold.Post(ud, HoldWorker.LiveAutoCenter,");
			var request = step2.LastIndexOf("if (exclusiveRequired && ud.IsExclusiveMode == true && autoCenter.HasValue", live);
			Assert.IsTrue(live > 0 && request > 0 && live - request < 400, "The spring's change is not asked of the driver while the device is held.");
			var refusal = step2.IndexOf("if (TakeLiveAutoCenter(ud, ud.HoldAutoCenter.Value))");
			var letGo = step2.IndexOf("NoteLetGo(ud, LetGoReason.Centering, 0);");
			Assert.IsTrue(refusal > 0 && letGo > refusal && letGo - refusal < 120, "A driver's refusal is not what lets go of the device.");
			Assert.AreEqual(1, Ui.Count(step2, "LetGoReason.Centering, 0)"), "The device is let go of for its centering somewhere else.");
		}
	}
}
