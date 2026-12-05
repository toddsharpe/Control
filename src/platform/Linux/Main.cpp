#include "control/Node.h"
#include "control/Run.h"
#include "control/Time.h"
#include "platform/Linux/Udp.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>

/*
 * The program a build names with -D CONTROL_PROGRAM, a header giving namespace program its nodes_t, SIM_DURATION and Simulate.
 */
#ifndef CONTROL_PROGRAM
#error "name the program's header with -D CONTROL_PROGRAM=\"<header>\""
#endif
#include CONTROL_PROGRAM

namespace
{
	/**
	 * Runs one node over UDP on the model's services until Ctrl-C or the duration passes.
	 *
	 * @tparam T_node The node's generated Node.
	 * @param duration How long to run, 0 for until Ctrl-C.
	 *
	 * @return The exit code.
	 */
	template <class T_node>
	int run(const control::nano_t duration)
	{
		control::Udp udp(T_node::SERVICES, T_node::LISTENS);
		if (!udp.Open())
			return 1;

		setvbuf(stdout, nullptr, _IOLBF, 0);
		auto node = control::MakeNode<T_node>(udp);
		fprintf(stderr, "%s: %u Hz, listening on", T_node::NAME, T_node::RATE);
		for (const size_t index : T_node::LISTENS)
		{
			const control::service_t& service = T_node::SERVICES[index];
			fprintf(stderr, " %s (%u.%u.%u.%u:%u)", service.name, service.address[0], service.address[1], service.address[2], service.address[3], service.port);
		}
		fprintf(stderr, "\n");
		const uint64_t cycles = control::Run(node, duration);
		fprintf(stderr, "%s: %llu cycles\n", T_node::NAME, static_cast<unsigned long long>(cycles));
		return 0;
	}

	/**
	 * Says how to run the program, naming the nodes it can be.
	 *
	 * @param self The program's path.
	 *
	 * @return The exit code.
	 */
	int usage(const char* const self)
	{
		fprintf(stderr, "usage: %s sim [seconds]       every node in one process, on simulated time\n", self);
		fprintf(stderr, "       %s <node> [seconds]    one node over UDP on the model's services, until Ctrl-C with no length\n", self);
		fprintf(stderr, "nodes:");
		for (const char* const name : program::nodes_t::NAMES)
			fprintf(stderr, " %s", name);
		fprintf(stderr, "\n");
		return 2;
	}
}

int main(int argc, char** argv)
{
	if (argc < 2)
		return usage(argv[0]);

	const bool timed = argc >= 3;
	const control::nano_t duration = timed ? atoi(argv[2]) * control::SECOND : 0;
	if (strcmp(argv[1], "sim") == 0)
	{
		program::Simulate(timed ? duration : program::SIM_DURATION);
		return 0;
	}

	int code = 2;
	if (!program::nodes_t::With(argv[1], [&]<class T_node>() { code = run<T_node>(duration); }))
		return usage(argv[0]);
	return code;
}
