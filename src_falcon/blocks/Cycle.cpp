#include "falcon/blocks/Cycle_block.h"
#include "runtime/Platform.h"

template <falcon::Block::Cycle::Params param>
bool falcon::Block::Cycle::Init(const Inputs&, const Outputs& out)
{
	//Is this right?
	out.LastCycleTime = Control::Platform::GetTime() / param.Period * param.Period;
	return true;
}

template <falcon::Block::Cycle::Params param>
void falcon::Block::Cycle::Run(const Inputs&, const Outputs& out)
{
	const Control::nano_t end = Control::Platform::GetTime();
	const Control::nano_t next = out.LastCycleTime + param.Period;

	//Wait until next cycle
	while (Control::Platform::GetTime() < next)
	{
		if constexpr (param.Spin)
			Control::Platform::SpinUntil(next);
		else
			Control::Platform::SleepUntil(next);
	}

	//Get wakeup time
	const Control::nano_t wakeup = Control::Platform::GetTime();
	const Control::nano_t cycleTime = wakeup / param.Period * param.Period;
	out.CycleTime = cycleTime;

	//Calculate skipped cycles
	out.SkippedCycles += static_cast<uint32_t>((cycleTime - next) / param.Period);
	out.Latency = wakeup - cycleTime;
	out.CycleDuration = end - out.LastCycleTime;
	out.LastCycleTime = cycleTime;
}

#include "falcon/blocks/instances/Cycle_block.h"
