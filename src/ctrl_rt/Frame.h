#pragma once

#include "ctrl_rt/Time.h"
#include <array>
#include <bit>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <type_traits>

namespace Control
{
	static_assert(std::endian::native == std::endian::little, "frames are little-endian and packed by copying, so the host must be little-endian too");

	static_assert(sizeof(bool) == 1, "a bool goes as one byte, 0 or 1");

	/**
	 * What a frame carries, which the type in its header says.
	 */
	enum class frame_type_e : uint16_t
	{
		Devices = 1,
		Command = 2,
		MultiDevices = 3
	};

	/**
	 * A node's id as a header carries it: the node's place among the members of the model's node_id enum.
	 */
	using node_id_t = uint16_t;

	/**
	 * The four bytes every frame starts with, the last of them the format's version.
	 */
	inline constexpr uint8_t MAGIC[4] = { 'N', 'M', 'P', '1' };

	/**
	 * The serial of the vehicle the frames are of, which every header carries.
	 */
	inline constexpr uint32_t SERIAL = 1;

	/**
	 * The schema hash's length: sixteen bytes of MD5.
	 */
	inline constexpr size_t HASH_SIZE = 16;

	/**
	 * The schema fragment's length: the compressed schema is padded to a whole number of them.
	 */
	inline constexpr size_t FRAGMENT_SIZE = 16;

	/**
	 * The largest frame a transport carries: a UDP payload an Ethernet frame holds unfragmented, with room to spare.
	 */
	inline constexpr size_t MAX_FRAME = 1400;

	/**
	 * The header of a frame of devices, a telemetry's or a share's; every field is little-endian and sits on its own alignment, so a frame's first bytes are read as one of these in place.
	 */
	struct [[gnu::may_alias]] devices_header_t
	{
		uint8_t magic[4];
		frame_type_e type;
		node_id_t node;
		nano_t timestamp;
		uint32_t serial;
		uint16_t sequence;
		uint8_t atomic_idx;
		uint8_t atomic_count;
		uint32_t reserved;
		uint16_t fragment_idx;
		uint16_t fragment_count;
		uint8_t hash[HASH_SIZE];
		uint8_t fragment[FRAGMENT_SIZE];
	};

	/**
	 * The header's length, after which the payload's fields run end to end.
	 */
	inline constexpr size_t HEADER_SIZE = sizeof(devices_header_t);

	static_assert(HEADER_SIZE == 64 && alignof(devices_header_t) == 8, "a devices header is 64 bytes with no padding");
	static_assert(offsetof(devices_header_t, type) == 4 && offsetof(devices_header_t, node) == 6 && offsetof(devices_header_t, timestamp) == 8 && offsetof(devices_header_t, serial) == 16, "every frame starts with the same twenty bytes");
	static_assert(offsetof(devices_header_t, sequence) == 20 && offsetof(devices_header_t, atomic_idx) == 22 && offsetof(devices_header_t, atomic_count) == 23 && offsetof(devices_header_t, reserved) == 24, "a devices header's own fields start at byte 20");
	static_assert(offsetof(devices_header_t, fragment_idx) == 28 && offsetof(devices_header_t, fragment_count) == 30 && offsetof(devices_header_t, hash) == 32 && offsetof(devices_header_t, fragment) == 48, "a devices header ends with its schema's hash and fragment");

	/**
	 * A frame's bytes, aligned as its header is, for a buffer whose header is read in place.
	 *
	 * @tparam Size The frame's length in bytes.
	 */
	template <size_t Size>
	struct alignas(devices_header_t) frame_t
	{
		uint8_t bytes[Size];
	};

	/**
	 * A schema's MD5.
	 */
	using hash_t = std::array<uint8_t, HASH_SIZE>;

	/**
	 * What identifies a message's frames and sizes them: the sender, the schema's hash and stream, and the length of the header and the whole payload.
	 */
	struct frame_spec_t
	{
		node_id_t node;
		hash_t hash;
		const uint8_t* schema;
		uint16_t fragments;
		size_t size;
	};

	/**
	 * Writes the header of a message's frame: the sender, the time, a whole message's atomic place, and the schema fragment the sequence number picks.
	 *
	 * @param[out] frame The frame, at least HEADER_SIZE bytes and aligned as the header is.
	 * @param spec The message's spec.
	 * @param now The time the frame is stamped with.
	 * @param sequence The message's place in its run.
	 */
	inline void WriteHeader(uint8_t* const frame, const frame_spec_t& spec, const nano_t now, const uint64_t sequence)
	{
		const uint16_t fragment = static_cast<uint16_t>(sequence % spec.fragments);
		devices_header_t& header = *reinterpret_cast<devices_header_t*>(frame);
		memcpy(header.magic, MAGIC, sizeof(MAGIC));
		header.type = frame_type_e::Devices;
		header.node = spec.node;
		header.timestamp = now;
		header.serial = SERIAL;
		header.sequence = static_cast<uint16_t>(sequence);
		header.atomic_idx = 0;
		header.atomic_count = 1;
		header.reserved = 0;
		header.fragment_idx = fragment;
		header.fragment_count = spec.fragments;
		memcpy(header.hash, spec.hash.data(), HASH_SIZE);
		memcpy(header.fragment, &spec.schema[fragment * FRAGMENT_SIZE], FRAGMENT_SIZE);
	}

	/**
	 * Checks a frame is the whole of a message, from whichever node: its length, its magic, its type and its schema's hash.
	 *
	 * @param frame The frame, aligned as the header is.
	 * @param length The frame's length in bytes.
	 * @param hash The message's schema hash.
	 * @param size The message's frame length in bytes.
	 *
	 * @return true when the frame is the message's.
	 */
	inline bool Matches(const uint8_t* const frame, const size_t length, const hash_t& hash, const size_t size)
	{
		const devices_header_t& header = *reinterpret_cast<const devices_header_t*>(frame);
		return length == size &&
			memcmp(header.magic, MAGIC, sizeof(MAGIC)) == 0 &&
			header.type == frame_type_e::Devices &&
			memcmp(header.hash, hash.data(), HASH_SIZE) == 0;
	}

	inline nano_t Stamp(const uint8_t* const frame)
	{
		return reinterpret_cast<const devices_header_t*>(frame)->timestamp;
	}

	inline node_id_t Sender(const uint8_t* const frame)
	{
		return reinterpret_cast<const devices_header_t*>(frame)->node;
	}

	/**
	 * Writes a value into a frame, little-endian, as the bytes it holds.
	 *
	 * @param[out] at Where the value goes.
	 * @param value The value.
	 */
	template <typename T>
	inline void Put(uint8_t* const at, const T& value)
	{
		using E = std::remove_all_extents_t<T>;
		static_assert(std::is_arithmetic_v<E> || std::is_enum_v<E>, "a frame carries numbers, bools, enums and arrays of them");
		static_assert(!std::is_enum_v<E> || sizeof(E) == sizeof(uint32_t), "an enum goes as its u32 ordinal");
		memcpy(at, &value, sizeof(T));
	}

	/**
	 * Reads a value from a frame, little-endian; a bool is true for any byte but 0, so whatever a frame holds it reads a bool that is true or false.
	 *
	 * @param at Where the value is.
	 * @param[out] value The value.
	 */
	template <typename T>
	inline void Get(const uint8_t* const at, T& value)
	{
		using E = std::remove_all_extents_t<T>;
		static_assert(std::is_arithmetic_v<E> || std::is_enum_v<E>, "a frame carries numbers, bools, enums and arrays of them");
		static_assert(!std::is_enum_v<E> || sizeof(E) == sizeof(uint32_t), "an enum goes as its u32 ordinal");
		if constexpr (std::is_same_v<E, bool> && std::is_array_v<T>)
		{
			size_t offset = 0;
			for (auto& element : value)
			{
				Get(at + offset, element);
				offset += sizeof(element);
			}
		}
		else if constexpr (std::is_same_v<T, bool>)
		{
			value = at[0] != 0;
		}
		else
		{
			memcpy(&value, at, sizeof(T));
		}
	}
}
