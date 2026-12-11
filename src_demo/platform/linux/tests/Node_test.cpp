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
	using bus_t = Sim::Bus<check::NODE_COUNT + 1>;
	using links_t = check::beta1::Links<Control::Linux::TripleBuffer>;

	/*
	 * Step 1: Take a link or a runner by what it offers, with no base class: a bus port and a socket are links, a node a runner.
	 */
	static_assert(Control::Transport<bus_t::Port>);
	static_assert(Control::Transport<Control::Udp>);
	static_assert(!Control::Transport<check::alpha1::State>);
	static_assert(Control::Runner<Control::Node<check::alpha1::Node, bus_t::Port>>);
	static_assert(!Control::Runner<bus_t::Port>);
	static_assert(Sim::Gcd<10 * Control::MILLISECOND, 20 * Control::MILLISECOND, 100 * Control::MILLISECOND>() == 10 * Control::MILLISECOND);

	/*
	 * Step 2: Listen on each service carrying a frame for the node: alpha on Links for beta_to_alpha and Commands for its commands, beta on Links, the ground on Telemetry for the shares it takes there.
	 */
	static_assert(check::alpha1::LISTENS.size() == 2 && check::alpha1::LISTENS[0] == check::Service::Links && check::alpha1::LISTENS[1] == check::Service::Commands);
	static_assert(check::beta1::LISTENS.size() == 1 && check::beta1::LISTENS[0] == check::Service::Links);
	static_assert(check::ground1::LISTENS.size() == 1 && check::ground1::LISTENS[0] == check::Service::Telemetry);
	static_assert(check::SERVICES[check::Service::Links].IsMulticast() && !check::SERVICES[check::Service::Commands].IsMulticast());
	static_assert(check::alpha1::alpha_to_beta::SERVICE == check::Service::Links && check::alpha1::Command::cmd_go::SERVICE == check::Service::Commands);

	/*
	 * Step 3: Run the three nodes on one bus for a second, beta on the links its doubler would share, which this test leaves out, and an operator setting alpha's Go a fifth of the way in, who hears the telemetry on Telemetry as a tool outside the model would.
	 */
	static constexpr std::array<size_t, 1> TELEMETRY = { check::Service::Telemetry };
	static bus_t bus;
	bus_t::Port alpha_port = bus.Attach(check::alpha1::INDEX, check::alpha1::LISTENS);
	bus_t::Port beta_port = bus.Attach(check::beta1::INDEX, check::beta1::LISTENS);
	bus_t::Port ground_port = bus.Attach(check::ground1::INDEX, check::ground1::LISTENS);
	bus_t::Port operator_port = bus.Attach(check::NODE_COUNT, TELEMETRY);

	static links_t links;
	auto alpha = Control::MakeNode<check::alpha1::Node>(alpha_port);
	auto beta = Control::MakeNode<check::beta1::Node>(beta_port, links);
	auto ground = Control::MakeNode<check::ground1::Node>(ground_port);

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
			Control::SendCommand<check::alpha1::Command::cmd_go>(operator_port, true, now);

		uint8_t frame[Control::MAX_FRAME];
		size_t length;
		size_t service;
		while ((length = operator_port.Receive(frame, sizeof(frame), service)) != 0)
		{
			heard.alpha += Control::Matches(frame, length, check::alpha1::alpha_telemetry::SPEC);
			heard.beta += Control::Matches(frame, length, check::beta1::beta_telemetry::SPEC);
			heard.alpha_health += Control::Matches(frame, length, check::alpha1::health::SPEC);
			heard.beta_health += Control::Matches(frame, length, check::beta1::health::SPEC);
		}
	};
	Sim::Simulate(Control::SECOND, operate, alpha, beta, ground);
	fclose(stdout);
	stdout = console;

	AssertEqual(alpha.Cycles(), 100u);
	AssertEqual(beta.Cycles(), 50u);
	AssertEqual(ground.Cycles(), 50u);
	AssertEqual(bus.Dropped(), 0u);
	AssertEqual(alpha.Inputs().cycle.control_time, 990 * Control::MILLISECOND);
	AssertEqual(alpha.Inputs().cycle.skipped_cycles, 0u);
	AssertEqual(alpha.Inputs().cycle.max_cycle_time, 0);

	/*
	 * Step 4: Deliver every frame on its schedule, each receipt connected: alpha_to_beta on alpha's even cycles, beta_to_alpha every fifth of beta's, still connected on alpha's last cycle at 990 ms though its last frame came at 910 ms, its period not yet passed, telemetry ten a second to whatever listens.
	 */
	AssertEqual(beta.Inputs().rx.alpha1.alpha_to_beta.count, 50u);
	AssertEqual(beta.Inputs().rx.alpha1.alpha_to_beta.stamp, 980 * Control::MILLISECOND);
	Assert(beta.Inputs().rx.alpha1.alpha_to_beta.connected);
	AssertEqual(alpha.Inputs().rx.beta1.beta_to_alpha.count, 10u);
	AssertEqual(alpha.Inputs().rx.beta1.beta_to_alpha.time, 910 * Control::MILLISECOND);
	Assert(alpha.Inputs().rx.beta1.beta_to_alpha.connected);
	AssertEqual(heard.alpha, 10u);
	AssertEqual(heard.beta, 10u);

	/*
	 * Step 5: Send one definition from each node listing it, each from its own fields: alpha's health and beta's are heard apart.
	 */
	AssertEqual(heard.alpha_health, 10u);
	AssertEqual(heard.beta_health, 10u);
	Assert(!Control::Same(check::alpha1::health::SPEC.node, check::beta1::health::SPEC.node));
	static_assert(check::alpha1::health::DIVIDER == 10 && check::beta1::health::DIVIDER == 5);
	AssertEqual(beta.Inputs().rx.rejected, 0u);
	AssertEqual(alpha.Inputs().rx.rejected, 0u);
	AssertEqual(ground.Inputs().rx.rejected, 0u);

	/*
	 * Step 6: Copy what the sender held when it packed the frame: alpha's Descend had counted to 7 + 99 on its 99th cycle.
	 */
	AssertEqual(beta.Inputs().alpha1.all.u32, 106u);
	AssertEqual(beta.Inputs().alpha1.all.pose.tally, 198u);
	Assert(beta.Inputs().alpha1.alpha.mode == check::alpha::Mode::Run);
	AssertEqual(beta.Inputs().alpha1.grid[1][2], 6.0f);
	AssertEqual(alpha.Inputs().beta1.count, 46u);
	Assert(alpha.Inputs().cmd.go);
	AssertEqual(alpha.Inputs().rx.commands.valid, 1u);

	/*
	 * Step 7: Forward what a node received: beta's beta_to_ground carries alpha's state on to the ground.
	 */
	Assert(ground.Inputs().beta1.alpha1.seq.current_state == beta.Inputs().alpha1.seq.current_state);
	Assert(ground.Inputs().beta1.alpha1.seq.current_state != check::alpha::seq_State::Start);

	/*
	 * Step 8: Refuse a frame from a model whose fields differ, by its hash, leaving the copies as they were, and alpha_to_beta not connected, the frame due on beta's cycle at 1000 ms having come only so.
	 */
	check::alpha1::State state{};
	check::alpha1::Inputs in{};
	const check::alpha1::Views views{ state, in };
	state.all.u32 = 999;
	uint8_t frame[check::alpha1::alpha_to_beta::SIZE];
	check::alpha1::Packalpha_to_beta(frame, views.alpha_to_beta_in, 0, 0);
	frame[Control::HASH_OFFSET] ^= 0xff;
	operator_port.Send(check::Service::Links, frame, sizeof(frame));
	beta.Cycle(Control::SECOND);
	AssertEqual(beta.Inputs().rx.rejected, 1u);
	AssertEqual(beta.Inputs().alpha1.all.u32, 106u);
	AssertEqual(beta.Inputs().rx.alpha1.alpha_to_beta.count, 50u);
	Assert(!beta.Inputs().rx.alpha1.alpha_to_beta.connected);

	/*
	 * Step 9: Leave a frame the model sends to someone else on a shared service, a node's own echo among them, without counting it, and count one on a service the node does not listen on.
	 */
	frame[Control::HASH_OFFSET] ^= 0xff;
	check::alpha1::State echo_state{};
	check::alpha1::Inputs echo{};
	const check::alpha1::Views echo_views{ echo_state, echo };
	check::alpha1::Inbox echo_inbox{};
	Assert(check::alpha1::Receive(frame, sizeof(frame), check::Service::Links, echo_inbox, echo_views) == Control::rx_e::Ignored);
	AssertEqual(echo.rx.rejected, 0u);
	check::ground1::State elsewhere_state{};
	check::ground1::Inputs elsewhere{};
	const check::ground1::Views elsewhere_views{ elsewhere_state, elsewhere };
	check::ground1::Inbox elsewhere_inbox{};
	Assert(check::ground1::Receive(frame, sizeof(frame), check::Service::Links, elsewhere_inbox, elsewhere_views) == Control::rx_e::Rejected);
	AssertEqual(elsewhere.rx.rejected, 1u);

	/*
	 * Step 10: Send a frame only in its slot and while its gate holds: alpha_to_ground on alpha's odd cycles once Go was set at 200 ms, the ground's last cycle at 980 ms taking them to the one sent at 970 ms.
	 */
	static_assert(check::alpha1::alpha_to_ground::DIVIDER == 2 && check::alpha1::alpha_to_ground::SLOT == 1 && check::Message::alpha_to_ground::PHASE == 10 * Control::MILLISECOND);
	AssertEqual(ground.Inputs().rx.alpha1.alpha_to_ground.count, 39u);
	AssertEqual(ground.Inputs().rx.alpha1.alpha_to_ground.stamp, 970 * Control::MILLISECOND);
	Assert(ground.Inputs().rx.alpha1.alpha_to_ground.connected);
	AssertEqual(ground.Inputs().alpha1.seq.signal.count, alpha.Inputs().seq.signal.count);
	AssertEqual(ground.Inputs().alpha1.seq.signal.low, alpha.Inputs().seq.signal.low);

	/*
	 * Step 11: Run an after machine on what the calcs wrote this cycle: beta's Notice saw alpha_to_beta at 0 ms and watch left Waiting then, on a second alpha and beta, which share the first's static fields, so once the first's are checked.
	 */
	Assert(beta.Inputs().watch.current_state == check::beta::watch_State::Done);
	{
		static bus_t first;
		bus_t::Port a = first.Attach(check::alpha1::INDEX, check::alpha1::LISTENS);
		bus_t::Port b = first.Attach(check::beta1::INDEX, check::beta1::LISTENS);
		static links_t unread;
		auto sender = Control::MakeNode<check::alpha1::Node>(a);
		auto watcher = Control::MakeNode<check::beta1::Node>(b, unread);
		FILE* const shown = stdout;
		stdout = fopen("/dev/null", "w");
		Sim::Simulate(10 * Control::MILLISECOND, [](const Control::nano_t) {}, sender, watcher);
		fclose(stdout);
		stdout = shown;
		Assert(watcher.Inputs().watch.current_state == check::beta::watch_State::Watching);
		AssertEqual(watcher.Inputs().watch.state_entry_time, 0);
	}

	/*
	 * Step 12: Send what a node's console took, once its exe keeps a copy, as a console frame, for whatever listens outside the model: the ground, which listens on its service for its shares, leaves it, and beta, which does not listen there, counts it.
	 */
	{
		static bus_t heard;
		bus_t::Port a = heard.Attach(check::alpha1::INDEX, check::alpha1::LISTENS);
		bus_t::Port listener = heard.Attach(check::ground1::INDEX, check::ground1::LISTENS);
		auto talker = Control::MakeNode<check::alpha1::Node>(a);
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
			AssertEqual(strncmp(reinterpret_cast<const char*>(&taken[Control::CONSOLE_TEXT_OFFSET]), "seq state=", 10), 0);
			AssertEqual(taken[Control::CONSOLE_SIZE - 1], 0);

			check::ground1::State ground_state{};
			check::ground1::Inputs ground_in{};
			const check::ground1::Views ground_views{ ground_state, ground_in };
			check::ground1::Inbox ground_inbox{};
			AssertEqual(service, check::Service::Telemetry);
			Assert(check::ground1::Receive(taken, length, service, ground_inbox, ground_views) == Control::rx_e::Ignored);
			AssertEqual(ground_in.rx.rejected, 0u);
			check::beta1::State beta_state{};
			check::beta1::Inputs beta_in{};
			const check::beta1::Views beta_views{ beta_state, beta_in };
			check::beta1::Inbox beta_inbox{};
			Assert(check::beta1::Receive(taken, length, service, beta_inbox, beta_views) == Control::rx_e::Rejected);
		}
		AssertEqual(consoles, 1);
	}

	/*
	 * Step 13: Stamp each cycle with its time, add the periods between it and the last to the skips, and keep the longest a cycle took as the loop measured it, which a simulation never does; a node starting anew skips nothing on its first cycle.
	 */
	{
		static bus_t paced;
		bus_t::Port g = paced.Attach(check::ground1::INDEX, check::ground1::LISTENS);
		auto late = Control::MakeNode<check::ground1::Node>(g);
		late.Cycle(Control::SECOND);
		AssertEqual(late.Inputs().cycle.skipped_cycles, 0u);
		late.Cycle(Control::SECOND + 20 * Control::MILLISECOND);
		AssertEqual(late.Inputs().cycle.skipped_cycles, 0u);
		late.Cycle(Control::SECOND + 80 * Control::MILLISECOND);
		AssertEqual(late.Inputs().cycle.control_time, Control::SECOND + 80 * Control::MILLISECOND);
		AssertEqual(late.Inputs().cycle.skipped_cycles, 2u);
		late.Cycle(Control::SECOND + 140 * Control::MILLISECOND);
		AssertEqual(late.Inputs().cycle.skipped_cycles, 4u);
		late.Took(3 * Control::MILLISECOND);
		late.Took(Control::MILLISECOND);
		AssertEqual(late.Inputs().cycle.max_cycle_time, 3 * Control::MILLISECOND);

		auto anew = Control::MakeNode<check::ground1::Node>(g);
		anew.Cycle(5 * Control::SECOND);
		AssertEqual(anew.Inputs().cycle.control_time, 5 * Control::SECOND);
		AssertEqual(anew.Inputs().cycle.skipped_cycles, 0u);
		AssertEqual(anew.Inputs().cycle.max_cycle_time, 0);
	}
}
