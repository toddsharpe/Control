#pragma once

#include "runtime/Node.h"
#include "runtime/Time.h"
#include <numeric>

namespace Sim
{
	/**
	 * Finds the step that lands on every period's cycles: the periods' greatest common divisor.
	 *
	 * @tparam T_periods The periods.
	 *
	 * @return The step.
	 */
	template <Control::nano_t... T_periods>
	consteval Control::nano_t Gcd()
	{
		Control::nano_t step = 0;
		((step = std::gcd(step, T_periods)), ...);
		return step;
	}

	/**
	 * Cycles a runner when a time falls on its period.
	 *
	 * @param runner The runner.
	 * @param now The time.
	 */
	template <Control::Runner T_runner>
	inline void CycleIfDue(T_runner& runner, const Control::nano_t now)
	{
		if (now % T_runner::PERIOD == 0)
			runner.Cycle(now);
	}

	/**
	 * Runs nodes in one process on simulated time, each on its own period, in the order given, so a run repeats exactly.
	 *
	 * @param duration How long to run.
	 * @param tick Called with the time before each step's nodes run, for whatever the run does from outside, such as an operator's commands.
	 * @param runners The nodes.
	 */
	template <typename T_tick, Control::Runner... T_runners>
	inline void Simulate(const Control::nano_t duration, T_tick&& tick, T_runners&... runners)
	{
		constexpr Control::nano_t step = Gcd<T_runners::PERIOD...>();
		static_assert(step > 0, "a simulation runs at least one node");

		for (Control::nano_t now = 0; now < duration; now += step)
		{
			tick(now);
			(CycleIfDue(runners, now), ...);
		}
	}
}
