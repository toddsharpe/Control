#pragma once

#include "platform/linux/TripleBuffer.h"
#include "platform/linux/UdpReceiver.h"
#include "platform/linux/UdpSender.h"
#include "runtime/Time.h"

/**
 * What each platform gives the code above it: a clock, waits and what it does around each of a node's cycles; platform/<platform> defines these.
 */
namespace Control::Platform
{
	/**
	 * Readies the platform before a node runs.
	 */
	void Init();

	/**
	 * Reads the platform's clock, which every node on one host shares.
	 *
	 * @return The time.
	 */
	nano_t GetTime();

	/**
	 * Waits until a time, returning at once when it has passed.
	 *
	 * @param desired The time to wait for.
	 */
	void SleepUntil(const nano_t desired);

	/**
	 * Waits until a time without yielding the core, polling the clock, for a node on a core of its own; returns at once when it has passed, and early when the platform asks the run to stop.
	 *
	 * @param desired The time to wait for.
	 */
	void SpinUntil(const nano_t desired);

	/**
	 * Checks whether the platform has asked the run to stop, as Ctrl-C does on Linux.
	 *
	 * @return true once a stop was asked for.
	 */
	bool Stopping();

	/**
	 * Readies the platform for a node's cycle, before the node runs it; the loop running the node calls it.
	 */
	void PreCycle();

	/**
	 * Finishes the platform's part of a node's cycle, after the node ran it; the loop running the node calls it.
	 */
	void PostCycle();

	using UdpRx = Control::Linux::UdpReceiver;

	using UdpTx = Control::Linux::UdpSender;

	template <typename T>
	using TripleBuffer = Control::Linux::TripleBuffer<T>;
}
