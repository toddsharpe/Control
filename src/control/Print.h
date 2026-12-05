#pragma once

#include <cstdio>
#include <type_traits>

namespace control
{
	/**
	 * Prints text as it is.
	 *
	 * @param text The text.
	 */
	inline void PrintText(const char* const text)
	{
		fputs(text, stdout);
	}

	/**
	 * Prints a value: a bool as true or false, an enum by the name its node's Name gives it, an array as [a,b,c].
	 *
	 * @param value The value.
	 */
	template <typename T>
	inline void Print(const T& value)
	{
		if constexpr (std::is_array_v<T>)
		{
			PrintText("[");
			bool first = true;
			for (const auto& element : value)
			{
				if (!first)
					PrintText(",");
				Print(element);
				first = false;
			}
			PrintText("]");
		}
		else if constexpr (std::is_enum_v<T>)
			PrintText(Name(value));
		else if constexpr (std::is_same_v<T, bool>)
			PrintText(value ? "true" : "false");
		else if constexpr (std::is_floating_point_v<T>)
			printf("%g", static_cast<double>(value));
		else if constexpr (std::is_signed_v<T>)
			printf("%lld", static_cast<long long>(value));
		else
			printf("%llu", static_cast<unsigned long long>(value));
	}
}
