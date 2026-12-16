//
// One virtual controller: made, fed and taken away through Windows’ Virtual HID Framework (VHF).
//
#include "Pad.h"
#include <cfgmgr32.h>
#include <strsafe.h>
#include <memory>

// What VHF calls.
static EVT_VHF_READY_FOR_NEXT_READ_REPORT OnWindowsAsks;
static EVT_VHF_ASYNC_OPERATION OnReadNow;
static EVT_VHF_ASYNC_OPERATION OnVibration;

// XInput shows this plus the controller’s number as the version number. A program can so find its own controllers.
constexpr USHORT VersionBase = 0x3600;

// Windows counts controllers with different container IDs as separate devices. The last byte becomes the number.
constexpr GUID ContainerBase = { 0xb678f039, 0xd22b, 0x4ddb, { 0x83, 0x59, 0xf1, 0x3e, 0xe5, 0xe4, 0x35, 0x00 } };

static PadDriver* DriverOf(const Pad* pad)
{
	return GetDriver(WdfFileObjectGetDevice(pad->File));
}

static HRESULT WriteName(WCHAR (&name)[16], UINT32 number)
{
	return StringCchPrintfW(name, ARRAYSIZE(name), L"x360cePad%02u", number);
}

// The IDs of all HID devices that are there now, each ended by a zero and the last by two. Null when Windows cannot say.
static std::unique_ptr<WCHAR[]> PresentDevices()
{
	constexpr ULONG presentOnly = CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT;
	ULONG length = 0;
	if (CM_Get_Device_ID_List_SizeW(&length, L"HID", presentOnly) != CR_SUCCESS || length == 0)
		return nullptr;
	std::unique_ptr<WCHAR[]> devices(new (std::nothrow) WCHAR[length]());
	if (devices && CM_Get_Device_ID_ListW(L"HID", devices.get(), length, presentOnly) != CR_SUCCESS)
		devices = nullptr;
	return devices;
}

// Whether one of these devices has this name at the end of its ID.
static bool Contains(PCWSTR devices, PCWSTR name)
{
	const size_t nameLength = wcslen(name);
	for (size_t length; (length = wcslen(devices)) != 0; devices += length + 1)
		if (length > nameLength && _wcsicmp(devices + length - nameLength, name) == 0)
			return true;
	return false;
}

// The wished number, or for 0 the highest free one, as the low ones belong to x360ce’s own tabs. 0 when there is none.
//
// Windows takes a controller away a little later than VhfDelete returns, and two devices must never have the same name.
// So a number counts as free only when its old controller is not among the devices any more.
static UINT32 FindNumber(const PadDriver* driver, PCWSTR devices, UINT32 wish)
{
	const UINT32 first = wish ? wish : VirtualPadCount;
	const UINT32 last = wish ? wish : 1;
	for (UINT32 number = first; number >= last; number--)
	{
		WCHAR name[16];
		if (!driver->Pads[number - 1] && SUCCEEDED(WriteName(name, number)) && !Contains(devices, name))
			return number;
	}
	return 0;
}

// Gives Windows the newest state when it has asked for one. The caller holds the pad’s lock, but not while VHF works:
// VHF can ask for the next state before it returns, and a program can send one. The loop then hands that over as well.
static NTSTATUS SubmitNewest(Pad* pad)
{
	NTSTATUS status = STATUS_SUCCESS;
	while (NT_SUCCESS(status) && pad->Vhf && pad->WindowsAsks && pad->HasNewest && !pad->IsSubmitting)
	{
		const VHFHANDLE vhf = pad->Vhf;
		pad->Taken = pad->Newest;
		pad->Packet = { reinterpret_cast<PUCHAR>(&pad->Taken), sizeof(pad->Taken), 0 };
		pad->WindowsAsks = pad->HasNewest = false;
		pad->IsSubmitting = true;
		ReleaseSRWLockExclusive(&pad->Lock);
		status = VhfReadReportSubmit(vhf, &pad->Packet);
		AcquireSRWLockExclusive(&pad->Lock);
		pad->IsSubmitting = false;
		if (!NT_SUCCESS(status))
			pad->WindowsAsks = pad->HasNewest = true; // The next state tries again.
		WakeAllConditionVariable(&pad->Submitted);
	}
	return status;
}

static void OnWindowsAsks(PVOID context)
{
	Pad* pad = static_cast<Pad*>(context);
	AcquireSRWLockExclusive(&pad->Lock);
	pad->WindowsAsks = true;
	SubmitNewest(pad);
	ReleaseSRWLockExclusive(&pad->Lock);
}

// A program can also ask for the state right now instead of waiting for the next one.
static void OnReadNow(PVOID context, VHFOPERATIONHANDLE operation, PVOID, PHID_XFER_PACKET packet)
{
	Pad* pad = static_cast<Pad*>(context);
	NTSTATUS status = STATUS_INVALID_PARAMETER;
	// Windows 10 can name a longer buffer than it made, so no more than the report itself is written.
	if (packet->reportId == 0 && packet->reportBufferLen >= sizeof(pad->Newest))
	{
		AcquireSRWLockShared(&pad->Lock);
		memcpy(packet->reportBuffer, &pad->Newest, sizeof(pad->Newest));
		ReleaseSRWLockShared(&pad->Lock);
		status = STATUS_SUCCESS;
	}
	VhfAsyncOperationComplete(operation, status);
}

static void OnVibration(PVOID context, VHFOPERATIONHANDLE operation, PVOID, PHID_XFER_PACKET packet)
{
	Pad* pad = static_cast<Pad*>(context);
	NTSTATUS status = STATUS_INVALID_PARAMETER;
	// Here too, no more than the report itself is read.
	if (packet->reportId == 0 && packet->reportBufferLen >= sizeof(pad->Vibration))
	{
		AcquireSRWLockExclusive(&pad->Lock);
		memcpy(&pad->Vibration, packet->reportBuffer, sizeof(pad->Vibration));
		pad->HasVibration = true;
		ReleaseSRWLockExclusive(&pad->Lock);
		AnswerWaiting(pad);
		status = STATUS_SUCCESS;
	}
	VhfAsyncOperationComplete(operation, status);
}

static NTSTATUS StartPad(Pad* pad, UINT32 number)
{
	// VHF is the driver below this one and wants a connection of its own to the device. It closes with this one.
	WDF_OBJECT_ATTRIBUTES attributes;
	WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
	attributes.ParentObject = pad->File;
	WDFIOTARGET target;
	NTSTATUS status = WdfIoTargetCreate(WdfFileObjectGetDevice(pad->File), &attributes, &target);
	if (!NT_SUCCESS(status))
		return status;
	WDF_IO_TARGET_OPEN_PARAMS open;
	WDF_IO_TARGET_OPEN_PARAMS_INIT_OPEN_BY_FILE(&open, nullptr);
	status = WdfIoTargetOpen(target, &open);
	if (!NT_SUCCESS(status))
		return status;

	if (FAILED(WriteName(pad->Name, number)))
		return STATUS_INVALID_PARAMETER;

	VHF_CONFIG config;
	VHF_CONFIG_INIT(&config, WdfIoTargetWdmGetTargetFileHandle(target), sizeof(XboxOneDescriptor),
		const_cast<PUCHAR>(XboxOneDescriptor));
	config.VhfClientContext = pad;
	config.VendorID = XboxOneVendor;
	config.ProductID = XboxOneProduct;
	config.VersionNumber = static_cast<USHORT>(VersionBase + number);
	config.HardwareIDs = const_cast<PWSTR>(XboxOneHardwareIds);
	config.HardwareIDsLength = sizeof(XboxOneHardwareIds);
	config.InstanceID = pad->Name;
	config.InstanceIDLength = static_cast<USHORT>((wcslen(pad->Name) + 1) * sizeof(WCHAR));
	config.ContainerID = ContainerBase;
	config.ContainerID.Data4[7] = static_cast<UCHAR>(number);
	config.EvtVhfReadyForNextReadReport = OnWindowsAsks;
	config.EvtVhfAsyncOperationGetInputReport = OnReadNow;
	config.EvtVhfAsyncOperationWriteReport = OnVibration;
	VHFHANDLE vhf;
	status = VhfCreate(&config, &vhf);
	if (!NT_SUCCESS(status))
		return status;

	// Complete before the start, as Windows can ask and vibrate before VhfStart returns. It starts at rest.
	AcquireSRWLockExclusive(&pad->Lock);
	pad->Vhf = vhf;
	pad->Newest = ToXboxOne({});
	pad->HasNewest = true;
	ReleaseSRWLockExclusive(&pad->Lock);
	status = VhfStart(vhf);
	if (!NT_SUCCESS(status))
		RemovePad(pad);
	return status;
}

NTSTATUS PlugPad(Pad* pad, const VirtualPadPlug& plug, VirtualPadPlugged* plugged)
{
	if (plug.Protocol != VirtualPadProtocol)
		return STATUS_REVISION_MISMATCH;
	if (plug.Type != VirtualPadXboxOne)
		return STATUS_NOT_SUPPORTED;
	if (plug.Number > VirtualPadCount)
		return STATUS_INVALID_PARAMETER;

	PadDriver* driver = DriverOf(pad);
	WdfWaitLockAcquire(driver->PlugLock, nullptr);
	const UINT32 removals = driver->Removals;
	WdfWaitLockRelease(driver->PlugLock);
	// Not under the lock: Windows may not answer while it goes to sleep, and OnSleep needs the lock.
	const auto devices = PresentDevices();
	WdfWaitLockAcquire(driver->PlugLock, nullptr);
	NTSTATUS status;
	if (pad->Number != 0)
		status = STATUS_INVALID_DEVICE_STATE;
	else if (!driver->Awake)
		status = STATUS_DEVICE_NOT_READY;
	else if (!devices || removals != driver->Removals) // There is no list, or it is older than the last removal.
		status = STATUS_DEVICE_BUSY;
	else if (const UINT32 number = FindNumber(driver, devices.get(), plug.Number); number == 0)
		status = STATUS_DEVICE_BUSY;
	else if (status = StartPad(pad, number); NT_SUCCESS(status))
	{
		pad->Number = number;
		driver->Pads[number - 1] = pad;
		*plugged = { number, VersionBase + number };
	}
	WdfWaitLockRelease(driver->PlugLock);
	return status;
}

NTSTATUS SendPad(Pad* pad, const VirtualPadState& state)
{
	NTSTATUS status = STATUS_DEVICE_NOT_CONNECTED;
	const XboxOneInput input = ToXboxOne(state);
	AcquireSRWLockExclusive(&pad->Lock);
	if (pad->Vhf)
	{
		pad->Newest = input;
		pad->HasNewest = true;
		status = SubmitNewest(pad);
	}
	ReleaseSRWLockExclusive(&pad->Lock);
	return status;
}

void AnswerWaiting(Pad* pad)
{
	WDFREQUEST request = nullptr;
	VirtualPadVibration vibration = {};
	AcquireSRWLockExclusive(&pad->Lock);
	const bool gone = !pad->Vhf;
	if (gone || pad->HasVibration)
	{
		if (!NT_SUCCESS(WdfIoQueueRetrieveRequestByFileObject(DriverOf(pad)->Waiting, pad->File, &request)))
			request = nullptr;
		else if (!gone)
		{
			vibration = pad->Vibration;
			pad->HasVibration = false;
		}
	}
	ReleaseSRWLockExclusive(&pad->Lock);
	if (!request)
		return;
	if (gone)
	{
		WdfRequestComplete(request, STATUS_DEVICE_NOT_CONNECTED);
		return;
	}
	void* answer;
	const NTSTATUS status = WdfRequestRetrieveOutputBuffer(request, sizeof(vibration), &answer, nullptr);
	if (NT_SUCCESS(status))
		memcpy(answer, &vibration, sizeof(vibration));
	WdfRequestCompleteWithInformation(request, status, NT_SUCCESS(status) ? sizeof(vibration) : 0);
}

void RemovePad(Pad* pad)
{
	AcquireSRWLockExclusive(&pad->Lock);
	const VHFHANDLE vhf = pad->Vhf;
	pad->Vhf = nullptr;
	// Nobody starts to use it any more, and the last one who does finishes first.
	while (pad->IsSubmitting)
		SleepConditionVariableSRW(&pad->Submitted, &pad->Lock, INFINITE, 0);
	ReleaseSRWLockExclusive(&pad->Lock);
	if (!vhf)
		return;
	DriverOf(pad)->Removals++;
	VhfDelete(vhf, TRUE); // Returns once no callback runs any more.
	AnswerWaiting(pad);
}

void ClosePad(Pad* pad)
{
	PadDriver* driver = DriverOf(pad);
	WdfWaitLockAcquire(driver->PlugLock, nullptr);
	RemovePad(pad);
	if (pad->Number != 0)
		driver->Pads[pad->Number - 1] = nullptr;
	WdfWaitLockRelease(driver->PlugLock);
}
