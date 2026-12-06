#include "control/Field.h"
#include <algorithm>
#include <cstdio>
#include <cstring>

namespace
{
	size_t element_size(const Control::type_code_t code)
	{
		switch (code)
		{
			case Control::type_code_t::Bool:
			case Control::type_code_t::U8:
			case Control::type_code_t::I8:
				return 1;
			case Control::type_code_t::U16:
			case Control::type_code_t::I16:
				return 2;
			case Control::type_code_t::U32:
			case Control::type_code_t::I32:
			case Control::type_code_t::F32:
			case Control::type_code_t::Enum:
				return 4;
			default:
				return 8;
		}
	}

	template <typename T>
	T read(const uint8_t* const at)
	{
		T value;
		memcpy(&value, at, sizeof(T));
		return value;
	}

	int format_element(const Control::field_t& field, const uint8_t* const at, char* const buffer, const size_t length)
	{
		switch (field.code)
		{
			case Control::type_code_t::Bool:
				return snprintf(buffer, length, "%s", read<bool>(at) ? "true" : "false");
			case Control::type_code_t::U8:
				return snprintf(buffer, length, "%u", static_cast<unsigned>(read<uint8_t>(at)));
			case Control::type_code_t::U16:
				return snprintf(buffer, length, "%u", static_cast<unsigned>(read<uint16_t>(at)));
			case Control::type_code_t::U32:
				return snprintf(buffer, length, "%lu", static_cast<unsigned long>(read<uint32_t>(at)));
			case Control::type_code_t::U64:
				return snprintf(buffer, length, "%llu", static_cast<unsigned long long>(read<uint64_t>(at)));
			case Control::type_code_t::I8:
				return snprintf(buffer, length, "%d", static_cast<int>(read<int8_t>(at)));
			case Control::type_code_t::I16:
				return snprintf(buffer, length, "%d", static_cast<int>(read<int16_t>(at)));
			case Control::type_code_t::I32:
				return snprintf(buffer, length, "%ld", static_cast<long>(read<int32_t>(at)));
			case Control::type_code_t::I64:
				return snprintf(buffer, length, "%lld", static_cast<long long>(read<int64_t>(at)));
			case Control::type_code_t::F32:
				return snprintf(buffer, length, "%g", static_cast<double>(read<float>(at)));
			case Control::type_code_t::F64:
				return snprintf(buffer, length, "%g", read<double>(at));
			case Control::type_code_t::Enum:
			{
				const uint32_t ordinal = read<uint32_t>(at);
				return snprintf(buffer, length, "%s", ordinal < field.name_count ? field.names[ordinal] : "?");
			}
		}
		return 0;
	}
}

size_t Control::Format(const field_t& field, const void* const record, char* const buffer, const size_t length)
{
	const uint8_t* const base = static_cast<const uint8_t*>(record) + field.offset;
	const size_t step = element_size(field.code);
	size_t used = 0;
	auto append = [&](const int written)
	{
		if (written > 0)
			used = std::min(used + static_cast<size_t>(written), length > 0 ? length - 1 : 0);
	};

	if (field.count == 1)
	{
		append(format_element(field, base, buffer, length));
		return used;
	}

	append(snprintf(buffer, length, "["));
	for (size_t i = 0; i < field.count; i++)
	{
		if (i > 0)
			append(snprintf(buffer + used, length - used, ", "));
		append(format_element(field, base + i * step, buffer + used, length - used));
	}
	append(snprintf(buffer + used, length - used, "]"));
	return used;
}
