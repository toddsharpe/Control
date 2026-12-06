#include "control/Platform.h"
#include <csignal>
#include <cstdio>
#include <ctime>

namespace
{
	volatile sig_atomic_t stopping = 0;

	void on_signal(const int)
	{
		stopping = 1;
	}
}

void Control::Platform::Init()
{
	struct sigaction action = {};
	action.sa_handler = on_signal;
	sigaction(SIGINT, &action, nullptr);
	sigaction(SIGTERM, &action, nullptr);
}

void Control::Platform::Write(const char* const text, const size_t length)
{
	fwrite(text, 1, length, stdout);
}

Control::nano_t Control::Platform::GetTime()
{
	timespec spec;
	clock_gettime(CLOCK_MONOTONIC, &spec);
	return static_cast<nano_t>(spec.tv_sec) * SECOND + spec.tv_nsec;
}

void Control::Platform::SleepUntil(const nano_t desired)
{
	timespec wake;
	wake.tv_sec = desired / SECOND;
	wake.tv_nsec = desired % SECOND;
	clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &wake, nullptr);
}

bool Control::Platform::Stopping()
{
	return stopping != 0;
}
