#pragma once

#include "runtime/Time.h"
#include "runtime/Wire.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace Control
{
	/**
	 * What a frame carries, which the type in its header says.
	 */
	enum class frame_type_e : uint16_t
	{
		Invalid = 0,
		Devices = 1,
		Command = 2,
		MultiDevices = 3,
		FileStream = 4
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
	 * What taking a frame did: taken, left as another node's, or refused as nothing the model sends.
	 */
	enum class rx_e
	{
		Accepted,
		Ignored,
		Rejected
	};

	/**
	 * Views a frame's first bytes as a devices header.
	 *
	 * @param frame The frame, at least HEADER_SIZE bytes and aligned as the header is.
	 *
	 * @return The header.
	 */
	inline devices_header_t& Header(uint8_t* const frame)
	{
		return *reinterpret_cast<devices_header_t*>(frame);
	}

	/**
	 * Views a received frame's first bytes as a devices header.
	 *
	 * @param frame The frame, at least HEADER_SIZE bytes and aligned as the header is.
	 *
	 * @return The header.
	 */
	inline const devices_header_t& Header(const uint8_t* const frame)
	{
		return *reinterpret_cast<const devices_header_t*>(frame);
	}

	/**
	 * Writes the header of one frame of a message: the sender, the time, the frame's place in its atomic set, and the schema fragment the sequence number picks.
	 *
	 * @param[out] frame The frame, at least HEADER_SIZE bytes and aligned as the header is.
	 * @param spec The message's spec.
	 * @param now The time the frame is stamped with.
	 * @param sequence The message's place in its run, which every frame of one atomic set shares.
	 * @param index The frame's place in its atomic set.
	 * @param count How many frames the atomic set has: one for a message that goes whole.
	 */
	inline void WriteHeader(uint8_t* const frame, const frame_spec_t& spec, const nano_t now, const uint64_t sequence, const uint8_t index = 0, const uint8_t count = 1)
	{
		const uint16_t fragment = static_cast<uint16_t>((sequence * count + index) % spec.fragments);
		devices_header_t& header = Header(frame);
		memcpy(header.magic, MAGIC, sizeof(MAGIC));
		header.type = frame_type_e::Devices;
		header.node = spec.node;
		header.timestamp = now;
		header.serial = SERIAL;
		header.sequence = static_cast<uint16_t>(sequence);
		header.atomic_idx = index;
		header.atomic_count = count;
		header.reserved = 0;
		header.fragment_idx = fragment;
		header.fragment_count = spec.fragments;
		memcpy(header.hash, spec.hash.data(), HASH_SIZE);
		memcpy(header.fragment, &spec.schema[fragment * FRAGMENT_SIZE], FRAGMENT_SIZE);
	}

	/**
	 * Checks a frame is the whole of a message: its length, its magic, its type, its sender and its schema's hash.
	 *
	 * @param frame The frame, aligned as the header is.
	 * @param length The frame's length in bytes.
	 * @param spec The message's spec.
	 *
	 * @return true when the frame is the message's.
	 */
	inline bool Matches(const uint8_t* const frame, const size_t length, const frame_spec_t& spec)
	{
		const devices_header_t& header = Header(frame);
		return length == spec.size &&
			memcmp(header.magic, MAGIC, sizeof(MAGIC)) == 0 &&
			header.type == frame_type_e::Devices &&
			header.node == spec.node &&
			memcmp(header.hash, spec.hash.data(), HASH_SIZE) == 0;
	}

	/**
	 * Reads the time a frame's sender stamped it with.
	 *
	 * @param frame The frame, aligned as the header is.
	 *
	 * @return The stamp.
	 */
	inline nano_t GetStamp(const uint8_t* const frame)
	{
		return Header(frame).timestamp;
	}

	/**
	 * Checks a message's gates, which ctrlgen renders as Gate for a message whose file lists any; a message with none is always open.
	 *
	 * @tparam M The message as ctrlgen renders it.
	 * @param in The fields the message's sender reads.
	 *
	 * @return true when every gate is true.
	 */
	template <typename M>
	inline bool Open(const typename M::Sent& in)
	{
		if constexpr (requires { M::Gate(in); })
			return M::Gate(in);
		else
			return true;
	}
}
