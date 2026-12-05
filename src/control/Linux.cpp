#include "control/Linux.h"
#include <csignal>
#include <ctime>

namespace
{
	volatile sig_atomic_t stopping = 0;

	void on_signal(const int)
	{
		stopping = 1;
	}

	timespec to_timespec(const control::nano_t time)
	{
		timespec spec;
		spec.tv_sec = time / control::SECOND;
		spec.tv_nsec = time % control::SECOND;
		return spec;
	}
}

control::nano_t control::posix::Now()
{
	timespec spec;
	clock_gettime(CLOCK_MONOTONIC, &spec);
	return static_cast<nano_t>(spec.tv_sec) * SECOND + spec.tv_nsec;
}

uint64_t control::posix::Run(Runner& runner, const nano_t duration)
{
	struct sigaction action = {};
	action.sa_handler = on_signal;
	sigaction(SIGINT, &action, nullptr);
	sigaction(SIGTERM, &action, nullptr);

	const nano_t start = Now();
	const nano_t period = runner.Period();
	uint64_t cycles = 0;
	while (!stopping)
	{
		const nano_t deadline = start + static_cast<nano_t>(cycles) * period;
		if (duration > 0 && deadline - start >= duration)
			break;

		const timespec wake = to_timespec(deadline);
		clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &wake, nullptr);
		runner.Cycle(deadline);
		cycles++;
	}

	return cycles;
}
