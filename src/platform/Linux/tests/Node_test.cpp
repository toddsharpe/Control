#include "Asserts.h"
#include "check/Model.h"
#include "control/Command.h"
#include "control/Node.h"
#include "platform/Linux/Udp.h"
#include "sim/Bus.h"
#include "sim/Sim.h"
#include <cstdio>
#include <cstring>

void NodeTests()
{
	using bus_t = Sim::Bus<Check::NODE_COUNT>;

	/*
	 * Step 1: Take a link or a runner by what it offers, with no base class: a bus port and a socket are links, a node a runner.
	 */
	static_assert(Control::Transport<bus_t::Port>);
	static_assert(Control::Transport<Control::Udp>);
	static_assert(!Control::Transport<Check::Alpha1::State>);
	static_assert(Control::Runner<Control::Node<Check::Alpha1::Node, bus_t::Port>>);
	static_assert(!Control::Runner<bus_t::Port>);
	static_assert(Sim::Gcd<10 * Control::MILLISECOND, 20 * Control::MILLISECOND, 100 * Control::MILLISECOND>() == 10 * Control::MILLISECOND);

	/*
	 * Step 2: Listen on each service carrying a frame for the node: alpha on Links for Back and Commands for its commands, beta on Links, the ground on Telemetry.
	 */
	static_assert(Check::Alpha1::LISTENS.size() == 2 && Check::Alpha1::LISTENS[0] == Check::Service::Links && Check::Alpha1::LISTENS[1] == Check::Service::Commands);
	static_assert(Check::Beta1::LISTENS.size() == 1 && Check::Beta1::LISTENS[0] == Check::Service::Links);
	static_assert(Check::Ground1::LISTENS.size() == 1 && Check::Ground1::LISTENS[0] == Check::Service::Telemetry);
	static_assert(Check::SERVICES[Check::Service::Links].IsMulticast() && !Check::SERVICES[Check::Service::Commands].IsMulticast());
	static_assert(Check::Alpha1::Data::SERVICE == Check::Service::Links && Check::Alpha1::Command::Cmd_Go::SERVICE == Check::Service::Commands);

	/*
	 * Step 3: Run the three nodes on one bus for a second, an operator setting alpha's Go a fifth of the way in.
	 */
	static bus_t bus;
	bus_t::Port alpha_port = bus.Attach(Check::Alpha1::INDEX, Check::Alpha1::LISTENS);
	bus_t::Port beta_port = bus.Attach(Check::Beta1::INDEX, Check::Beta1::LISTENS);
	bus_t::Port ground_port = bus.Attach(Check::Ground1::INDEX, Check::Ground1::LISTENS);
	bus_t::Port operator_port = bus.Attach(Check::NODE_COUNT);

	auto alpha = Control::MakeNode<Check::Alpha1::Node>(alpha_port);
	auto beta = Control::MakeNode<Check::Beta1::Node>(beta_port);
	auto ground = Control::MakeNode<Check::Ground1::Node>(ground_port);

	FILE* const console = stdout;
	stdout = fopen("/dev/null", "w");
	const auto operate = [&](const Control::nano_t now)
	{
		if (now == 200 * Control::MILLISECOND)
			Control::SendCommand<Check::Alpha1::Command::Cmd_Go>(operator_port, true, now);
	};
	Sim::Simulate(Control::SECOND, operate, alpha, beta, ground);
	fclose(stdout);
	stdout = console;

	AssertEqual(alpha.Cycles(), 100u);
	AssertEqual(beta.Cycles(), 50u);
	AssertEqual(ground.Cycles(), 10u);
	AssertEqual(bus.Dropped(), 0u);

	/*
	 * Step 4: Deliver every frame on its schedule: Data on alpha's even cycles, Back every fifth of beta's, telemetry ten a second.
	 */
	AssertEqual(beta.Inputs().Rx.alpha1.Data.Count, 50u);
	AssertEqual(beta.Inputs().Rx.alpha1.Data.Stamp, 980 * Control::MILLISECOND);
	AssertEqual(alpha.Inputs().Rx.beta1.Back.Count, 10u);
	AssertEqual(ground.Inputs().Rx.alpha1.AlphaTelemetry.Count, 10u);
	AssertEqual(ground.Inputs().Rx.beta1.BetaTelemetry.Count, 10u);

	/*
	 * Step 5: Send one definition from each node listing it, each from its own fields: alpha's Health and beta's reach the ground apart.
	 */
	AssertEqual(ground.Inputs().Rx.alpha1.Health.Count, 10u);
	AssertEqual(ground.Inputs().Rx.beta1.Health.Count, 10u);
	Assert(!Control::Same(Check::Alpha1::Health::SPEC.node, Check::Beta1::Health::SPEC.node));
	static_assert(Check::Alpha1::Health::DIVIDER == 10 && Check::Beta1::Health::DIVIDER == 5);
	AssertEqual(beta.Inputs().Rx.Rejected, 0u);
	AssertEqual(alpha.Inputs().Rx.Rejected, 0u);
	AssertEqual(ground.Inputs().Rx.Rejected, 0u);

	/*
	 * Step 6: Copy what the sender held when it packed the frame: alpha's Descend had counted to 7 + 99 on its 99th cycle.
	 */
	AssertEqual(beta.Inputs().alpha1.All.U32, 106u);
	Assert(beta.Inputs().alpha1.All.Mode == Check::Alpha::Mode::Run);
	AssertEqual(beta.Inputs().alpha1.Grid[1][2], 6.0f);
	AssertEqual(alpha.Inputs().beta1.Count, 46u);
	Assert(alpha.Inputs().Cmd.Go);
	AssertEqual(alpha.Inputs().Rx.Commands.Valid, 1u);

	/*
	 * Step 7: Forward what a node received: beta's telemetry carries alpha's state on to the ground.
	 */
	Assert(ground.Inputs().beta1.alpha1.Seq.CurrentState == beta.Inputs().alpha1.Seq.CurrentState);
	Assert(ground.Inputs().alpha1.Seq.CurrentState != Check::Alpha::Seq_State::Start);

	/*
	 * Step 8: Run an after machine on what the calcs wrote this cycle: beta's Notice saw Data at 0 ms and Watch left Waiting then.
	 */
	{
		static bus_t first;
		bus_t::Port a = first.Attach(Check::Alpha1::INDEX, Check::Alpha1::LISTENS);
		bus_t::Port b = first.Attach(Check::Beta1::INDEX, Check::Beta1::LISTENS);
		auto sender = Control::MakeNode<Check::Alpha1::Node>(a);
		auto watcher = Control::MakeNode<Check::Beta1::Node>(b);
		FILE* const shown = stdout;
		stdout = fopen("/dev/null", "w");
		Sim::Simulate(10 * Control::MILLISECOND, [](const Control::nano_t) {}, sender, watcher);
		fclose(stdout);
		stdout = shown;
		Assert(watcher.Inputs().Watch.CurrentState == Check::Beta::Watch_State::Watching);
		AssertEqual(watcher.Inputs().Watch.StateEntryTime, 0);
	}
	Assert(beta.Inputs().Watch.CurrentState == Check::Beta::Watch_State::Done);

	/*
	 * Step 9: Refuse a frame from a model whose fields differ, by its hash, leaving the copies as they were.
	 */
	Check::Alpha1::State state{};
	Check::Alpha1::Inputs in{};
	state.All.U32 = 999;
	uint8_t frame[Check::Alpha1::Data::SIZE];
	Check::Alpha1::PackData(frame, state, in, 0, 0);
	frame[Control::HASH_OFFSET] ^= 0xff;
	operator_port.Send(Check::Service::Links, frame, sizeof(frame));
	beta.Cycle(Control::SECOND);
	AssertEqual(beta.Inputs().Rx.Rejected, 1u);
	AssertEqual(beta.Inputs().alpha1.All.U32, 106u);

	/*
	 * Step 10: Leave a frame the model sends to someone else on a shared service, a node's own echo among them, without counting it.
	 */
	frame[Control::HASH_OFFSET] ^= 0xff;
	Check::Alpha1::Inputs echo{};
	Assert(Check::Alpha1::Receive(frame, sizeof(frame), echo, 0) == Control::rx_e::Ignored);
	AssertEqual(echo.Rx.Rejected, 0u);
	Check::Ground1::Inputs elsewhere{};
	Assert(Check::Ground1::Receive(frame, sizeof(frame), elsewhere, 0) == Control::rx_e::Rejected);
}
