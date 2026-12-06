#pragma once

#include "control/Platform.h"
#include "control/Wire.h"
#include <cstdio>
#include <cstring>
#include <type_traits>

namespace Control
{
	/**
	 * Prints text as it is, to the platform's console.
	 *
	 * @param text The text.
	 */
	inline void PrintText(const char* const text)
	{
		Platform::Write(text, strlen(text));
	}

	/**
	 * Prints a value: a bool as true or false, an enum by the name its node's Name gives it, an array as [a,b,c], a struct as {a,b,c}.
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
		else if constexpr (Record<T>)
		{
			PrintText("{");
			bool first = true;
			T::Each(value, [&first](const auto& member) {
				if (!first)
					PrintText(",");
				Print(member);
				first = false;
			});
			PrintText("}");
		}
		else if constexpr (std::is_enum_v<T>)
			PrintText(Name(value));
		else if constexpr (std::is_same_v<T, bool>)
			PrintText(value ? "true" : "false");
		else
		{
			char text[32];
			if constexpr (std::is_floating_point_v<T>)
				snprintf(text, sizeof(text), "%g", static_cast<double>(value));
			else if constexpr (std::is_signed_v<T>)
				snprintf(text, sizeof(text), "%lld", static_cast<long long>(value));
			else
				snprintf(text, sizeof(text), "%llu", static_cast<unsigned long long>(value));
			PrintText(text);
		}
	}
}
