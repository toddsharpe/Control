#pragma once

#include "runtime/Frame.h"
#include "runtime/Service.h"
#include "runtime/Transport.h"
#include "platform/linux/TripleBuffer.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <span>

namespace Control::Linux
{
	/**
	 * Linux's link over shared memory: a POSIX shared memory object per shared service, /control.<service>, holding a triple buffer of the newest frame on it, which the node writing it and the node reading it map from two processes.
	 */
	class Shared
	{
	public:
		/**
		 * The most services a model has, each of which may be shared memory.
		 */
		static constexpr size_t MAX_SERVICES = 64;

		/**
		 * Makes the link over the model's services, mapping none until Open or a first Send.
		 *
		 * @param services The model's services, by index.
		 * @param listens The services the node listens on, its shared ones among them.
		 */
		Shared(const std::span<const service_t> services, const std::span<const size_t> listens);

		/**
		 * Unmaps every service mapped, leaving each object for the other node and the next run.
		 */
		~Shared();

		Shared(const Shared&) = delete;
		Shared& operator=(const Shared&) = delete;

		/**
		 * Maps each shared service the node listens on.
		 *
		 * @return Whether every one mapped.
		 */
		bool Open();

		/**
		 * Puts a frame in its shared service's triple buffer and publishes it, mapping the service on its first frame.
		 *
		 * @param service The service's index.
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 *
		 * @return Whether the service is shared memory, mapped, and fits the frame.
		 */
		bool Send(const size_t service, const uint8_t* const frame, const size_t length);

		/**
		 * Takes the newest frame of the next shared service the node listens on that has one it has not taken.
		 *
		 * @param[out] buffer Where the frame goes.
		 * @param length The buffer's length in bytes.
		 * @param[out] service The index of the service it came in on.
		 *
		 * @return The frame's length, or 0 when none waits.
		 */
		size_t Receive(uint8_t* const buffer, const size_t length, size_t& service);

	private:
		/**
		 * One frame, as a slot of the triple buffer holds it.
		 */
		struct slot_t
		{
			uint32_t length;
			uint8_t bytes[MAX_FRAME];
		};

		/**
		 * What a service's shared memory object holds: a mark that it was made as this link makes it, and the triple buffer.
		 */
		struct region_t
		{
			uint32_t magic;
			TripleBuffer<slot_t> buffer;
		};

		/**
		 * Opens a service's object, making and starting it under a lock when it is new or not as this link makes it, and maps it.
		 *
		 * @param service The service's index.
		 *
		 * @return The mapped object, or null after saying why it could not be.
		 */
		region_t* Map(const size_t service);

		const std::span<const service_t> services;
		const std::span<const size_t> listens;
		std::array<region_t*, MAX_SERVICES> regions;
		size_t next;
	};

	static_assert(Transport<Shared>);
}
