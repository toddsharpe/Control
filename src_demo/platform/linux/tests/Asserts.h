#pragma once

#include <cstdio>

namespace Tests
{
	/**
	 * The checks made so far.
	 */
	inline int checks = 0;

	/**
	 * The checks that failed so far.
	 */
	inline int failures = 0;
}

/**
 * Checks a condition holds, printing where it did not.
 */
#define Assert(condition) \
	do \
	{ \
		Tests::checks++; \
		if (!(condition)) \
		{ \
			Tests::failures++; \
			printf("%s:%d: Assert(%s) failed\n", __FILE__, __LINE__, #condition); \
		} \
	} while (0)

/**
 * Checks a value equals what was expected, printing where it did not.
 */
#define AssertEqual(actual, expected) \
	do \
	{ \
		Tests::checks++; \
		const auto actual_ = (actual); \
		const auto expected_ = (expected); \
		if (!(actual_ == expected_)) \
		{ \
			Tests::failures++; \
			printf("%s:%d: AssertEqual(%s, %s) failed\n", __FILE__, __LINE__, #actual, #expected); \
		} \
	} while (0)
