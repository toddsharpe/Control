#include "nighthawk/rocket/blocks/Cycle_block.h"
#include "ctrl_rt/Platform.h"

template <nighthawk::Cycle::Params param>
bool nighthawk::Cycle::Init(const Inputs&, const Outputs& out)
{
	//Is this right?
	out.LastCycleTime = Control::GetTime() / param.Period * param.Period;
	return true;
}

template <nighthawk::Cycle::Params param>
void nighthawk::Cycle::Run(const Inputs&, const Outputs& out)
{
	const Control::nano_t end = Control::GetTime();
	const Control::nano_t next = out.LastCycleTime + param.Period;

	//Wait until next cycle
	while (Control::GetTime() < next)
	{
		if constexpr (param.Spin)
			Control::SpinUntil(next);
		else
			Control::SleepUntil(next);
	}

	//Get wakeup time
	const Control::nano_t wakeup = Control::GetTime();
	const Control::nano_t cycleTime = wakeup / param.Period * param.Period;
	out.cycle.time = cycleTime;

	//Calculate skipped cycles
	out.cycle.skipped += static_cast<uint32_t>((cycleTime - next) / param.Period);
	out.cycle.latency = wakeup - cycleTime;
	out.cycle.duration = end - out.LastCycleTime;
	out.LastCycleTime = cycleTime;
}

#include "nighthawk/rocket/blocks/instances/Cycle_block.h"
