#include "nighthawk/rocket/blocks/Pid_block.h"
#include "ctrl_rt/Time.h"
#include <algorithm>

template <nighthawk::Block::Pid::Params>
bool nighthawk::Block::Pid::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <nighthawk::Block::Pid::Params param>
void nighthawk::Block::Pid::Run(const Inputs& in, const Outputs& out)
{
	if (!in.Active)
	{
		out.Integral = 0.0f;
		out.Command = 0.0f;
		return;
	}

	const float error = in.Setpoint - in.Measurement;
	float command = param.Kp * error - param.Kd * in.Rate;
	if constexpr (param.Ki != 0.0f)
	{
		out.Integral += error * (static_cast<float>(param.Period) / Control::SECOND);
		command += param.Ki * out.Integral;
	}
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}

#include "nighthawk/rocket/blocks/instances/Pid_block.h"
