#pragma once

#include "runtime/Enum.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * What a field's elements are: a primitive, in command TypeCode order, or an enum's u32 ordinal.
	 */
	enum class type_code_t : uint8_t
	{
		Bool,
		U8,
		U16,
		U32,
		U64,
		I8,
		I16,
		I32,
		I64,
		F32,
		F64,
		Enum
	};

	/**
	 * A field as code walking a record by name sees it: its name, type, element count and offset, and what names an enum's ordinal.
	 */
	struct field_t
	{
		const char* name;
		type_code_t code;
		size_t count;
		size_t offset;

		/**
		 * Names an enum field's ordinal, OrdinalName of its enum, or nullptr for a field of no enum.
		 */
		const char* (*to_str)(uint32_t ordinal);
	};

	/**
	 * Names an ordinal of an enum by the enum's generated to_str, which a field's row holds for a field of it.
	 *
	 * @tparam T The enum.
	 * @param ordinal The ordinal.
	 *
	 * @return The member's name, or ? for an ordinal no member has.
	 */
	template <typename T>
	constexpr const char* OrdinalName(const uint32_t ordinal)
	{
		return to_str(static_cast<T>(ordinal));
	}

	/**
	 * Writes a field's value as text: a scalar as itself, an array as [a, b, c] and an enum by name.
	 *
	 * @param field The field.
	 * @param record The record holding it.
	 * @param[out] buffer Where the text goes.
	 * @param length The buffer's length in bytes.
	 *
	 * @return The text's length, short of length when it fit.
	 */
	size_t Format(const field_t& field, const void* const record, char* const buffer, const size_t length);
}
