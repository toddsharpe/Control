#pragma once

#include "runtime/Calc.h"
#include "runtime/Frame.h"
#include "runtime/Place.h"
#include "runtime/Receipt.h"
#include "runtime/Time.h"
#include "runtime/Transport.h"
#include "runtime/TripleBuffer.h"
#include "runtime/Tuple.h"
#include "runtime/Wire.h"
#include <cstddef>
#include <cstdint>
#include <type_traits>
#include <utility>

namespace Control
{
	/**
	 * One part of a message, a device or a member of one, as generated data places it: where it starts in the frame and where it is in the payload.
	 *
	 * @tparam AT Where the part starts in the frame, in bytes.
	 * @tparam PATH The part's place in the payload, each step a pointer to a member.
	 */
	template <size_t AT, auto... PATH>
	struct Part
	{
		/**
		 * Reaches the part in a payload.
		 *
		 * @param payload The payload.
		 *
		 * @return The part.
		 */
		template <typename T_payload>
		static constexpr auto& Of(T_payload& payload)
		{
			return Reach<PATH...>(payload);
		}

		/**
		 * Puts the part's value in a frame.
		 *
		 * @param[out] frame The frame.
		 * @param value The value.
		 */
		template <typename T>
		static void Put(uint8_t* const frame, const T& value)
		{
			Control::Put(&frame[AT], value);
		}

		/**
		 * Gets the part's value from a frame.
		 *
		 * @param frame The frame.
		 * @param[out] value Where the value goes.
		 */
		template <typename T>
		static void Get(const uint8_t* const frame, T& value)
		{
			Control::Get(&frame[AT], value);
		}
	};

	/**
	 * One bool of a message, which its frame packs as one bit among its bools.
	 *
	 * @tparam AT Where the message's bools start in the frame, in bytes.
	 * @tparam BIT The bool's bit among them, the first the low bit of the first byte.
	 * @tparam PATH The bool's place in the payload, each step a pointer to a member.
	 */
	template <size_t AT, size_t BIT, auto... PATH>
	struct Bit
	{
		/**
		 * Reaches the bool in a payload.
		 *
		 * @param payload The payload.
		 *
		 * @return The bool.
		 */
		template <typename T_payload>
		static constexpr auto& Of(T_payload& payload)
		{
			return Reach<PATH...>(payload);
		}

		/**
		 * Puts the bool in a frame.
		 *
		 * @param[out] frame The frame.
		 * @param value The bool.
		 */
		static void Put(uint8_t* const frame, const bool value)
		{
			PutBit(&frame[AT], BIT, value);
		}

		/**
		 * Gets the bool from a frame.
		 *
		 * @param frame The frame.
		 * @param[out] value Where the bool goes.
		 */
		static void Get(const uint8_t* const frame, bool& value)
		{
			GetBit(&frame[AT], BIT, value);
		}
	};

	/**
	 * The parts of a message a view reaches, in the view's order, which everything moving the message goes by: packing a frame, unpacking one, and copying into and out of a held frame or a triple buffer's slot.
	 *
	 * @tparam T_parts Each part, a Part or a Bit.
	 */
	template <class... T_parts>
	struct Parts
	{
		static constexpr size_t SIZE = sizeof...(T_parts);

		/**
		 * Puts each part in a frame from a sender's view.
		 *
		 * @tparam T_payload The message's payload, whose parts the view's fields must be the types of.
		 * @param[out] frame The frame.
		 * @param view The sender's view, a field per part.
		 */
		template <typename T_payload, typename T_view>
		static void Pack(uint8_t* const frame, const T_view& view)
		{
			Pack<T_payload>(frame, view, std::index_sequence_for<T_parts...>());
		}

		/**
		 * Gets each part from a frame into a payload.
		 *
		 * @param frame The frame.
		 * @param[out] payload The payload.
		 */
		template <typename T_payload>
		static void Unpack(const uint8_t* const frame, T_payload& payload)
		{
			(T_parts::Get(frame, T_parts::Of(payload)), ...);
		}

		/**
		 * Copies each part from a sender's view into a payload.
		 *
		 * @param[out] payload The payload.
		 * @param view The sender's view, a field per part.
		 */
		template <typename T_payload, typename T_view>
		static constexpr void Publish(T_payload& payload, const T_view& view)
		{
			Publish(payload, view, std::index_sequence_for<T_parts...>());
		}

		/**
		 * Copies each part from a payload into a receiver's view.
		 *
		 * @param view The receiver's view, a field per part.
		 * @param payload The payload.
		 */
		template <typename T_view, typename T_payload>
		static constexpr void Take(const T_view& view, const T_payload& payload)
		{
			Take(view, payload, std::index_sequence_for<T_parts...>());
		}

	private:
		template <typename T_payload, typename T_view, size_t... I>
		static void Pack(uint8_t* const frame, const T_view& view, std::index_sequence<I...>)
		{
			static_assert((std::is_same_v<std::remove_cvref_t<decltype(Control::Get<I>(view))>, std::remove_cvref_t<decltype(T_parts::Of(std::declval<T_payload&>()))>> && ...), "a view's fields are the types of the message's parts");
			(T_parts::Put(frame, Control::Get<I>(view)), ...);
		}

		template <typename T_payload, typename T_view, size_t... I>
		static constexpr void Publish(T_payload& payload, const T_view& view, std::index_sequence<I...>)
		{
			(Copy(T_parts::Of(payload), Control::Get<I>(view)), ...);
		}

		template <typename T_view, typename T_payload, size_t... I>
		static constexpr void Take(const T_view& view, const T_payload& payload, std::index_sequence<I...>)
		{
			(Copy(Control::Get<I>(view), T_parts::Of(payload)), ...);
		}
	};

	/**
	 * The gates of a message, which goes only while each is true, by where a sender's view holds each.
	 *
	 * @tparam GATES Each gate's place in the sender's view.
	 */
	template <size_t... GATES>
	struct Gates
	{
		/**
		 * Says whether every gate is true.
		 *
		 * @param view The sender's view.
		 *
		 * @return Whether the message goes.
		 */
		template <typename T_view>
		static constexpr bool Open([[maybe_unused]] const T_view& view)
		{
			return (Control::Get<GATES>(view) && ...);
		}
	};

	/**
	 * Packs a message's frame from its sender's view: the header, then each part.
	 *
	 * @tparam T_spec The message as its node sends it.
	 * @param[out] frame The frame.
	 * @param in The sender's view of the message.
	 * @param now The time, which stamps the frame.
	 * @param sequence How many of the message went before, which picks the fragment of its schema the frame carries.
	 */
	template <class T_spec>
	inline void Pack(uint8_t (&frame)[T_spec::SIZE], const typename T_spec::Inputs& in, const nano_t now, const uint64_t sequence)
	{
		WriteHeader(frame, T_spec::SPEC, now, sequence);
		T_spec::send_t::template Pack<typename T_spec::Payload>(frame, in);
	}

	/**
	 * Unpacks a message's frame into what its receiver holds until the step taking it, newest winning.
	 *
	 * @tparam T_message The message.
	 * @param frame The frame.
	 * @param[out] held What the receiver holds.
	 */
	template <class T_message>
	inline void Unpack(const uint8_t* const frame, held_t<typename T_message::Payload>& held)
	{
		T_message::take_t::Unpack(frame, held.payload);
		Hold(frame, held);
	}

	/**
	 * Where a node sends a message's frames: its link and the service on it.
	 *
	 * @tparam T_transport The link's type.
	 */
	template <Transport T_transport>
	struct port_t
	{
		T_transport& transport;
		size_t service;
	};

	/**
	 * The calc sending a message: on the cycles it is due, while its gates hold, it reads the sender's fields through the message's view and puts them in a frame on a link, or in a triple buffer for a task.
	 *
	 * @tparam T_spec The message as its node sends it.
	 */
	template <class T_spec>
	struct Send
	{
		/**
		 * Says whether the message goes this cycle.
		 *
		 * @param in The sender's view of the message.
		 * @param cycle The cycle.
		 *
		 * @return Whether it is the message's cycle and each of its gates is true.
		 */
		static constexpr bool Due(const typename T_spec::Inputs& in, const cycle_t& cycle)
		{
			return cycle.count % T_spec::DIVIDER == T_spec::SLOT && T_spec::gates_t::Open(in);
		}

		/**
		 * Sends the message's frame on a service when it is due.
		 *
		 * @param in The sender's view of the message.
		 * @param port The link and the service the frame goes on.
		 * @param cycle The cycle.
		 */
		template <Transport T_transport>
		static void Run(const typename T_spec::Inputs& in, const port_t<T_transport>& port, const cycle_t& cycle)
		{
			if (Due(in, cycle))
			{
				uint8_t frame[T_spec::SIZE];
				Pack<T_spec>(frame, in, cycle.now, cycle.count / T_spec::DIVIDER);
				port.transport.Send(port.service, frame, sizeof(frame));
			}
		}

		/**
		 * Publishes the message in a triple buffer when it is due, stamped with the time, so its reader takes one cycle's whole.
		 *
		 * @param in The sender's view of the message.
		 * @param[in,out] buffer The triple buffer between the node and its task.
		 * @param cycle The cycle.
		 */
		template <TripleBuffer T_buffer>
		static void Run(const typename T_spec::Inputs& in, T_buffer& buffer, const cycle_t& cycle)
		{
			if (Due(in, cycle))
			{
				stamped_t<typename T_spec::Payload>& slot = buffer.Back();
				slot.stamp = cycle.now;
				T_spec::send_t::Publish(slot.payload, in);
				buffer.Publish();
			}
		}
	};

	/**
	 * The calc taking a message: the newest that came since it last took one goes into the receiver's copies through the message's view and is counted in, the copies staying as they were when none came, then its receipt's connected clears when one was due and did not come.
	 *
	 * @tparam T_message The message.
	 */
	template <class T_message>
	struct Take
	{
		/**
		 * Gives the receipt a receiver's view of the message ends with.
		 *
		 * @param out The receiver's view of the message.
		 *
		 * @return The receipt's fields.
		 */
		static constexpr receipt_t Receipt(const typename T_message::Outputs& out)
		{
			constexpr size_t AT = T_message::take_t::SIZE;
			return { Get<AT>(out), Get<AT + 1>(out), Get<AT + 2>(out), Get<AT + 3>(out) };
		}

		/**
		 * Takes the frame the node holds, when one came.
		 *
		 * @param out The receiver's view of the message.
		 * @param[in,out] held The frame the node holds since it came.
		 * @param cycle The cycle.
		 */
		static void Run(const typename T_message::Outputs& out, held_t<typename T_message::Payload>& held, const cycle_t& cycle)
		{
			const receipt_t receipt = Receipt(out);
			if (Claim(held))
			{
				T_message::take_t::Take(out, held.payload);
				Taken(held, receipt, cycle.now);
			}
			Expect(receipt, cycle.now, T_message::PERIOD);
		}

		/**
		 * Takes the newest slot published in a triple buffer, when one was since the last taken.
		 *
		 * @param out The receiver's view of the message.
		 * @param[in,out] buffer The triple buffer between the node and its task.
		 * @param cycle The cycle.
		 */
		template <TripleBuffer T_buffer>
		static void Run(const typename T_message::Outputs& out, T_buffer& buffer, const cycle_t& cycle)
		{
			const receipt_t receipt = Receipt(out);
			if (buffer.Take())
			{
				const stamped_t<typename T_message::Payload>& slot = buffer.Front();
				T_message::take_t::Take(out, slot.payload);
				Taken(slot, receipt, cycle.now);
			}
			Expect(receipt, cycle.now, T_message::PERIOD);
		}
	};
}
