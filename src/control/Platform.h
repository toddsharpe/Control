#pragma once

#include "control/Time.h"
#include <cstddef>

/**
 * What each platform gives the code above it: a console, a clock and waits; src/platform/<Platform> defines these.
 */
namespace Control::Platform
{
	/**
	 * Readies the platform before a node runs.
	 */
	void Init();

	/**
	 * Writes text to the platform's console, where a machine's trace lands.
	 *
	 * @param text The text.
	 * @param length The text's length in bytes.
	 */
	void Write(const char* const text, const size_t length);

	/**
	 * Takes what the console was written since the last take, up to a length, which a node's console frames carry to the ground; nothing where the console is a terminal of its own, as Linux's is until a node's exe keeps a copy.
	 *
	 * @param[out] text Where the text goes.
	 * @param capacity The most bytes to take.
	 *
	 * @return The bytes taken.
	 */
	size_t ReadConsole(char* const text, const size_t capacity);

	/**
	 * Reads the platform's clock, which every node on one host shares.
	 *
	 * @return The time.
	 */
	nano_t GetTime();

	/**
	 * Waits until a time, returning at once when it has passed.
	 *
	 * @param desired The time to wait for.
	 */
	void SleepUntil(const nano_t desired);

	/**
	 * Checks whether the platform has asked the run to stop, as Ctrl-C does on Linux.
	 *
	 * @return true once a stop was asked for.
	 */
	bool Stopping();
}
