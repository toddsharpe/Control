#include "Asserts.h"
#include "check/Model.h"
#include "control/Wire.h"
#include <cstring>

void WireTests()
{
	using check::alpha::Mode;

	/*
	 * Step 1: Count each type as the generator does: an enum four bytes, a bool one, an array its elements.
	 */
	static_assert(control::WIRE_SIZE<bool> == 1);
	static_assert(control::WIRE_SIZE<uint8_t> == 1);
	static_assert(control::WIRE_SIZE<int16_t> == 2);
	static_assert(control::WIRE_SIZE<float> == 4);
	static_assert(control::WIRE_SIZE<double> == 8);
	static_assert(control::WIRE_SIZE<Mode> == 4);
	static_assert(control::WIRE_SIZE<float[2][3]> == 24);
	static_assert(control::WIRE_SIZE<Mode[2]> == 8);

	/*
	 * Step 2: Write an enum as its u32 ordinal and a bool as one byte, and read both back.
	 */
	{
		uint8_t bytes[8] = {};
		AssertEqual(control::Put(bytes, Mode::Halt), 4u);
		AssertEqual(bytes[0], 2);
		AssertEqual(bytes[1] | bytes[2] | bytes[3], 0);
		AssertEqual(control::Put(&bytes[4], true), 1u);
		AssertEqual(bytes[4], 1);

		Mode mode = Mode::Idle;
		bool flag = false;
		control::Get(bytes, mode);
		control::Get(&bytes[4], flag);
		Assert(mode == Mode::Halt);
		Assert(flag);
	}

	/*
	 * Step 3: Write a rectangular array row by row, little-endian, and read it back whole.
	 */
	{
		const float grid[2][3] = { { 1, 2, 3 }, { 4, 5, 6 } };
		uint8_t bytes[24] = {};
		AssertEqual(control::Put(bytes, grid), 24u);

		float fourth;
		memcpy(&fourth, &bytes[12], sizeof(fourth));
		AssertEqual(fourth, 4.0f);

		float back[2][3] = {};
		AssertEqual(control::Get(bytes, back), 24u);
		Assert(control::Same(back, grid));
	}

	/*
	 * Step 4: Write the widest integers at their extremes.
	 */
	{
		uint8_t bytes[16] = {};
		control::Put(bytes, INT64_MIN);
		control::Put(&bytes[8], UINT64_MAX);
		int64_t low = 0;
		uint64_t high = 0;
		control::Get(bytes, low);
		control::Get(&bytes[8], high);
		AssertEqual(low, INT64_MIN);
		AssertEqual(high, UINT64_MAX);
		AssertEqual(bytes[7], 0x80);
	}
}
