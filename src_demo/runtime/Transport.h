#pragma once

#include <concepts>
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * A link frames go out on and come in from: Send one to a service's index, false when it could not go, and Receive the next one waiting on a service the node listens on with the index of the service it came in on, 0 bytes when none waits.
	 *
	 * @tparam T The link's type.
	 */
	template <typename T>
	concept Transport = requires(T transport, const size_t service, const uint8_t* const frame, uint8_t* const buffer, const size_t length, size_t& from)
	{
		{ transport.Send(service, frame, length) } -> std::same_as<bool>;
		{ transport.Receive(buffer, length, from) } -> std::same_as<size_t>;
	};
}
