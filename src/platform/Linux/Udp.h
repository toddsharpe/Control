#pragma once

#include "control/Service.h"
#include "control/Transport.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <span>

namespace control
{
	/**
	 * A Transport over UDP to the model's services, joining each multicast one on CONTROL_MULTICAST_IF (else 127.0.0.1) with a TTL of CONTROL_MULTICAST_TTL (else 0), so by default nothing leaves the host.
	 */
	class Udp
	{
	public:
		/**
		 * The most services a node listens on, each on a socket of its own.
		 */
		static constexpr size_t MAX_LISTENS = 8;

		/**
		 * Makes a node's link, closed until Open.
		 *
		 * @param services Every service of the model, its generated SERVICES.
		 * @param listens The services the node listens on, its generated LISTENS.
		 */
		Udp(const std::span<const service_t> services, const std::span<const size_t> listens);

		~Udp();

		Udp(const Udp&) = delete;

		Udp& operator=(const Udp&) = delete;

		/**
		 * Opens a socket to send on and one per service the node listens on, joining each multicast group.
		 *
		 * @return false when a socket could not be made, bound or joined.
		 */
		bool Open();

		/**
		 * Sends one frame to a service.
		 *
		 * @param service The service's index.
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 *
		 * @return false when the datagram could not be sent whole.
		 */
		bool Send(const size_t service, const uint8_t* const frame, const size_t length);

		/**
		 * Takes the next datagram waiting on any service the node listens on, without blocking, each in turn.
		 *
		 * @param[out] buffer Where the frame goes.
		 * @param length The buffer's length in bytes.
		 *
		 * @return The frame's length, 0 when none waits.
		 */
		size_t Receive(uint8_t* const buffer, const size_t length);

	private:
		const std::span<const service_t> services;
		const std::span<const size_t> listens;
		int send_fd;
		std::array<int, MAX_LISTENS> listen_fds;
		size_t next;
	};

	static_assert(Transport<Udp>);
}
