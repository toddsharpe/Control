#include "Asserts.h"
#include "demo/Model.h"
#include "runtime/Command.h"
#include "runtime/Node.h"
#include "sim/Bus.h"
#include <cstdint>

void PadTests()
{
	using bus_t = Sim::Bus<Demo::NODE_COUNT>;
	using launch_t = Demo::pad::Launch_State;

	/*
	 * Step 1: Run the demo's pad alone at its 10 Hz, the test standing in for fc1: its link every cycle while it is heard, and its radio too while it says it is armed and the radio is up.
	 */
	static bus_t bus;
	bus_t::Port pad_port = bus.Attach(Demo::pad1::INDEX, Demo::pad1::LISTENS);
	bus_t::Port outside = bus.Attach(Demo::NODE_COUNT);
	auto pad1 = Control::MakeNode<Demo::pad1::Node>(pad_port);
	Demo::fc1::State fc_state{};
	Demo::fc1::Inputs fc_in{};
	const Demo::fc1::Views fc_views{ fc_state, fc_in };
	bool link = true;
	bool radio = true;
	uint64_t sequence = 0;
	Control::nano_t now = 0;
	const auto run = [&](const Control::nano_t length)
	{
		for (const Control::nano_t until = now + length; now < until; now += Demo::pad1::Node::PERIOD)
		{
			if (link)
			{
				uint8_t frame[Demo::fc1::Fc_to_Pad::SIZE];
				Demo::fc1::PackFc_to_Pad(frame, fc_views.Fc_to_Pad_in, now, sequence);
				outside.Send(Demo::fc1::Fc_to_Pad::SERVICE, frame, sizeof(frame));
			}
			if (link && radio && fc_in.Flight.Armed)
			{
				uint8_t packet[Demo::fc1::FcRadio::SIZE];
				Demo::fc1::PackFcRadio(packet, fc_views.FcRadio_in, now, sequence);
				outside.Send(Demo::fc1::FcRadio::SERVICE, packet, sizeof(packet));
			}
			sequence++;
			pad1.Cycle(now);
		}
	};
	const auto launch = [&] { return pad1.Inputs().Launch; };
	const auto arm = [&](const bool armed)
	{
		fc_in.Flight.Armed = armed;
		fc_in.Flight.ReadyForLaunch = !armed;
	};

	/*
	 * Step 2: Arm only on the operator's arm with fc1 ready, and count down only with launch held and fc1's radio heard.
	 */
	arm(false);
	run(500 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Idle);
	Control::SendCommand<Demo::pad1::Command::Cmd_Arm>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Armed && launch().Armed);

	arm(true);
	radio = false;
	Control::SendCommand<Demo::pad1::Command::Cmd_Launch>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Armed);
	radio = true;
	run(200 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Countdown && launch().Counting);
	Assert(pad1.State().Comms.Radio && pad1.State().Comms.Fc);

	/*
	 * Step 3: Check comms on every cycle of the count: fc1's radio quiet for a second aborts it, though its link is still heard.
	 */
	radio = false;
	run(500 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Countdown);
	run(800 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Aborted && launch().Abort && !launch().Armed);
	Assert(!pad1.State().Comms.Radio && pad1.State().Comms.Fc);

	/*
	 * Step 4: Hold the abort until launch is let go and fc1 stands down to ready, then return to Idle and arm again for a new attempt on the arm still held.
	 */
	arm(false);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Aborted);
	Control::SendCommand<Demo::pad1::Command::Cmd_Launch>(outside, false, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Armed && !launch().Abort);

	/*
	 * Step 5: Abort a count on fc1's link gone quiet too, radio and all.
	 */
	arm(true);
	radio = true;
	Control::SendCommand<Demo::pad1::Command::Cmd_Launch>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Countdown);
	link = false;
	run(1300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Aborted && !pad1.State().Comms.Fc);

	/*
	 * Step 6: Run a whole count once comms are back: five seconds, then fc1 told to light the engine for a second, then Cooldown until launch is let go.
	 */
	link = true;
	arm(false);
	Control::SendCommand<Demo::pad1::Command::Cmd_Launch>(outside, false, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Armed);
	arm(true);
	Control::SendCommand<Demo::pad1::Command::Cmd_Launch>(outside, true, now);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Countdown);
	run(4800 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Countdown);
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Ignition && launch().Ignite && launch().Armed);
	run(1000 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Cooldown && !launch().Ignite);
	Control::SendCommand<Demo::pad1::Command::Cmd_Launch>(outside, false, now);
	arm(false);
	fc_in.Flight.ReadyForLaunch = false;
	run(300 * Control::MILLISECOND);
	Assert(launch().CurrentState == launch_t::Idle);
}
