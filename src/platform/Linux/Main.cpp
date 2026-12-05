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
	 * The port node 0 listens on; node i listens on this plus i, on 127.0.0.1 only.
	 */
	constexpr uint16_t BASE_PORT = 47200;

	/**
	 * Runs one node over UDP on this host until Ctrl-C or the duration passes.
	 *
	 * @tparam T_node The node's generated Node.
	 * @param duration How long to run, 0 for until Ctrl-C.
	 *
	 * @return The exit code.
	 */
	template <class T_node>
	int run(const control::nano_t duration)
	{
		control::Udp udp(T_node::INDEX, BASE_PORT);
		if (!udp.Open())
			return 1;

		setvbuf(stdout, nullptr, _IOLBF, 0);
		auto node = control::MakeNode<T_node>(udp);
		fprintf(stderr, "%s: 127.0.0.1:%zu at %u Hz\n", T_node::NAME, BASE_PORT + T_node::INDEX, T_node::RATE);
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
		fprintf(stderr, "       %s <node> [seconds]    one node over UDP on 127.0.0.1, until Ctrl-C with no length\n", self);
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
