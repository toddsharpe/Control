#pragma once

#include <cstdint>

namespace Control
{
	/**
	 * A time or a duration, in nanoseconds.
	 */
	using nano_t = int64_t;

	/**
	 * A second, in nanoseconds.
	 */
	inline constexpr nano_t SECOND = 1'000'000'000;
}
