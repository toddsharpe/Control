#pragma once

#include "ctrl_rt/Block.h"
#include "ctrl_rt/Error.h"
#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Platform.h"
#include "ctrl_rt/Time.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	template <typename M>
	struct Socket
	{
		using Service = Net::endpoint_t;

		struct Tx
		{
			bool Open(const Service& service)
			{
				return udp.Init(service);
			}

			frame_t<M::SIZE>& Begin()
			{
				return frame;
			}

			void Send()
			{
				udp.Write(frame.bytes, M::SIZE);
			}

		private:
			Platform::UdpTx udp;
			frame_t<M::SIZE> frame;
		};

		struct Rx
		{
			bool Open(const Service& service, const size_t frames)
			{
				return udp.Init(service, frames, M::RX_SIZE);
			}

			const uint8_t* Next(size_t& length)
			{
				length = udp.Read(frame.bytes, M::RX_SIZE);
				return length == 0 ? nullptr : frame.bytes;
			}

		private:
			Platform::UdpRx udp;
			frame_t<M::RX_SIZE> frame;
		};
	};

	template <typename M>
	struct Memory
	{
		static_assert(Platform::triple_buffer<Platform::TripleBuffer<frame_t<M::SIZE>>, frame_t<M::SIZE>>, "the platform's PlatformTypes.h defines Platform::TripleBuffer, which meets triple_buffer");

		using Service = const char*;

		struct Tx
		{
			bool Open(const Service service)
			{
				return buffer.Init(service);
			}

			frame_t<M::SIZE>& Begin()
			{
				return buffer.Back();
			}

			void Send()
			{
				buffer.Publish();
			}

		private:
			Platform::TripleBuffer<frame_t<M::SIZE>> buffer;
		};

		struct Rx
		{
			bool Open(const Service service, const size_t)
			{
				RET_IF_NOT(buffer.Init(service), false);
				buffer.Take();
				return true;
			}

			const uint8_t* Next(size_t& length)
			{
				if (!buffer.Take())
					return nullptr;
				length = M::SIZE;
				return buffer.Front().bytes;
			}

		private:
			Platform::TripleBuffer<frame_t<M::SIZE>> buffer;
		};
	};

	template <typename M, template <typename> typename Link>
	struct Share
	{
		struct Tx
		{
			using Inputs = typename M::Inputs;

			struct Outputs
			{
			};

			struct Params
			{
				node_id_t Sender;
				typename Link<M>::Service Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT(link<param>.Open(param.Service), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs&)
			{
				if (in.cycle_time % M::PERIOD != M::PHASE)
					return;
				if (!Gate<M>(in))
					return;

				frame_t<M::SIZE>& frame = link<param>.Begin();
				WriteHeader(frame.bytes, SPEC<param>, in.cycle_time, in.cycle_time / M::PERIOD);
				M::Pack(&frame.bytes[HEADER_SIZE], in);
				link<param>.Send();
			}

		private:
			template <Params param>
			static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

			template <Params param>
			static inline typename Link<M>::Tx link;
		};

		struct Rx
		{
			static constexpr size_t FRAMES = 2;

			struct Inputs
			{
				const nano_t& cycle_time;
			};

			using Outputs = typename M::Outputs;

			struct Params
			{
				node_id_t Sender;
				typename Link<M>::Service Service;
			};

			template <Params param>
			static bool Init(const Inputs&, const Outputs&)
			{
				RET_IF_NOT(link<param>.Open(param.Service, FRAMES), false);
				return true;
			}

			template <Params param>
			static void Run(const Inputs& in, const Outputs& out)
			{
				bool taken = false;
				size_t length = 0;
				for (size_t i = 0; i < FRAMES; i++)
				{
					const uint8_t* const frame = link<param>.Next(length);
					if (frame == nullptr)
						break;
					if (!Matches(frame, length, SPEC<param>))
					{
						out.rx_rejected++;
						continue;
					}

					M::Unpack(&frame[HEADER_SIZE], out);
					out.rx_stamp = Stamp(frame);
					taken = true;
				}

				if (taken)
				{
					out.rx_count++;
					out.rx_time = in.cycle_time;
					out.rx_connected = true;
				}
				if (in.cycle_time - out.rx_time >= M::PERIOD)
					out.rx_connected = false;
			}

		private:
			template <Params param>
			static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };

			template <Params param>
			static inline typename Link<M>::Rx link;
		};
	};
}
