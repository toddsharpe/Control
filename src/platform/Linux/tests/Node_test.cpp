#include "Asserts.h"
#include "check/Model.h"
#include "control/Bus.h"
#include "control/Command.h"
#include "control/Node.h"
#include "control/Sim.h"
#include "platform/Linux/Udp.h"
#include <cstdio>
#include <cstring>

void NodeTests()
{
	using bus_t = control::Bus<check::NODE_COUNT>;

	/*
	 * Step 1: Take a link or a runner by what it offers, with no base class: a bus port and a socket are links, a node a runner.
	 */
	static_assert(control::Transport<bus_t::Port>);
	static_assert(control::Transport<control::Udp>);
	static_assert(!control::Transport<check::alpha::State>);
	static_assert(control::Runner<control::Node<check::alpha::Node, bus_t::Port>>);
	static_assert(!control::Runner<bus_t::Port>);
	static_assert(control::Gcd<10 * control::MILLISECOND, 20 * control::MILLISECOND, 100 * control::MILLISECOND>() == 10 * control::MILLISECOND);

	/*
	 * Step 2: Listen on each service carrying a frame for the node: alpha on Links for Back and Commands for its commands, beta on Links, the ground on Telemetry.
	 */
	static_assert(check::alpha::LISTENS.size() == 2 && check::alpha::LISTENS[0] == check::service::Links && check::alpha::LISTENS[1] == check::service::Commands);
	static_assert(check::beta::LISTENS.size() == 1 && check::beta::LISTENS[0] == check::service::Links);
	static_assert(check::ground::LISTENS.size() == 1 && check::ground::LISTENS[0] == check::service::Telemetry);
	static_assert(check::SERVICES[check::service::Links].IsMulticast() && !check::SERVICES[check::service::Commands].IsMulticast());
	static_assert(check::alpha::Data::SERVICE == check::service::Links && check::alpha::command::Cmd_Go::SERVICE == check::service::Commands);

	/*
	 * Step 3: Run the three nodes on one bus for a second, an operator setting alpha's Go a fifth of the way in.
	 */
	static bus_t bus;
	bus_t::Port alpha_port = bus.Attach(check::alpha::INDEX, check::alpha::LISTENS);
	bus_t::Port beta_port = bus.Attach(check::beta::INDEX, check::beta::LISTENS);
	bus_t::Port ground_port = bus.Attach(check::ground::INDEX, check::ground::LISTENS);
	bus_t::Port operator_port = bus.Attach(check::NODE_COUNT);

	auto alpha = control::MakeNode<check::alpha::Node>(alpha_port);
	auto beta = control::MakeNode<check::beta::Node>(beta_port);
	auto ground = control::MakeNode<check::ground::Node>(ground_port);

	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	const auto operate = [&](const control::nano_t now)
	{
		if (now == 200 * control::MILLISECOND)
			control::SendCommand<check::alpha::command::Cmd_Go>(operator_port, true, now);
	};
	control::Simulate(control::SECOND, operate, alpha, beta, ground);
	fclose(stdout);
	stdout = console;

	AssertEqual(alpha.Cycles(), 100u);
	AssertEqual(beta.Cycles(), 50u);
	AssertEqual(ground.Cycles(), 10u);
	AssertEqual(bus.Dropped(), 0u);

	/*
	 * Step 4: Deliver every frame on its schedule: Data on alpha's even cycles, Back every fifth of beta's, telemetry ten a second.
	 */
	AssertEqual(beta.Inputs().Rx.alpha.Data.Count, 50u);
	AssertEqual(beta.Inputs().Rx.alpha.Data.Stamp, 980 * control::MILLISECOND);
	AssertEqual(alpha.Inputs().Rx.beta.Back.Count, 10u);
	AssertEqual(ground.Inputs().Rx.alpha.AlphaTelemetry.Count, 10u);
	AssertEqual(ground.Inputs().Rx.beta.BetaTelemetry.Count, 10u);

	/*
	 * Step 5: Send one definition from each node listing it, each from its own fields: alpha's Health and beta's reach the ground apart.
	 */
	AssertEqual(ground.Inputs().Rx.alpha.Health.Count, 10u);
	AssertEqual(ground.Inputs().Rx.beta.Health.Count, 10u);
	Assert(!control::Same(check::alpha::Health::SPEC.node, check::beta::Health::SPEC.node));
	static_assert(check::alpha::Health::DIVIDER == 10 && check::beta::Health::DIVIDER == 5);
	AssertEqual(beta.Inputs().Rx.Rejected, 0u);
	AssertEqual(alpha.Inputs().Rx.Rejected, 0u);
	AssertEqual(ground.Inputs().Rx.Rejected, 0u);

	/*
	 * Step 6: Copy what the sender held when it packed the frame: alpha's Descend had counted to 7 + 99 on its 99th cycle.
	 */
	AssertEqual(beta.Inputs().alpha.All.U32, 106u);
	Assert(beta.Inputs().alpha.All.Mode == check::alpha::Mode::Run);
	AssertEqual(beta.Inputs().alpha.Grid[1][2], 6.0f);
	AssertEqual(alpha.Inputs().beta.Count, 46u);
	Assert(alpha.Inputs().Cmd.Go);
	AssertEqual(alpha.Inputs().Rx.Commands.Valid, 1u);

	/*
	 * Step 7: Forward what a node received: beta's telemetry carries alpha's state on to the ground.
	 */
	Assert(ground.Inputs().beta.alpha.Seq.CurrentState == beta.Inputs().alpha.Seq.CurrentState);
	Assert(ground.Inputs().alpha.Seq.CurrentState != check::alpha::Seq_State::Start);

	/*
	 * Step 8: Run an after machine on what the calcs wrote this cycle: beta's Notice saw Data at 0 ms and Watch left Waiting then.
	 */
	{
		static bus_t first;
		bus_t::Port a = first.Attach(check::alpha::INDEX, check::alpha::LISTENS);
		bus_t::Port b = first.Attach(check::beta::INDEX, check::beta::LISTENS);
		auto sender = control::MakeNode<check::alpha::Node>(a);
		auto watcher = control::MakeNode<check::beta::Node>(b);
		FILE* const shown = stdout;
		stdout = fopen("/dev/null", "w");
		control::Simulate(10 * control::MILLISECOND, [](const control::nano_t) {}, sender, watcher);
		fclose(stdout);
		stdout = shown;
		Assert(watcher.Inputs().Watch.CurrentState == check::beta::Watch_State::Watching);
		AssertEqual(watcher.Inputs().Watch.StateEntryTime, 0);
	}
	Assert(beta.Inputs().Watch.CurrentState == check::beta::Watch_State::Done);

	/*
	 * Step 9: Refuse a frame from a model whose fields differ, by its hash, leaving the copies as they were.
	 */
	check::alpha::State state{};
	check::alpha::Inputs in{};
	state.All.U32 = 999;
	uint8_t frame[check::alpha::Data::SIZE];
	check::alpha::PackData(frame, state, in, 0, 0);
	frame[control::HASH_OFFSET] ^= 0xff;
	operator_port.Send(check::service::Links, frame, sizeof(frame));
	beta.Cycle(control::SECOND);
	AssertEqual(beta.Inputs().Rx.Rejected, 1u);
	AssertEqual(beta.Inputs().alpha.All.U32, 106u);

	/*
	 * Step 10: Leave a frame the model sends to someone else on a shared service, a node's own echo among them, without counting it.
	 */
	frame[control::HASH_OFFSET] ^= 0xff;
	check::alpha::Inputs echo{};
	Assert(check::alpha::Receive(frame, sizeof(frame), echo, 0) == control::rx_e::Ignored);
	AssertEqual(echo.Rx.Rejected, 0u);
	check::ground::Inputs elsewhere{};
	Assert(check::ground::Receive(frame, sizeof(frame), elsewhere, 0) == control::rx_e::Rejected);
}
