#include "runtime/Platform.h"
#include "platform/linux/Console.h"
#include <csignal>
#include <cstdio>
#include <cstring>
#include <ctime>

namespace
{
	volatile sig_atomic_t stopping = 0;

	/**
	 * Whether the console keeps a copy of what it writes, for a node's console frames.
	 */
	bool keeping = false;

	/**
	 * The copy not yet taken, past which what is written is dropped from it.
	 */
	char kept[4096];

	/**
	 * The bytes of the copy not yet taken.
	 */
	size_t held = 0;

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
	if (!keeping)
		return;

	const size_t room = sizeof(kept) - held;
	const size_t taken = length < room ? length : room;
	memcpy(&kept[held], text, taken);
	held += taken;
}

size_t Control::Platform::ReadConsole(char* const text, const size_t capacity)
{
	const size_t taken = held < capacity ? held : capacity;
	memcpy(text, kept, taken);
	memmove(kept, &kept[taken], held - taken);
	held -= taken;
	return taken;
}

void Control::Platform::KeepConsole(const bool keep)
{
	keeping = keep;
	held = 0;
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
