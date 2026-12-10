#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Command.h"
#include <cmath>
#include <cstring>
#include <string>
#include <zlib.h>

void CommandTests()
{
	using Gain = Check::alpha1::Command::Cmd_Gain;

	/*
	 * Step 1: Pack Nighthawk's command frame: type 2, the node, the stamp, the name's CRC-32, the TypeCode and the value.
	 */
	uint8_t frame[Control::COMMAND_SIZE];
	Control::PackCommand<Gain>(frame, 2.5f, 77);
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
	Check::alpha1::State state{};
	Check::alpha1::Inputs in{};
	const Check::alpha1::Views views{ state, in };
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Accepted);
	AssertEqual(in.Cmd.Gain, 2.5f);
	AssertEqual(in.Rx.Commands.Valid, 1u);

	/*
	 * Step 3: Refuse a type the sender disagrees on, a float that is not a number and a name nobody declared.
	 */
	frame[20] = 10;
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Rejected);
	frame[20] = 9;
	const float nan = std::nanf("");
	memcpy(&frame[24], &nan, sizeof(nan));
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Rejected);
	frame[16] ^= 1;
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Rejected);
	AssertEqual(in.Cmd.Gain, 2.5f);
	AssertEqual(in.Rx.Commands.Invalid, 3u);

	/*
	 * Step 4: Leave a command addressed to another node, which a shared service brings, uncounted; count a short one as nothing the model sends.
	 */
	Control::PackCommand<Check::alpha1::Command::Cmd_Go>(frame, true, 0);
	frame[1] = 'b';
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Ignored);
	AssertEqual(in.Rx.Commands.Invalid, 3u);
	frame[1] = 'a';
	Assert(Check::alpha1::Receive(frame, sizeof(frame) - 1, Check::Service::Commands, views, 0) == Control::rx_e::Rejected);
	AssertEqual(in.Rx.Rejected, 1u);
	Assert(!in.Cmd.Go);

	/*
	 * Step 5: Count a command that comes in on a service other than the node's commands, whose handler takes none.
	 */
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Links, views, 0) == Control::rx_e::Rejected);
	AssertEqual(in.Rx.Rejected, 2u);
	Assert(!in.Cmd.Go);

	/*
	 * Step 6: Refuse a command addressed to a node that takes none.
	 */
	Control::PackCommand<Check::alpha1::Command::Cmd_Go>(frame, true, 0);
	memcpy(&frame[1], "beta1\0\0", 7);
	Check::beta1::State beta_state{};
	Check::beta1::Inputs beta{};
	const Check::beta1::Views beta_views{ beta_state, beta };
	Assert(Check::beta1::Receive(frame, sizeof(frame), Check::Service::Commands, beta_views, 0) == Control::rx_e::Rejected);
	AssertEqual(beta.Rx.Rejected, 1u);

	/*
	 * Step 7: Carry a signed value at its own width.
	 */
	Control::PackCommand<Check::alpha1::Command::Cmd_Offset>(frame, -300, 0);
	AssertEqual(frame[20], 6);
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Accepted);
	AssertEqual(in.Cmd.Offset, -300);

	/*
	 * Step 8: Carry an enum as its u32 ordinal, under u32's TypeCode, and refuse an ordinal no member has.
	 */
	Assert(in.Cmd.Band == Check::Band::Mid);
	Control::PackCommand<Check::alpha1::Command::Cmd_Band>(frame, Check::Band::High, 0);
	AssertEqual(frame[20], 3);
	AssertEqual(frame[24], 2);
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Accepted);
	Assert(in.Cmd.Band == Check::Band::High);
	frame[24] = 3;
	const uint32_t invalid = in.Rx.Commands.Invalid;
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Commands, views, 0) == Control::rx_e::Rejected);
	Assert(in.Cmd.Band == Check::Band::High);
	AssertEqual(in.Rx.Commands.Invalid, invalid + 1);
	AssertEqual(std::string(Check::to_str(Check::Band::Low)), std::string("Low"));
}
