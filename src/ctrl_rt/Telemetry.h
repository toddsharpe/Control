#pragma once

#include "ctrl_rt/Block.h"
#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Platform.h"
#include <cstddef>
#include <cstdint>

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
}
