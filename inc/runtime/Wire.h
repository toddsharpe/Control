#pragma once

#include <bit>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <type_traits>

namespace Control
{
	static_assert(std::endian::native == std::endian::little, "frames are little-endian and packed by copying, so the host must be little-endian too");

	/**
	 * Writes a bool into a frame's bools, eight to a byte, the first in the low bit of the first byte; a frame's are written in order, so each byte's first clears it.
	 *
	 * @param[out] at Where the frame's bools start.
	 * @param bit The bool's place among them.
	 * @param value The bool.
	 */
	inline void PutBit(uint8_t* const at, const size_t bit, const bool value)
	{
		uint8_t& byte = at[bit / 8];
		if (bit % 8 == 0)
			byte = 0;
		if (value)
			byte = static_cast<uint8_t>(byte | 1u << (bit % 8));
	}

	/**
	 * Reads a bool from a frame's bools, eight to a byte, the first in the low bit of the first byte.
	 *
	 * @param at Where the frame's bools start.
	 * @param bit The bool's place among them.
	 * @param[out] value The bool.
	 */
	inline void GetBit(const uint8_t* const at, const size_t bit, bool& value)
	{
		value = (at[bit / 8] >> (bit % 8) & 1u) != 0;
	}

	/**
	 * Writes a value into a frame, little-endian.
	 *
	 * @param[out] at Where the value goes.
	 * @param value The value.
	 *
	 * @return The bytes written.
	 */
	template <typename T>
	inline size_t Put(uint8_t* const at, const T& value)
	{
		if constexpr (std::is_array_v<T>)
		{
			size_t offset = 0;
			for (const auto& element : value)
				offset += Put(at + offset, element);
			return offset;
		}
		else if constexpr (std::is_enum_v<T>)
		{
			const uint32_t ordinal = static_cast<uint32_t>(value);
			memcpy(at, &ordinal, sizeof(ordinal));
			return sizeof(ordinal);
		}
		else if constexpr (std::is_same_v<T, bool>)
		{
			at[0] = value ? 1 : 0;
			return 1;
		}
		else
		{
			static_assert(std::is_arithmetic_v<T>, "a frame carries numbers, bools, enums and arrays of them");
			memcpy(at, &value, sizeof(T));
			return sizeof(T);
		}
	}

	/**
	 * Reads a value from a frame, little-endian.
	 *
	 * @param at Where the value is.
	 * @param[out] value The value.
	 *
	 * @return The bytes read.
	 */
	template <typename T>
	inline size_t Get(const uint8_t* const at, T& value)
	{
		if constexpr (std::is_array_v<T>)
		{
			size_t offset = 0;
			for (auto& element : value)
				offset += Get(at + offset, element);
			return offset;
		}
		else if constexpr (std::is_enum_v<T>)
		{
			uint32_t ordinal;
			memcpy(&ordinal, at, sizeof(ordinal));
			value = static_cast<T>(ordinal);
			return sizeof(ordinal);
		}
		else if constexpr (std::is_same_v<T, bool>)
		{
			value = at[0] != 0;
			return 1;
		}
		else
		{
			static_assert(std::is_arithmetic_v<T>, "a frame carries numbers, bools, enums and arrays of them");
			memcpy(&value, at, sizeof(T));
			return sizeof(T);
		}
	}
}
