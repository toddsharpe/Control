#include "control/Node.h"
#include "control/Run.h"
#include "control/Time.h"
#include "platform/Linux/Console.h"
#include "platform/Linux/Udp.h"
#include <cstdio>
#include <cstdlib>

/*
 * The program a node's exe is, which its build names with -D CONTROL_PROGRAM: ctrlgen's <namespace>/<node>/Program.h, giving namespace Program its node_t.
 */
#ifndef CONTROL_PROGRAM
#error "name the node's program with -D CONTROL_PROGRAM=\"<namespace>/<node>/Program.h\""
#endif
#include CONTROL_PROGRAM

int main(int argc, char** argv)
{
	using node_t = Program::node_t;

	/*
	 * Step 1: Run for the seconds given, or until Ctrl-C with none.
	 */
	if (argc > 2)
	{
		fprintf(stderr, "usage: %s [seconds]    %s over UDP on the model's services, until Ctrl-C with no length\n", argv[0], node_t::NAME);
		return 2;
	}
	const Control::nano_t duration = argc == 2 ? atoi(argv[1]) * Control::SECOND : 0;

	/*
	 * Step 2: Open the node's services, the ones it listens on joined, and run it on the platform's clock.
	 */
	Control::Udp udp(node_t::SERVICES, node_t::LISTENS);
	if (!udp.Open())
		return 1;

	setvbuf(stdout, nullptr, _IOLBF, 0);
	if constexpr (node_t::CONSOLE)
		Control::Platform::KeepConsole(true);
	auto node = Control::MakeNode<node_t>(udp);
	fprintf(stderr, "%s: %u Hz, listening on", node_t::NAME, node_t::RATE);
	for (const size_t index : node_t::LISTENS)
	{
		const Control::service_t& service = node_t::SERVICES[index];
		fprintf(stderr, " %s (%u.%u.%u.%u:%u)", service.name, service.address[0], service.address[1], service.address[2], service.address[3], service.port);
	}
	fprintf(stderr, "\n");
	const uint64_t cycles = Control::Run(node, duration);
	fprintf(stderr, "%s: %llu cycles\n", node_t::NAME, static_cast<unsigned long long>(cycles));
	return 0;
}
