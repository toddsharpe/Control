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
}

control::nano_t control::posix::Now()
{
	timespec spec;
	clock_gettime(CLOCK_MONOTONIC, &spec);
	return static_cast<nano_t>(spec.tv_sec) * SECOND + spec.tv_nsec;
}

void control::posix::CatchStop()
{
	struct sigaction action = {};
	action.sa_handler = on_signal;
	sigaction(SIGINT, &action, nullptr);
	sigaction(SIGTERM, &action, nullptr);
}

bool control::posix::Stopping()
{
	return stopping != 0;
}

void control::posix::SleepUntil(const nano_t deadline)
{
	timespec wake;
	wake.tv_sec = deadline / SECOND;
	wake.tv_nsec = deadline % SECOND;
	clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &wake, nullptr);
}
