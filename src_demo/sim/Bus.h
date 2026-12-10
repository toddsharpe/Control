#pragma once

#include "runtime/Frame.h"
#include "runtime/Transport.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <span>

namespace Sim
{
	/**
	 * Every node's inbox in one process, so a whole model runs in one program with no sockets: a frame sent to a service lands in each inbox subscribed to it.
	 *
	 * @tparam T_nodes How many nodes the model has.
	 * @tparam T_depth How many frames each inbox holds before a send to it fails.
	 */
	template <size_t T_nodes, size_t T_depth = 32>
	class Bus
	{
	public:
		/**
		 * One node's end of the bus, a Transport: it sends to services and receives what its subscriptions bring.
		 */
		class Port
		{
		public:
			/**
			 * Joins a node to the bus.
			 *
			 * @param bus The bus.
			 * @param self The node's index.
			 */
			Port(Bus& bus, const size_t self) :
				bus(bus),
				self(self)
			{
			}

			/**
			 * Sends one frame to every node subscribed to a service, this one too when it is, as multicast loops a sender's own frames back.
			 *
			 * @param service The service's index.
			 * @param frame The frame.
			 * @param length The frame's length in bytes.
			 *
			 * @return false when an inbox was full or the frame too long.
			 */
			bool Send(const size_t service, const uint8_t* const frame, const size_t length)
			{
				return bus.Push(service, frame, length);
			}

			/**
			 * Takes the next frame in this node's inbox.
			 *
			 * @param[out] buffer Where the frame goes.
			 * @param length The buffer's length in bytes.
			 * @param[out] service The index of the service it was sent to.
			 *
			 * @return The frame's length, 0 when none waits.
			 */
			size_t Receive(uint8_t* const buffer, const size_t length, size_t& service)
			{
				return bus.Pop(self, buffer, length, service);
			}

		private:
			Bus& bus;
			const size_t self;
		};

		/**
		 * Starts with every inbox empty and no subscriptions.
		 */
		Bus() :
			inboxes(),
			subscriptions(),
			dropped()
		{
		}

		/**
		 * Gives a node its end of the bus, subscribed to the services it listens on; an index past the nodes makes a port that only sends, as an operator's does.
		 *
		 * @param node The node's index.
		 * @param listens The services the node listens on, its generated LISTENS.
		 *
		 * @return The port.
		 */
		Port Attach(const size_t node, const std::span<const size_t> listens = {})
		{
			if (node < T_nodes)
			{
				for (const size_t service : listens)
					subscriptions[node] |= uint64_t{1} << service;
			}
			return Port(*this, node);
		}

		/**
		 * Counts the frames an inbox refused because it was full or the frame too long.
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
			size_t service;
			size_t length;
			uint8_t bytes[Control::MAX_FRAME];
		};

		struct inbox_t
		{
			std::array<slot_t, T_depth> slots;
			size_t read;
			size_t write;
		};

		bool Push(const size_t service, const uint8_t* const frame, const size_t length)
		{
			bool sent = true;
			for (size_t node = 0; node < T_nodes; node++)
			{
				if ((subscriptions[node] >> service & 1) == 0)
					continue;

				inbox_t& inbox = inboxes[node];
				if (length > Control::MAX_FRAME || inbox.write - inbox.read == T_depth)
				{
					dropped++;
					sent = false;
					continue;
				}

				slot_t& slot = inbox.slots[inbox.write % T_depth];
				slot.service = service;
				slot.length = length;
				memcpy(slot.bytes, frame, length);
				inbox.write++;
			}
			return sent;
		}

		size_t Pop(const size_t node, uint8_t* const buffer, const size_t length, size_t& service)
		{
			if (node >= T_nodes || inboxes[node].read == inboxes[node].write)
				return 0;

			inbox_t& inbox = inboxes[node];
			const slot_t& slot = inbox.slots[inbox.read % T_depth];
			inbox.read++;
			if (slot.length > length)
				return 0;

			memcpy(buffer, slot.bytes, slot.length);
			service = slot.service;
			return slot.length;
		}

		std::array<inbox_t, T_nodes> inboxes;
		std::array<uint64_t, T_nodes> subscriptions;
		size_t dropped;
	};

	static_assert(Control::Transport<Bus<1>::Port>);
}
