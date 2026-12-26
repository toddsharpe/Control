#pragma once

#include "ctrl_rt/Frame.h"
#include "ctrl_rt/Net.h"
#include "ctrl_rt/Time.h"
#include "PlatformTypes.h"
#include <concepts>
#include <cstddef>
#include <cstdint>

/**
 * What each platform gives the code above it: the id of the node it runs, which each sender and command set takes at Init so every frame it sends carries it and every command it takes is addressed to it, a clock, waits and a stop, and the UdpRx, UdpTx and TripleBuffer its PlatformTypes.h defines to meet the concepts here; platform/<platform> defines these.
 */
namespace Platform
{
	template <typename T>
	concept udp_receiver = std::default_initializable<T> && requires(T udp, const Net::endpoint_t& endpoint, uint8_t* const buffer, const size_t count)
	{
		{ udp.Init(endpoint, count, count) } -> std::convertible_to<bool>;
		{ udp.Read(buffer, count) } -> std::convertible_to<size_t>;
	};

	template <typename T>
	concept udp_sender = std::default_initializable<T> && requires(T udp, const Net::endpoint_t& endpoint, const uint8_t* const frame, const size_t length)
	{
		{ udp.Init(endpoint) } -> std::convertible_to<bool>;
		udp.Write(frame, length);
	};

	template <typename B, typename T>
	concept triple_buffer = std::default_initializable<B> && requires(B buffer, const B& published, const char* const name)
	{
		{ buffer.Init(name) } -> std::convertible_to<bool>;
		{ buffer.Back() } -> std::same_as<T&>;
		buffer.Publish();
		{ buffer.Take() } -> std::convertible_to<bool>;
		{ published.Front() } -> std::same_as<const T&>;
	};

	/**
	 * Readies the platform before a node runs.
	 */
	void Init();

	Control::node_id_t GetNodeId();

	/**
	 * Reads the platform's clock, which every node on one host shares.
	 *
	 * @return The time.
	 */
	Control::nano_t GetTime();

	/**
	 * Waits until a time, returning at once when it has passed.
	 *
	 * @param desired The time to wait for.
	 */
	void SleepUntil(const Control::nano_t desired);

	/**
	 * Waits until a time without yielding the core, polling the clock, for a node on a core of its own; returns at once when it has passed, and early when the platform asks the run to stop.
	 *
	 * @param desired The time to wait for.
	 */
	void SpinUntil(const Control::nano_t desired);

	/**
	 * Checks whether the platform has asked the run to stop, as Ctrl-C does on Linux.
	 *
	 * @return true once a stop was asked for.
	 */
	bool Stopping();

	static_assert(udp_receiver<UdpRx>, "the platform's PlatformTypes.h defines Platform::UdpRx, which meets udp_receiver");

	static_assert(udp_sender<UdpTx>, "the platform's PlatformTypes.h defines Platform::UdpTx, which meets udp_sender");
}
