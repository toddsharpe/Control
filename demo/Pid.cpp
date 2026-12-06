#include "demo/calc/Pid.h"
#include <algorithm>

void demo::calc::Pid::Run(const Inputs& in, const Outputs& out, State& self, const Params& param, const control::cycle_t& cycle)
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
	 * Step 2: Drive the error to zero on its size, its integral and the measurement's rate, within the limit.
	 */
	const float error = in.Setpoint - in.Measurement;
	self.Integral += error * cycle.Dt();
	const float command = param.Kp * error + param.Ki * self.Integral - param.Kd * in.Rate;
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}
