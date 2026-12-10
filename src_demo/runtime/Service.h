#pragma once

#include <array>
#include <cstdint>

namespace Control
{
	/**
	 * A service from the model's services file: where frames go, a multicast group any number of nodes join, a unicast address one node listens on, or shared memory one node writes and another reads.
	 */
	struct service_t
	{
		const char* name;
		std::array<uint8_t, 4> address;
		uint16_t port;

		/**
		 * Whether the service is shared memory between two nodes of one machine, a triple buffer holding the newest frame of the one share it carries, which has no address or port.
		 */
		bool shared;

		/**
		 * The longest frame anything in the model sends on the service, in bytes, which sizes a socket listening on it, or 0 when nothing does.
		 */
		uint16_t longest;

		/**
		 * Checks whether the address is a multicast group.
		 *
		 * @return true for an address from 224.0.0.0 to 239.255.255.255 on a service that is no shared memory.
		 */
		constexpr bool IsMulticast() const
		{
			return !shared && address[0] >= 224 && address[0] <= 239;
		}
	};
}
