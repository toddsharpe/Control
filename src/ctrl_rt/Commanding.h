#pragma once

#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Platform.h"
#include "ctrl_rt/Time.h"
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

	template <typename T>
		requires std::is_enum_v<T>
	inline bool TakeCommand(const command_frame_t& frame, T& value, const T end)
	{
		std::underlying_type_t<T> ordinal;
		if (!TakeCommand(frame, ordinal) || ordinal >= static_cast<std::underlying_type_t<T>>(end))
			return false;

		value = static_cast<T>(ordinal);
		return true;
	}

	inline bool TakeCommand(const command_frame_t& frame, const std::span<const command_t> table)
	{
		const auto store = [&frame]<typename T>(const command_t& command, T value)
		{
			if (!TakeCommand(frame, value))
				return false;
			if constexpr (std::is_integral_v<T>)
			{
				if (command.count != 0 && static_cast<uint64_t>(value) >= command.count)
					return false;
			}

			memcpy(command.field, &value, sizeof(value));
			return true;
		};

		for (const command_t& command : table)
		{
			if (command.hash != frame.hash)
				continue;

			switch (command.code)
			{
				case TypeCode<bool>():
					return store(command, bool{});
				case TypeCode<uint8_t>():
					return store(command, uint8_t{});
				case TypeCode<uint16_t>():
					return store(command, uint16_t{});
				case TypeCode<uint32_t>():
					return store(command, uint32_t{});
				case TypeCode<uint64_t>():
					return store(command, uint64_t{});
				case TypeCode<int8_t>():
					return store(command, int8_t{});
				case TypeCode<int16_t>():
					return store(command, int16_t{});
				case TypeCode<int32_t>():
					return store(command, int32_t{});
				case TypeCode<int64_t>():
					return store(command, int64_t{});
				case TypeCode<float>():
					return store(command, float{});
				case TypeCode<double>():
					return store(command, double{});
				default:
					return false;
			}
		}
		return false;
	}

	enum class command_read_e : uint8_t
	{
		None,
		Rejected,
		Command
	};

	inline command_read_e ReadCommand(Platform::UdpRx& udp, command_frame_t& command)
	{
		alignas(command_frame_t) uint8_t frame[MAX_FRAME];
		const size_t length = udp.Read(frame, sizeof(frame));
		if (length == 0)
			return command_read_e::None;
		if (!IsCommand(frame, length))
			return command_read_e::Rejected;

		memcpy(&command, frame, COMMAND_SIZE);
		return command_read_e::Command;
	}
}
