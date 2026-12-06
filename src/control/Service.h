#pragma once

#include <array>
#include <cstdint>

namespace Control
{
	/**
	 * A service from the model's services file: where frames go, a multicast group any number of nodes join or a unicast address one node listens on.
	 */
	struct service_t
	{
		const char* name;
		std::array<uint8_t, 4> address;
		uint16_t port;

		/**
		 * Checks whether the address is a multicast group.
		 *
		 * @return true for an address from 224.0.0.0 to 239.255.255.255.
		 */
		constexpr bool IsMulticast() const
		{
			return address[0] >= 224 && address[0] <= 239;
		}
	};
}
