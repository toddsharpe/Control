#pragma once

#include "runtime/Service.h"
#include "runtime/Transport.h"
#include <cstddef>
#include <cstdint>
#include <span>

namespace Control
{
	/**
	 * A link that sends each frame as its service says, shared memory through one link and every other service through another, and takes frames from both, so a node's code is the same whichever its peers are.
	 *
	 * @tparam T_sockets The link for services with an address, as Linux's Udp.
	 * @tparam T_shared The link for shared-memory services, as Linux's Shared.
	 */
	template <Transport T_sockets, Transport T_shared>
	class Split
	{
	public:
		/**
		 * Makes the link over the model's services and the two links beneath it.
		 *
		 * @param services The model's services, which say which are shared memory.
		 * @param sockets The link for services with an address.
		 * @param shared The link for shared-memory services.
		 */
		Split(const std::span<const service_t> services, T_sockets& sockets, T_shared& shared) :
			services(services),
			sockets(sockets),
			shared(shared)
		{
		}

		/**
		 * Sends a frame through the link its service goes on.
		 *
		 * @param service The service's index.
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 *
		 * @return Whether the link took it.
		 */
		bool Send(const size_t service, const uint8_t* const frame, const size_t length)
		{
			if (service < services.size() && services[service].shared)
				return shared.Send(service, frame, length);
			return sockets.Send(service, frame, length);
		}

		/**
		 * Takes the next frame waiting, from shared memory first.
		 *
		 * @param[out] buffer Where the frame goes.
		 * @param length The buffer's length in bytes.
		 * @param[out] service The index of the service it came in on.
		 *
		 * @return The frame's length, or 0 when none waits.
		 */
		size_t Receive(uint8_t* const buffer, const size_t length, size_t& service)
		{
			const size_t taken = shared.Receive(buffer, length, service);
			return taken != 0 ? taken : sockets.Receive(buffer, length, service);
		}

	private:
		const std::span<const service_t> services;
		T_sockets& sockets;
		T_shared& shared;
	};
}
