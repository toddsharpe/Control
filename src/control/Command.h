#pragma once

#include "control/Frame.h"
#include "control/Time.h"
#include "control/Transport.h"
#include "control/Wire.h"
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <type_traits>

namespace control
{
	/**
	 * The offset of the CRC-32 of the command's name, a u32: the first of the command frame's own fields.
	 */
	inline constexpr size_t COMMAND_HASH_OFFSET = 16;

	/**
	 * The offset of the value's TypeCode, a u8 before three bytes of padding.
	 */
	inline constexpr size_t COMMAND_CODE_OFFSET = 20;

	/**
	 * The value's offset, right after the header.
	 */
	inline constexpr size_t COMMAND_VALUE_OFFSET = 24;

	/**
	 * A command frame's length: every frame carries eight bytes of value, a narrower one zero-extended.
	 */
	inline constexpr size_t COMMAND_SIZE = 32;

	/**
	 * The TypeCode a command frame gives a primitive, in Nighthawk's order; an enum travels as its u32 ordinal, as a field does.
	 *
	 * @tparam T The primitive or enum.
	 *
	 * @return The code.
	 */
	template <typename T>
	consteval uint8_t TypeCode()
	{
		if constexpr (std::is_enum_v<T>)
			return TypeCode<std::underlying_type_t<T>>();
		else if constexpr (std::is_same_v<T, bool>)
			return 0;
		else if constexpr (std::is_same_v<T, uint8_t>)
			return 1;
		else if constexpr (std::is_same_v<T, uint16_t>)
			return 2;
		else if constexpr (std::is_same_v<T, uint32_t>)
			return 3;
		else if constexpr (std::is_same_v<T, uint64_t>)
			return 4;
		else if constexpr (std::is_same_v<T, int8_t>)
			return 5;
		else if constexpr (std::is_same_v<T, int16_t>)
			return 6;
		else if constexpr (std::is_same_v<T, int32_t>)
			return 7;
		else if constexpr (std::is_same_v<T, int64_t>)
			return 8;
		else if constexpr (std::is_same_v<T, float>)
			return 9;
		else
		{
			static_assert(std::is_same_v<T, double>, "a command is one primitive");
			return 10;
		}
	}

	/**
	 * Checks a frame is a whole command, for whichever node.
	 *
	 * @param frame The frame.
	 * @param length The frame's length in bytes.
	 *
	 * @return true when the frame is a command.
	 */
	inline bool IsCommand(const uint8_t* const frame, const size_t length)
	{
		return length == COMMAND_SIZE && frame[0] == static_cast<uint8_t>(frame_type_e::Command);
	}

	/**
	 * Checks the node a frame's header names: the commanded node in a command, the sender in any other.
	 *
	 * @param frame The frame.
	 * @param node The node's name as the header carries it.
	 *
	 * @return true when the header names the node.
	 */
	inline bool IsFor(const uint8_t* const frame, const node_name_t& node)
	{
		return memcmp(&frame[NODE_OFFSET], node.data(), NODE_SIZE) == 0;
	}

	/**
	 * Reads the CRC-32 of the name of the command a frame sets.
	 *
	 * @param frame The command frame.
	 *
	 * @return The hash.
	 */
	inline uint32_t GetCommandHash(const uint8_t* const frame)
	{
		uint32_t hash;
		Get(&frame[COMMAND_HASH_OFFSET], hash);
		return hash;
	}

	/**
	 * Takes a command's value when the sender agrees on its type and, for a float, it is a number.
	 *
	 * @param frame The command frame.
	 * @param[out] value The value, left alone when refused.
	 *
	 * @return false when the type disagrees or a float is NaN or infinite.
	 */
	template <typename T>
		requires(!std::is_enum_v<T>)
	inline bool TakeCommand(const uint8_t* const frame, T& value)
	{
		if (frame[COMMAND_CODE_OFFSET] != TypeCode<T>())
			return false;

		T taken;
		Get(&frame[COMMAND_VALUE_OFFSET], taken);
		if constexpr (std::is_floating_point_v<T>)
		{
			if (!std::isfinite(taken))
				return false;
		}

		value = taken;
		return true;
	}

	/**
	 * Takes an enum command's value when the sender sends it as an ordinal and the ordinal names one of the enum's members.
	 *
	 * @param frame The command frame.
	 * @param[out] value The value, left alone when refused.
	 * @param count How many members the enum has.
	 *
	 * @return false when the type disagrees or the ordinal is past the last member.
	 */
	template <typename T>
		requires std::is_enum_v<T>
	inline bool TakeCommand(const uint8_t* const frame, T& value, const uint32_t count)
	{
		std::underlying_type_t<T> ordinal;
		if (!TakeCommand(frame, ordinal) || ordinal >= count)
			return false;

		value = static_cast<T>(ordinal);
		return true;
	}

	/**
	 * Packs a command frame from a generated command tag and a value of its type.
	 *
	 * @tparam T_command The tag, with type, HASH and NODE_NAME.
	 * @param[out] frame The frame.
	 * @param value The value.
	 * @param now The time the frame is stamped with.
	 */
	template <class T_command>
	inline void PackCommand(uint8_t (&frame)[COMMAND_SIZE], const typename T_command::type value, const nano_t now)
	{
		memset(frame, 0, sizeof(frame));
		frame[0] = static_cast<uint8_t>(frame_type_e::Command);
		memcpy(&frame[NODE_OFFSET], T_command::NODE_NAME.data(), NODE_SIZE);
		Put(&frame[STAMP_OFFSET], now);
		Put(&frame[COMMAND_HASH_OFFSET], T_command::HASH);
		frame[COMMAND_CODE_OFFSET] = TypeCode<typename T_command::type>();
		Put(&frame[COMMAND_VALUE_OFFSET], value);
	}

	/**
	 * Sends a command to the node its tag names, on the service its commands go on.
	 *
	 * @tparam T_command The tag, with type, HASH, SERVICE and NODE_NAME.
	 * @tparam T_transport The link's type.
	 * @param transport The link the frame goes out on.
	 * @param value The value.
	 * @param now The time the frame is stamped with.
	 *
	 * @return false when the frame could not be sent.
	 */
	template <class T_command, Transport T_transport>
	inline bool SendCommand(T_transport& transport, const typename T_command::type value, const nano_t now)
	{
		uint8_t frame[COMMAND_SIZE];
		PackCommand<T_command>(frame, value, now);
		return transport.Send(T_command::SERVICE, frame, sizeof(frame));
	}
}
