#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Command.h"
#include "runtime/Dispatch.h"
#include "runtime/Enum.h"
#include <cmath>
#include <cstring>
#include <string>
#include <zlib.h>

void CommandTests()
{
	using Gain = check::alpha1::Command::cmd_gain;

	/*
	 * Step 1: Pack the command frame: type 2, the node, the stamp, the name's CRC-32, the TypeCode and the value.
	 */
	uint8_t frame[Control::COMMAND_SIZE];
	Control::PackCommand<Gain>(frame, 2.5f, 77);
	AssertEqual(frame[0], 2);
	AssertEqual(memcmp(&frame[1], "alpha1\0", 7), 0);
	AssertEqual(frame[8], 77);
	uint32_t hash;
	memcpy(&hash, &frame[16], sizeof(hash));
	AssertEqual(hash, static_cast<uint32_t>(crc32(0, reinterpret_cast<const Bytef*>("cmd.gain"), 8)));
	AssertEqual(frame[20], 9);
	float value;
	memcpy(&value, &frame[24], sizeof(value));
	AssertEqual(value, 2.5f);
	AssertEqual(frame[28] | frame[29] | frame[30] | frame[31], 0);

	/*
	 * Step 2: Take it into the node's inputs, counted valid.
	 */
	check::alpha1::State state{};
	check::alpha1::Inputs in{};
	const Control::Bound<check::alpha1::Views> views{ state, in };
	check::alpha1::Inbox inbox{};
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Accepted);
	AssertEqual(in.cmd.gain, 2.5f);
	AssertEqual(in.rx.commands.valid, 1u);

	/*
	 * Step 3: Refuse a type the sender disagrees on, a float that is not a number and a name nobody declared.
	 */
	frame[20] = 10;
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Rejected);
	frame[20] = 9;
	const float nan = std::nanf("");
	memcpy(&frame[24], &nan, sizeof(nan));
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Rejected);
	frame[16] ^= 1;
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Rejected);
	AssertEqual(in.cmd.gain, 2.5f);
	AssertEqual(in.rx.commands.invalid, 3u);

	/*
	 * Step 4: Leave a command addressed to another node, which a shared service brings, uncounted; count a short one as nothing the model sends.
	 */
	Control::PackCommand<check::alpha1::Command::cmd_go>(frame, true, 0);
	frame[1] = 'b';
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Ignored);
	AssertEqual(in.rx.commands.invalid, 3u);
	frame[1] = 'a';
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame) - 1, check::Service::Commands, inbox, views) == Control::rx_e::Rejected);
	AssertEqual(in.rx.rejected, 1u);
	Assert(!in.cmd.go);

	/*
	 * Step 5: Count a command that comes in on a service other than the node's commands, whose handler takes none.
	 */
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::beta1_to_alpha1, inbox, views) == Control::rx_e::Rejected);
	AssertEqual(in.rx.rejected, 2u);
	Assert(!in.cmd.go);

	/*
	 * Step 6: Refuse a command addressed to a node that takes none.
	 */
	Control::PackCommand<check::alpha1::Command::cmd_go>(frame, true, 0);
	memcpy(&frame[1], "beta1\0\0", 7);
	check::beta1::State beta_state{};
	check::beta1::Inputs beta{};
	const Control::Bound<check::beta1::Views> beta_views{ beta_state, beta };
	check::beta1::Inbox beta_inbox{};
	Assert(Control::Dispatch<check::beta1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, beta_inbox, beta_views) == Control::rx_e::Rejected);
	AssertEqual(beta.rx.rejected, 1u);

	/*
	 * Step 7: Carry a signed value at its own width.
	 */
	Control::PackCommand<check::alpha1::Command::cmd_offset>(frame, -300, 0);
	AssertEqual(frame[20], 6);
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Accepted);
	AssertEqual(in.cmd.offset, -300);

	/*
	 * Step 8: Carry an enum as its u32 ordinal, under u32's TypeCode, and refuse an ordinal no member has.
	 */
	Assert(in.cmd.band == check::band::Mid);
	Control::PackCommand<check::alpha1::Command::cmd_band>(frame, check::band::High, 0);
	AssertEqual(frame[20], 3);
	AssertEqual(frame[24], 2);
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Accepted);
	Assert(in.cmd.band == check::band::High);
	frame[24] = 3;
	const uint32_t invalid = in.rx.commands.invalid;
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Rejected);
	Assert(in.cmd.band == check::band::High);
	AssertEqual(in.rx.commands.invalid, invalid + 1);
	AssertEqual(std::string(Control::to_str(check::band::Low)), std::string("Low"));

	/*
	 * Step 9: Override a field Descend writes: level is what Descend wrote, level_ctrl, until the operator sends their value and overrides it, and Descend's again once they stop.
	 */
	state.level_ctrl = 7;
	Control::Override::Init(views.Descend_override);
	AssertEqual(in.level, 7);
	Control::PackCommand<check::alpha1::Command::level_operator>(frame, 42, 0);
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Accepted);
	Control::Override::Init(views.Descend_override);
	AssertEqual(in.level, 7);
	Control::PackCommand<check::alpha1::Command::level_override>(frame, true, 0);
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Accepted);
	Control::Override::Init(views.Descend_override);
	AssertEqual(in.level, 42);
	AssertEqual(state.level_ctrl, 7);
	Control::PackCommand<check::alpha1::Command::level_override>(frame, false, 0);
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(frame, sizeof(frame), check::Service::Commands, inbox, views) == Control::rx_e::Accepted);
	Control::Override::Init(views.Descend_override);
	AssertEqual(in.level, 7);
}
