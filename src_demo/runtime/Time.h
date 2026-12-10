#pragma once

#include <cstdint>

namespace Control
{
	/**
	 * A time or a duration, in nanoseconds.
	 */
	using nano_t = int64_t;

	/**
	 * A microsecond, in nanoseconds.
	 */
	inline constexpr nano_t MICROSECOND = 1'000;

	/**
	 * A millisecond, in nanoseconds.
	 */
	inline constexpr nano_t MILLISECOND = 1'000'000;

	/**
	 * A second, in nanoseconds.
	 */
	inline constexpr nano_t SECOND = 1'000'000'000;
}
