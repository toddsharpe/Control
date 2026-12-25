#include "ctrl_rt/Platform.h"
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

void Platform::Init()
{
	setvbuf(stdout, nullptr, _IOLBF, 0);

	struct sigaction action = {};
	action.sa_handler = on_signal;
	sigaction(SIGINT, &action, nullptr);
	sigaction(SIGTERM, &action, nullptr);
}

Control::nano_t Platform::GetTime()
{
	timespec spec;
	clock_gettime(CLOCK_MONOTONIC, &spec);
	return static_cast<Control::nano_t>(spec.tv_sec) * Control::SECOND + spec.tv_nsec;
}

void Platform::SleepUntil(const Control::nano_t desired)
{
	timespec wake;
	wake.tv_sec = desired / Control::SECOND;
	wake.tv_nsec = desired % Control::SECOND;
	clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &wake, nullptr);
}

void Platform::SpinUntil(const Control::nano_t desired)
{
	while (GetTime() < desired && !Stopping())
	{
#if defined(__x86_64__) || defined(__i386__)
		__builtin_ia32_pause();
#elif defined(__aarch64__) || defined(__arm__)
		asm volatile("yield");
#endif
	}
}

bool Platform::Stopping()
{
	return stopping != 0;
}
