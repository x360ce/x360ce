//
// x360ce’s virtual controller driver: connections, commands and sleep. Pad.cpp makes the controllers.
//
// It runs in user mode, on top of Windows’ Virtual HID Framework (VHF), and can make nothing but game controllers.
//
#include "Pad.h"

// What Windows’ driver framework calls.
static EVT_WDF_DRIVER_DEVICE_ADD OnDeviceAdd;
static EVT_WDF_DEVICE_D0_ENTRY OnAwake;
static EVT_WDF_DEVICE_D0_EXIT OnSleep;
static EVT_WDF_DEVICE_FILE_CREATE OnOpen;
static EVT_WDF_FILE_CLOSE OnClose;
static EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL OnCommand;

template <typename T> static const T* Input(WDFREQUEST request)
{
	void* data;
	return NT_SUCCESS(WdfRequestRetrieveInputBuffer(request, sizeof(T), &data, nullptr)) ? static_cast<T*>(data) : nullptr;
}

template <typename T> static T* Output(WDFREQUEST request)
{
	void* data;
	return NT_SUCCESS(WdfRequestRetrieveOutputBuffer(request, sizeof(T), &data, nullptr)) ? static_cast<T*>(data) : nullptr;
}

static void OnCommand(WDFQUEUE queue, WDFREQUEST request, size_t, size_t, ULONG command)
{
	PadDriver* driver = GetDriver(WdfIoQueueGetDevice(queue));
	Pad* pad = GetPad(WdfRequestGetFileObject(request));
	NTSTATUS status = STATUS_INVALID_PARAMETER;
	size_t answered = 0;
	switch (command)
	{
	case GetInfo:
		if (auto* info = Output<VirtualPadInfo>(request))
		{
			*info = { VirtualPadProtocol, 0, { DRIVER_VERSION } };
			WdfWaitLockAcquire(driver->PlugLock, nullptr);
			for (const Pad* other : driver->Pads)
				info->PadCount += other != nullptr;
			WdfWaitLockRelease(driver->PlugLock);
			answered = sizeof(*info);
			status = STATUS_SUCCESS;
		}
		break;
	case PlugIn:
	{
		const auto* plug = Input<VirtualPadPlug>(request);
		auto* plugged = Output<VirtualPadPlugged>(request);
		if (plug && plugged)
		{
			// The question and the answer can share one buffer.
			const VirtualPadPlug wish = *plug;
			status = PlugPad(pad, wish, plugged);
			if (NT_SUCCESS(status))
				answered = sizeof(*plugged);
		}
		break;
	}
	case SendState:
		if (const auto* state = Input<VirtualPadState>(request))
			status = SendPad(pad, *state);
		break;
	case WaitForVibration:
		if (Output<VirtualPadVibration>(request))
		{
			// The program can close the connection as soon as the request waits, so this keeps the pad until here.
			const WDFFILEOBJECT file = pad->File;
			WdfObjectReference(file);
			status = WdfRequestForwardToIoQueue(request, driver->Waiting);
			if (NT_SUCCESS(status))
				AnswerWaiting(pad);
			WdfObjectDereference(file);
			if (NT_SUCCESS(status))
				return;
		}
		break;
	default:
		status = STATUS_INVALID_DEVICE_REQUEST;
	}
	WdfRequestCompleteWithInformation(request, status, answered);
}

static void OnOpen(WDFDEVICE, WDFREQUEST request, WDFFILEOBJECT file)
{
	Pad* pad = GetPad(file); // WDF gives it filled with zeros.
	pad->File = file;
	InitializeSRWLock(&pad->Lock);
	InitializeConditionVariable(&pad->Submitted);
	WdfRequestComplete(request, STATUS_SUCCESS);
}

static void OnClose(WDFFILEOBJECT file)
{
	ClosePad(GetPad(file));
}

static NTSTATUS OnAwake(WDFDEVICE device, WDF_POWER_DEVICE_STATE)
{
	PadDriver* driver = GetDriver(device);
	WdfWaitLockAcquire(driver->PlugLock, nullptr);
	driver->Awake = true;
	WdfWaitLockRelease(driver->PlugLock);
	return STATUS_SUCCESS;
}

// VHF cannot sleep while it has a controller: the PC hangs and crashes after five minutes with DRIVER_POWER_STATE_FAILURE.
// This driver sits above VHF, so Windows asks it first, and it takes all controllers away. x360ce plugs them in again.
static NTSTATUS OnSleep(WDFDEVICE device, WDF_POWER_DEVICE_STATE)
{
	PadDriver* driver = GetDriver(device);
	WdfWaitLockAcquire(driver->PlugLock, nullptr);
	driver->Awake = false;
	for (Pad* pad : driver->Pads)
		if (pad)
			RemovePad(pad);
	WdfWaitLockRelease(driver->PlugLock);
	return STATUS_SUCCESS;
}

static NTSTATUS OnDeviceAdd(WDFDRIVER, PWDFDEVICE_INIT init)
{
	// VHF is the device’s own driver and decides about its power. This one only filters.
	WdfFdoInitSetFilter(init);

	WDF_PNPPOWER_EVENT_CALLBACKS power;
	WDF_PNPPOWER_EVENT_CALLBACKS_INIT(&power);
	power.EvtDeviceD0Entry = OnAwake;
	power.EvtDeviceD0Exit = OnSleep;
	WdfDeviceInitSetPnpPowerEventCallbacks(init, &power);

	WDF_OBJECT_ATTRIBUTES attributes;
	WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, Pad);
	WDF_FILEOBJECT_CONFIG files;
	WDF_FILEOBJECT_CONFIG_INIT(&files, OnOpen, OnClose, WDF_NO_EVENT_CALLBACK);
	files.AutoForwardCleanupClose = WdfFalse;
	WdfDeviceInitSetFileObjectConfig(init, &files, &attributes);

	WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, PadDriver);
	WDFDEVICE device;
	NTSTATUS status = WdfDeviceCreate(&init, &attributes, &device);
	if (!NT_SUCCESS(status))
		return status;
	PadDriver* driver = GetDriver(device);

	WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
	attributes.ParentObject = device;
	status = WdfWaitLockCreate(&attributes, &driver->PlugLock);
	if (!NT_SUCCESS(status))
		return status;

	// Neither queue stops for sleep: a driver above the one that decides about power must not hold requests back.
	WDF_IO_QUEUE_CONFIG queue;
	WDF_IO_QUEUE_CONFIG_INIT(&queue, WdfIoQueueDispatchManual);
	queue.PowerManaged = WdfFalse;
	status = WdfIoQueueCreate(device, &queue, WDF_NO_OBJECT_ATTRIBUTES, &driver->Waiting);
	if (!NT_SUCCESS(status))
		return status;
	WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queue, WdfIoQueueDispatchParallel);
	queue.PowerManaged = WdfFalse;
	queue.EvtIoDeviceControl = OnCommand;
	status = WdfIoQueueCreate(device, &queue, WDF_NO_OBJECT_ATTRIBUTES, nullptr);
	if (!NT_SUCCESS(status))
		return status;

	return WdfDeviceCreateDeviceInterface(device, &VirtualPadInterface, nullptr);
}

extern "C" NTSTATUS DriverEntry(PDRIVER_OBJECT driver, PUNICODE_STRING registryPath)
{
	WDF_DRIVER_CONFIG config;
	WDF_DRIVER_CONFIG_INIT(&config, OnDeviceAdd);
	return WdfDriverCreate(driver, registryPath, WDF_NO_OBJECT_ATTRIBUTES, &config, WDF_NO_HANDLE);
}
