#pragma once
//
// One virtual controller, and the driver’s device that all of them share.
//
#define WIN32_NO_STATUS
#include <windows.h>
#undef WIN32_NO_STATUS
#include <ntstatus.h>
#include <wdf.h>
#include <vhf.h>
#include "Protocol.h"
#include "XboxOne.h"

// One open connection, with its controller once that is plugged in.
struct Pad
{
	WDFFILEOBJECT File;
	UINT32 Number;              // 0 until it is plugged in, then its own until the connection closes. PlugLock guards it.
	WCHAR Name[16];             // Windows’ name for the controller, the same for the same number every time.

	SRWLOCK Lock;               // Guards what follows. Never held while calling VHF, which can call back at the same time.
	VHFHANDLE Vhf;              // Null while there is no controller.
	XboxOneInput Newest;        // Waits here until Windows asks for a state, so the last one always arrives.
	bool HasNewest;
	bool WindowsAsks;
	XboxOneInput Taken;         // Windows reads this one, through Packet. Both stay as they are until Windows asks again.
	HID_XFER_PACKET Packet;
	bool IsSubmitting;          // A thread is handing Taken over. Only one does at a time, so the states stay in order.
	CONDITION_VARIABLE Submitted;
	bool HasVibration;
	VirtualPadVibration Vibration;
};
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(Pad, GetPad)

// The one device of the driver.
struct PadDriver
{
	WDFWAITLOCK PlugLock;       // Controllers are made and removed one at a time.
	Pad* Pads[VirtualPadCount]; // Who has which number.
	UINT32 Removals;            // How many controllers were taken away so far.
	bool Awake;                 // False from before Windows sleeps until it is awake.
	WDFQUEUE Waiting;           // The requests that wait for vibration.
};
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(PadDriver, GetDriver)

// Makes the controller. Says busy while its number is in use.
NTSTATUS PlugPad(Pad* pad, const VirtualPadPlug& plug, VirtualPadPlugged* plugged);

// Hands a state to Windows, at once or as soon as Windows asks for one.
NTSTATUS SendPad(Pad* pad, const VirtualPadState& state);

// Answers the waiting request when there is something to tell: new vibration, or that the controller is gone.
void AnswerWaiting(Pad* pad);

// Takes the controller away and keeps its number. The caller holds PlugLock.
void RemovePad(Pad* pad);

// Takes the controller away and frees its number.
void ClosePad(Pad* pad);
