#pragma once

#include "runtime/Service.h"
#include "runtime/Transport.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <span>

namespace Control
{
	/**
	 * A Transport over UDP to the model's services, a nonblocking socket of its own per service it sends on and per service it listens on, joining each multicast one on CONTROL_MULTICAST_IF (else 127.0.0.1) with a TTL of CONTROL_MULTICAST_TTL (else 0), so by default nothing leaves the host; it leaves shared-memory services to Shared.
	 */
	class Udp
	{
	public:
		/**
		 * The most services a node sends on, each on a socket of its own.
		 */
		static constexpr size_t MAX_SENDS = 16;

		/**
		 * The most services a node listens on, each on a socket of its own.
		 */
		static constexpr size_t MAX_LISTENS = 8;

		/**
		 * The frames a socket listening on a service holds while none is taken, each as long as the service's longest, past which Linux drops what comes; it holds a third of frames too short to fill its least buffer.
		 */
		static constexpr size_t LISTEN_FRAMES = 2;

		/**
		 * Makes a node's link, closed until Open.
		 *
		 * @param services Every service of the model, its generated SERVICES.
		 * @param sends The services the node sends on, its generated SENDS.
		 * @param listens The services the node listens on, its generated LISTENS.
		 */
		Udp(const std::span<const service_t> services, const std::span<const size_t> sends, const std::span<const size_t> listens);

		~Udp();

		Udp(const Udp&) = delete;

		Udp& operator=(const Udp&) = delete;

		/**
		 * Opens a socket per service the node sends on, multicast leaving by the chosen interface, and one per service it listens on, its receive buffer sized for LISTEN_FRAMES of the service's longest frame, joining each multicast group.
		 *
		 * @return false when a socket could not be made, sized, bound or joined.
		 */
		bool Open();

		/**
		 * Sends one frame to a service on its own socket.
		 *
		 * @param service The service's index.
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 *
		 * @return false when the node does not send on the service, or the datagram could not be sent whole.
		 */
		bool Send(const size_t service, const uint8_t* const frame, const size_t length);

		/**
		 * Takes the next datagram waiting on any service the node listens on, without blocking, each socket in turn.
		 *
		 * @param[out] buffer Where the frame goes.
		 * @param length The buffer's length in bytes.
		 * @param[out] service The index of the service whose socket it came in on.
		 *
		 * @return The frame's length, 0 when none waits.
		 */
		size_t Receive(uint8_t* const buffer, const size_t length, size_t& service);

	private:
		const std::span<const service_t> services;
		const std::span<const size_t> sends;
		const std::span<const size_t> listens;
		std::array<int, MAX_SENDS> send_fds;
		std::array<int, MAX_LISTENS> listen_fds;
		size_t next;
	};

	static_assert(Transport<Udp>);
}
