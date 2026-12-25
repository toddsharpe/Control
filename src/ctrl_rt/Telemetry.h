#pragma once

#include "ctrl_rt/Block.h"
#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Platform.h"
#include "ctrl_rt/Time.h"
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <span>

namespace Control
{
	/**
	 * Sends a telemetry on a socket: each period, at the message's phase and while its gates are open, the header and the sender's fields in one frame.
	 *
	 * @tparam M The telemetry as ctrlgen renders it: its constants, the fields its sender reads as Inputs, Pack, which writes them into a frame's payload, and the service it goes on as SERVICE.
	 */
	template <typename M>
	struct Telemetry
	{
		using Inputs = typename M::Inputs;

		using Outputs = typename M::Outputs;

		struct Params
		{
			node_id_t Sender;
			Net::endpoint_t Service = M::SERVICE;
		};

		template <Params param>
		static bool Init(const Inputs&, const Outputs&)
		{
			RET_IF_NOT(udp<param>.Init(param.Service), false);
			return true;
		}

		template <Params param>
		static void Run(const Inputs& in, const Outputs&)
		{
			if (in.cycle_time % M::PERIOD != M::PHASE)
				return;
			if (!Gate<M>(in))
				return;

			frame_t<M::SIZE> frame;
			WriteHeader(frame.bytes, SPEC<param>, in.cycle_time, in.cycle_time / M::PERIOD);
			M::Pack(&frame.bytes[HEADER_SIZE], in);
			udp<param>.Write(frame.bytes, sizeof(frame.bytes));
		}

	private:
		template <Params param>
		static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

		template <Params param>
		static inline Platform::UdpTx udp;
	};

	/**
	 * The header of a frame of several samples of a telemetry's devices, a sample period apart; every field is little-endian and sits on its own alignment, so a frame's first bytes are read as one of these in place.
	 */
	struct [[gnu::may_alias]] multi_header_t
	{
		uint8_t magic[4];
		frame_type_e type;
		node_id_t node;
		nano_t timestamp;
		uint32_t serial;
		uint16_t sequence;
		uint16_t sample_count;
		uint32_t sample_period;
		uint16_t fragment_idx;
		uint16_t fragment_count;
		uint8_t hash[HASH_SIZE];
		uint8_t fragment[FRAGMENT_SIZE];
	};

	/**
	 * The header's length, after which each device's values run end to end, oldest first, one device after another.
	 */
	inline constexpr size_t MULTI_HEADER_SIZE = sizeof(multi_header_t);

	static_assert(MULTI_HEADER_SIZE == 64 && alignof(multi_header_t) == 8, "a multi-devices header is 64 bytes with no padding");
	static_assert(offsetof(multi_header_t, type) == 4 && offsetof(multi_header_t, node) == 6 && offsetof(multi_header_t, timestamp) == 8 && offsetof(multi_header_t, serial) == 16, "every frame starts with the same twenty bytes");
	static_assert(offsetof(multi_header_t, sequence) == 20 && offsetof(multi_header_t, sample_count) == 22 && offsetof(multi_header_t, sample_period) == 24, "a multi-devices header's own fields start at byte 20");
	static_assert(offsetof(multi_header_t, fragment_idx) == 28 && offsetof(multi_header_t, fragment_count) == 30 && offsetof(multi_header_t, hash) == 32 && offsetof(multi_header_t, fragment) == 48, "a multi-devices header ends with its schema's hash and fragment, where a devices header has them");

	/**
	 * What identifies a multi-sample telemetry's frames and lays them out: the sender, the schema's hash and stream, the time between samples, and the bytes each device takes in one sample.
	 */
	struct multi_spec_t
	{
		node_id_t node;
		hash_t hash;
		const uint8_t* schema;
		uint16_t fragments;
		uint32_t period;
		std::span<const uint16_t> widths;
	};

	/**
	 * Writes the header of one frame of samples: the sender, the first sample's time, how many samples follow it and how far apart, and the schema fragment the sequence number picks.
	 *
	 * @param[out] frame The frame, at least MULTI_HEADER_SIZE bytes and aligned as the header is.
	 * @param spec The telemetry's spec.
	 * @param first The time of the frame's first sample.
	 * @param sequence The frame's place among the telemetry's frames.
	 * @param count How many samples the frame carries.
	 */
	inline void WriteMulti(uint8_t* const frame, const multi_spec_t& spec, const nano_t first, const uint64_t sequence, const uint16_t count)
	{
		const uint16_t fragment = static_cast<uint16_t>(sequence % spec.fragments);
		multi_header_t& header = *reinterpret_cast<multi_header_t*>(frame);
		memcpy(header.magic, MAGIC, sizeof(MAGIC));
		header.type = frame_type_e::MultiDevices;
		header.node = spec.node;
		header.timestamp = first;
		header.serial = SERIAL;
		header.sequence = static_cast<uint16_t>(sequence);
		header.sample_count = count;
		header.sample_period = spec.period;
		header.fragment_idx = fragment;
		header.fragment_count = spec.fragments;
		memcpy(header.hash, spec.hash.data(), HASH_SIZE);
		memcpy(header.fragment, &spec.schema[fragment * FRAGMENT_SIZE], FRAGMENT_SIZE);
	}

	/**
	 * Checks a frame is one of samples whose payload is a whole number of them, for whichever node and telemetry.
	 *
	 * @param frame The frame, aligned as the header is.
	 * @param length The frame's length in bytes.
	 *
	 * @return true when the frame is a multi-devices frame.
	 */
	inline bool IsMulti(const uint8_t* const frame, const size_t length)
	{
		if (length < MULTI_HEADER_SIZE)
			return false;

		const multi_header_t& header = *reinterpret_cast<const multi_header_t*>(frame);
		return memcmp(header.magic, MAGIC, sizeof(MAGIC)) == 0 &&
			header.type == frame_type_e::MultiDevices &&
			header.sample_count > 0 &&
			(length - MULTI_HEADER_SIZE) % header.sample_count == 0;
	}

	/**
	 * The samples a multi-sample telemetry holds between frames: one run of them, each a sample period after the one before and laid out as a devices frame's payload.
	 *
	 * @tparam Size One sample's length in bytes.
	 * @tparam Count The most samples one frame carries.
	 */
	template <size_t Size, size_t Count>
	class Samples
	{
		static_assert(Size > 0 && Count > 0 && Count <= UINT16_MAX && MULTI_HEADER_SIZE + Size * Count <= MAX_FRAME, "a frame holds its header and at least one whole sample");

	public:
		/**
		 * Takes a sample, sending first what is held when the sample does not follow it by one sample period, and after when the frame is full.
		 *
		 * @param sample The sample, Size bytes.
		 * @param now The sample's time.
		 * @param spec The telemetry's spec, whose widths add up to Size.
		 * @param udp What the frames go on.
		 */
		void Take(const uint8_t* const sample, const nano_t now, const multi_spec_t& spec, Platform::UdpTx& udp)
		{
			if (held > 0 && now != first + static_cast<nano_t>(held) * spec.period)
				Send(spec, udp);
			if (held == 0)
				first = now;
			memcpy(&samples[held * Size], sample, Size);
			held++;
			if (held == Count)
				Send(spec, udp);
		}

		/**
		 * Sends the samples held as one frame, each device's values together, and holds none after; nothing goes when none is held.
		 *
		 * @param spec The telemetry's spec, whose widths add up to Size.
		 * @param udp What the frame goes on.
		 */
		void Send(const multi_spec_t& spec, Platform::UdpTx& udp)
		{
			if (held == 0)
				return;

			alignas(multi_header_t) uint8_t frame[MULTI_HEADER_SIZE + Size * Count];
			WriteMulti(frame, spec, first, sent, static_cast<uint16_t>(held));
			size_t offset = 0;
			for (const uint16_t width : spec.widths)
			{
				for (size_t i = 0; i < held; i++)
					memcpy(&frame[MULTI_HEADER_SIZE + held * offset + i * width], &samples[i * Size + offset], width);
				offset += width;
			}
			udp.Write(frame, MULTI_HEADER_SIZE + held * Size);
			sent++;
			held = 0;
		}

	private:
		uint8_t samples[Size * Count] = {};
		nano_t first = 0;
		size_t held = 0;
		uint64_t sent = 0;
	};

	/**
	 * Sends a multi-sample telemetry on a socket: takes a sample each sample period while its gates are open, and sends what is held at the telemetry's phase, when a frame is full, and when a gate closes.
	 *
	 * @tparam M The telemetry as ctrlgen renders it: its constants, the service it goes on among them as SERVICE, the fields its sender reads as Inputs, and Pack, which writes them into a frame's payload, here one sample.
	 */
	template <typename M>
	struct Sampled
	{
		using Inputs = typename M::Inputs;

		using Outputs = typename M::Outputs;

		struct Params
		{
			node_id_t Sender;
		};

		template <Params param>
		static bool Init(const Inputs&, const Outputs&)
		{
			RET_IF_NOT(udp<param>.Init(M::SERVICE), false);
			return true;
		}

		template <Params param>
		static void Run(const Inputs& in, const Outputs&)
		{
			if (in.cycle_time % M::SAMPLE_PERIOD != M::PHASE % M::SAMPLE_PERIOD)
				return;

			static constexpr multi_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SAMPLE_PERIOD, M::WIDTHS };
			if (!Gate<M>(in))
			{
				samples<param>.Send(SPEC, udp<param>);
				return;
			}

			uint8_t sample[M::SIZE - HEADER_SIZE];
			M::Pack(sample, in);
			samples<param>.Take(sample, in.cycle_time, SPEC, udp<param>);
			if (in.cycle_time % M::PERIOD == M::PHASE)
				samples<param>.Send(SPEC, udp<param>);
		}

	private:
		template <Params param>
		static inline Platform::UdpTx udp;

		template <Params param>
		static inline Samples<M::SIZE - HEADER_SIZE, M::SAMPLES> samples;
	};
}
