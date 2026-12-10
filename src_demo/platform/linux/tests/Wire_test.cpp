#include "Asserts.h"
#include "check/Model.h"
#include "runtime/Wire.h"
#include <cstring>

void WireTests()
{
	using Check::alpha::Mode;

	/*
	 * Step 1: Count each type as the generator does: an enum four bytes, a bool one, an array its elements, a struct its members without padding.
	 */
	static_assert(Control::WIRE_SIZE<bool> == 1);
	static_assert(Control::WIRE_SIZE<uint8_t> == 1);
	static_assert(Control::WIRE_SIZE<int16_t> == 2);
	static_assert(Control::WIRE_SIZE<float> == 4);
	static_assert(Control::WIRE_SIZE<double> == 8);
	static_assert(Control::WIRE_SIZE<Mode> == 4);
	static_assert(Control::WIRE_SIZE<float[2][3]> == 24);
	static_assert(Control::WIRE_SIZE<Mode[2]> == 8);
	static_assert(Control::WIRE_SIZE<Check::Meters> == 4);
	static_assert(Control::WIRE_SIZE<Check::Pair> == 5 && sizeof(Check::Pair) == 8);
	static_assert(Control::WIRE_SIZE<Check::Pose> == 4 + 8 + 4 + 5);
	static_assert(Control::WIRE_SIZE<Check::Pair[2]> == 10);

	/*
	 * Step 2: Write an enum as its u32 ordinal and a bool as one byte, and read both back.
	 */
	{
		uint8_t bytes[8] = {};
		AssertEqual(Control::Put(bytes, Mode::Halt), 4u);
		AssertEqual(bytes[0], 2);
		AssertEqual(bytes[1] | bytes[2] | bytes[3], 0);
		AssertEqual(Control::Put(&bytes[4], true), 1u);
		AssertEqual(bytes[4], 1);

		Mode mode = Mode::Idle;
		bool flag = false;
		Control::Get(bytes, mode);
		Control::Get(&bytes[4], flag);
		Assert(mode == Mode::Halt);
		Assert(flag);
	}

	/*
	 * Step 3: Write a rectangular array row by row, little-endian, and read it back whole.
	 */
	{
		const float grid[2][3] = { { 1, 2, 3 }, { 4, 5, 6 } };
		uint8_t bytes[24] = {};
		AssertEqual(Control::Put(bytes, grid), 24u);

		float fourth;
		memcpy(&fourth, &bytes[12], sizeof(fourth));
		AssertEqual(fourth, 4.0f);

		float back[2][3] = {};
		AssertEqual(Control::Get(bytes, back), 24u);
		Assert(Control::Same(back, grid));
	}

	/*
	 * Step 4: Write the widest integers at their extremes.
	 */
	{
		uint8_t bytes[16] = {};
		Control::Put(bytes, INT64_MIN);
		Control::Put(&bytes[8], UINT64_MAX);
		int64_t low = 0;
		uint64_t high = 0;
		Control::Get(bytes, low);
		Control::Get(&bytes[8], high);
		AssertEqual(low, INT64_MIN);
		AssertEqual(high, UINT64_MAX);
		AssertEqual(bytes[7], 0x80);
	}

	/*
	 * Step 5: Write a struct member by member, nested ones and arrays within it too, with no padding between, and read it back.
	 */
	{
		const Check::Pose pose{ 7.5f, { 2, -2 }, Check::Band::Low, { 9, -1000 } };
		uint8_t bytes[Control::WIRE_SIZE<Check::Pose>] = {};
		AssertEqual(Control::Put(bytes, pose), sizeof(bytes));
		AssertEqual(bytes[16], 9);

		int32_t count;
		memcpy(&count, &bytes[17], sizeof(count));
		AssertEqual(count, -1000);

		Check::Pose back{};
		AssertEqual(Control::Get(bytes, back), sizeof(bytes));
		AssertEqual(back.Height, 7.5f);
		AssertEqual(back.Tilt[1], -2.0f);
		Assert(back.Level == Check::Band::Low);
		AssertEqual(back.Pair.Count, -1000);
		Assert(Control::Same(back, pose));
	}

	/*
	 * Step 6: Compare structs as they pack, so padding holding different bytes does not make two equal values differ.
	 */
	{
		Check::Pair a;
		Check::Pair b;
		memset(static_cast<void*>(&a), 0x00, sizeof(a));
		memset(static_cast<void*>(&b), 0xff, sizeof(b));
		a.Low = b.Low = 4;
		a.Count = b.Count = 5;
		Assert(Control::Same(a, b));
		b.Count = 6;
		Assert(!Control::Same(a, b));
	}
}
