#include "runtime/Node.h"
#include "runtime/Run.h"
#include "runtime/Split.h"
#include "runtime/Task.h"
#include "runtime/Time.h"
#include "platform/linux/Console.h"
#include "platform/linux/Shared.h"
#include "platform/linux/TripleBuffer.h"
#include "platform/linux/Udp.h"
#include <cstdio>
#include <cstdlib>
#include <thread>
#include <vector>

/*
 * The program a node's exe is, which its build names with -D CONTROL_PROGRAM: ctrlgen's <namespace>/<node>/Program.h, giving namespace Program its node_t, links_t and tasks_t.
 */
#ifndef CONTROL_PROGRAM
#error "name the node's program with -D CONTROL_PROGRAM=\"<namespace>/<node>/Program.h\""
#endif
#include CONTROL_PROGRAM

int main(int argc, char** argv)
{
	using node_t = Program::node_t;
	using links_t = Program::links_t<Control::Linux::TripleBuffer>;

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
	 * Step 2: Open the node's services, a socket per one it sends on and per one it listens on, the multicast ones joined, each shared-memory one mapped, which another process on this host writes or reads.
	 */
	Control::Udp udp(node_t::SERVICES, node_t::SENDS, node_t::LISTENS);
	Control::Linux::Shared shared(node_t::SERVICES, node_t::LISTENS);
	if (!udp.Open() || !shared.Open())
		return 1;
	Control::Split link(node_t::SERVICES, udp, shared);

	setvbuf(stdout, nullptr, _IOLBF, 0);
	if constexpr (node_t::CONSOLE)
		Control::Platform::KeepConsole(true);
	links_t links;
	auto node = Control::MakeNode<node_t>(link, links);
	fprintf(stderr, "%s: %g Hz, listening on", node_t::NAME, node_t::RATE);
	for (const size_t index : node_t::LISTENS)
	{
		const Control::service_t& service = node_t::SERVICES[index];
		if (service.shared)
			fprintf(stderr, " %s (shared memory)", service.name);
		else
			fprintf(stderr, " %s (%u.%u.%u.%u:%u)", service.name, service.address[0], service.address[1], service.address[2], service.address[3], service.port);
	}
	fprintf(stderr, "\n");

	/*
	 * Step 3: Run the node on the platform's clock. A node with tasks first starts each on a thread of its own, where an STM32H7 would give it a timer's interrupt, each at its own period from the node's start, sharing with the node only through their links, and waits for them once the node stops.
	 */
	Control::Platform::Init();
	const Control::nano_t start = Control::Platform::GetTime();
	uint64_t cycles;
	if constexpr (node_t::HAS_TASKS)
	{
		std::vector<std::thread> threads;
		Program::tasks_t::Each([&]<class T_task>()
		{
			fprintf(stderr, "%s: %g Hz beside %s\n", T_task::NAME, T_task::RATE, node_t::NAME);
			threads.emplace_back([&links, start, duration]
			{
				Control::Task<T_task, links_t> task(links);
				const uint64_t ran = Control::Pace(task, start, duration);
				fprintf(stderr, "%s: %llu cycles\n", T_task::NAME, static_cast<unsigned long long>(ran));
			});
		});
		cycles = Control::Pace(node, start, duration);
		for (std::thread& thread : threads)
			thread.join();
	}
	else
		cycles = Control::Pace(node, start, duration);
	fprintf(stderr, "%s: %llu cycles\n", node_t::NAME, static_cast<unsigned long long>(cycles));
	return 0;
}
