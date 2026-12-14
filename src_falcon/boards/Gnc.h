#pragma once

namespace falcon::GncBoard
{
	struct Inputs
	{
		float x;
		float z;
		float vx;
		float vz;
		float pitch;
		float rate;
		float accel;
		float prop;
	};

	struct Outputs
	{
		float rcs;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
