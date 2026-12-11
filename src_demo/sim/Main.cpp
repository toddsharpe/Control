#include "runtime/Time.h"
#include <cstdio>
#include <cstdlib>

/*
 * The simulation a build names with -D CONTROL_PROGRAM, a header giving namespace Program its SIM_DURATION and Simulate; each node's own exe uses platform/linux/Main.cpp instead.
 */
#ifndef CONTROL_PROGRAM
#error "name the program's header with -D CONTROL_PROGRAM=\"<header>\""
#endif
#include CONTROL_PROGRAM

int main(int argc, char** argv)
{
	if (argc > 2)
	{
		fprintf(stderr, "usage: %s [seconds]    every node in one process, on simulated time\n", argv[0]);
		return 2;
	}

	Program::Simulate(argc == 2 ? atoi(argv[1]) * Control::SECOND : Program::SIM_DURATION);
	return 0;
}
