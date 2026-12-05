#pragma once

#include <concepts>
#include <cstddef>
#include <cstdint>

namespace control
{
	/**
	 * A link frames go out on and come in from: Send one to a node's index, false when it could not go, and Receive the next one waiting, 0 bytes when none waits.
	 *
	 * @tparam T The link's type.
	 */
	template <typename T>
	concept Transport = requires(T transport, const size_t node, const uint8_t* const frame, uint8_t* const buffer, const size_t length)
	{
		{ transport.Send(node, frame, length) } -> std::same_as<bool>;
		{ transport.Receive(buffer, length) } -> std::same_as<size_t>;
	};
}
