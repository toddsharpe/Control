#pragma once

#include "runtime/Calc.h"
#include "runtime/Command.h"
#include "runtime/Dispatch.h"
#include "runtime/Frame.h"
#include "runtime/Message.h"
#include "runtime/Place.h"
#include "runtime/Print.h"
#include "runtime/Time.h"
#include "runtime/Wire.h"
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <type_traits>

namespace Control
{
	/**
	 * One scalar a round trip sets before it packs a frame, to a value unlike its default.
	 *
	 * @tparam T_place The scalar's place in the sender's fields.
	 * @tparam VALUE The value.
	 */
	template <class T_place, auto VALUE>
	struct Value
	{
		template <typename T_state, typename T_inputs>
		static constexpr void Set(T_state& state, T_inputs& in)
		{
			T_place::Bind(state, in, in) = VALUE;
		}
	};

	/**
	 * The scalars a round trip sets before it packs a frame.
	 *
	 * @tparam T_values Each scalar and its value.
	 */
	template <class... T_values>
	struct Values
	{
		template <typename T_state, typename T_inputs>
		static constexpr void Set([[maybe_unused]] T_state& state, [[maybe_unused]] T_inputs& in)
		{
			(T_values::Set(state, in), ...);
		}
	};

	/**
	 * A field a message carries and the receiver's copy of it, which a round trip compares.
	 *
	 * @tparam T The field's type, which each is compared as, a record holding fields beside its members as the record alone.
	 * @tparam T_copy The copy's place in the receiver's fields.
	 * @tparam T_field The field's place in the sender's fields.
	 */
	template <typename T, class T_copy, class T_field>
	struct Pair
	{
		template <typename T_state, typename T_inputs, typename T_out_state, typename T_out>
		static bool Matches(T_state& state, T_inputs& in, T_out_state& out_state, T_out& out)
		{
			return Same<T>(T_copy::Bind(out_state, out, out), T_field::Bind(state, in, in));
		}
	};

	/**
	 * The fields a message carries, each with the receiver's copy of it.
	 *
	 * @tparam T_pairs Each field and its copy.
	 */
	template <class... T_pairs>
	struct Pairs
	{
		/**
		 * Counts the fields whose copies differ from them.
		 *
		 * @param state The sender's own fields.
		 * @param in The sender's inputs.
		 * @param out_state The receiver's own fields.
		 * @param out The receiver's inputs.
		 *
		 * @return How many differ.
		 */
		template <typename T_state, typename T_inputs, typename T_out_state, typename T_out>
		static int Differ([[maybe_unused]] T_state& state, [[maybe_unused]] T_inputs& in, [[maybe_unused]] T_out_state& out_state, [[maybe_unused]] T_out& out)
		{
			return (0 + ... + (T_pairs::Matches(state, in, out_state, out) ? 0 : 1));
		}
	};

	/**
	 * A check of one message for one receiver: packs it from values unlike every default, receives it, takes it, and compares each field with the receiver's copy and its receipt with the times given.
	 *
	 * @tparam T_sender The sender's data.
	 * @tparam T_receiver The receiver's data.
	 * @tparam T_spec The message as its sender sends it.
	 * @tparam SEND The sender's view of the message, a member of its views.
	 * @tparam TAKE The receiver's view of the message, a member of its views.
	 * @tparam HELD Where the receiver holds the message, a member of its inbox.
	 * @tparam SERVICE The index of the service the message reaches the receiver on.
	 * @tparam T_values The scalars it sets, a Values.
	 * @tparam T_pairs The fields it compares, a Pairs.
	 * @tparam T_receipt The place of the message's receipt in the receiver's fields.
	 */
	template <class T_sender, class T_receiver, class T_spec, auto SEND, auto TAKE, auto HELD, size_t SERVICE, class T_values, class T_pairs, class T_receipt>
	struct MessageTrip
	{
		/**
		 * Runs the check.
		 *
		 * @param sent The time the frame is stamped with.
		 * @param arrived The time the receiver takes it.
		 *
		 * @return The checks that failed, 0 when every one passed.
		 */
		static int Run(const nano_t sent, const nano_t arrived)
		{
			typename T_sender::state_t state{};
			typename T_sender::inputs_t in{};
			T_values::Set(state, in);
			const Bound<typename T_sender::views_t> views(state, in);
			uint8_t frame[T_spec::SIZE];
			Pack<T_spec>(frame, views.*SEND, sent, 0);

			typename T_receiver::state_t out_state{};
			typename T_receiver::inputs_t out{};
			const Bound<typename T_receiver::views_t> out_views(out_state, out);
			typename T_receiver::inbox_t inbox{};
			int failures = 0;
			if (Dispatch<T_receiver>::Receive(frame, sizeof(frame), SERVICE, inbox, out_views) != rx_e::Accepted)
				failures++;
			const cycle_t cycle = { arrived, T_receiver::PERIOD, 0 };
			Take<T_spec>::Run(out_views.*TAKE, inbox.*HELD, cycle);
			failures += T_pairs::Differ(state, in, out_state, out);
			const auto& receipt = T_receipt::Bind(out_state, out, out);
			if (receipt.count != 1 || receipt.time != arrived || receipt.stamp != sent || !receipt.connected)
				failures++;
			if (failures != 0)
			{
				std::printf("RoundTrip: %s to %s: ", T_spec::NAME, T_receiver::NAME);
				Print(failures);
				std::printf(" checks failed\n");
			}
			return failures;
		}
	};

	/**
	 * A check of one command of a node: packs it with a value unlike its default, and sees the node take it.
	 *
	 * @tparam T_node The node's data.
	 * @tparam T_command The command's tag as the node takes it.
	 * @tparam VALUE The value.
	 * @tparam T_place The place of the command's field in the node's fields.
	 * @tparam T_valid The place of the node's count of valid commands in its fields.
	 */
	template <class T_node, class T_command, auto VALUE, class T_place, class T_valid>
	struct CommandTrip
	{
		/**
		 * Runs the check.
		 *
		 * @param sent The time the frame is stamped with.
		 *
		 * @return The checks that failed, 0 when every one passed.
		 */
		static int Run(const nano_t sent, const nano_t)
		{
			const typename T_command::type value = VALUE;
			uint8_t frame[COMMAND_SIZE];
			PackCommand<T_command>(frame, value, sent);

			typename T_node::state_t state{};
			typename T_node::inputs_t in{};
			const Bound<typename T_node::views_t> views(state, in);
			typename T_node::inbox_t inbox{};
			int failures = 0;
			if (Dispatch<T_node>::Receive(frame, sizeof(frame), T_command::SERVICE, inbox, views) != rx_e::Accepted)
				failures++;
			if (T_place::Bind(state, in, in) != value || T_valid::Bind(state, in, in) != 1)
				failures++;
			if (failures != 0)
			{
				std::printf("RoundTrip: %s's %s: ", T_node::NAME, T_command::NAME);
				Print(failures);
				std::printf(" checks failed\n");
			}
			return failures;
		}
	};

	/**
	 * The round trips of a model, a check per message and receiver and per command, which generated data lists so every one is exercised by construction.
	 *
	 * @tparam SENT The time each trip stamps its frame with.
	 * @tparam ARRIVED The time each trip says the frame arrived.
	 * @tparam T_trips Each trip.
	 */
	template <nano_t SENT, nano_t ARRIVED, class... T_trips>
	struct Trips
	{
		/**
		 * Runs every message's and command's round trip.
		 *
		 * @return The checks that failed, 0 when every one passed.
		 */
		static int Run()
		{
			return (0 + ... + T_trips::Run(SENT, ARRIVED));
		}
	};
}
