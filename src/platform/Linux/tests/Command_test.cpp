#include "Asserts.h"
#include "check/Model.h"
#include "control/Command.h"
#include <cmath>
#include <cstring>
#include <string>
#include <zlib.h>

void CommandTests()
{
	using Gain = check::alpha1::command::Cmd_Gain;

	/*
	 * Step 1: Pack Nighthawk's command frame: type 2, the node, the stamp, the name's CRC-32, the TypeCode and the value.
	 */
	uint8_t frame[control::COMMAND_SIZE];
	control::PackCommand<Gain>(frame, 2.5f, 77);
	AssertEqual(frame[0], 2);
	AssertEqual(memcmp(&frame[1], "alpha1\0", 7), 0);
	AssertEqual(frame[8], 77);
	uint32_t hash;
	memcpy(&hash, &frame[16], sizeof(hash));
	AssertEqual(hash, static_cast<uint32_t>(crc32(0, reinterpret_cast<const Bytef*>("Cmd.Gain"), 8)));
	AssertEqual(frame[20], 9);
	float value;
	memcpy(&value, &frame[24], sizeof(value));
	AssertEqual(value, 2.5f);
	AssertEqual(frame[28] | frame[29] | frame[30] | frame[31], 0);

	/*
	 * Step 2: Take it into the node's inputs, counted valid.
	 */
	check::alpha1::Inputs in{};
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Accepted);
	AssertEqual(in.Cmd.Gain, 2.5f);
	AssertEqual(in.Rx.Commands.Valid, 1u);

	/*
	 * Step 3: Refuse a type the sender disagrees on, a float that is not a number and a name nobody declared.
	 */
	frame[20] = 10;
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Rejected);
	frame[20] = 9;
	const float nan = std::nanf("");
	memcpy(&frame[24], &nan, sizeof(nan));
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Rejected);
	frame[16] ^= 1;
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Rejected);
	AssertEqual(in.Cmd.Gain, 2.5f);
	AssertEqual(in.Rx.Commands.Invalid, 3u);

	/*
	 * Step 4: Leave a command addressed to another node, which a shared service brings, uncounted; count a short one as nothing the model sends.
	 */
	control::PackCommand<check::alpha1::command::Cmd_Go>(frame, true, 0);
	frame[1] = 'b';
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Ignored);
	AssertEqual(in.Rx.Commands.Invalid, 3u);
	frame[1] = 'a';
	Assert(check::alpha1::Receive(frame, sizeof(frame) - 1, in, 0) == control::rx_e::Rejected);
	AssertEqual(in.Rx.Rejected, 1u);
	Assert(!in.Cmd.Go);

	/*
	 * Step 5: Refuse a command addressed to a node that takes none.
	 */
	control::PackCommand<check::alpha1::command::Cmd_Go>(frame, true, 0);
	memcpy(&frame[1], "beta1\0\0", 7);
	check::beta1::Inputs beta{};
	Assert(check::beta1::Receive(frame, sizeof(frame), beta, 0) == control::rx_e::Rejected);
	AssertEqual(beta.Rx.Rejected, 1u);

	/*
	 * Step 6: Carry a signed value at its own width.
	 */
	control::PackCommand<check::alpha1::command::Cmd_Offset>(frame, -300, 0);
	AssertEqual(frame[20], 6);
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Accepted);
	AssertEqual(in.Cmd.Offset, -300);

	/*
	 * Step 7: Carry an enum as its u32 ordinal, under u32's TypeCode, and refuse an ordinal no member has.
	 */
	Assert(in.Cmd.Band == check::Band::Mid);
	control::PackCommand<check::alpha1::command::Cmd_Band>(frame, check::Band::High, 0);
	AssertEqual(frame[20], 3);
	AssertEqual(frame[24], 2);
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Accepted);
	Assert(in.Cmd.Band == check::Band::High);
	frame[24] = 3;
	const uint32_t invalid = in.Rx.Commands.Invalid;
	Assert(check::alpha1::Receive(frame, sizeof(frame), in, 0) == control::rx_e::Rejected);
	Assert(in.Cmd.Band == check::Band::High);
	AssertEqual(in.Rx.Commands.Invalid, invalid + 1);
	AssertEqual(std::string(check::Name(check::Band::Low)), std::string("Low"));
}
