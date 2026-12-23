#include "nodes/motor/FinBoard.h"
#include "ctrl_rt/Platform.h"
#include <algorithm>
#include <cmath>

namespace
{
	constexpr float SLEW = 150.0f;

	constexpr float IDLE = 0.1f;

	constexpr float PER_RATE = 0.01f;

	constexpr float LONGEST = 0.05f;

	nighthawk::FinBoard::Outputs driven = {};

	float position[2] = {};

	Control::nano_t last = 0;
}

bool nighthawk::FinBoard::Init()
{
	last = Control::Platform::GetTime();
	return true;
}

bool nighthawk::FinBoard::Read(Inputs& in)
{
	const Control::nano_t now = Control::Platform::GetTime();
	const float dt = std::clamp(static_cast<float>(now - last) / Control::SECOND, 0.0f, LONGEST);
	last = now;

	for (int i = 0; i < 2; i++)
	{
		const float step = driven.powered ? std::clamp(driven.target[i] - position[i], -SLEW * dt, SLEW * dt) : 0.0f;
		const float rate = dt > 0.0f ? step / dt : 0.0f;
		position[i] += step;
		in.position[i] = position[i];
		in.current[i] = driven.powered ? IDLE + PER_RATE * std::fabs(rate) : 0.0f;
	}
	return true;
}

bool nighthawk::FinBoard::Write(const Outputs& out)
{
	driven = out;
	return true;
}
