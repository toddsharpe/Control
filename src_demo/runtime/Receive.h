#pragma once

#include "runtime/Command.h"
#include "runtime/Enum.h"
#include "runtime/Frame.h"
#include "runtime/Message.h"
#include "runtime/Tuple.h"
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace Control
{
	/**
	 * One command a node takes: where its value goes.
	 *
	 * @tparam T_command The command's tag: its type and HASH.
	 * @tparam VIEW The view it is taken through, a member of the node's views: its commands block's, or for one overriding a field, the view its writer's step writes it through.
	 * @tparam POS The place of the command's field in that view.
	 */
	template <class T_command, auto VIEW, size_t POS>
	struct Command
	{
		static constexpr uint32_t HASH = T_command::HASH;

		/**
		 * Takes the command's value from a frame into its field, when the frame carries a value it can hold.
		 *
		 * @param frame The frame.
		 * @param views The node's views.
		 *
		 * @return Whether the field took the value.
		 */
		template <typename T_views>
		static bool Take(const uint8_t* const frame, const T_views& views)
		{
			using type = typename T_command::type;
			type& value = Get<POS>(views.*VIEW);
			if constexpr (std::is_enum_v<type>)
				return TakeCommand(frame, value, static_cast<uint32_t>(ENUM_COUNT<type>));
			else
				return TakeCommand(frame, value);
		}
	};

	/**
	 * The rule of a service that takes the node's commands: a command frame for another node is ignored, one whose field takes its value is counted valid and accepted, and any other is counted invalid and rejected.
	 *
	 * @tparam NODE The address of the node's name as frames carry it.
	 * @tparam VIEW The node's commands block's view, a member of its views, whose last two fields count the valid and the invalid.
	 * @tparam T_commands Each command the node takes.
	 */
	template <auto NODE, auto VIEW, class... T_commands>
	struct Commands
	{
		template <typename T_inbox, typename T_views>
		static bool Receive(const uint8_t* const frame, const size_t length, T_inbox&, const T_views& views, rx_e& result)
		{
			if (!IsCommand(frame, length))
				return false;
			if (!IsFor(frame, *NODE))
			{
				result = rx_e::Ignored;
				return true;
			}

			constexpr size_t SIZE = std::remove_cvref_t<decltype(views.*VIEW)>::SIZE;
			const uint32_t hash = GetCommandHash(frame);
			if (((hash == T_commands::HASH && T_commands::Take(frame, views)) || ...))
			{
				Get<SIZE - 2>(views.*VIEW)++;
				result = rx_e::Accepted;
			}
			else
			{
				Get<SIZE - 1>(views.*VIEW)++;
				result = rx_e::Rejected;
			}
			return true;
		}
	};

	/**
	 * The rule of a service that carries commands to a node taking none: a command frame for another node is ignored, and one for this node is counted and rejected.
	 *
	 * @tparam NODE The address of the node's name as frames carry it.
	 */
	template <auto NODE>
	struct Refuse
	{
		template <typename T_inbox, typename T_views>
		static bool Receive(const uint8_t* const frame, const size_t length, T_inbox&, const T_views& views, rx_e& result)
		{
			if (!IsCommand(frame, length))
				return false;
			if (!IsFor(frame, *NODE))
			{
				result = rx_e::Ignored;
				return true;
			}
			Get<0>(views.Receiver_out)++;
			result = rx_e::Rejected;
			return true;
		}
	};

	/**
	 * The rule of a message the node takes: its frame is unpacked into what the node holds until the step taking it, and accepted.
	 *
	 * @tparam T_spec The message as its sender sends it.
	 * @tparam HELD Where the node holds it, a member of its inbox.
	 */
	template <class T_spec, auto HELD>
	struct Held
	{
		template <typename T_inbox, typename T_views>
		static bool Receive(const uint8_t* const frame, const size_t length, T_inbox& inbox, const T_views&, rx_e& result)
		{
			if (!Matches(frame, length, T_spec::SPEC))
				return false;
			Unpack<T_spec>(frame, inbox.*HELD);
			result = rx_e::Accepted;
			return true;
		}
	};

	/**
	 * The rule of the messages a service carries for other nodes: each one's frame is ignored.
	 *
	 * @tparam T_specs Each message as its sender sends it.
	 */
	template <class... T_specs>
	struct Left
	{
		template <typename T_inbox, typename T_views>
		static bool Receive(const uint8_t* const frame, const size_t length, T_inbox&, const T_views&, rx_e& result)
		{
			if (!(Matches(frame, length, T_specs::SPEC) || ...))
				return false;
			result = rx_e::Ignored;
			return true;
		}
	};

	/**
	 * What a node does with a frame that came in on one service: the first of its rules to know the frame decides, and a frame none knows is counted and rejected.
	 *
	 * @tparam SERVICE_INDEX The service's index.
	 * @tparam T_rules Each rule, in order: a Commands or Refuse, each Held, then a Left.
	 */
	template <size_t SERVICE_INDEX, class... T_rules>
	struct Handler
	{
		static constexpr size_t SERVICE = SERVICE_INDEX;

		template <typename T_inbox, typename T_views>
		static rx_e Receive([[maybe_unused]] const uint8_t* const frame, [[maybe_unused]] const size_t length, [[maybe_unused]] T_inbox& inbox, const T_views& views)
		{
			rx_e result = rx_e::Rejected;
			if ((T_rules::Receive(frame, length, inbox, views, result) || ...))
				return result;
			Get<0>(views.Receiver_out)++;
			return rx_e::Rejected;
		}
	};

	/**
	 * What a node does with each frame that comes in: the handler of the service it came in on takes it, and a frame on a service the node does not listen on is counted and rejected.
	 *
	 * @tparam T_handlers Each service's handler.
	 */
	template <class... T_handlers>
	struct Handlers
	{
		/**
		 * Takes one frame that came in on a service.
		 *
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 * @param service The index of the service it came in on.
		 * @param[in,out] inbox The frames the node holds until the steps taking them.
		 * @param views The node's views.
		 *
		 * @return Accepted when a message or command took it, Ignored when it was for another node, Rejected when nothing in the model sends it there.
		 */
		template <typename T_inbox, typename T_views>
		static rx_e Receive([[maybe_unused]] const uint8_t* const frame, [[maybe_unused]] const size_t length, [[maybe_unused]] const size_t service, [[maybe_unused]] T_inbox& inbox, const T_views& views)
		{
			rx_e result = rx_e::Rejected;
			if (((service == T_handlers::SERVICE && (result = T_handlers::Receive(frame, length, inbox, views), true)) || ...))
				return result;
			Get<0>(views.Receiver_out)++;
			return rx_e::Rejected;
		}
	};
}
