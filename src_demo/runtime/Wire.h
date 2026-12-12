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
	 * A struct's members as pointers to them, in the order a frame packs them, which generated data lists as the struct's members_t.
	 *
	 * @tparam MEMBERS A pointer to each member.
	 */
	template <auto... MEMBERS>
	struct Members
	{
		/**
		 * Hands a function each member of a struct, in order.
		 *
		 * @param self The struct.
		 * @param function What takes each member.
		 */
		template <typename T_self, typename T_function>
		static constexpr void Each(T_self& self, T_function&& function)
		{
			(function(self.*MEMBERS), ...);
		}
	};

	/**
	 * A payload's devices as the places they are in it, in the order a frame packs them, its bools last, which generated data lists as the payload's members_t.
	 *
	 * @tparam T_places The place of each device, a Control::At.
	 */
	template <class... T_places>
	struct Devices
	{
		/**
		 * Hands a function each device of a payload, in order.
		 *
		 * @param self The payload.
		 * @param function What takes each device.
		 */
		template <typename T_self, typename T_function>
		static constexpr void Each(T_self& self, T_function&& function)
		{
			(function(T_places::Of(self)), ...);
		}
	};

	/**
	 * A struct the model declares, whose generated members_t hands a function its members in the order a frame packs them.
	 */
	template <typename T>
	concept Record = requires { typename T::members_t; };

	/**
	 * A telemetry's or share's payload, whose generated members_t hands a function its devices in the order a frame packs them, its BOOLS bools last, which a frame packs eight to a byte.
	 */
	template <typename T>
	concept Payload = Record<T> && requires { T::BOOLS; };

	/**
	 * Whether a payload's device is one of the bools it packs in bits.
	 */
	template <typename T>
	inline constexpr bool IS_BIT = std::is_same_v<std::remove_cvref_t<T>, bool>;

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
	 * Counts the bytes a value takes in a frame: an enum its u32 ordinal, a bool one byte, an array its elements end to end, a struct its members, and a payload its devices with its bools eight to a byte.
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
		else if constexpr (Payload<T>)
		{
			size_t size = 0;
			T value{};
			T::members_t::Each(value, [&size](const auto& device)
			{
				if constexpr (!IS_BIT<decltype(device)>)
					size += WireSize<std::remove_cvref_t<decltype(device)>>();
			});
			return size + (T::BOOLS + 7) / 8;
		}
		else if constexpr (Record<T>)
		{
			size_t size = 0;
			T value{};
			T::members_t::Each(value, [&size](const auto& member) { size += WireSize<std::remove_cvref_t<decltype(member)>>(); });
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
		else if constexpr (Payload<T>)
		{
			size_t offset = 0, bit = 0;
			T::members_t::Each(value, [at, &offset, &bit](const auto& device)
			{
				if constexpr (IS_BIT<decltype(device)>)
					PutBit(at + offset, bit++, device);
				else
					offset += Put(at + offset, device);
			});
			return offset + (bit + 7) / 8;
		}
		else if constexpr (Record<T>)
		{
			size_t offset = 0;
			T::members_t::Each(value, [at, &offset](const auto& member) { offset += Put(at + offset, member); });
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
		else if constexpr (Payload<T>)
		{
			size_t offset = 0, bit = 0;
			T::members_t::Each(value, [at, &offset, &bit](auto& device)
			{
				if constexpr (IS_BIT<decltype(device)>)
					GetBit(at + offset, bit++, device);
				else
					offset += Get(at + offset, device);
			});
			return offset + (bit + 7) / 8;
		}
		else if constexpr (Record<T>)
		{
			size_t offset = 0;
			T::members_t::Each(value, [at, &offset](auto& member) { offset += Get(at + offset, member); });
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
