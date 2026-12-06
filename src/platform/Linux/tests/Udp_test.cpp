#include "Asserts.h"
#include "check/Model.h"
#include "control/Command.h"
#include "platform/Linux/Udp.h"
#include <unistd.h>

namespace
{
	/**
	 * Takes the next frame on a link, waiting up to a tenth of a second for the loopback to bring it.
	 *
	 * @param link The link.
	 * @param[out] buffer Where the frame goes.
	 * @param length The buffer's length in bytes.
	 *
	 * @return The frame's length, 0 when none came.
	 */
	size_t await(Control::Udp& link, uint8_t* const buffer, const size_t length)
	{
		for (int i = 0; i < 100; i++)
		{
			const size_t received = link.Receive(buffer, length);
			if (received != 0)
				return received;
			usleep(1000);
		}
		return 0;
	}
}

void UdpTests()
{
	/*
	 * Step 1: Open alpha's and beta's links on the test model's services, on the loopback with a TTL of 0 so nothing leaves the host.
	 */
	Control::Udp alpha(Check::Alpha1::Node::SERVICES, Check::Alpha1::Node::LISTENS);
	Control::Udp beta(Check::Beta1::Node::SERVICES, Check::Beta1::Node::LISTENS);
	Assert(alpha.Open());
	Assert(beta.Open());

	/*
	 * Step 2: Send Alpha_to_Beta to the Links group, which both join: beta takes it and alpha hears its own echo.
	 */
	Check::Alpha1::State state{};
	Check::Alpha1::Inputs in{};
	state.All.U32 = 4242;
	uint8_t frame[Check::Alpha1::Alpha_to_Beta::SIZE];
	Check::Alpha1::PackAlpha_to_Beta(frame, state, in, 7, 0);
	Assert(alpha.Send(Check::Alpha1::Alpha_to_Beta::SERVICE, frame, sizeof(frame)));

	uint8_t buffer[Control::MAX_FRAME];
	Check::Beta1::Inputs taken{};
	const size_t length = await(beta, buffer, sizeof(buffer));
	AssertEqual(length, sizeof(frame));
	Assert(Check::Beta1::Receive(buffer, length, taken, 0) == Control::rx_e::Accepted);
	AssertEqual(taken.alpha1.All.U32, 4242u);

	Check::Alpha1::Inputs heard{};
	const size_t echo = await(alpha, buffer, sizeof(buffer));
	AssertEqual(echo, sizeof(frame));
	Assert(Check::Alpha1::Receive(buffer, echo, heard, 0) == Control::rx_e::Ignored);

	/*
	 * Step 3: Send a command to the unicast Commands service, which only alpha binds.
	 */
	uint8_t command[Control::COMMAND_SIZE];
	Control::PackCommand<Check::Alpha1::Command::Cmd_Gain>(command, 3.0f, 0);
	Assert(beta.Send(Check::Alpha1::Command::Cmd_Gain::SERVICE, command, sizeof(command)));
	const size_t got = await(alpha, buffer, sizeof(buffer));
	AssertEqual(got, sizeof(command));
	Assert(Check::Alpha1::Receive(buffer, got, heard, 0) == Control::rx_e::Accepted);
	AssertEqual(heard.Cmd.Gain, 3.0f);
}
