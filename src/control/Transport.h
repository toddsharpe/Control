#pragma once

#include <cstddef>
#include <cstdint>

namespace control
{
	/**
	 * A link frames go out on and come in from, addressed by a node's index in the model.
	 */
	class Transport
	{
	public:
		virtual ~Transport() = default;

		/**
		 * Sends one frame to a node.
		 *
		 * @param node The node's index.
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 *
		 * @return false when the frame could not be sent.
		 */
		virtual bool Send(const size_t node, const uint8_t* const frame, const size_t length) = 0;

		/**
		 * Takes the next frame waiting for this node.
		 *
		 * @param[out] buffer Where the frame goes.
		 * @param length The buffer's length in bytes.
		 *
		 * @return The frame's length, 0 when none waits.
		 */
		virtual size_t Receive(uint8_t* const buffer, const size_t length) = 0;
	};
}
