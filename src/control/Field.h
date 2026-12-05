#pragma once

#include <cstddef>
#include <cstdint>

namespace control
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
	 * A field as code walking a record by name sees it: its name, type, element count and offset, and an enum's names.
	 */
	struct field_t
	{
		const char* name;
		type_code_t code;
		size_t count;
		size_t offset;
		const char* const* names;
		size_t name_count;
	};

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
