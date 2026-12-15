#pragma once

#include "runtime/Net.h"
#include <cstddef>
#include <cstdint>

namespace Control::Linux
{
	class UdpReceiver
	{
	public:
		UdpReceiver();

		~UdpReceiver();

		UdpReceiver(const UdpReceiver&) = delete;

		UdpReceiver& operator=(const UdpReceiver&) = delete;

		/**
		 * Opens the socket on a service, with room for the frames that wait between two reads, and says so when the kernel gives it less.
		 *
		 * @param endpoint The service's address and port.
		 * @param frames How many frames the socket holds; a frame that arrives past them is dropped.
		 * @param size The length of the largest of those frames, in bytes.
		 * @return False when the socket could not be opened.
		 */
		bool Init(const Net::endpoint_t& endpoint, const size_t frames, const size_t size);

		size_t Read(uint8_t* const buffer, const size_t length);

	private:
		int fd;
	};
}
