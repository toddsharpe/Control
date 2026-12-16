#pragma once

#include "runtime/Error.h"
#include "runtime/Frame.h"
#include "runtime/Net.h"
#include "runtime/Platform.h"
#include "runtime/Time.h"
#include <cstddef>
#include <cstdint>
#include <iterator>
#include <utility>

namespace Control
{
	/**
	 * Names one atomic part of a message that is split, for the Pack that writes that part.
	 *
	 * @tparam Index The part's place among the message's parts.
	 */
	template <size_t Index>
	struct part_t
	{
	};

	/**
	 * Sends a message on a socket: each period, at the message's phase and while its gates are open, the header and the sender's fields, as one frame or as one frame for each atomic part.
	 *
	 * @tparam M The message as ctrlgen renders it: its constants, the fields its sender reads as Sent, and Pack, which writes them into a frame's payload; a telemetry names the service it goes on as SERVICE, where a share's sender is told its own, and a message that is split gives each part's length in PARTS and a Pack for each part.
	 */
	template <typename M>
	struct Telemetry
	{
		using Inputs = typename M::Sent;

		struct Outputs
		{
		};

		struct Params
		{
			node_id_t Sender;
			Net::endpoint_t Service = M::SERVICE;
		};

		template <Params param>
		static bool Init(const Inputs&, const Outputs&)
		{
			static constexpr Net::endpoint_t ENDPOINT = param.Service;
			RET_IF_NOT(udp<param>.Init(ENDPOINT), false);
			return true;
		}

		template <Params param>
		static void Run(const Inputs& in, const Outputs&)
		{
			if (in.CycleTime % M::PERIOD != M::PHASE)
				return;
			if (!Open<M>(in))
				return;

			if constexpr (requires { M::PARTS; })
			{
				Parts<param>(in, std::make_index_sequence<std::size(M::PARTS)>());
			}
			else
			{
				frame_t<M::SIZE> frame;
				WriteHeader(frame.bytes, SPEC<param>, in.CycleTime, in.CycleTime / M::PERIOD);
				M::Pack(&frame.bytes[HEADER_SIZE], in);
				udp<param>.Write(frame.bytes, sizeof(frame.bytes));
			}
		}

	private:
		template <Params param, size_t... Index>
		static void Parts(const Inputs& in, std::index_sequence<Index...>)
		{
			(Part<param, Index>(in), ...);
		}

		template <Params param, size_t Index>
		static void Part(const Inputs& in)
		{
			frame_t<M::PARTS[Index]> frame;
			WriteHeader(frame.bytes, SPEC<param>, in.CycleTime, in.CycleTime / M::PERIOD, static_cast<uint8_t>(Index), static_cast<uint8_t>(std::size(M::PARTS)));
			M::Pack(part_t<Index>(), &frame.bytes[HEADER_SIZE], in);
			udp<param>.Write(frame.bytes, sizeof(frame.bytes));
		}

		template <Params param>
		static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

		template <Params param>
		static inline Platform::UdpTx udp;
	};
}
