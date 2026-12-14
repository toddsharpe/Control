#pragma once

namespace falcon::EngineBoard
{
	struct Inputs
	{
		float pressure;
		float gimbal;
	};

	struct Outputs
	{
		bool valve;
		bool igniter;
		float throttle;
		float gimbal;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
