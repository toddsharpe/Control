#pragma once

#include <cstddef>
#include <cstdint>

namespace Control::Linux::SimLink
{
	inline constexpr uint16_t PORT = 27900;

	inline constexpr size_t NAME = 8;

	inline constexpr size_t MAX = 1024;

	bool Send(const void* data, size_t size);

	bool Receive(void* data, size_t size);

	template <typename T>
	bool Send(const T& value)
	{
		return Send(&value, sizeof(T));
	}

	template <typename T>
	bool Receive(T& value)
	{
		return Receive(&value, sizeof(T));
	}
}
