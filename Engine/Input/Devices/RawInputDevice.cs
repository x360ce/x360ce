using JocysCom.ClassLibrary.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace x360ce.Engine
{
	/// <summary>A HID game controller as Raw Input lists it: who it is, and its controls.</summary>
	/// <remarks>
	/// The device owns a copy of its preparsed data, which the HID parser reads every report with, and frees it when
	/// disposed. Nothing else is held open: the device itself is opened only for a moment, to read its product name.
	/// </remarks>
	public sealed class RawInputDevice : IInputSourceDevice, IDisposable
	{
		/// <summary>The Generic Desktop page, on which the game controller collections are.</summary>
		const int GenericDesktopPage = 0x01;
		const int JoystickUsage = 0x04;
		const int GamepadUsage = 0x05;
		const int MultiAxisControllerUsage = 0x08;

		/// <summary>A device described by its preparsed data alone, as recorded from a real one; it has no handle, path or name.</summary>
		/// <param name="description">Where the controls are, for a device whose preparsed data names none; null for one that describes itself.</param>
		/// <returns>The device, or null when the HID parser does not accept the data.</returns>
		public static RawInputDevice FromPreparsedData(byte[] preparsedData, RawInputDescription description = null)
		{
			var device = new RawInputDevice(preparsedData);
			if (device.Controls != null)
			{
				if (description != null)
				{
					device.Description = description;
					device.Controls = description.Controls();
				}
				return device;
			}
			device.Dispose();
			return null;
		}

		/// <summary>Where the device's controls are in its report, when its own description names none; null for a device the HID parser reads.</summary>
		public RawInputDescription Description { get; private set; }

		RawInputDevice(byte[] preparsedData)
		{
			PreparsedDataSize = preparsedData.Length;
			PreparsedData = Marshal.AllocHGlobal(PreparsedDataSize);
			Marshal.Copy(preparsedData, 0, PreparsedData, PreparsedDataSize);
			ReadCapabilities();
		}

		~RawInputDevice()
		{
			Free();
		}

		public void Dispose()
		{
			Free();
			GC.SuppressFinalize(this);
		}

		void Free()
		{
			if (PreparsedData == IntPtr.Zero)
				return;
			Marshal.FreeHGlobal(PreparsedData);
			PreparsedData = IntPtr.Zero;
		}

		#region Identity

		public InputSourceType Source { get { return InputSourceType.RawInput; } }

		/// <summary>The handle Raw Input gives the device for this session. It changes when the device is reconnected.</summary>
		public IntPtr Handle { get; private set; }

		/// <summary>The device interface path, which DirectInput reports for the same device too.</summary>
		public string InterfacePath { get; private set; }

		public int VendorId { get; private set; }

		public int ProductId { get; private set; }

		public int Version { get; private set; }

		/// <summary>The usage page of the device's top-level collection.</summary>
		public int UsagePage { get; private set; }

		/// <summary>The usage of the device's top-level collection: joystick, gamepad or multi-axis controller, or its vendor's for a device of <see cref="RawInputDescription.Known"/>.</summary>
		public int Usage { get; private set; }

		/// <summary>The product name the device reports, or null when it reports none.</summary>
		public string ProductName { get; private set; }

		/// <summary>The same for the device on every connection and every start: see <see cref="GetInstanceGuid"/>.</summary>
		public Guid InstanceGuid { get; private set; }

		/// <summary>The product GUID DirectInput gives the same device: see <see cref="GetProductGuid"/>.</summary>
		public Guid ProductGuid { get; private set; }

		/// <summary>An instance GUID made from the device's interface path, so it stays the same across reconnects and restarts.</summary>
		/// <remarks>An MD5 hash of the path in upper case, since Windows reports the same path in either case.</remarks>
		public static Guid GetInstanceGuid(string interfacePath)
		{
			return JocysCom.ClassLibrary.Security.MD5Helper.GetGuid(interfacePath.ToUpperInvariant());
		}

		/// <summary>The product GUID DirectInput gives a HID device: {PPPPVVVV-0000-0000-0000-504944564944}.</summary>
		/// <remarks>The product ID is the high word of the first field and the vendor ID the low; the last six bytes spell "PIDVID".</remarks>
		public static Guid GetProductGuid(int vendorId, int productId)
		{
			var data1 = unchecked((int)(((uint)productId << 16) | ((uint)vendorId & 0xFFFF)));
			return new Guid(data1, 0, 0, 0, 0, (byte)'P', (byte)'I', (byte)'D', (byte)'V', (byte)'I', (byte)'D');
		}

		#endregion

		#region Capabilities

		/// <summary>The device's preparsed data, in memory the device owns; zero once it is disposed.</summary>
		public IntPtr PreparsedData { get; private set; }

		public int PreparsedDataSize { get; private set; }

		/// <summary>The length of an input report in bytes, report ID included.</summary>
		public int InputReportLength { get; private set; }

		/// <summary>The device's input controls, one for each data index and in that order, or null when the HID parser does not accept the preparsed data.</summary>
		/// <remarks>
		/// A range of usages is one control per data index, each with its own usage. Of a set of aliased usages, which
		/// share one data index, the one not flagged as an alias is kept. Nothing is merged or left out: a second hat
		/// switch or a vendor-defined value is a control of its own.
		/// </remarks>
		public RawInputControl[] Controls { get; private set; }

		void ReadCapabilities()
		{
			var caps = new HIDP_CAPS();
			if (NativeMethods.HidP_GetCaps(PreparsedData, ref caps) != RawInputNative.HIDP_STATUS_SUCCESS)
				return;
			InputReportLength = (ushort)caps.InputReportByteLength;
			int valueCount;
			int buttonCount;
			var values = ReadCaps(false, (ushort)caps.NumberInputValueCaps, out valueCount);
			var buttons = ReadCaps(true, (ushort)caps.NumberInputButtonCaps, out buttonCount);
			var length = Math.Max(0, (int)(ushort)caps.NumberInputDataIndices);
			length = Math.Max(length, LastDataIndex(values, valueCount) + 1);
			length = Math.Max(length, LastDataIndex(buttons, buttonCount) + 1);
			var controls = new RawInputControl[length];
			var aliased = new bool[length];
			AddControls(values, valueCount, false, controls, aliased);
			AddControls(buttons, buttonCount, true, controls, aliased);
			Controls = controls;
		}

		/// <summary>HIDP_VALUE_CAPS or HIDP_BUTTON_CAPS entries for input reports, as bytes.</summary>
		byte[] ReadCaps(bool buttons, int count, out int read)
		{
			read = 0;
			if (count == 0)
				return new byte[0];
			var length = (ushort)count;
			var caps = new byte[count * RawInputNative.HIDP_CAPS_Entry_Size];
			var status = buttons
				? RawInputNative.HidP_GetButtonCaps(RawInputNative.HidP_Input, caps, ref length, PreparsedData)
				: RawInputNative.HidP_GetValueCaps(RawInputNative.HidP_Input, caps, ref length, PreparsedData);
			if (status == RawInputNative.HIDP_STATUS_SUCCESS)
				read = Math.Min(length, count);
			return caps;
		}

		// Offsets of the HIDP_VALUE_CAPS and HIDP_BUTTON_CAPS fields used here.
		const int CapUsagePage = 0;
		const int CapReportId = 2;
		const int CapIsAlias = 3;
		const int CapLinkCollection = 6;
		const int CapIsRange = 12;
		const int ButtonCapReportCount = 16;
		const int ValueCapBitSize = 18;
		const int ValueCapReportCount = 20;
		const int ValueCapLogicalMin = 40;
		const int ValueCapLogicalMax = 44;
		const int CapUsageMin = 56;
		const int CapUsageMax = 58;
		const int CapDataIndexMin = 68;
		const int CapDataIndexMax = 70;

		static int LastDataIndex(byte[] caps, int count)
		{
			var last = -1;
			for (var i = 0; i < count; i++)
			{
				var o = i * RawInputNative.HIDP_CAPS_Entry_Size;
				var isRange = caps[o + CapIsRange] != 0;
				last = Math.Max(last, BitConverter.ToUInt16(caps, o + (isRange ? CapDataIndexMax : CapDataIndexMin)));
			}
			return last;
		}

		static void AddControls(byte[] caps, int count, bool buttons, RawInputControl[] controls, bool[] aliased)
		{
			for (var i = 0; i < count; i++)
			{
				var o = i * RawInputNative.HIDP_CAPS_Entry_Size;
				var isRange = caps[o + CapIsRange] != 0;
				var isAlias = caps[o + CapIsAlias] != 0;
				int usageMin = BitConverter.ToUInt16(caps, o + CapUsageMin);
				int usageMax = isRange ? BitConverter.ToUInt16(caps, o + CapUsageMax) : usageMin;
				int indexMin = BitConverter.ToUInt16(caps, o + CapDataIndexMin);
				int indexMax = isRange ? BitConverter.ToUInt16(caps, o + CapDataIndexMax) : indexMin;
				for (var index = indexMin; index <= indexMax; index++)
				{
					if (controls[index] != null && !(aliased[index] && !isAlias))
						continue;
					aliased[index] = isAlias;
					controls[index] = new RawInputControl
					{
						DataIndex = index,
						IsButton = buttons,
						UsagePage = BitConverter.ToUInt16(caps, o + CapUsagePage),
						// A range has as many usages as data indexes; if it has fewer, the last usage repeats.
						Usage = Math.Min(usageMin + index - indexMin, usageMax),
						LinkCollection = BitConverter.ToUInt16(caps, o + CapLinkCollection),
						ReportId = caps[o + CapReportId],
						ReportCount = BitConverter.ToUInt16(caps, o + (buttons ? ButtonCapReportCount : ValueCapReportCount)),
						BitSize = buttons ? 0 : BitConverter.ToUInt16(caps, o + ValueCapBitSize),
						LogicalMin = buttons ? 0 : BitConverter.ToInt32(caps, o + ValueCapLogicalMin),
						LogicalMax = buttons ? 0 : BitConverter.ToInt32(caps, o + ValueCapLogicalMax),
					};
				}
			}
		}

		#endregion

		#region Enumeration

		/// <summary>The HID game controllers attached: devices whose top-level collection is a joystick, a gamepad or a multi-axis controller, and those of <see cref="RawInputDescription.Known"/>.</summary>
		/// <remarks>Nothing else is listed, keyboards and mice included. The caller disposes the devices.</remarks>
		public static List<RawInputDevice> GetGameControllers()
		{
			var devices = new List<RawInputDevice>();
			foreach (var entry in GetDeviceList())
			{
				if (entry.dwType != RawInputNative.RIM_TYPEHID)
					continue;
				var device = FromHandle(entry.hDevice);
				if (device != null)
					devices.Add(device);
			}
			return devices;
		}

		/// <summary>The HID game controller Raw Input knows by <paramref name="handle"/>, as <see cref="GetGameControllers"/> lists it.</summary>
		/// <returns>The device, or null when the handle is not a HID game controller's or Windows no longer knows it. The caller disposes the device.</returns>
		public static RawInputDevice FromHandle(IntPtr handle)
		{
			var info = GetDeviceInfo(handle);
			if (info == null)
				return null;
			// RID_DEVICE_INFO_HID follows cbSize and dwType.
			var vendorId = BitConverter.ToInt32(info, 8);
			var productId = BitConverter.ToInt32(info, 12);
			var usagePage = BitConverter.ToUInt16(info, 20);
			var usage = BitConverter.ToUInt16(info, 22);
			if (!IsGameController(vendorId, productId, usagePage, usage))
				return null;
			var description = RawInputDescription.Find(vendorId, productId, usagePage);
			var path = GetDeviceName(handle);
			var preparsed = GetPreparsedData(handle);
			if (string.IsNullOrEmpty(path) || preparsed == null)
				return null;
			var device = FromPreparsedData(preparsed, description);
			if (device == null)
				return null;
			device.Handle = handle;
			device.InterfacePath = path;
			device.VendorId = vendorId;
			device.ProductId = productId;
			device.Version = BitConverter.ToInt32(info, 16);
			device.UsagePage = usagePage;
			device.Usage = usage;
			device.ProductName = GetProductName(path);
			device.InstanceGuid = GetInstanceGuid(path);
			device.ProductGuid = GetProductGuid(device.VendorId, device.ProductId);
			return device;
		}

		/// <summary>Whether Raw Input lists a HID device as a game controller: one of <see cref="RawInputDescription.Known"/>, or one whose top-level collection is a joystick, a gamepad or a multi-axis controller.</summary>
		public static bool IsGameController(int vendorId, int productId, int usagePage, int usage)
		{
			return RawInputDescription.Find(vendorId, productId, usagePage) != null
				|| usagePage == GenericDesktopPage && (usage == JoystickUsage || usage == GamepadUsage || usage == MultiAxisControllerUsage);
		}

		const int HidpStatusSuccess = 0x00110000;

		/// <summary>Whether Raw Input should list the HID device at this interface path as a game controller, read from the device itself; null when it cannot be opened and read.</summary>
		public static bool? IsGameControllerAt(string interfacePath)
		{
			if (string.IsNullOrEmpty(interfacePath))
				return null;
			using (var handle = NativeMethods.CreateFile(interfacePath, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero))
			{
				if (handle.IsInvalid)
					return null;
				var attributes = new HIDD_ATTRIBUTES();
				attributes.Size = Marshal.SizeOf(attributes);
				var preparsed = IntPtr.Zero;
				if (!NativeMethods.HidD_GetAttributes(handle, ref attributes) || !NativeMethods.HidD_GetPreparsedData(handle, ref preparsed))
					return null;
				try
				{
					var caps = new HIDP_CAPS();
					if (NativeMethods.HidP_GetCaps(preparsed, ref caps) != HidpStatusSuccess)
						return null;
					return IsGameController(attributes.VendorID, attributes.ProductID, (ushort)caps.UsagePage, (ushort)caps.Usage);
				}
				finally
				{
					NativeMethods.HidD_FreePreparsedData(preparsed);
				}
			}
		}

		internal static RawInputNative.RAWINPUTDEVICELIST[] GetDeviceList()
		{
			var entrySize = (uint)Marshal.SizeOf(typeof(RawInputNative.RAWINPUTDEVICELIST));
			// A device that arrives between counting and listing makes the list too small, so it is counted again.
			for (var attempt = 0; attempt < 3; attempt++)
			{
				uint count = 0;
				if (RawInputNative.GetRawInputDeviceList(null, ref count, entrySize) == uint.MaxValue || count == 0)
					break;
				var list = new RawInputNative.RAWINPUTDEVICELIST[count];
				var listed = RawInputNative.GetRawInputDeviceList(list, ref count, entrySize);
				if (listed != uint.MaxValue)
				{
					if (listed < list.Length)
						Array.Resize(ref list, (int)listed);
					return list;
				}
				if (Marshal.GetLastWin32Error() != RawInputNative.ERROR_INSUFFICIENT_BUFFER)
					break;
			}
			return new RawInputNative.RAWINPUTDEVICELIST[0];
		}

		/// <summary>The device's RID_DEVICE_INFO as bytes, or null when Windows does not give it.</summary>
		static byte[] GetDeviceInfo(IntPtr handle)
		{
			var info = new byte[RawInputNative.RID_DEVICE_INFO_Size];
			BitConverter.GetBytes(RawInputNative.RID_DEVICE_INFO_Size).CopyTo(info, 0);
			var size = (uint)info.Length;
			var copied = RawInputNative.GetRawInputDeviceInfo(handle, RawInputNative.RIDI_DEVICEINFO, info, ref size);
			if (copied == uint.MaxValue || copied < info.Length || BitConverter.ToUInt32(info, 4) != RawInputNative.RIM_TYPEHID)
				return null;
			return info;
		}

		internal static string GetDeviceName(IntPtr handle)
		{
			uint chars = 0;
			if (RawInputNative.GetRawInputDeviceInfo(handle, RawInputNative.RIDI_DEVICENAME, null, ref chars) == uint.MaxValue || chars == 0)
				return null;
			var name = new byte[chars * 2];
			var copied = RawInputNative.GetRawInputDeviceInfo(handle, RawInputNative.RIDI_DEVICENAME, name, ref chars);
			if (copied == uint.MaxValue)
				return null;
			var text = Encoding.Unicode.GetString(name);
			var end = text.IndexOf('\0');
			return end < 0 ? text : text.Substring(0, end);
		}

		static byte[] GetPreparsedData(IntPtr handle)
		{
			uint size = 0;
			if (RawInputNative.GetRawInputDeviceInfo(handle, RawInputNative.RIDI_PREPARSEDDATA, null, ref size) == uint.MaxValue || size == 0)
				return null;
			var data = new byte[size];
			var copied = RawInputNative.GetRawInputDeviceInfo(handle, RawInputNative.RIDI_PREPARSEDDATA, data, ref size);
			if (copied == uint.MaxValue || copied != data.Length)
				return null;
			return data;
		}

		/// <summary>The product name the device reports, or null when it reports none.</summary>
		/// <remarks>Opened with no access asked, which needs no rights and does not disturb whoever reads the device.</remarks>
		static string GetProductName(string path)
		{
			using (var handle = NativeMethods.CreateFile(path, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero))
			{
				if (handle.IsInvalid)
					return null;
				// A USB string holds at most 126 characters.
				var name = new StringBuilder(127);
				if (!NativeMethods.HidD_GetProductString(handle, name, name.Capacity * 2))
					return null;
				var text = name.ToString().Trim();
				return text.Length == 0 ? null : text;
			}
		}

		#endregion
	}
}
