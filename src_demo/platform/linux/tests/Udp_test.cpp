#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Command.h"
#include "runtime/Dispatch.h"
#include "runtime/Message.h"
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
	static constexpr size_t COMMANDS[] = { check::Service::Commands };
	Control::Udp alpha(check::alpha1::Node::SERVICES, check::alpha1::Node::SENDS, check::alpha1::Node::LISTENS);
	Control::Udp beta(check::beta1::Node::SERVICES, check::beta1::Node::SENDS, check::beta1::Node::LISTENS);
	Control::Udp ground(check::alpha1::Node::SERVICES, COMMANDS, {});
	Assert(alpha.Open());
	Assert(beta.Open());
	Assert(ground.Open());

	/*
	 * Step 2: Send alpha_to_beta to the alpha1_to_beta1 group, which only beta joins, and beta takes it.
	 */
	check::alpha1::State state{};
	check::alpha1::Inputs in{};
	const Control::Bound<check::alpha1::Views> views{ state, in };
	in.all.u32 = 4242;
	uint8_t frame[check::alpha1::alpha_to_beta::SIZE];
	Control::Pack<check::alpha1::alpha_to_beta>(frame, views.alpha_to_beta_in, 7, 0);
	Assert(alpha.Send(check::Service::alpha1_to_beta1, frame, sizeof(frame)));

	uint8_t buffer[Control::MAX_FRAME];
	size_t service = 0;
	check::beta1::State taken_state{};
	check::beta1::Inputs taken{};
	const Control::Bound<check::beta1::Views> taken_views{ taken_state, taken };
	check::beta1::Inbox taken_inbox{};
	const size_t length = await(beta, buffer, sizeof(buffer), service);
	AssertEqual(length, sizeof(frame));
	AssertEqual(service, check::Service::alpha1_to_beta1);
	Assert(Control::Dispatch<check::beta1::Node>::Receive(buffer, length, service, taken_inbox, taken_views) == Control::rx_e::Accepted);
	Control::Take<check::Message::alpha_to_beta>::Run(taken_views.alpha1_alpha_to_beta_out, taken_inbox.alpha1_alpha_to_beta, { 0, check::beta1::Node::PERIOD });
	AssertEqual(taken.alpha1.all.u32, 4242u);

	/*
	 * Step 3: Send a command from the ground to the unicast Commands service, which only alpha binds, and which alpha's link says it came in on; beta, which sends on no socket of Commands, cannot.
	 */
	check::alpha1::State heard_state{};
	check::alpha1::Inputs heard{};
	const Control::Bound<check::alpha1::Views> heard_views{ heard_state, heard };
	check::alpha1::Inbox heard_inbox{};
	uint8_t command[Control::COMMAND_SIZE];
	Control::PackCommand<check::alpha1::Command::cmd_gain>(command, 3.0f, 0);
	Assert(!beta.Send(check::alpha1::Command::cmd_gain::SERVICE, command, sizeof(command)));
	Assert(ground.Send(check::alpha1::Command::cmd_gain::SERVICE, command, sizeof(command)));
	const size_t got = await(alpha, buffer, sizeof(buffer), service);
	AssertEqual(got, sizeof(command));
	AssertEqual(service, check::Service::Commands);
	Assert(Control::Dispatch<check::alpha1::Node>::Receive(buffer, got, service, heard_inbox, heard_views) == Control::rx_e::Accepted);
	AssertEqual(heard.cmd.gain, 3.0f);

	/*
	 * Step 4: Send commands alpha does not take: its socket holds two, or three as short as these, and drops the rest.
	 */
	constexpr size_t SENT = 8;
	for (size_t i = 0; i < SENT; i++)
		Assert(ground.Send(check::alpha1::Command::cmd_gain::SERVICE, command, sizeof(command)));
	usleep(20000);
	size_t held = 0;
	while (alpha.Receive(buffer, sizeof(buffer), service) != 0)
		held++;
	Assert(held >= Control::Udp::LISTEN_FRAMES && held < SENT);
}
