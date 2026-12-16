#pragma once

#include "runtime/Frame.h"
#include "runtime/Time.h"
#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <string_view>

namespace Control
{
	/**
	 * The most bytes of a file's name a header carries; a shorter name is padded with zeros and one of this length has no zero after it.
	 */
	inline constexpr size_t FILE_NAME_SIZE = 28;

	/**
	 * The header of a frame of a file stream, the bytes of one file from one offset on; every field is little-endian and sits on its own alignment, so a frame's first bytes are read as one of these in place.
	 */
	struct [[gnu::may_alias]] file_header_t
	{
		uint8_t magic[4];
		frame_type_e type;
		node_id_t node;
		nano_t timestamp;
		uint32_t serial;
		char name[FILE_NAME_SIZE];
		uint64_t offset;
		uint64_t length;
	};

	/**
	 * The header's length, after which the file's bytes run to the frame's end.
	 */
	inline constexpr size_t FILE_HEADER_SIZE = sizeof(file_header_t);

	static_assert(FILE_HEADER_SIZE == 64 && alignof(file_header_t) == 8, "a file stream header is 64 bytes with no padding");
	static_assert(offsetof(file_header_t, type) == 4 && offsetof(file_header_t, node) == 6 && offsetof(file_header_t, timestamp) == 8 && offsetof(file_header_t, serial) == 16, "every frame starts with the same twenty bytes");
	static_assert(offsetof(file_header_t, name) == 20 && offsetof(file_header_t, offset) == 48 && offsetof(file_header_t, length) == 56, "a file stream header's own fields start at byte 20");

	/**
	 * Views a frame's first bytes as a file stream header.
	 *
	 * @param frame The frame, at least FILE_HEADER_SIZE bytes and aligned as the header is.
	 *
	 * @return The header.
	 */
	inline file_header_t& FileHeader(uint8_t* const frame)
	{
		return *reinterpret_cast<file_header_t*>(frame);
	}

	/**
	 * Views a received frame's first bytes as a file stream header.
	 *
	 * @param frame The frame, at least FILE_HEADER_SIZE bytes and aligned as the header is.
	 *
	 * @return The header.
	 */
	inline const file_header_t& FileHeader(const uint8_t* const frame)
	{
		return *reinterpret_cast<const file_header_t*>(frame);
	}

	/**
	 * Packs the header of one frame of a file stream, whose bytes the caller puts after it.
	 *
	 * @param[out] frame The frame, at least FILE_HEADER_SIZE bytes and aligned as the header is.
	 * @param node The node the file is from.
	 * @param name The file's name, cut to FILE_NAME_SIZE bytes.
	 * @param offset Where in the file the frame's bytes start.
	 * @param length The file's length as of this frame, the bytes of the frame counted.
	 * @param now The time the frame is stamped with.
	 */
	inline void PackFile(uint8_t* const frame, const node_id_t node, const std::string_view name, const uint64_t offset, const uint64_t length, const nano_t now)
	{
		file_header_t& header = FileHeader(frame);
		memcpy(header.magic, MAGIC, sizeof(MAGIC));
		header.type = frame_type_e::FileStream;
		header.node = node;
		header.timestamp = now;
		header.serial = SERIAL;
		memset(header.name, 0, FILE_NAME_SIZE);
		memcpy(header.name, name.data(), std::min(name.size(), FILE_NAME_SIZE));
		header.offset = offset;
		header.length = length;
	}

	/**
	 * Checks a frame is one of a file stream whose bytes lie inside the length it gives, for whichever node and file.
	 *
	 * @param frame The frame, aligned as the header is.
	 * @param length The frame's length in bytes.
	 *
	 * @return true when the frame is a file stream's.
	 */
	inline bool IsFile(const uint8_t* const frame, const size_t length)
	{
		if (length < FILE_HEADER_SIZE)
			return false;

		const file_header_t& header = FileHeader(frame);
		const uint64_t size = length - FILE_HEADER_SIZE;
		return memcmp(header.magic, MAGIC, sizeof(MAGIC)) == 0 &&
			header.type == frame_type_e::FileStream &&
			header.offset <= header.length &&
			size <= header.length - header.offset;
	}

	/**
	 * Reads the name of the file a frame carries.
	 *
	 * @param header The frame's header.
	 *
	 * @return The name, up to its first zero.
	 */
	inline std::string_view FileName(const file_header_t& header)
	{
		return std::string_view(header.name, strnlen(header.name, FILE_NAME_SIZE));
	}
}
