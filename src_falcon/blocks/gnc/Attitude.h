#pragma once

#include <cmath>

namespace falcon::Attitude
{
	inline constexpr float DEGREES = 57.29577951f;

	inline float Wrap(const float angle)
	{
		return angle - 360.0f * std::floor((angle + 180.0f) / 360.0f);
	}

	inline float Nearest(const float target, const float pitch)
	{
		return pitch + Wrap(target - pitch);
	}

	inline float Retrograde(const float vx, const float vz, const float pitch)
	{
		return Nearest(std::atan2(-vx, -vz) * DEGREES, pitch);
	}
}
