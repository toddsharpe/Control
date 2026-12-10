#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Command.h"
#include "platform/linux/Udp.h"
#include <unistd.h>

namespace
{
	/**
	 * Takes the next frame on a link, waiting up to a tenth of a second for the loopback to bring it.
	 *
	 * @param link The link.
	 * @param[out] buffer Where the frame goes.
	 * @param length The buffer's length in bytes.
	 * @param[out] service The index of the service it came in on.
	 *
	 * @return The frame's length, 0 when none came.
	 */
	size_t await(Control::Udp& link, uint8_t* const buffer, const size_t length, size_t& service)
	{
		for (int i = 0; i < 100; i++)
		{
			const size_t received = link.Receive(buffer, length, service);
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
	 * Step 1: Open alpha's and beta's links on the test model's services, and a ground's sending only commands, on the loopback with a TTL of 0 so nothing leaves the host.
	 */
	static constexpr size_t COMMANDS[] = { Check::Service::Commands };
	Control::Udp alpha(Check::alpha1::Node::SERVICES, Check::alpha1::Node::SENDS, Check::alpha1::Node::LISTENS);
	Control::Udp beta(Check::beta1::Node::SERVICES, Check::beta1::Node::SENDS, Check::beta1::Node::LISTENS);
	Control::Udp ground(Check::alpha1::Node::SERVICES, COMMANDS, {});
	Assert(alpha.Open());
	Assert(beta.Open());
	Assert(ground.Open());

	/*
	 * Step 2: Send Alpha_to_Beta to the Links group, which both join: beta takes it and alpha hears its own echo.
	 */
	Check::alpha1::State state{};
	Check::alpha1::Inputs in{};
	const Check::alpha1::Views views{ state, in };
	state.All.U32 = 4242;
	uint8_t frame[Check::alpha1::Alpha_to_Beta::SIZE];
	Check::alpha1::PackAlpha_to_Beta(frame, views.Alpha_to_Beta_in, 7, 0);
	Assert(alpha.Send(Check::alpha1::Alpha_to_Beta::SERVICE, frame, sizeof(frame)));

	uint8_t buffer[Control::MAX_FRAME];
	size_t service = 0;
	Check::beta1::State taken_state{};
	Check::beta1::Inputs taken{};
	const Check::beta1::Views taken_views{ taken_state, taken };
	const size_t length = await(beta, buffer, sizeof(buffer), service);
	AssertEqual(length, sizeof(frame));
	AssertEqual(service, Check::Service::Links);
	Assert(Check::beta1::Receive(buffer, length, service, taken_views, 0) == Control::rx_e::Accepted);
	AssertEqual(taken.alpha1.All.U32, 4242u);

	Check::alpha1::State heard_state{};
	Check::alpha1::Inputs heard{};
	const Check::alpha1::Views heard_views{ heard_state, heard };
	const size_t echo = await(alpha, buffer, sizeof(buffer), service);
	AssertEqual(echo, sizeof(frame));
	Assert(Check::alpha1::Receive(buffer, echo, service, heard_views, 0) == Control::rx_e::Ignored);

	/*
	 * Step 3: Send a command from the ground to the unicast Commands service, which only alpha binds, and which alpha's link says it came in on; beta, which sends on no socket of Commands, cannot.
	 */
	uint8_t command[Control::COMMAND_SIZE];
	Control::PackCommand<Check::alpha1::Command::Cmd_Gain>(command, 3.0f, 0);
	Assert(!beta.Send(Check::alpha1::Command::Cmd_Gain::SERVICE, command, sizeof(command)));
	Assert(ground.Send(Check::alpha1::Command::Cmd_Gain::SERVICE, command, sizeof(command)));
	const size_t got = await(alpha, buffer, sizeof(buffer), service);
	AssertEqual(got, sizeof(command));
	AssertEqual(service, Check::Service::Commands);
	Assert(Check::alpha1::Receive(buffer, got, service, heard_views, 0) == Control::rx_e::Accepted);
	AssertEqual(heard.Cmd.Gain, 3.0f);

	/*
	 * Step 4: Send commands alpha does not take: its socket holds two, or three as short as these, and drops the rest.
	 */
	constexpr size_t SENT = 8;
	for (size_t i = 0; i < SENT; i++)
		Assert(ground.Send(Check::alpha1::Command::Cmd_Gain::SERVICE, command, sizeof(command)));
	usleep(20000);
	size_t held = 0;
	while (alpha.Receive(buffer, sizeof(buffer), service) != 0)
		held++;
	Assert(held >= Control::Udp::LISTEN_FRAMES && held < SENT);
}
