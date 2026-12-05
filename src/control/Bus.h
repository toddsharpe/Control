#pragma once

#include "control/Frame.h"
#include "control/Transport.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace control
{
	/**
	 * Every node's inbox in one process, so a whole model runs in one program with no sockets.
	 *
	 * @tparam T_nodes How many nodes the model has.
	 * @tparam T_depth How many frames each inbox holds before a send fails.
	 */
	template <size_t T_nodes, size_t T_depth = 32>
	class Bus
	{
	public:
		/**
		 * One node's end of the bus: it sends into the others' inboxes and receives from its own.
		 */
		class Port : public Transport
		{
		public:
			Port(Bus& bus, const size_t self) :
				bus(bus),
				self(self)
			{
			}

			bool Send(const size_t node, const uint8_t* const frame, const size_t length) override
			{
				return bus.Push(node, frame, length);
			}

			size_t Receive(uint8_t* const buffer, const size_t length) override
			{
				return bus.Pop(self, buffer, length);
			}

		private:
			Bus& bus;
			const size_t self;
		};

		/**
		 * Starts with every inbox empty.
		 */
		Bus() :
			inboxes(),
			dropped()
		{
		}

		/**
		 * Gives a node its end of the bus; an index past the nodes makes a port that only sends, as an operator's does.
		 *
		 * @param node The node's index.
		 *
		 * @return The port.
		 */
		Port Attach(const size_t node)
		{
			return Port(*this, node);
		}

		/**
		 * Counts the frames refused because an inbox was full or the frame too long.
		 *
		 * @return The count.
		 */
		size_t Dropped() const
		{
			return dropped;
		}

	private:
		struct slot_t
		{
			size_t length;
			uint8_t bytes[MAX_FRAME];
		};

		struct inbox_t
		{
			std::array<slot_t, T_depth> slots;
			size_t read;
			size_t write;
		};

		bool Push(const size_t node, const uint8_t* const frame, const size_t length)
		{
			if (node >= T_nodes || length > MAX_FRAME || inboxes[node].write - inboxes[node].read == T_depth)
			{
				dropped++;
				return false;
			}

			inbox_t& inbox = inboxes[node];
			slot_t& slot = inbox.slots[inbox.write % T_depth];
			slot.length = length;
			memcpy(slot.bytes, frame, length);
			inbox.write++;
			return true;
		}

		size_t Pop(const size_t node, uint8_t* const buffer, const size_t length)
		{
			if (node >= T_nodes || inboxes[node].read == inboxes[node].write)
				return 0;

			inbox_t& inbox = inboxes[node];
			const slot_t& slot = inbox.slots[inbox.read % T_depth];
			inbox.read++;
			if (slot.length > length)
				return 0;

			memcpy(buffer, slot.bytes, slot.length);
			return slot.length;
		}

		std::array<inbox_t, T_nodes> inboxes;
		size_t dropped;
	};
}
