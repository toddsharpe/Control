#include "demo/Fly.h"
#include "control/Command.h"
#include "control/Field.h"
#include "control/Node.h"
#include "demo/Model.h"
#include "sim/Bus.h"
#include "sim/Sim.h"
#include <cstdio>

namespace
{
	using bus_t = Sim::Bus<Demo::NODE_COUNT>;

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

void Demo::Fly(const Control::nano_t duration)
{
	/*
	 * Step 1: Put each node on the bus, subscribed to the services it listens on, and the operator on a port past them that only sends.
	 */
	static bus_t bus;
	bus_t::Port fc1_port = bus.Attach(Fc1::INDEX, Fc1::LISTENS);
	bus_t::Port ground1_port = bus.Attach(Ground1::INDEX, Ground1::LISTENS);
	bus_t::Port motor1_port = bus.Attach(Motor1::INDEX, Motor1::LISTENS);
	bus_t::Port motor2_port = bus.Attach(Motor2::INDEX, Motor2::LISTENS);
	bus_t::Port pyro1_port = bus.Attach(Pyro1::INDEX, Pyro1::LISTENS);
	bus_t::Port operator_port = bus.Attach(NODE_COUNT);

	auto fc1 = Control::MakeNode<Fc1::Node>(fc1_port);
	auto ground1 = Control::MakeNode<Ground1::Node>(ground1_port);
	auto motor1 = Control::MakeNode<Motor1::Node>(motor1_port);
	auto motor2 = Control::MakeNode<Motor2::Node>(motor2_port);
	auto pyro1 = Control::MakeNode<Pyro1::Node>(pyro1_port);

	/*
	 * Step 2: Fly, the operator arming the pyro board half a second in, the flight computer at one second, and launching at two.
	 */
	const auto operate = [&](const Control::nano_t now)
	{
		if (now == 500 * Control::MILLISECOND)
			Control::SendCommand<Pyro1::Command::Cmd_Arm>(operator_port, true, now);
		if (now == Control::SECOND)
			Control::SendCommand<Fc1::Command::Cmd_Arm>(operator_port, true, now);
		if (now == 2 * Control::SECOND)
			Control::SendCommand<Fc1::Command::Cmd_Launch>(operator_port, true, now);
	};
	Sim::Simulate(duration, operate, fc1, ground1, motor1, motor2, pyro1);

	/*
	 * Step 3: Print what the ground ended up holding, by its generated field table.
	 */
	printf("\n");
	dump("ground1's inputs at the end, by the generated field table:", Ground1::INPUT_FIELDS, &ground1.Inputs());
	printf("\nframes dropped: %zu\n", bus.Dropped());
}
