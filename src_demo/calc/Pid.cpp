#include "demo/calc/Pid.h"
#include <algorithm>

template <demo::Calc::Pid::Params>
void demo::Calc::Pid::Init(const Inputs&, const Outputs&, State&)
{
	/*
	 * Step 1: Start from the defaults, no command and no integral until the loop is first active.
	 */
}

template <demo::Calc::Pid::Params param>
void demo::Calc::Pid::Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)
{
	/*
	 * Step 1: Command nothing and forget the integral while inactive, so a loop starts afresh each time it is enabled.
	 */
	if (!in.Active)
	{
		self.Integral = 0.0f;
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
		self.Integral += error * cycle.Dt();
		command += param.Ki * self.Integral;
	}
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}

#include "demo/calc/instances/Pid.h"
