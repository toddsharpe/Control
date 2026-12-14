#include "falcon/blocks/Pid_block.h"
#include "runtime/Time.h"
#include <algorithm>

template <falcon::Block::Pid::Params>
bool falcon::Block::Pid::Init(const Inputs&, const Outputs&)
{
	/*
	 * Step 1: Start from the defaults, no command and no integral until the loop is first active.
	 */
	return true;
}

template <falcon::Block::Pid::Params param>
void falcon::Block::Pid::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Command nothing and forget the integral while inactive, so a loop starts afresh each time it is enabled.
	 */
	if (!in.Active)
	{
		out.Integral = 0.0f;
		out.Command = 0.0f;
		return;
	}

	/*
	 * Step 2: Drive the error to zero on its size and the measurement's rate, and on its integral only in a loop given an integral gain, which its params decide where it compiles.
	 */
	const float error = in.Setpoint - in.Measurement;
	float command = param.Kp * error - param.Kd * in.Rate;
	if constexpr (param.Ki != 0.0f)
	{
		out.Integral += error * (static_cast<float>(param.Period) / Control::SECOND);
		command += param.Ki * out.Integral;
	}
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}

#include "falcon/blocks/instances/Pid_block.h"
