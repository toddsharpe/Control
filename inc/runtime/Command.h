#pragma once

#include "runtime/Error.h"
#include "runtime/Frame.h"
#include "runtime/Net.h"
#include "runtime/Platform.h"
#include "runtime/Time.h"
#include "runtime/Wire.h"
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <span>
#include <type_traits>

namespace Control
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
	 * The TypeCode a command frame gives a primitive; an enum travels as its u32 ordinal, as a field does.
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
	 * Packs a command frame from a command's hash and a value of its type.
	 *
	 * @tparam T The value's type, the command's own.
	 * @param[out] frame The frame.
	 * @param node The node the command is for.
	 * @param hash The CRC-32 of the command's name.
	 * @param value The value.
	 * @param now The time the frame is stamped with.
	 */
	template <typename T>
	inline void PackCommand(uint8_t (&frame)[COMMAND_SIZE], const node_name_t& node, const uint32_t hash, const T value, const nano_t now)
	{
		memset(frame, 0, sizeof(frame));
		frame[0] = static_cast<uint8_t>(frame_type_e::Command);
		memcpy(&frame[NODE_OFFSET], node.data(), NODE_SIZE);
		Put(&frame[STAMP_OFFSET], now);
		Put(&frame[COMMAND_HASH_OFFSET], hash);
		frame[COMMAND_CODE_OFFSET] = TypeCode<T>();
		Put(&frame[COMMAND_VALUE_OFFSET], value);
	}

	struct command_t
	{
		template <typename T>
			requires(!std::is_enum_v<T>)
		constexpr command_t(const uint32_t hash, T& field) :
			field(&field),
			hash(hash),
			count(0),
			code(TypeCode<T>())
		{
		}

		template <typename T>
			requires std::is_enum_v<T>
		constexpr command_t(const uint32_t hash, T& field, const uint16_t count) :
			field(&field),
			hash(hash),
			count(count),
			code(TypeCode<T>())
		{
		}

		void* field;
		uint32_t hash;
		uint16_t count;
		uint8_t code;
	};

	struct Commands
	{
		struct Inputs
		{
		};

		struct Outputs
		{
			std::span<const command_t> Table;
			struct Receipt_t
			{
				uint32_t& valid;
				uint32_t& invalid;
			} Receipt;
			uint32_t& Rejected;
		};

		struct Params
		{
			node_name_t Node;
			Net::endpoint_t Service;
			size_t Frames;
		};

		template <Params param>
		static bool Init(const Inputs&, const Outputs&)
		{
			static constexpr Net::endpoint_t ENDPOINT = param.Service;
			RET_IF_NOT(udp<param>.Init(ENDPOINT, param.Frames * COMMAND_SIZE), false);
			return true;
		}

		template <Params param>
		static void Run(const Inputs&, const Outputs& out)
		{
			static constexpr node_name_t NODE = param.Node;
			uint8_t frame[MAX_FRAME];
			for (size_t i = 0; i < param.Frames; i++)
			{
				const size_t length = udp<param>.Read(frame, sizeof(frame));
				if (length == 0)
					break;
				if (!IsCommand(frame, length))
				{
					out.Rejected++;
					continue;
				}
				if (!IsFor(frame, NODE))
					continue;

				if (Take(frame, out.Table))
					out.Receipt.valid++;
				else
					out.Receipt.invalid++;
			}
		}

	private:
		template <typename T>
		static bool Store(const uint8_t* const frame, const command_t& command)
		{
			T value;
			if (!TakeCommand(frame, value))
				return false;
			if constexpr (std::is_integral_v<T>)
			{
				if (command.count != 0 && static_cast<uint64_t>(value) >= command.count)
					return false;
			}

			memcpy(command.field, &value, sizeof(value));
			return true;
		}

		static bool Take(const uint8_t* const frame, const std::span<const command_t> table)
		{
			const uint32_t hash = GetCommandHash(frame);
			for (const command_t& command : table)
			{
				if (command.hash != hash)
					continue;

				switch (command.code)
				{
					case TypeCode<bool>():
						return Store<bool>(frame, command);
					case TypeCode<uint8_t>():
						return Store<uint8_t>(frame, command);
					case TypeCode<uint16_t>():
						return Store<uint16_t>(frame, command);
					case TypeCode<uint32_t>():
						return Store<uint32_t>(frame, command);
					case TypeCode<uint64_t>():
						return Store<uint64_t>(frame, command);
					case TypeCode<int8_t>():
						return Store<int8_t>(frame, command);
					case TypeCode<int16_t>():
						return Store<int16_t>(frame, command);
					case TypeCode<int32_t>():
						return Store<int32_t>(frame, command);
					case TypeCode<int64_t>():
						return Store<int64_t>(frame, command);
					case TypeCode<float>():
						return Store<float>(frame, command);
					case TypeCode<double>():
						return Store<double>(frame, command);
					default:
						return false;
				}
			}
			return false;
		}

		template <Params param>
		static inline Platform::UdpRx udp;
	};
}
