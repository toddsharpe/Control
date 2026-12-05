#include "control/Bus.h"
#include "control/Command.h"
#include "control/Field.h"
#include "control/Linux.h"
#include "control/Node.h"
#include "control/Sim.h"
#include "control/Udp.h"
#include "demo/Model.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>

namespace
{
	/**
	 * The port node 0 listens on in a UDP run; node i listens on this plus i, on 127.0.0.1 only.
	 */
	constexpr uint16_t BASE_PORT = 47200;

	/**
	 * How long a simulated flight runs when the command line names no length, in seconds.
	 */
	constexpr int SIM_SECONDS = 60;

	using bus_t = control::Bus<demo::NODE_COUNT>;

	/**
	 * Prints every field of a record by name, as its generated field table describes it.
	 *
	 * @param title The line above the fields.
	 * @param fields The record's field table.
	 * @param record The record.
	 */
	template <size_t N>
	void dump(const char* const title, const std::array<control::field_t, N>& fields, const void* const record)
	{
		printf("%s\n", title);
		char text[256];
		for (const control::field_t& field : fields)
		{
			control::Format(field, record, text, sizeof(text));
			printf("  %-30s %s\n", field.name, text);
		}
	}

	/**
	 * Flies the model in one process: a bus carries every frame, and an operator sets the delay and arms both boards.
	 *
	 * @param seconds How long to fly.
	 *
	 * @return The exit code.
	 */
	int simulate(const int seconds)
	{
		static bus_t bus;
		bus_t::Port fc_port = bus.Attach(demo::fc::INDEX);
		bus_t::Port ground_port = bus.Attach(demo::ground::INDEX);
		bus_t::Port pyro_port = bus.Attach(demo::pyro::INDEX);
		bus_t::Port operator_port = bus.Attach(demo::NODE_COUNT);

		auto fc = control::MakeNode<demo::fc::Node>(fc_port);
		auto ground = control::MakeNode<demo::ground::Node>(ground_port);
		auto pyro = control::MakeNode<demo::pyro::Node>(pyro_port);

		const auto operate = [&](const control::nano_t now)
		{
			if (now == 500 * control::MILLISECOND)
				control::SendCommand<demo::fc::command::Cmd_Delay>(operator_port, 1.5f, now);
			if (now == control::SECOND)
			{
				control::SendCommand<demo::pyro::command::Cmd_Arm>(operator_port, true, now);
				control::SendCommand<demo::fc::command::Cmd_Arm>(operator_port, true, now);
			}
		};
		control::Simulate(seconds * control::SECOND, operate, fc, ground, pyro);

		printf("\n");
		dump("ground's inputs at the end, by the generated field table:", demo::ground::INPUT_FIELDS, &ground.Inputs());
		printf("\nframes dropped: %zu\n", bus.Dropped());
		return 0;
	}

	/**
	 * Runs one node over UDP on this host until Ctrl-C or the duration passes.
	 *
	 * @param seconds How long to run, 0 for until Ctrl-C.
	 *
	 * @return The exit code.
	 */
	template <class T_node>
	int fly(const int seconds)
	{
		control::Udp udp(T_node::INDEX, BASE_PORT);
		if (!udp.Open())
			return 1;

		setvbuf(stdout, nullptr, _IOLBF, 0);
		auto node = control::MakeNode<T_node>(udp);
		fprintf(stderr, "%s: 127.0.0.1:%zu at %u Hz\n", T_node::NAME, BASE_PORT + T_node::INDEX, T_node::RATE);
		const uint64_t cycles = control::posix::Run(node, seconds * control::SECOND);
		fprintf(stderr, "%s: %llu cycles\n", T_node::NAME, static_cast<unsigned long long>(cycles));
		return 0;
	}

	int usage()
	{
		fprintf(stderr, "usage: demo sim [seconds]\n");
		fprintf(stderr, "       demo udp <fc|pyro|ground> [seconds]\n");
		return 2;
	}
}

int main(int argc, char** argv)
{
	if (argc >= 2 && strcmp(argv[1], "sim") == 0)
		return simulate(argc >= 3 ? atoi(argv[2]) : SIM_SECONDS);

	if (argc >= 3 && strcmp(argv[1], "udp") == 0)
	{
		const int seconds = argc >= 4 ? atoi(argv[3]) : 0;
		if (strcmp(argv[2], "fc") == 0)
			return fly<demo::fc::Node>(seconds);
		if (strcmp(argv[2], "pyro") == 0)
			return fly<demo::pyro::Node>(seconds);
		if (strcmp(argv[2], "ground") == 0)
			return fly<demo::ground::Node>(seconds);
	}

	return usage();
}
