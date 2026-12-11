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
	 * The first byte of every frame, which says what follows.
	 */
	enum class frame_type_e : uint8_t
	{
		Telemetry = 0,
		Console = 1,
		Command = 2
	};

	/**
	 * The node name's offset in every frame, after the type byte.
	 */
	inline constexpr size_t NODE_OFFSET = 1;

	/**
	 * The node name's length: seven bytes, zero-padded.
	 */
	inline constexpr size_t NODE_SIZE = 7;

	/**
	 * The timestamp's offset in every frame: an i64 of the sender's time.
	 */
	inline constexpr size_t STAMP_OFFSET = 8;

	/**
	 * The schema fragment's index's offset, a u16.
	 */
	inline constexpr size_t INDEX_OFFSET = 16;

	/**
	 * The schema fragment count's offset, a u16.
	 */
	inline constexpr size_t COUNT_OFFSET = 18;

	/**
	 * The schema hash's offset: sixteen bytes of MD5.
	 */
	inline constexpr size_t HASH_OFFSET = 20;

	/**
	 * The schema hash's length.
	 */
	inline constexpr size_t HASH_SIZE = 16;

	/**
	 * The schema fragment's offset.
	 */
	inline constexpr size_t FRAGMENT_OFFSET = 36;

	/**
	 * The schema fragment's length: the compressed schema is padded to a whole number of them.
	 */
	inline constexpr size_t FRAGMENT_SIZE = 16;

	/**
	 * The header's length, after which the payload's fields run end to end.
	 */
	inline constexpr size_t HEADER_SIZE = 52;

	/**
	 * The largest frame a transport carries: a UDP payload an Ethernet frame holds unfragmented.
	 */
	inline constexpr size_t MAX_FRAME = 1472;

	/**
	 * A node's name as a header carries it.
	 */
	using node_name_t = std::array<uint8_t, NODE_SIZE>;

	/**
	 * A schema's MD5.
	 */
	using hash_t = std::array<uint8_t, HASH_SIZE>;

	/**
	 * What identifies a message's frames and sizes them: the sender, the schema's hash and stream, and the length.
	 */
	struct frame_spec_t
	{
		node_name_t node;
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
	 * Writes a frame's header: the type, the sender, the time, and the schema fragment the sequence number picks.
	 *
	 * @param[out] frame The frame, at least HEADER_SIZE bytes.
	 * @param spec The message's spec.
	 * @param now The time the frame is stamped with.
	 * @param sequence The frame's place in its message's run.
	 */
	inline void WriteHeader(uint8_t* const frame, const frame_spec_t& spec, const nano_t now, const uint64_t sequence)
	{
		const uint16_t index = static_cast<uint16_t>(sequence % spec.fragments);
		frame[0] = static_cast<uint8_t>(frame_type_e::Telemetry);
		memcpy(&frame[NODE_OFFSET], spec.node.data(), NODE_SIZE);
		Put(&frame[STAMP_OFFSET], now);
		Put(&frame[INDEX_OFFSET], index);
		Put(&frame[COUNT_OFFSET], spec.fragments);
		memcpy(&frame[HASH_OFFSET], spec.hash.data(), HASH_SIZE);
		memcpy(&frame[FRAGMENT_OFFSET], &spec.schema[index * FRAGMENT_SIZE], FRAGMENT_SIZE);
	}

	/**
	 * Checks a frame is one of a message's: its length, its type, its sender and its schema's hash.
	 *
	 * @param frame The frame.
	 * @param length The frame's length in bytes.
	 * @param spec The message's spec.
	 *
	 * @return true when the frame is the message's.
	 */
	inline bool Matches(const uint8_t* const frame, const size_t length, const frame_spec_t& spec)
	{
		return length == spec.size &&
			frame[0] == static_cast<uint8_t>(frame_type_e::Telemetry) &&
			memcmp(&frame[NODE_OFFSET], spec.node.data(), NODE_SIZE) == 0 &&
			memcmp(&frame[HASH_OFFSET], spec.hash.data(), HASH_SIZE) == 0;
	}

	/**
	 * Reads the time a frame's sender stamped it with.
	 *
	 * @param frame The frame.
	 *
	 * @return The stamp.
	 */
	inline nano_t GetStamp(const uint8_t* const frame)
	{
		nano_t stamp;
		Get(&frame[STAMP_OFFSET], stamp);
		return stamp;
	}

	/**
	 * Counts a message's valid frame in: one more received, when it arrived and when it was sent, and connected.
	 *
	 * @tparam T_receipt The generated receipt, with Count, Time, Stamp and Connected.
	 * @param frame The frame.
	 * @param[in,out] receipt The receipt.
	 * @param now The time it arrived.
	 */
	template <typename T_receipt>
	inline void Received(const uint8_t* const frame, T_receipt& receipt, const nano_t now)
	{
		receipt.count++;
		receipt.time = now;
		receipt.stamp = GetStamp(frame);
		receipt.connected = true;
	}
}
