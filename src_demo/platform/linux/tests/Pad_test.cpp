#include "Asserts.h"
#include "demo/Model.h"
#include "runtime/Command.h"
#include "runtime/Message.h"
#include "runtime/Node.h"
#include "sim/Bus.h"
#include <cstdint>

void PadTests()
{
	using bus_t = Sim::Bus<demo::NODE_COUNT>;
	using launch_t = demo::pad::launch_State;

	/*
	 * Step 1: Run the demo's pad alone at its 10 Hz, the test standing in for fc1: its link every cycle while it is heard, and its radio while it says it is armed and the radio is up.
	 */
	static bus_t bus;
	bus_t::Port pad_port = bus.Attach(demo::pad1::INDEX, demo::pad1::LISTENS);
	bus_t::Port outside = bus.Attach(demo::NODE_COUNT);
	auto pad1 = Control::MakeNode<demo::pad1::Node>(pad_port);
	demo::fc1::State fc_state{};
	demo::fc1::Inputs fc_in{};
	const Control::Bound<demo::fc1::Views> fc_views{ fc_state, fc_in };
	bool link = true;
	bool radio = true;
	uint64_t sequence = 0;
	Control::nano_t now = 0;
	const auto run = [&](const Control::nano_t length)
	{
		for (const Control::nano_t until = now + length; now < until; now += demo::pad1::Node::PERIOD)
		{
			if (link)
			{
				uint8_t frame[demo::fc1::fc_to_pad::SIZE];
				Control::Pack<demo::fc1::fc_to_pad>(frame, fc_views.fc_to_pad_in, now, sequence);
				outside.Send(demo::Service::fc1_to_pad1, frame, sizeof(frame));
			}
			if (radio && fc_in.flight.armed)
			{
				uint8_t packet[demo::fc1::fc_radio::SIZE];
				Control::Pack<demo::fc1::fc_radio>(packet, fc_views.fc_radio_in, now, sequence);
				outside.Send(demo::Service::fc1_to_pad1_radio, packet, sizeof(packet));
			}
			sequence++;
			pad1.Cycle(now);
		}
	};
	const auto launch = [&] { return pad1.Inputs().launch; };
	const auto arm = [&](const bool armed)
	{
		fc_in.flight.armed = armed;
		fc_in.flight.ready_for_launch = !armed;
	};

	/*
	 * Step 2: Arm only on the operator's arm with fc1 ready, and count down only with launch held and fc1's radio heard.
	 */
	arm(false);
	run(500 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Idle);
	Control::SendCommand<demo::pad1::Command::cmd_arm>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Armed && launch().armed);

	arm(true);
	radio = false;
	Control::SendCommand<demo::pad1::Command::cmd_launch>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Armed);
	radio = true;
	run(200 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Countdown && launch().counting);
	Assert(pad1.Inputs().comms.radio && pad1.Inputs().comms.fc);

	/*
	 * Step 3: Check comms on every cycle of the count: fc1's radio quiet for a second aborts it, though its link is still heard.
	 */
	radio = false;
	run(500 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Countdown);
	run(800 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Aborted && launch().abort && !launch().armed);
	Assert(!pad1.Inputs().comms.radio && pad1.Inputs().comms.fc);

	/*
	 * Step 4: Hold the abort until launch is let go and fc1 stands down to ready, then return to Idle and arm again for a new attempt on the arm still held.
	 */
	arm(false);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Aborted);
	Control::SendCommand<demo::pad1::Command::cmd_launch>(outside, false, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Armed && !launch().abort);

	/*
	 * Step 5: Abort a count on fc1's link gone quiet too, though its radio is still heard.
	 */
	arm(true);
	radio = true;
	Control::SendCommand<demo::pad1::Command::cmd_launch>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Countdown);
	link = false;
	run(1300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Aborted && !pad1.Inputs().comms.fc && pad1.Inputs().comms.radio);

	/*
	 * Step 6: Run a whole count once comms are back: five seconds, then fc1 told to light the engine for a second, then Cooldown until launch is let go.
	 */
	link = true;
	arm(false);
	Control::SendCommand<demo::pad1::Command::cmd_launch>(outside, false, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Armed);
	arm(true);
	Control::SendCommand<demo::pad1::Command::cmd_launch>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Countdown);
	run(4800 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Countdown);
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Ignition && launch().ignite && launch().armed);
	run(1000 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Cooldown && !launch().ignite);
	Control::SendCommand<demo::pad1::Command::cmd_launch>(outside, false, now);
	arm(false);
	fc_in.flight.ready_for_launch = false;
	run(300 * Control::MILLISECOND);
	Assert(launch().current_state == launch_t::Idle);
}
