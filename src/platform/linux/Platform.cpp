#include "runtime/Platform.h"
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

void Control::Platform::Init()
{
	struct sigaction action = {};
	action.sa_handler = on_signal;
	sigaction(SIGINT, &action, nullptr);
	sigaction(SIGTERM, &action, nullptr);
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

void Control::Platform::SpinUntil(const nano_t desired)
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

bool Control::Platform::Stopping()
{
	return stopping != 0;
}

void Control::Platform::PreCycle()
{
}

void Control::Platform::PostCycle()
{
}
