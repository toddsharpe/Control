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
	 * A struct the model declares, whose generated Each hands a function its members in the order a frame packs them.
	 */
	template <typename T>
	concept Record = requires(T& value) { T::Each(value, [](auto&) {}); };

	/**
	 * Counts the bytes a value takes in a frame: an enum its u32 ordinal, a bool one byte, an array its elements end to end, a struct its members.
	 *
	 * @tparam T The value's type.
	 *
	 * @return The bytes.
	 */
	template <typename T>
	consteval size_t WireSize()
	{
		if constexpr (std::is_array_v<T>)
			return std::extent_v<T> * WireSize<std::remove_extent_t<T>>();
		else if constexpr (Record<T>)
		{
			size_t size = 0;
			T value{};
			T::Each(value, [&size](const auto& member) { size += WireSize<std::remove_cvref_t<decltype(member)>>(); });
			return size;
		}
		else if constexpr (std::is_enum_v<T>)
			return sizeof(uint32_t);
		else if constexpr (std::is_same_v<T, bool>)
			return 1;
		else
		{
			static_assert(std::is_arithmetic_v<T>, "a frame carries numbers, bools, enums, structs and arrays of them");
			return sizeof(T);
		}
	}

	/**
	 * The bytes a value of type T takes in a frame, which generated code checks against the generator's count.
	 */
	template <typename T>
	inline constexpr size_t WIRE_SIZE = WireSize<T>();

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
		else if constexpr (Record<T>)
		{
			size_t offset = 0;
			T::Each(value, [at, &offset](const auto& member) { offset += Put(at + offset, member); });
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
		else if constexpr (Record<T>)
		{
			size_t offset = 0;
			T::Each(value, [at, &offset](auto& member) { offset += Get(at + offset, member); });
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
			memcpy(&value, at, sizeof(T));
			return sizeof(T);
		}
	}

	/**
	 * Checks two values hold the same bits, which is how a round trip proves a value survived; a struct is compared as it packs, so its padding never counts.
	 *
	 * @param a One value.
	 * @param b The other.
	 *
	 * @return true when every byte matches.
	 */
	template <typename T>
	inline bool Same(const T& a, const T& b)
	{
		if constexpr (Record<std::remove_all_extents_t<T>>)
		{
			uint8_t x[WIRE_SIZE<T>];
			uint8_t y[WIRE_SIZE<T>];
			Put(x, a);
			Put(y, b);
			return memcmp(x, y, sizeof(x)) == 0;
		}
		else
			return memcmp(&a, &b, sizeof(T)) == 0;
	}
}
