#pragma once
//
// The Xbox One controller as Windows’ own XInputHID driver expects it: who it is, what its reports hold, and how an
// XInput state becomes one. A second controller type would be a second file like this one.
//
// The report descriptor is from WinUHid, Copyright (c) 2025 Cameron Gutman, MIT licence: see WinUHid.LICENSE.txt.
//
#include "Protocol.h"

constexpr USHORT XboxOneVendor = 0x045E;
constexpr USHORT XboxOneProduct = 0x02FF;
// XInputHID is installed for this ID. Games look for IG_ in the device’s name to tell XInput controllers from others.
constexpr WCHAR XboxOneHardwareIds[] = L"HID\\VID_045E&PID_02FF&IG_00\0";

constexpr UINT8 XboxOneDescriptor[] =
{
	0x05, 0x01,                   // Usage page: generic desktop
	0x09, 0x05,                   // Usage: game pad
	0xA1, 0x01,                   // Collection: application
	0xA1, 0x00,                   //   Collection: physical, the left stick
	0x09, 0x30,                   //     Usage: X
	0x09, 0x31,                   //     Usage: Y
	0x15, 0x00,                   //     Logical minimum: 0
	0x27, 0xFF, 0xFF, 0x00, 0x00, //     Logical maximum: 65535
	0x95, 0x02,                   //     Report count: 2
	0x75, 0x10,                   //     Report size: 16
	0x81, 0x02,                   //     Input: data
	0xC0,                         //   End collection
	0xA1, 0x00,                   //   Collection: physical, the right stick
	0x09, 0x33,                   //     Usage: Rx
	0x09, 0x34,                   //     Usage: Ry
	0x15, 0x00,                   //     Logical minimum: 0
	0x27, 0xFF, 0xFF, 0x00, 0x00, //     Logical maximum: 65535
	0x95, 0x02,                   //     Report count: 2
	0x75, 0x10,                   //     Report size: 16
	0x81, 0x02,                   //     Input: data
	0xC0,                         //   End collection
	0x05, 0x01,                   //   Usage page: generic desktop
	0x09, 0x32,                   //   Usage: Z, the left trigger
	0x15, 0x00,                   //   Logical minimum: 0
	0x26, 0xFF, 0x03,             //   Logical maximum: 1023
	0x95, 0x01,                   //   Report count: 1
	0x75, 0x0A,                   //   Report size: 10
	0x81, 0x02,                   //   Input: data
	0x15, 0x00,                   //   Logical minimum: 0
	0x25, 0x00,                   //   Logical maximum: 0
	0x75, 0x06,                   //   Report size: 6
	0x95, 0x01,                   //   Report count: 1
	0x81, 0x03,                   //   Input: constant
	0x05, 0x01,                   //   Usage page: generic desktop
	0x09, 0x35,                   //   Usage: Rz, the right trigger
	0x15, 0x00,                   //   Logical minimum: 0
	0x26, 0xFF, 0x03,             //   Logical maximum: 1023
	0x95, 0x01,                   //   Report count: 1
	0x75, 0x0A,                   //   Report size: 10
	0x81, 0x02,                   //   Input: data
	0x15, 0x00,                   //   Logical minimum: 0
	0x25, 0x00,                   //   Logical maximum: 0
	0x75, 0x06,                   //   Report size: 6
	0x95, 0x01,                   //   Report count: 1
	0x81, 0x03,                   //   Input: constant
	0x05, 0x09,                   //   Usage page: button
	0x19, 0x01,                   //   Usage minimum: 1
	0x29, 0x0A,                   //   Usage maximum: 10
	0x95, 0x0A,                   //   Report count: 10
	0x75, 0x01,                   //   Report size: 1
	0x81, 0x02,                   //   Input: data
	0x15, 0x00,                   //   Logical minimum: 0
	0x25, 0x00,                   //   Logical maximum: 0
	0x75, 0x06,                   //   Report size: 6
	0x95, 0x01,                   //   Report count: 1
	0x81, 0x03,                   //   Input: constant
	0x05, 0x01,                   //   Usage page: generic desktop
	0x09, 0x39,                   //   Usage: hat switch
	0x15, 0x01,                   //   Logical minimum: 1
	0x25, 0x08,                   //   Logical maximum: 8
	0x35, 0x00,                   //   Physical minimum: 0
	0x46, 0x3B, 0x01,             //   Physical maximum: 315
	0x66, 0x14, 0x00,             //   Unit: degrees
	0x75, 0x04,                   //   Report size: 4
	0x95, 0x01,                   //   Report count: 1
	0x81, 0x42,                   //   Input: data, with a state for none
	0x75, 0x04,                   //   Report size: 4
	0x95, 0x01,                   //   Report count: 1
	0x15, 0x00,                   //   Logical minimum: 0
	0x25, 0x00,                   //   Logical maximum: 0
	0x35, 0x00,                   //   Physical minimum: 0
	0x45, 0x00,                   //   Physical maximum: 0
	0x65, 0x00,                   //   Unit: none
	0x81, 0x03,                   //   Input: constant
	0xA1, 0x02,                   //   Collection: logical, the vibration
	0x05, 0x0F,                   //     Usage page: physical input device
	0x09, 0x97,                   //     Usage: which motors
	0x15, 0x00,                   //     Logical minimum: 0
	0x25, 0x01,                   //     Logical maximum: 1
	0x75, 0x04,                   //     Report size: 4
	0x95, 0x01,                   //     Report count: 1
	0x91, 0x02,                   //     Output: data
	0x15, 0x00,                   //     Logical minimum: 0
	0x25, 0x00,                   //     Logical maximum: 0
	0x91, 0x03,                   //     Output: constant
	0x09, 0x70,                   //     Usage: strength
	0x15, 0x00,                   //     Logical minimum: 0
	0x25, 0x64,                   //     Logical maximum: 100
	0x75, 0x08,                   //     Report size: 8
	0x95, 0x04,                   //     Report count: 4
	0x91, 0x02,                   //     Output: data
	0x09, 0x50,                   //     Usage: duration
	0x66, 0x01, 0x10,             //     Unit: seconds
	0x55, 0x0E,                   //     Unit exponent: -2
	0x26, 0xFF, 0x00,             //     Logical maximum: 255
	0x95, 0x01,                   //     Report count: 1
	0x91, 0x02,                   //     Output: data
	0x09, 0xA7,                   //     Usage: delay before the start
	0x91, 0x02,                   //     Output: data
	0x65, 0x00,                   //     Unit: none
	0x55, 0x00,                   //     Unit exponent: 0
	0x09, 0x7C,                   //     Usage: how many times more
	0x91, 0x02,                   //     Output: data
	0xC0,                         //   End collection
	0x05, 0x01,                   //   Usage page: generic desktop
	0x09, 0x80,                   //   Usage: system control
	0xA1, 0x00,                   //   Collection: physical
	0x09, 0x85,                   //     Usage: system main menu, the Guide button
	0x15, 0x00,                   //     Logical minimum: 0
	0x25, 0x01,                   //     Logical maximum: 1
	0x95, 0x01,                   //     Report count: 1
	0x75, 0x01,                   //     Report size: 1
	0x81, 0x02,                   //     Input: data
	0x15, 0x00,                   //     Logical minimum: 0
	0x25, 0x00,                   //     Logical maximum: 0
	0x75, 0x07,                   //     Report size: 7
	0x95, 0x01,                   //     Report count: 1
	0x81, 0x03,                   //     Input: constant
	0xC0,                         //   End collection
	0x05, 0x06,                   //   Usage page: generic device controls
	0x09, 0x20,                   //   Usage: battery strength
	0x15, 0x00,                   //   Logical minimum: 0
	0x26, 0xFF, 0x00,             //   Logical maximum: 255
	0x75, 0x08,                   //   Report size: 8
	0x95, 0x01,                   //   Report count: 1
	0x81, 0x02,                   //   Input: data
	0xC0,                         // End collection
};

#pragma pack(push, 1)
// One input report, in the order of the descriptor.
struct XboxOneInput
{
	UINT16 LeftX, LeftY, RightX, RightY; // 0 to 65535. Up is 0, the other way round than in XInput.
	UINT16 LeftTrigger, RightTrigger;    // 0 to 1023.
	UINT16 Buttons;                      // From the lowest bit: A, B, X, Y, LB, RB, Back, Start, left stick, right stick.
	UINT8 Hat;                           // 0 for none, 1 for up, and clockwise to 8 for up and left.
	UINT8 Guide;
	UINT8 Battery;
};
#pragma pack(pop)
static_assert(sizeof(XboxOneInput) == 17);

// Programs turn 1023 steps back into 255 in different ways. Rounded up here, each of them gives the same value again.
inline UINT16 ToXboxOneTrigger(UINT8 value)
{
	return static_cast<UINT16>((value * 1023 + 254) / 255);
}

inline XboxOneInput ToXboxOne(const VirtualPadState& state)
{
	// XInput’s bits for the buttons, in the order of the report.
	constexpr UINT16 buttons[] = { 0x1000, 0x2000, 0x4000, 0x8000, 0x0100, 0x0200, 0x0020, 0x0010, 0x0040, 0x0080 };
	// For each way XInput’s four direction bits can be set: 1 up, 2 down, 4 left, 8 right. Opposite ones cancel out.
	constexpr UINT8 hats[16] = { 0, 1, 5, 0, 7, 8, 6, 7, 3, 2, 4, 3, 0, 1, 5, 0 };

	XboxOneInput input = {};
	input.LeftX = static_cast<UINT16>(state.LeftX + 0x8000);
	input.LeftY = static_cast<UINT16>(0x7FFF - state.LeftY);
	input.RightX = static_cast<UINT16>(state.RightX + 0x8000);
	input.RightY = static_cast<UINT16>(0x7FFF - state.RightY);
	input.LeftTrigger = ToXboxOneTrigger(state.LeftTrigger);
	input.RightTrigger = ToXboxOneTrigger(state.RightTrigger);
	for (UINT32 i = 0; i < ARRAYSIZE(buttons); i++)
		if (state.Buttons & buttons[i])
			input.Buttons |= 1 << i;
	input.Hat = hats[state.Buttons & 0xF];
	input.Guide = (state.Buttons & 0x0400) != 0;
	input.Battery = 0xFF;
	return input;
}
