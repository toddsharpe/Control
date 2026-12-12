#include "sim/Fly.h"
#include "runtime/Command.h"
#include "runtime/Enum.h"
#include "runtime/Node.h"
#include "runtime/Task.h"
#include "demo/Model.h"
#include "demo/pad1/Fields.h"
#include "demo/fc1/fc_ctrl/Task.h"
#include "demo/fc1/Links.h"
#include "platform/linux/TripleBuffer.h"
#include "sim/Bus.h"
#include "sim/Field.h"
#include "sim/Sim.h"
#include <cstdio>

namespace
{
	using bus_t = Sim::Bus<demo::NODE_COUNT>;

	/**
	 * How often the run prints a line through the boost, in the pad's cycles.
	 */
	constexpr uint32_t BOOST_LINES = 5;

	/**
	 * What the last line showed, and how many lines and pad cycles there have been.
	 */
	struct shown_t
	{
		uint32_t lines;
		uint32_t cycles;
		demo::pad::launch_State pad;
		demo::fc::flight_State fc;
		demo::motor::drive_State motor1;
		demo::motor::drive_State motor2;
		demo::pyro::seq_State pyro;
	};

	/**
	 * Prints every field of a record by name, as its generated field table describes it.
	 *
	 * @param title The line above the fields.
	 * @param fields The record's field table.
	 * @param record The record.
	 */
	template <size_t N>
	void dump(const char* const title, const std::array<Control::field_t, N>& fields, const void* const record)
	{
		printf("%s\n", title);
		char text[256];
		for (const Control::field_t& field : fields)
		{
			Control::Format(field, record, text, sizeof(text));
			printf("  %-30s %s\n", field.name, text);
		}
	}
}

void demo::Fly(const Control::nano_t duration)
{
	/*
	 * Step 1: Put each node on the bus, subscribed to the services it listens on, fc1 also on the triple buffers it shares with its task, and the operator on a port past them that only sends.
	 */
	static bus_t bus;
	bus_t::Port fc1_port = bus.Attach(fc1::INDEX, fc1::LISTENS);
	bus_t::Port fc_gnc1_port = bus.Attach(fc_gnc1::INDEX, fc_gnc1::LISTENS);
	bus_t::Port pad1_port = bus.Attach(pad1::INDEX, pad1::LISTENS);
	bus_t::Port motor1_port = bus.Attach(motor1::INDEX, motor1::LISTENS);
	bus_t::Port motor2_port = bus.Attach(motor2::INDEX, motor2::LISTENS);
	bus_t::Port pyro1_port = bus.Attach(pyro1::INDEX, pyro1::LISTENS);
	bus_t::Port operator_port = bus.Attach(NODE_COUNT);

	fc1::Links<Control::Linux::TripleBuffer> fc1_links;
	auto fc1 = Control::MakeNode<fc1::Node>(fc1_port, fc1_links);
	auto fc_gnc1 = Control::MakeNode<fc_gnc1::Node>(fc_gnc1_port);
	auto pad1 = Control::MakeNode<pad1::Node>(pad1_port);
	auto motor1 = Control::MakeNode<motor1::Node>(motor1_port);
	auto motor2 = Control::MakeNode<motor2::Node>(motor2_port);
	auto pyro1 = Control::MakeNode<pyro1::Node>(pyro1_port);

	/*
	 * Step 2: Run fc1's control loop beside it on the same simulated clock, a runner of its own as an STM32H7's timer interrupt would run it, after fc1 on a cycle they share.
	 */
	auto fc1_ctrl = Control::MakeTask<fc1::fc_ctrl::Task>(fc1_links);

	/*
	 * Step 3: Have the operator arm the pyro board half a second in and the pad at one second, then hold launch at two.
	 *
	 * The operator lets go two seconds into that count, which aborts it; the pad returns to Idle and arms again on the arm still held, and launch held again at six counts down to ignition at eleven.
	 *
	 * Letting go once the rocket flies brings the pad back to Idle, where it stays, the rocket in flight being no longer ready for launch.
	 */
	const auto operate = [&](const Control::nano_t now)
	{
		if (now == 500 * Control::MILLISECOND)
			Control::SendCommand<pyro1::Command::cmd_arm>(operator_port, true, now);
		if (now == Control::SECOND)
			Control::SendCommand<pad1::Command::cmd_arm>(operator_port, true, now);
		if (now == 2 * Control::SECOND)
			Control::SendCommand<pad1::Command::cmd_launch>(operator_port, true, now);
		if (now == 4 * Control::SECOND)
			Control::SendCommand<pad1::Command::cmd_launch>(operator_port, false, now);
		if (now == 6 * Control::SECOND)
			Control::SendCommand<pad1::Command::cmd_launch>(operator_port, true, now);
		if (now == 13 * Control::SECOND)
			Control::SendCommand<pad1::Command::cmd_launch>(operator_port, false, now);
	};

	/*
	 * Step 4: Fly, printing a line on the pad's cycle whenever the countdown or any node's state moves, and every half second through the boost, from each node's own fields, which the run sees all of.
	 */
	shown_t shown = {};
	const auto show = [&](const Control::nano_t now)
	{
		if (now == 0 || now % pad1::Node::PERIOD != 0)
			return;
		shown.cycles++;

		const pad::launch_State pad = pad1.Inputs().launch.current_state;
		const fc::flight_State flight = fc1.Inputs().flight.current_state;
		const motor::drive_State drive1 = motor1.Inputs().drive.current_state;
		const motor::drive_State drive2 = motor2.Inputs().drive.current_state;
		const pyro::seq_State seq = pyro1.Inputs().seq.current_state;
		const bool changed = shown.lines == 0 || pad != shown.pad || flight != shown.fc || drive1 != shown.motor1 || drive2 != shown.motor2 || seq != shown.pyro;
		const bool boosting = flight == fc::flight_State::Boost && shown.cycles % BOOST_LINES == 0;
		if (!changed && !boosting)
			return;

		const auto& nav = fc_gnc1.State().nav;
		printf("%6.1f s  pad %-9s fc %-8s m1 %-6s m2 %-6s pyro %-6s  alt %6.1f m  pitch %5.2f/%4.1f  yaw %5.2f  gimbal %5.2f %5.2f\n",
			static_cast<double>(now) / Control::SECOND,
			Control::to_str(pad),
			Control::to_str(flight),
			Control::to_str(drive1),
			Control::to_str(drive2),
			Control::to_str(seq),
			static_cast<double>(fc_gnc1.Inputs().nav.altitude),
			static_cast<double>(nav.angle.pitch),
			static_cast<double>(fc_gnc1.State().gnc.target.pitch),
			static_cast<double>(nav.angle.yaw),
			static_cast<double>(motor1.Inputs().axis.position),
			static_cast<double>(motor2.Inputs().axis.position));

		shown.pad = pad;
		shown.fc = flight;
		shown.motor1 = drive1;
		shown.motor2 = drive2;
		shown.pyro = seq;
		shown.lines++;
	};
	Sim::Simulate(duration, [&](const Control::nano_t now) { operate(now); show(now); }, fc1, fc1_ctrl, fc_gnc1, pad1, motor1, motor2, pyro1);

	/*
	 * Step 5: Print what the pad ended up holding, by its generated field table.
	 */
	printf("\n");
	dump("pad1's inputs at the end, by the generated field table:", pad1::INPUT_FIELDS, &pad1.Inputs());
	printf("\nframes dropped: %zu\n", bus.Dropped());
}
