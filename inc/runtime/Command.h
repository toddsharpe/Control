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
	 * A command frame, whole; every field is little-endian and sits on its own alignment, so a frame's bytes are read as one of these in place.
	 */
	struct [[gnu::may_alias]] command_frame_t
	{
		uint8_t magic[4];
		frame_type_e type;
		node_id_t node;
		nano_t timestamp;
		uint32_t serial;
		uint16_t sequence;
		uint8_t code;
		uint8_t reserved;
		uint64_t hash;
		uint8_t value[8];
	};

	/**
	 * A command frame's length: every frame carries eight bytes of value, a narrower one zero-extended.
	 */
	inline constexpr size_t COMMAND_SIZE = sizeof(command_frame_t);

	static_assert(COMMAND_SIZE == 40 && alignof(command_frame_t) == 8, "a command frame is 40 bytes with no padding");
	static_assert(offsetof(command_frame_t, type) == 4 && offsetof(command_frame_t, node) == 6 && offsetof(command_frame_t, timestamp) == 8 && offsetof(command_frame_t, serial) == 16, "every frame starts with the same twenty bytes");
	static_assert(offsetof(command_frame_t, sequence) == 20 && offsetof(command_frame_t, code) == 22 && offsetof(command_frame_t, reserved) == 23 && offsetof(command_frame_t, hash) == 24 && offsetof(command_frame_t, value) == 32, "a command frame's own fields start at byte 20");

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
	 * @param frame The frame, aligned as a command frame is.
	 * @param length The frame's length in bytes.
	 *
	 * @return true when the frame is a command.
	 */
	inline bool IsCommand(const uint8_t* const frame, const size_t length)
	{
		const command_frame_t& command = *reinterpret_cast<const command_frame_t*>(frame);
		return length == COMMAND_SIZE && memcmp(command.magic, MAGIC, sizeof(MAGIC)) == 0 && command.type == frame_type_e::Command;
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
	inline bool TakeCommand(const command_frame_t& frame, T& value)
	{
		if (frame.code != TypeCode<T>())
			return false;

		T taken;
		Get(frame.value, taken);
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
	inline bool TakeCommand(const command_frame_t& frame, T& value, const uint32_t count)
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
	 * @param hash The command's hash: the first eight bytes of the MD5 of its name, as a little-endian u64.
	 * @param value The value.
	 * @param now The time the frame is stamped with.
	 * @param sequence The frame's place among the commands its sender has sent.
	 */
	template <typename T>
	inline void PackCommand(command_frame_t& frame, const node_id_t node, const uint64_t hash, const T value, const nano_t now, const uint16_t sequence = 0)
	{
		frame = {};
		memcpy(frame.magic, MAGIC, sizeof(MAGIC));
		frame.type = frame_type_e::Command;
		frame.node = node;
		frame.timestamp = now;
		frame.serial = SERIAL;
		frame.sequence = sequence;
		frame.code = TypeCode<T>();
		frame.hash = hash;
		Put(frame.value, value);
	}

	struct command_t
	{
		template <typename T>
			requires(!std::is_enum_v<T>)
		constexpr command_t(const uint64_t hash, T& field) :
			hash(hash),
			field(&field),
			count(0),
			code(TypeCode<T>())
		{
		}

		template <typename T>
			requires std::is_enum_v<T>
		constexpr command_t(const uint64_t hash, T& field, const uint16_t count) :
			hash(hash),
			field(&field),
			count(count),
			code(TypeCode<T>())
		{
		}

		uint64_t hash;
		void* field;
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
			node_id_t Node;
			Net::endpoint_t Service;
			size_t Frames;
		};

		template <Params param>
		static bool Init(const Inputs&, const Outputs&)
		{
			static constexpr Net::endpoint_t ENDPOINT = param.Service;
			RET_IF_NOT(udp<param>.Init(ENDPOINT, param.Frames, COMMAND_SIZE), false);
			return true;
		}

		template <Params param>
		static void Run(const Inputs&, const Outputs& out)
		{
			alignas(command_frame_t) uint8_t frame[MAX_FRAME];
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

				const command_frame_t& command = *reinterpret_cast<const command_frame_t*>(frame);
				if (command.node != param.Node)
					continue;

				if (Take(command, out.Table))
					out.Receipt.valid++;
				else
					out.Receipt.invalid++;
			}
		}

	private:
		template <typename T>
		static bool Store(const command_frame_t& frame, const command_t& command)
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

		static bool Take(const command_frame_t& frame, const std::span<const command_t> table)
		{
			for (const command_t& command : table)
			{
				if (command.hash != frame.hash)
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
