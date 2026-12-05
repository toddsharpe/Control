#pragma once

#include "control/Transport.h"
#include <cstddef>
#include <cstdint>

namespace control
{
	/**
	 * UDP between the nodes of one host: node i listens on 127.0.0.1 at the base port plus i, and nothing leaves the loopback.
	 */
	class Udp : public Transport
	{
	public:
		/**
		 * Makes a node's link, closed until Open.
		 *
		 * @param self The node's index, whose port it listens on.
		 * @param base The port node 0 listens on.
		 */
		Udp(const size_t self, const uint16_t base);

		~Udp() override;

		Udp(const Udp&) = delete;

		Udp& operator=(const Udp&) = delete;

		/**
		 * Binds the node's port, non-blocking.
		 *
		 * @return false when the socket could not be made or bound.
		 */
		bool Open();

		bool Send(const size_t node, const uint8_t* const frame, const size_t length) override;

		size_t Receive(uint8_t* const buffer, const size_t length) override;

	private:
		const size_t self;
		const uint16_t base;
		int socket_fd;
	};
}
