#pragma once

#include <cstddef>
#include <iterator>

namespace Control
{
	/**
	 * An enum's members' names by ordinal, as NAMES, which generated data specializes for each enum the model declares.
	 *
	 * @tparam T The enum.
	 */
	template <typename T>
	struct Enum;

	/**
	 * How many members an enum has.
	 *
	 * @tparam T The enum.
	 */
	template <typename T>
	inline constexpr size_t ENUM_COUNT = std::size(Enum<T>::NAMES);

	/**
	 * Names an enum's value.
	 *
	 * @param value The value.
	 *
	 * @return The member's name, or ? for a value no member has.
	 */
	template <typename T>
	constexpr const char* to_str(const T value)
	{
		const size_t ordinal = static_cast<size_t>(value);
		return ordinal < ENUM_COUNT<T> ? Enum<T>::NAMES[ordinal] : "?";
	}
}
