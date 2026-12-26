using JocysCom.ClassLibrary.IO;
using SharpDX.DirectInput;
using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Xml.Serialization;

namespace x360ce.Engine.Data
{
	public partial class UserDevice : IDisplayName, IUserRecord
	{

		public UserDevice()
		{
			DateCreated = DateTime.Now;
			DateUpdated = DateCreated;
			IsEnabled = true;
			ConnectionClass = Guid.Empty;
		}

		[XmlIgnore]
		public string DisplayName
		{
			get
			{
				return string.Format("{0} - {1}", InstanceId, InstanceName);
			}
		}

		/// <summary>
		/// Whether <see cref="InputSourceType"/> is written to x360ce.UserDevices.xml and sent to the web service:
		/// only for a device the program does not read through DirectInput.
		/// </summary>
		/// <remarks>
		/// The program keeps a DirectInput device at 0, so a file written before the property existed reads back
		/// unchanged, and the device's checksum, which leaves out a value at 0, stays what it was. 1 is DirectInput
		/// too and is left out the same way. The database stores both as 1 (<see cref="StoreInputSource"/>).
		/// </remarks>
		public bool ShouldSerializeInputSourceType()
		{
			return !IsDirectInput;
		}

		#region Input source of a device in the database

		/// <summary>
		/// Gives every device sent without an input source the one the database stores for it: DirectInput.
		/// </summary>
		/// <remarks>
		/// A program before 4.25 sends no input source, and a newer one sends none for a DirectInput device, so a
		/// device that arrives without one is a DirectInput device. Called before the devices are inserted or copied
		/// over the stored rows. An older program updating a row that a newer one saved under the same InstanceGuid
		/// would set it back to DirectInput; that does not happen, because a Raw Input device takes its InstanceGuid
		/// from its HID path, and no older program knows that device.
		/// </remarks>
		public static void StoreInputSource(UserDevice[] devices)
		{
			foreach (var device in devices)
				if (device.InputSourceType == 0)
					device.InputSourceType = (int)Engine.InputSourceType.DirectInput;
		}

		/// <summary>
		/// The stored devices of the kinds the program reads, each with its input source as the program keeps it:
		/// 0 for DirectInput.
		/// </summary>
		/// <param name="devices">Devices as stored. A row at 0 counts as DirectInput.</param>
		/// <param name="values">
		/// The values of the program's message. <see cref="CloudKey.InputSourceTypes"/> names the kinds it reads; a
		/// program that sends none, as every program before 4.25, reads DirectInput only.
		/// </param>
		/// <remarks>
		/// Handing a DirectInput device back at 0 keeps its checksum the one the program took, so an unchanged
		/// device is not sent again. The devices are changed in place, so they must not be tracked by a context that
		/// is saved later; the web service reads them untracked.
		/// </remarks>
		public static UserDevice[] FilterByInputSource(UserDevice[] devices, KeyValueList values)
		{
			var directInput = (int)Engine.InputSourceType.DirectInput;
			var readable = values.GetValue(CloudKey.InputSourceTypes, directInput);
			if (readable == 0)
				readable = directInput;
			var list = devices.Where(x =>
			{
				var kind = x.InputSourceType == 0 ? directInput : x.InputSourceType;
				return (readable & kind) == kind;
			}).ToArray();
			foreach (var device in list)
				if (device.InputSourceType == directInput)
					device.InputSourceType = 0;
			return list;
		}

		#endregion

		/// <summary>Whether the program reads the device through DirectInput: <see cref="InputSourceType"/> 0, as the program keeps it, or 1.</summary>
		[XmlIgnore]
		public bool IsDirectInput => InputSourceType == 0 || InputSourceType == (int)Engine.InputSourceType.DirectInput;

		/// <summary>The source the program reads the device through, DirectInput whether <see cref="InputSourceType"/> holds 0 or 1.</summary>
		[XmlIgnore]
		public Engine.InputSourceType InputSource => IsDirectInput ? Engine.InputSourceType.DirectInput : (Engine.InputSourceType)InputSourceType;

		/// <summary>Whether <paramref name="other"/> is this device's twin: the same controller, read through another source.</summary>
		/// <remarks>
		/// Twins have the same HID interface path, which DirectInput and Raw Input report in different letter case, so the
		/// paths are compared without regard to case. Both read each control into the same place.
		/// </remarks>
		public bool IsTwinOf(UserDevice other)
		{
			return other != null
				&& other.InputSource != InputSource
				&& !string.IsNullOrEmpty(HidDevicePath)
				&& string.Equals(HidDevicePath, other.HidDevicePath, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>The twin this Raw Input device's force feedback goes through: the same controller read through DirectInput, whose driver takes force feedback. Null for any other device, or when there is none.</summary>
		/// <remarks>
		/// Raw Input only reads: Windows offers no way to write to a device through it. A pad's or wheel's driver takes
		/// vibration and wheel forces through DirectInput; an Xbox controller's DirectInput side takes none, and its motors
		/// are reached through XInput instead.
		/// </remarks>
		/// <param name="devices">The devices listed.</param>
		public UserDevice ForceTwin(System.Collections.Generic.IEnumerable<UserDevice> devices)
		{
			if (InputSource != Engine.InputSourceType.RawInput || devices == null)
				return null;
			foreach (var device in devices)
				if (device != null && device.IsDirectInput && device.IsTwinOf(this) && (device.CapFlags & (int)DeviceFlags.ForceFeedback) != 0)
					return device;
			return null;
		}

		/// <summary>The same controller read through DirectInput, when this is a Raw Input device that has one: the online one first. Null otherwise.</summary>
		/// <remarks>
		/// Read in the Raw Input device's place while Raw Input cannot see it. Raw Input stops listing a controller that
		/// HID Hide hides, whatever programs HID Hide allows, while DirectInput still reads it for an allowed program; and it
		/// does not list it again when HID Hide shows it, until the controller is plugged in again.
		///
		/// HidHide-RawInput-Workaround: removed when a released HID Hide lets Raw Input's own open through
		/// (nefarius/HidHide pull request 226); `.ai/developer.instructions.md` says how to check.
		/// </remarks>
		/// <param name="devices">The devices listed.</param>
		public UserDevice DirectInputTwin(System.Collections.Generic.IEnumerable<UserDevice> devices)
		{
			if (InputSource != Engine.InputSourceType.RawInput || devices == null)
				return null;
			UserDevice offline = null;
			foreach (var device in devices)
			{
				if (device == null || !device.IsDirectInput || !device.IsTwinOf(this))
					continue;
				if (device.IsOnline)
					return device;
				offline = offline ?? device;
			}
			return offline;
		}

		/// <summary>The same controller read through Raw Input, when this is a DirectInput device that has one. Null otherwise.</summary>
		/// <param name="devices">The devices listed.</param>
		public UserDevice RawInputTwin(System.Collections.Generic.IEnumerable<UserDevice> devices)
		{
			if (!IsDirectInput || devices == null)
				return null;
			foreach (var device in devices)
				if (device != null && device.InputSource == Engine.InputSourceType.RawInput && device.IsTwinOf(this))
					return device;
			return null;
		}

		public void LoadInstance(DeviceInstance ins)
		{
			// Names from the driver are cleaned on the way in, so the settings file stays writable.
			var instanceName = EngineHelper.ToXmlText(ins.InstanceName);
			var productName = EngineHelper.ToXmlText(ins.ProductName);
			if (InstanceGuid != ins.InstanceGuid)
				InstanceGuid = ins.InstanceGuid;
			if (InstanceName != instanceName)
				InstanceName = instanceName;
			if (ProductGuid != ins.ProductGuid)
				ProductGuid = ins.ProductGuid;
			if (ProductName != productName)
				ProductName = productName;
			ForceFeedbackDriver = Engine.ForceFeedbackDriver.FileOf(ins.ForceFeedbackDriverGuid);
		}

		/// <summary>
		/// Cleans the strings Windows reported for a device of characters XML cannot hold, in
		/// place, so both loaders below take the same text and the settings file stays writable.
		/// </summary>
		static DeviceInfo Clean(DeviceInfo info)
		{
			if (info == null)
				return null;
			info.Manufacturer = EngineHelper.ToXmlText(info.Manufacturer);
			info.Description = EngineHelper.ToXmlText(info.Description);
			info.DeviceId = EngineHelper.ToXmlText(info.DeviceId);
			info.HardwareIds = EngineHelper.ToXmlText(info.HardwareIds);
			info.DevicePath = EngineHelper.ToXmlText(info.DevicePath);
			info.ParentDeviceId = EngineHelper.ToXmlText(info.ParentDeviceId);
			info.ClassDescription = EngineHelper.ToXmlText(info.ClassDescription);
			return info;
		}

		public void LoadCapabilities(Capabilities cap)
		{
			// Check if value is same to reduce grid refresh.
			if (CapAxeCount != cap.AxeCount)
				CapAxeCount = cap.AxeCount;
			if (CapButtonCount != cap.ButtonCount)
				CapButtonCount = cap.ButtonCount;
			if (CapDriverVersion != cap.DriverVersion)
				CapDriverVersion = cap.DriverVersion;
			if (CapFirmwareRevision != cap.FirmwareRevision)
				CapFirmwareRevision = cap.FirmwareRevision;
			if (CapFlags != (int)cap.Flags)
				CapFlags = (int)cap.Flags;
			if (CapForceFeedbackMinimumTimeResolution != cap.ForceFeedbackMinimumTimeResolution)
				CapForceFeedbackMinimumTimeResolution = cap.ForceFeedbackMinimumTimeResolution;
			if (CapForceFeedbackSamplePeriod != cap.ForceFeedbackSamplePeriod)
				CapForceFeedbackSamplePeriod = cap.ForceFeedbackSamplePeriod;
			if (CapHardwareRevision != cap.HardwareRevision)
				CapHardwareRevision = cap.HardwareRevision;
			if (CapPovCount != cap.PovCount)
				CapPovCount = cap.PovCount;
			if (CapIsHumanInterfaceDevice != cap.IsHumanInterfaceDevice)
				CapIsHumanInterfaceDevice = cap.IsHumanInterfaceDevice;
			if (CapSubtype != cap.Subtype)
				CapSubtype = cap.Subtype;
			if (CapType != (int)cap.Type)
				CapType = (int)cap.Type;
		}

		public void LoadDevDeviceInfo(DeviceInfo info)
		{
			Clean(info);
			if (info == null)
			{
				DevManufacturer = "";
				DevVendorId = 0;
				DevProductId = 0;
				DevRevision = 0;
				DevDescription = "";
				DevDeviceId = "";
				DevHardwareIds = "";
				DevDevicePath = "";
				DevParentDeviceId = "";
				DevClassGuid = Guid.Empty;
				DevClassDescription = "";
			}
			else
			{
				// Check if value is same to reduce grid refresh.
				if (DevManufacturer != info.Manufacturer)
					DevManufacturer = info.Manufacturer;
				if (DevVendorId != (int)info.VendorId)
					DevVendorId = (int)info.VendorId;
				if (DevProductId != (int)info.ProductId)
					DevProductId = (int)info.ProductId;
				if (DevRevision != (int)info.Revision)
					DevRevision = (int)info.Revision;
				if (DevDescription != info.Description)
					DevDescription = info.Description;
				if (DevDeviceId != info.DeviceId)
					DevDeviceId = info.DeviceId;
				if (DevHardwareIds != info.HardwareIds)
					DevHardwareIds = info.HardwareIds;
				if (DevDevicePath != info.DevicePath)
					DevDevicePath = info.DevicePath;
				if (DevParentDeviceId != info.ParentDeviceId)
					DevParentDeviceId = info.ParentDeviceId;
				if (DevClassGuid != info.ClassGuid)
					DevClassGuid = info.ClassGuid;
				if (DevClassDescription != info.ClassDescription)
					DevClassDescription = info.ClassDescription;
			}
		}

		public void LoadHidDeviceInfo(DeviceInfo info)
		{
			Clean(info);
			if (info == null)
			{
				HidManufacturer = "";
				HidVendorId = 0;
				HidProductId = 0;
				HidRevision = 0;
				HidDescription = "";
				HidDeviceId = "";
				HidHardwareIds = "";
				HidDevicePath = "";
				HidParentDeviceId = "";
				HidClassGuid = Guid.Empty;
				HidClassDescription = "";
			}
			else
			{
				// Check if value is same to reduce grid refresh.
				if (HidManufacturer != info.Manufacturer)
					HidManufacturer = info.Manufacturer;
				if (HidVendorId != (int)info.VendorId)
					HidVendorId = (int)info.VendorId;
				if (HidProductId != (int)info.ProductId)
					HidProductId = (int)info.ProductId;
				if (HidRevision != (int)info.Revision)
					HidRevision = (int)info.Revision;
				if (HidDescription != info.Description)
					HidDescription = info.Description;
				if (HidDeviceId != info.DeviceId)
					HidDeviceId = info.DeviceId;
				if (HidHardwareIds != info.HardwareIds)
					HidHardwareIds = info.HardwareIds;
				if (HidDevicePath != info.DevicePath)
					HidDevicePath = info.DevicePath;
				if (HidParentDeviceId != info.ParentDeviceId)
					HidParentDeviceId = info.ParentDeviceId;
				if (HidClassGuid != info.ClassGuid)
					HidClassGuid = info.ClassGuid;
				if (HidClassDescription != info.ClassDescription)
					HidClassDescription = info.ClassDescription;
			}
		}

		#region Ignored properties used by application to store various device states.

		[XmlIgnore]
		public bool DeviceChanged;

		/// <summary>The file of the device's force feedback driver, or empty when it has none.</summary>
		[XmlIgnore]
		public string ForceFeedbackDriver = "";

		/// <summary>The DirectInput device it is read and driven through; null for a Raw Input device, or one not opened yet.</summary>
		[XmlIgnore]
		public DirectInputDevice Device;

		[XmlIgnore]
		public DeviceObjectItem[] DeviceObjects;

		[XmlIgnore]
		public DeviceEffectItem[] DeviceEffects;

		/// <summary>DInput JoystickState State.</summary>
		[XmlIgnore]
		public JoystickState JoState;

		/// <summary>X360CE custom DirectInput state used for configuration.</summary>
		[XmlIgnore]
		public SourceState SourceState;

		[XmlIgnore]
		public long SourceStateTime;

		/// <summary>How many times each button has been pressed in the states the engine has shown, from the device's first read on.</summary>
		/// <remarks>
		/// Counted by the input thread as it shows each state, a press that came and went between two passes included, and read
		/// by the interface, which draws ten times a second: a count that grew since its last look is a press it did not see, so
		/// a tap shorter than that still lights the button. Made with the device and written in place, so counting makes nothing.
		/// </remarks>
		[XmlIgnore]
		public readonly int[] ButtonPresses = new int[128];

		/// <summary>The state shown before <see cref="SourceState"/>. The input thread fills this object again on the next poll and shows it, so a state stays unchanged for one whole poll after it is replaced. Whoever keeps a state longer takes a <see cref="SourceState.Clone"/>.</summary>
		[XmlIgnore]
		public SourceState OldSourceState;

		[XmlIgnore]
		public long OldSourceStateTime;

		[XmlIgnore]
		public SourceState OriginSourceState;

		[XmlIgnore]
		public long OriginSourceStateTime;

		/// <summary>The two DirectInput states the input thread reads this device into, in turn; <see cref="JoState"/> is the one read last.</summary>
		/// <remarks>Made on the first two reads and kept, so a poll makes no new state, and the one shown is never the one being read into.</remarks>
		[XmlIgnore]
		public JoystickState[] JoStates;

		/// <summary>Which of <see cref="JoStates"/> the next poll reads into.</summary>
		[XmlIgnore]
		public int JoStateTurn;

		/// <summary>The reading of a device with axes that report movement, before the state shown is worked out from it. The input thread's own, filled on every poll.</summary>
		[XmlIgnore]
		public SourceState SourceStateRead;

		/// <summary>The axes, one bit each as in <see cref="DiAxeMask"/>, that report how far they moved rather than where they are: a mouse's, a trackball's, a spinner's.</summary>
		/// <remarks>Set by the input thread when the device's objects are first read; none for a device read as a gamepad (<see cref="SourceState.TrustedRelativeMask"/>). The state shown works these axes out from where they were first read.</remarks>
		[XmlIgnore]
		public int DiRelativeAxisMask;

		/// <summary>The sliders, one bit each as in <see cref="DiSliderMask"/>, that report how far they moved rather than where they are: a spinner's dial.</summary>
		/// <remarks>Set with <see cref="DiRelativeAxisMask"/>, and worked out the same way.</remarks>
		[XmlIgnore]
		public int DiRelativeSliderMask;

		/// <summary>Whether the device was acquired since the origin of its moving axes and sliders was taken, so the next reading takes it again.</summary>
		/// <remarks>Set by the input thread each time it acquires the device. A device object made again, as after putting controllers in order, keeps running totals of its own.</remarks>
		[XmlIgnore]
		public bool DiRelativeRestart;

		[XmlIgnore]
		public ForceFeedbackState FFState;

		/// <summary>The worker that drives this device's rumble motors by HID reports, while a tab sends force to it. Set by the engine only.</summary>
		/// <remarks>
		/// A DragonRise gamepad's motors are reached by reports rather than effects, so the engine starts one the first
		/// time a tab's game rumbles the device and ends it when the tabs stop sending, the device is unticked or the
		/// program closes. The worker says the stop it is asked for and ends by itself, so nothing waits for it on the
		/// engine thread.
		/// </remarks>
		[XmlIgnore]
		public DragonRiseRumble RumbleState;

		/// <summary>The Auto button's run on the Force Feedback page, while one is on. Set by the interface, driven by the engine.</summary>
		[XmlIgnore]
		public volatile SpringCalibration SpringCalibration;

		/// <summary>The wheel's friction until Auto measures it or it is set by hand on the Wheel tab, in percent of its force: enough to bring even a geared wheel such as a G27 home from its stops.</summary>
		public const int DefaultForceSpringFriction = 20;

		/// <summary>The least force that turns the wheel and brings it home, in percent of its force: <see cref="ForceSpringFriction"/>, or <see cref="DefaultForceSpringFriction"/> while that is nought.</summary>
		/// <remarks>
		/// The centering spring never pushes less outside the centre, so the wheel comes home from any angle, whatever the
		/// car. It belongs to the wheel, so it is kept with the device. The Auto button's run measures it
		/// (<see cref="Engine.SpringCalibration.Result"/>): a geared or belt wheel needs much, a direct drive wheel little.
		/// </remarks>
		public int GetForceSpringFriction()
		{
			var friction = ForceSpringFriction;
			return friction > 0 ? friction : DefaultForceSpringFriction;
		}

		/// <summary>Sets the wheel's friction, keeping <see cref="DefaultForceSpringFriction"/> as nought.</summary>
		/// <remarks>
		/// Nought, the default, is left out of x360ce.UserDevices.xml, of what is sent to the web service and of the
		/// device's checksum, so a device whose friction was never changed stays as it was stored before the column existed.
		/// </remarks>
		/// <param name="percent">The friction, 1 to 100.</param>
		public void SetForceSpringFriction(int percent)
		{
			var friction = percent == DefaultForceSpringFriction ? 0 : percent;
			if (ForceSpringFriction != friction)
				ForceSpringFriction = friction;
		}

		/// <summary>Whether <see cref="ForceSpringFriction"/> is written: only when it is not the default, nought.</summary>
		public bool ShouldSerializeForceSpringFriction()
		{
			return ForceSpringFriction != 0;
		}

		/// <summary>The car's speed in km/h from a live source, such as a game's telemetry, or null to use the Speed setting. Not stored.</summary>
		/// <remarks>
		/// While set it replaces the setting in the centering spring's curve (<see cref="SpringCurve"/>), and the engine
		/// builds the curve again when it changes. Kept here rather than on the force state, which is made again whenever
		/// the device's force feedback is switched off and on. Written by any thread and read by the engine on every poll,
		/// so it is held as one number, -1 for none.
		/// </remarks>
		[XmlIgnore, NotMapped]
		public int? ForceSpringSpeedOverride
		{
			get { var speed = _ForceSpringSpeedOverride; return speed < 0 ? (int?)null : speed; }
			set { _ForceSpringSpeedOverride = value.HasValue ? Math.Max(0, value.Value) : -1; }
		}
		volatile int _ForceSpringSpeedOverride = -1;

		/// <summary>Short name of the live telemetry source currently driving this wheel's spring, or null while idle. Not stored.</summary>
		[XmlIgnore, NotMapped]
		public string WheelTelemetrySource { get { return _WheelTelemetrySource; } set { _WheelTelemetrySource = value; } }
		volatile string _WheelTelemetrySource;

		/// <summary>Current 5-bit RGB/RPM shift LED bitmask (0x00..0x1F) for this wheel. Not stored.</summary>
		[XmlIgnore, NotMapped]
		public byte WheelLedMask { get { return (byte)_WheelLedMask; } set { _WheelLedMask = value; } }
		volatile int _WheelLedMask;

		/// <summary>Last 5-bit LED bitmask sent to this wheel's HID interface, or -1 before any was sent. Engine thread only.</summary>
		[XmlIgnore, NotMapped]
		public int LastSentWheelLedMask = -1;

		/// <summary>LED masks the wheel's HID interface was sent, and of them those it would not take, with the last refusal's error. Written by the thread that sends them, read by a recording.</summary>
		[XmlIgnore, NotMapped]
		public int WheelLedSends, WheelLedRefused, WheelLedLastError;

		/// <summary>Optional manual test sweep bitmask (0..31), or -1 for normal live telemetry LED drive. Not stored.</summary>
		[XmlIgnore, NotMapped]
		public int WheelLedTestMask { get { return _WheelLedTestMask; } set { _WheelLedTestMask = value; } }
		volatile int _WheelLedTestMask = -1;

		/// <summary>Per-device smoothed steering velocity state for gamepad steering-filter lead compensation. Engine thread only.</summary>
		[XmlIgnore, NotMapped]
		public SteeringLeadState SteeringLead;

		[XmlIgnore]
		public bool? IsExclusiveMode;

		/// <summary>Whether the engine left the wheel's own centering on when it last held the device exclusively. Set by the engine only.</summary>
		/// <remarks>Set when the device is held, and changed while it stays held when its driver takes that; a driver that does not has it held again.</remarks>
		[XmlIgnore]
		public bool AutoCenter;

		/// <summary>Whether the engine set the device's own centering when it last held it exclusively, as <see cref="AutoCenter"/> says, or left it as the driver has it. Set by the engine only.</summary>
		[XmlIgnore]
		public bool AutoCenterSet;

		/// <summary>The device's own centering as its driver had it before the engine first set it, or null until then. Set by the engine only.</summary>
		/// <remarks>Given back each time the engine lets go of the device, so the driver and the wheel maker's software are left in charge as they were.</remarks>
		[XmlIgnore]
		public bool? AutoCenterBefore;

		/// <summary>Why the engine last let go of the device, as a <c>DInputHelper.LetGoReason</c>, for a recording to say. Set by the engine only.</summary>
		[XmlIgnore]
		public int LetGoReason;

		/// <summary>The error that made the engine let go of the device, or nought when none did. Set by the engine only.</summary>
		[XmlIgnore]
		public int LetGoError;

		/// <summary>Where the device's hold change stands: idle, queued, running or done, as the hold worker numbers them. The engine queues a change and takes in a done one; the worker runs it.</summary>
		/// <remarks>
		/// Taking or giving up the hold is a call into the device's driver, and a driver can fail to return from it. So the
		/// engine never makes one: it hands the device to the hold worker, reads nothing from it until the worker is done, and
		/// every other thread may read this to see whether the device is waiting on its driver.
		/// </remarks>
		[XmlIgnore]
		public volatile int HoldState;

		/// <summary>What the queued or running hold change does, as the hold worker numbers them. Written before <see cref="HoldState"/> says queued.</summary>
		[XmlIgnore]
		public int HoldKind;

		/// <summary>The device's own centering the queued hold change sets, or null to leave it as the driver has it.</summary>
		[XmlIgnore]
		public bool? HoldAutoCenter;

		/// <summary>The device the hold change was queued for, so a result for a device since opened again is not taken for the new one.</summary>
		[XmlIgnore]
		public DirectInputDevice HoldDevice;

		/// <summary>The call the hold worker made last, as an error report names it.</summary>
		[XmlIgnore]
		public string HoldStep;

		/// <summary>The failure of the hold change, thrown again on the engine thread when it takes the change in.</summary>
		[XmlIgnore]
		public System.Runtime.ExceptionServices.ExceptionDispatchInfo HoldFault;

		/// <summary>When the hold change began to run, as an <see cref="Environment.TickCount"/>.</summary>
		[XmlIgnore]
		public int HoldStartedAt;

		/// <summary>The device's driver has not answered a hold change for too long. Set by the engine, cleared when the driver answers.</summary>
		[XmlIgnore]
		public volatile bool HoldStuck;

		/// <summary>The device is to be let go of as soon as its hold change under way ends, because the game stopped using it.</summary>
		[XmlIgnore]
		public bool HoldReleaseDue;

		/// <summary>Whether the driver took a live change of its own centering, which the hold worker made on the device while it stayed held. Written by the hold worker before it says done.</summary>
		[XmlIgnore]
		public bool HoldTaken;

		/// <summary>The own centering the driver refused to change while the device was held, or null. Not asked again until the device is let go of, which gives the driver's own centering back.</summary>
		[XmlIgnore]
		public bool? AutoCenterPending;

		/// <summary>The device was held again since its force effects were last told so. Set by the engine only.</summary>
		/// <remarks>
		/// A device let go of and held again forgets what was playing, so the next force update starts its effects again.
		/// Kept here rather than read from the poll that held it, because that poll can skip the force while it rests.
		/// </remarks>
		[XmlIgnore]
		public bool ForceResumeDue;

		/// <summary>The error of the last failed read of this device. Set by the engine only.</summary>
		[XmlIgnore]
		public int DiReadError;

		/// <summary>Reads of this device that failed in a row. Set by the engine only.</summary>
		/// <remarks>After two, the engine rests the device until <see cref="DiReadRetryAt"/>.</remarks>
		[XmlIgnore]
		public int DiReadFailures;

		/// <summary>The <see cref="System.Environment.TickCount"/> from which a resting device is read again. Set by the engine only.</summary>
		[XmlIgnore]
		public int DiReadRetryAt;

		/// <summary>Whether a fault in this run of failed polls has been reported. Set by the engine only.</summary>
		[XmlIgnore]
		public bool DiReadFaultReported;

		/// <summary>Whether the Raw Input hub did not have this Raw Input device when the engine last read it. Set by the engine only.</summary>
		/// <remarks>
		/// Written when it changes: set by the read that does not find the device, which puts its state at rest once, and
		/// cleared by the next that does. While it is set the device reaches its controller as nothing, as a DirectInput
		/// device whose read failed does. The hub loses a device when it is unplugged, a moment before the device list
		/// marks it offline.
		/// </remarks>
		[XmlIgnore]
		public bool RawInputMissing;

		/// <summary>What this device's controller reads in place of <see cref="SourceState"/> while an AutoHotkey script changes it; null otherwise. Set by the engine only.</summary>
		/// <remarks><see cref="SourceState"/> stays what the device reported, so the screen and the input log show the device itself.</remarks>
		[XmlIgnore]
		public SourceState ScriptState;

		/// <summary>Attempts at this device's force feedback that failed in a row. Set by the engine only.</summary>
		/// <remarks>After two, the force rests until <see cref="ForceRetryAt"/> and is then sent again. The device is read all the while.</remarks>
		[XmlIgnore]
		public int ForceFailures;

		/// <summary>The <see cref="System.Environment.TickCount"/> from which force feedback that failed is tried again. Set by the engine only.</summary>
		[XmlIgnore]
		public int ForceRetryAt;

		/// <summary>The error code of the fault reported in this run of force feedback failures, or nought while none is. Set by the engine only.</summary>
		/// <remarks>The first failure of the run that is not a device condition. The Issues tab names it until an attempt succeeds.</remarks>
		[XmlIgnore]
		public int ForceFault;

		[XmlIgnore]
		public string DevHardwareIds;

		[XmlIgnore]
		public string HidHardwareIds;

		[XmlIgnore, NotMapped]
		public bool IsOnline
		{
			get { return _IsOnline; }
			set { SetProperty(ref _IsOnline, value); }
		}
		bool _IsOnline;

		[XmlIgnore]
		public string InstanceId
		{
			get
			{
				return EngineHelper.GetID(InstanceGuid);
			}
		}

		[XmlIgnore]
		public bool IsMouse => CapType == (int)SharpDX.DirectInput.DeviceType.Mouse;

		[XmlIgnore]
		public bool IsKeyboard => CapType == (int)SharpDX.DirectInput.DeviceType.Keyboard;

		[XmlIgnore]
		public bool AllowHide
		{
			get
			{
				return
					!IsKeyboard &&
					!IsMouse &&
					ConnectionClass != JocysCom.ClassLibrary.Win32.DEVCLASS.SYSTEM &&
					// Device Id must be set.
					!string.IsNullOrEmpty(HidDeviceId);
			}
		}


		#endregion
	}
}
