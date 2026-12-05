#pragma once

#include "control/Transport.h"
#include <cstddef>
#include <cstdint>

namespace control
{
	/**
	 * A Transport over UDP between the nodes of one host: node i listens on 127.0.0.1 at the base port plus i, and nothing leaves the loopback.
	 */
	class Udp
	{
	public:
		/**
		 * Makes a node's link, closed until Open.
		 *
		 * @param self The node's index, whose port it listens on.
		 * @param base The port node 0 listens on.
		 */
		Udp(const size_t self, const uint16_t base);

		~Udp();

		Udp(const Udp&) = delete;

		Udp& operator=(const Udp&) = delete;

		/**
		 * Binds the node's port, non-blocking.
		 *
		 * @return false when the socket could not be made or bound.
		 */
		bool Open();

		/**
		 * Sends one frame to a node's port.
		 *
		 * @param node The node's index.
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 *
		 * @return false when the datagram could not be sent whole.
		 */
		bool Send(const size_t node, const uint8_t* const frame, const size_t length);

		/**
		 * Takes the next datagram waiting on this node's port, without blocking.
		 *
		 * @param[out] buffer Where the frame goes.
		 * @param length The buffer's length in bytes.
		 *
		 * @return The frame's length, 0 when none waits.
		 */
		size_t Receive(uint8_t* const buffer, const size_t length);

	private:
		const size_t self;
		const uint16_t base;
		int socket_fd;
	};

	static_assert(Transport<Udp>);
}
