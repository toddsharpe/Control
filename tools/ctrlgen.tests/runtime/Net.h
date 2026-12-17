#pragma once

#include <cstdint>

namespace Net
{
	/**
	 * An IPv4 address, packed in host order, so bytes[0] is the last octet written.
	 */
	struct ipv4_addr_t
	{
		/**
		 * The address as one word, or as its octets.
		 */
		union
		{
			/**
			 * The address in host order.
			 */
			uint32_t addr;

			/**
			 * The octets, bytes[0] the last written.
			 */
			uint8_t bytes[4];
		};

		/**
		 * The address 0.0.0.0.
		 */
		constexpr ipv4_addr_t() : addr()
		{

		}

		/**
		 * An address written the way it is read, a0 first, so the bytes go in reversed.
		 *
		 * @param a0 The first octet.
		 * @param a1 The second octet.
		 * @param a2 The third octet.
		 * @param a3 The last octet.
		 */
		constexpr ipv4_addr_t(const uint8_t a0, const uint8_t a1, const uint8_t a2, const uint8_t a3) : bytes{a3, a2, a1, a0}
		{

		}
	};

	/**
	 * An address and a port, a socket's end of a conversation.
	 */
	struct endpoint_t
	{
		/**
		 * The address.
		 */
		ipv4_addr_t addr;

		/**
		 * The port, or zero below the transport layer.
		 */
		uint16_t port;
	};
}
