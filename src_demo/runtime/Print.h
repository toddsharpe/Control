#pragma once

#include "runtime/Enum.h"
#include "runtime/Wire.h"
#include <cstdio>
#include <type_traits>

namespace Control
{
	/**
	 * Prints a value to stdout: a bool as true or false, an enum by its member's name, an array as [a,b,c], a struct as {a,b,c}.
	 *
	 * @param value The value.
	 */
	template <typename T>
	inline void Print(const T& value)
	{
		if constexpr (std::is_array_v<T>)
		{
			printf("[");
			bool first = true;
			for (const auto& element : value)
			{
				if (!first)
					printf(",");
				Print(element);
				first = false;
			}
			printf("]");
		}
		else if constexpr (Record<T>)
		{
			printf("{");
			bool first = true;
			T::members_t::Each(value, [&first](const auto& member) {
				if (!first)
					printf(",");
				Print(member);
				first = false;
			});
			printf("}");
		}
		else if constexpr (std::is_enum_v<T>)
			printf("%s", to_str(value));
		else if constexpr (std::is_same_v<T, bool>)
			printf("%s", value ? "true" : "false");
		else if constexpr (std::is_floating_point_v<T>)
			printf("%g", static_cast<double>(value));
		else if constexpr (std::is_signed_v<T>)
			printf("%lld", static_cast<long long>(value));
		else
			printf("%llu", static_cast<unsigned long long>(value));
	}
}
