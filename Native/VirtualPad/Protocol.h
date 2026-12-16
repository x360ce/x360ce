#pragma once
//
// What x360ce and its virtual controller driver say to each other.
//
// One open connection is one controller: plug it in, send its states, wait for vibration. Closing the connection takes
// the controller away. Windows closes it as well when the program ends, however it ends.
//
// App.v4/VirtualPads/X360cePad.cs is the other side. Change both together and raise VirtualPadProtocol.
//
#include <windows.h>
#include <winioctl.h>

constexpr GUID VirtualPadInterface = { 0x71b63f05, 0xb371, 0x4538, { 0x9f, 0x22, 0xc4, 0xe6, 0xc8, 0xb9, 0xf5, 0x05 } };

constexpr UINT32 VirtualPadProtocol = 1;
constexpr UINT32 VirtualPadCount = 16;  // The highest controller number, for the whole PC.
constexpr UINT32 VirtualPadXboxOne = 1; // The only controller type so far.

enum VirtualPadCommand : ULONG
{
	// Answers VirtualPadInfo. Needs no controller.
	GetInfo = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800, METHOD_BUFFERED, FILE_READ_DATA),
	// Takes VirtualPadPlug, answers VirtualPadPlugged. Once for each connection.
	PlugIn = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x801, METHOD_BUFFERED, FILE_READ_DATA | FILE_WRITE_DATA),
	// Takes VirtualPadState.
	SendState = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x802, METHOD_BUFFERED, FILE_WRITE_DATA),
	// Answers VirtualPadVibration when a program has sent one that was not answered yet, or fails when the controller goes.
	WaitForVibration = CTL_CODE(FILE_DEVICE_UNKNOWN, 0x803, METHOD_BUFFERED, FILE_READ_DATA),
};

struct VirtualPadInfo
{
	UINT32 Protocol;
	UINT32 PadCount;    // Numbers that all programs together have now.
	UINT16 Version[4];  // Of the driver that runs, which can be older than the installed one.
};
static_assert(sizeof(VirtualPadInfo) == 16);

struct VirtualPadPlug
{
	UINT32 Protocol;
	UINT32 Type;
	UINT32 Number;      // 1 to VirtualPadCount, or 0 for any free one.
};
static_assert(sizeof(VirtualPadPlug) == 12);

struct VirtualPadPlugged
{
	UINT32 Number;
	UINT32 Version;     // The version number that XInput shows for this controller, different for each number.
};
static_assert(sizeof(VirtualPadPlugged) == 8);

// The same as XINPUT_GAMEPAD.
struct VirtualPadState
{
	UINT16 Buttons;
	UINT8 LeftTrigger, RightTrigger;
	INT16 LeftX, LeftY, RightX, RightY;
};
static_assert(sizeof(VirtualPadState) == 12);

// As the controller received it. The motors run for Duration after Delay, and then Repeat more times.
struct VirtualPadVibration
{
	UINT8 Motors;       // Which of the four motors this is for: bits 0 and 1 the big ones, 2 and 3 those in the triggers.
	UINT8 LeftTrigger, RightTrigger, Left, Right; // 0 to 100.
	UINT8 Duration, Delay; // In hundredths of a second.
	UINT8 Repeat;
};
static_assert(sizeof(VirtualPadVibration) == 8);
