#include "Asserts.h"
#include "check/Model.h"
#include "check/beta1/Links.h"
#include "runtime/Command.h"
#include "runtime/Console.h"
#include "runtime/Node.h"
#include "platform/linux/Console.h"
#include "platform/linux/TripleBuffer.h"
#include "platform/linux/Udp.h"
#include "sim/Bus.h"
#include "sim/Sim.h"
#include <array>
#include <cstdio>
#include <cstring>

void NodeTests()
{
	using bus_t = Sim::Bus<Check::NODE_COUNT + 1>;
	using links_t = Check::beta1::Links<Control::Linux::TripleBuffer>;

	/*
	 * Step 1: Take a link or a runner by what it offers, with no base class: a bus port and a socket are links, a node a runner.
	 */
	static_assert(Control::Transport<bus_t::Port>);
	static_assert(Control::Transport<Control::Udp>);
	static_assert(!Control::Transport<Check::alpha1::State>);
	static_assert(Control::Runner<Control::Node<Check::alpha1::Node, bus_t::Port>>);
	static_assert(!Control::Runner<bus_t::Port>);
	static_assert(Sim::Gcd<10 * Control::MILLISECOND, 20 * Control::MILLISECOND, 100 * Control::MILLISECOND>() == 10 * Control::MILLISECOND);

	/*
	 * Step 2: Listen on each service carrying a frame for the node: alpha on Links for Beta_to_Alpha and Commands for its commands, beta on Links, the ground on Telemetry for the shares it takes there.
	 */
	static_assert(Check::alpha1::LISTENS.size() == 2 && Check::alpha1::LISTENS[0] == Check::Service::Links && Check::alpha1::LISTENS[1] == Check::Service::Commands);
	static_assert(Check::beta1::LISTENS.size() == 1 && Check::beta1::LISTENS[0] == Check::Service::Links);
	static_assert(Check::ground1::LISTENS.size() == 1 && Check::ground1::LISTENS[0] == Check::Service::Telemetry);
	static_assert(Check::SERVICES[Check::Service::Links].IsMulticast() && !Check::SERVICES[Check::Service::Commands].IsMulticast());
	static_assert(Check::alpha1::Alpha_to_Beta::SERVICE == Check::Service::Links && Check::alpha1::Command::Cmd_Go::SERVICE == Check::Service::Commands);

	/*
	 * Step 3: Run the three nodes on one bus for a second, beta on the links its Doubler would share, which this test leaves out, and an operator setting alpha's Go a fifth of the way in, who hears the telemetry on Telemetry as a tool outside the model would.
	 */
	static constexpr std::array<size_t, 1> TELEMETRY = { Check::Service::Telemetry };
	static bus_t bus;
	bus_t::Port alpha_port = bus.Attach(Check::alpha1::INDEX, Check::alpha1::LISTENS);
	bus_t::Port beta_port = bus.Attach(Check::beta1::INDEX, Check::beta1::LISTENS);
	bus_t::Port ground_port = bus.Attach(Check::ground1::INDEX, Check::ground1::LISTENS);
	bus_t::Port operator_port = bus.Attach(Check::NODE_COUNT, TELEMETRY);

	static links_t links;
	auto alpha = Control::MakeNode<Check::alpha1::Node>(alpha_port);
	auto beta = Control::MakeNode<Check::beta1::Node>(beta_port, links);
	auto ground = Control::MakeNode<Check::ground1::Node>(ground_port);

	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	struct
	{
		uint32_t alpha;
		uint32_t beta;
		uint32_t alpha_health;
		uint32_t beta_health;
	} heard = {};
	const auto operate = [&](const Control::nano_t now)
	{
		if (now == 200 * Control::MILLISECOND)
			Control::SendCommand<Check::alpha1::Command::Cmd_Go>(operator_port, true, now);

		uint8_t frame[Control::MAX_FRAME];
		size_t length;
		size_t service;
		while ((length = operator_port.Receive(frame, sizeof(frame), service)) != 0)
		{
			heard.alpha += Control::Matches(frame, length, Check::alpha1::AlphaTelemetry::SPEC);
			heard.beta += Control::Matches(frame, length, Check::beta1::BetaTelemetry::SPEC);
			heard.alpha_health += Control::Matches(frame, length, Check::alpha1::Health::SPEC);
			heard.beta_health += Control::Matches(frame, length, Check::beta1::Health::SPEC);
		}
	};
	Sim::Simulate(Control::SECOND, operate, alpha, beta, ground);
	fclose(stdout);
	stdout = console;

	AssertEqual(alpha.Cycles(), 100u);
	AssertEqual(beta.Cycles(), 50u);
	AssertEqual(ground.Cycles(), 10u);
	AssertEqual(bus.Dropped(), 0u);
	AssertEqual(alpha.Inputs().Cycle.ControlTime, 990 * Control::MILLISECOND);
	AssertEqual(alpha.Inputs().Cycle.SkippedCycles, 0u);
	AssertEqual(alpha.Inputs().Cycle.MaxCycleTime, 0);

	/*
	 * Step 4: Deliver every frame on its schedule: Alpha_to_Beta on alpha's even cycles, Beta_to_Alpha every fifth of beta's, telemetry ten a second to whatever listens.
	 */
	AssertEqual(beta.Inputs().Rx.alpha1.Alpha_to_Beta.Count, 50u);
	AssertEqual(beta.Inputs().Rx.alpha1.Alpha_to_Beta.Stamp, 980 * Control::MILLISECOND);
	AssertEqual(alpha.Inputs().Rx.beta1.Beta_to_Alpha.Count, 10u);
	AssertEqual(heard.alpha, 10u);
	AssertEqual(heard.beta, 10u);

	/*
	 * Step 5: Send one definition from each node listing it, each from its own fields: alpha's Health and beta's are heard apart.
	 */
	AssertEqual(heard.alpha_health, 10u);
	AssertEqual(heard.beta_health, 10u);
	Assert(!Control::Same(Check::alpha1::Health::SPEC.node, Check::beta1::Health::SPEC.node));
	static_assert(Check::alpha1::Health::DIVIDER == 10 && Check::beta1::Health::DIVIDER == 5);
	AssertEqual(beta.Inputs().Rx.Rejected, 0u);
	AssertEqual(alpha.Inputs().Rx.Rejected, 0u);
	AssertEqual(ground.Inputs().Rx.Rejected, 0u);

	/*
	 * Step 6: Copy what the sender held when it packed the frame: alpha's Descend had counted to 7 + 99 on its 99th cycle.
	 */
	AssertEqual(beta.Inputs().alpha1.All.U32, 106u);
	AssertEqual(beta.Inputs().alpha1.All.Pose.Tally, 198u);
	Assert(beta.Inputs().alpha1.Alpha.Mode == Check::alpha::Mode::Run);
	AssertEqual(beta.Inputs().alpha1.Grid[1][2], 6.0f);
	AssertEqual(alpha.Inputs().beta1.Count, 46u);
	Assert(alpha.Inputs().Cmd.Go);
	AssertEqual(alpha.Inputs().Rx.Commands.Valid, 1u);

	/*
	 * Step 7: Forward what a node received: beta's Beta_to_Ground carries alpha's state on to the ground.
	 */
	Assert(ground.Inputs().beta1.alpha1.Seq.CurrentState == beta.Inputs().alpha1.Seq.CurrentState);
	Assert(ground.Inputs().beta1.alpha1.Seq.CurrentState != Check::alpha::Seq_State::Start);

	/*
	 * Step 8: Refuse a frame from a model whose fields differ, by its hash, leaving the copies as they were.
	 */
	Check::alpha1::State state{};
	Check::alpha1::Inputs in{};
	const Check::alpha1::Views views{ state, in };
	state.All.U32 = 999;
	uint8_t frame[Check::alpha1::Alpha_to_Beta::SIZE];
	Check::alpha1::PackAlpha_to_Beta(frame, views.Alpha_to_Beta_in, 0, 0);
	frame[Control::HASH_OFFSET] ^= 0xff;
	operator_port.Send(Check::Service::Links, frame, sizeof(frame));
	beta.Cycle(Control::SECOND);
	AssertEqual(beta.Inputs().Rx.Rejected, 1u);
	AssertEqual(beta.Inputs().alpha1.All.U32, 106u);

	/*
	 * Step 9: Leave a frame the model sends to someone else on a shared service, a node's own echo among them, without counting it, and count one on a service the node does not listen on.
	 */
	frame[Control::HASH_OFFSET] ^= 0xff;
	Check::alpha1::State echo_state{};
	Check::alpha1::Inputs echo{};
	const Check::alpha1::Views echo_views{ echo_state, echo };
	Assert(Check::alpha1::Receive(frame, sizeof(frame), Check::Service::Links, echo_views, 0) == Control::rx_e::Ignored);
	AssertEqual(echo.Rx.Rejected, 0u);
	Check::ground1::State elsewhere_state{};
	Check::ground1::Inputs elsewhere{};
	const Check::ground1::Views elsewhere_views{ elsewhere_state, elsewhere };
	Assert(Check::ground1::Receive(frame, sizeof(frame), Check::Service::Links, elsewhere_views, 0) == Control::rx_e::Rejected);
	AssertEqual(elsewhere.Rx.Rejected, 1u);

	/*
	 * Step 10: Send a frame only in its slot and while its gate holds: Alpha_to_Ground on alpha's odd cycles once Go was set at 200 ms, the ground's last cycle at 900 ms taking them to the one sent at 890 ms.
	 */
	static_assert(Check::alpha1::Alpha_to_Ground::DIVIDER == 2 && Check::alpha1::Alpha_to_Ground::SLOT == 1 && Check::Message::Alpha_to_Ground::PHASE == 10 * Control::MILLISECOND);
	AssertEqual(ground.Inputs().Rx.alpha1.Alpha_to_Ground.Count, 35u);
	AssertEqual(ground.Inputs().Rx.alpha1.Alpha_to_Ground.Stamp, 890 * Control::MILLISECOND);
	AssertEqual(ground.Inputs().alpha1.Seq.Signal.Count, alpha.Inputs().Seq.Signal.Count);
	AssertEqual(ground.Inputs().alpha1.Seq.Signal.Low, alpha.Inputs().Seq.Signal.Low);

	/*
	 * Step 11: Run an after machine on what the calcs wrote this cycle: beta's Notice saw Alpha_to_Beta at 0 ms and Watch left Waiting then, on a second alpha and beta, which share the first's static fields, so once the first's are checked.
	 */
	Assert(beta.Inputs().Watch.CurrentState == Check::beta::Watch_State::Done);
	{
		static bus_t first;
		bus_t::Port a = first.Attach(Check::alpha1::INDEX, Check::alpha1::LISTENS);
		bus_t::Port b = first.Attach(Check::beta1::INDEX, Check::beta1::LISTENS);
		static links_t unread;
		auto sender = Control::MakeNode<Check::alpha1::Node>(a);
		auto watcher = Control::MakeNode<Check::beta1::Node>(b, unread);
		FILE* const shown = stdout;
		stdout = fopen("/dev/null", "w");
		Sim::Simulate(10 * Control::MILLISECOND, [](const Control::nano_t) {}, sender, watcher);
		fclose(stdout);
		stdout = shown;
		Assert(watcher.Inputs().Watch.CurrentState == Check::beta::Watch_State::Watching);
		AssertEqual(watcher.Inputs().Watch.StateEntryTime, 0);
	}

	/*
	 * Step 12: Send what a node's console took, once its exe keeps a copy, as Nighthawk's console frame, for whatever listens outside the model: the ground, which listens on its service for its shares, leaves it, and beta, which does not listen there, counts it.
	 */
	{
		static bus_t heard;
		bus_t::Port a = heard.Attach(Check::alpha1::INDEX, Check::alpha1::LISTENS);
		bus_t::Port listener = heard.Attach(Check::ground1::INDEX, Check::ground1::LISTENS);
		auto talker = Control::MakeNode<Check::alpha1::Node>(a);
		FILE* const shown = stdout;
		stdout = fopen("/dev/null", "w");
		Control::Platform::KeepConsole(true);
		talker.Cycle(0);
		Control::Platform::KeepConsole(false);
		talker.Cycle(10 * Control::MILLISECOND);
		fclose(stdout);
		stdout = shown;

		uint8_t taken[Control::MAX_FRAME];
		size_t length;
		size_t service;
		int consoles = 0;
		while ((length = listener.Receive(taken, sizeof(taken), service)) != 0)
		{
			if (!Control::IsConsole(taken, length))
				continue;
			consoles++;
			AssertEqual(memcmp(&taken[Control::NODE_OFFSET], "alpha1\0", 7), 0);
			AssertEqual(taken[Control::CONSOLE_SEQUENCE_OFFSET] | taken[Control::CONSOLE_SEQUENCE_OFFSET + 1] << 8, 0);
			AssertEqual(memcmp(&taken[Control::CONSOLE_FILE_OFFSET], "console\0\0\0\0\0\0\0\0\0", 16), 0);
			AssertEqual(strncmp(reinterpret_cast<const char*>(&taken[Control::CONSOLE_TEXT_OFFSET]), "Seq state=", 10), 0);
			AssertEqual(taken[Control::CONSOLE_SIZE - 1], 0);

			Check::ground1::State ground_state{};
			Check::ground1::Inputs ground_in{};
			const Check::ground1::Views ground_views{ ground_state, ground_in };
			AssertEqual(service, Check::Service::Telemetry);
			Assert(Check::ground1::Receive(taken, length, service, ground_views, 0) == Control::rx_e::Ignored);
			AssertEqual(ground_in.Rx.Rejected, 0u);
			Check::beta1::State beta_state{};
			Check::beta1::Inputs beta_in{};
			const Check::beta1::Views beta_views{ beta_state, beta_in };
			Assert(Check::beta1::Receive(taken, length, service, beta_views, 0) == Control::rx_e::Rejected);
		}
		AssertEqual(consoles, 1);
	}

	/*
	 * Step 13: Stamp each cycle with its time, add the periods between it and the last to the skips, and keep the longest a cycle took as the loop measured it, which a simulation never does; a node starting anew skips nothing on its first cycle.
	 */
	{
		static bus_t paced;
		bus_t::Port g = paced.Attach(Check::ground1::INDEX, Check::ground1::LISTENS);
		auto late = Control::MakeNode<Check::ground1::Node>(g);
		late.Cycle(Control::SECOND);
		AssertEqual(late.Inputs().Cycle.SkippedCycles, 0u);
		late.Cycle(Control::SECOND + 100 * Control::MILLISECOND);
		AssertEqual(late.Inputs().Cycle.SkippedCycles, 0u);
		late.Cycle(Control::SECOND + 400 * Control::MILLISECOND);
		AssertEqual(late.Inputs().Cycle.ControlTime, Control::SECOND + 400 * Control::MILLISECOND);
		AssertEqual(late.Inputs().Cycle.SkippedCycles, 2u);
		late.Cycle(Control::SECOND + 700 * Control::MILLISECOND);
		AssertEqual(late.Inputs().Cycle.SkippedCycles, 4u);
		late.Took(3 * Control::MILLISECOND);
		late.Took(Control::MILLISECOND);
		AssertEqual(late.Inputs().Cycle.MaxCycleTime, 3 * Control::MILLISECOND);

		auto anew = Control::MakeNode<Check::ground1::Node>(g);
		anew.Cycle(5 * Control::SECOND);
		AssertEqual(anew.Inputs().Cycle.ControlTime, 5 * Control::SECOND);
		AssertEqual(anew.Inputs().Cycle.SkippedCycles, 0u);
		AssertEqual(anew.Inputs().Cycle.MaxCycleTime, 0);
	}
}
