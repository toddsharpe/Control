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
	size_t await(control::Udp& link, uint8_t* const buffer, const size_t length)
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
	control::Udp alpha(check::alpha::Node::SERVICES, check::alpha::Node::LISTENS);
	control::Udp beta(check::beta::Node::SERVICES, check::beta::Node::LISTENS);
	Assert(alpha.Open());
	Assert(beta.Open());

	/*
	 * Step 2: Send Data to the Links group, which both join: beta takes it and alpha hears its own echo.
	 */
	check::alpha::State state{};
	check::alpha::Inputs in{};
	state.All.U32 = 4242;
	uint8_t frame[check::alpha::Data::SIZE];
	check::alpha::PackData(frame, state, in, 7, 0);
	Assert(alpha.Send(check::alpha::Data::SERVICE, frame, sizeof(frame)));

	uint8_t buffer[control::MAX_FRAME];
	check::beta::Inputs taken{};
	const size_t length = await(beta, buffer, sizeof(buffer));
	AssertEqual(length, sizeof(frame));
	Assert(check::beta::Receive(buffer, length, taken, 0) == control::rx_e::Accepted);
	AssertEqual(taken.alpha.All.U32, 4242u);

	check::alpha::Inputs heard{};
	const size_t echo = await(alpha, buffer, sizeof(buffer));
	AssertEqual(echo, sizeof(frame));
	Assert(check::alpha::Receive(buffer, echo, heard, 0) == control::rx_e::Ignored);

	/*
	 * Step 3: Send a command to the unicast Commands service, which only alpha binds.
	 */
	uint8_t command[control::COMMAND_SIZE];
	control::PackCommand<check::alpha::command::Cmd_Gain>(command, 3.0f, 0);
	Assert(beta.Send(check::alpha::command::Cmd_Gain::SERVICE, command, sizeof(command)));
	const size_t got = await(alpha, buffer, sizeof(buffer));
	AssertEqual(got, sizeof(command));
	Assert(check::alpha::Receive(buffer, got, heard, 0) == control::rx_e::Accepted);
	AssertEqual(heard.Cmd.Gain, 3.0f);
}
