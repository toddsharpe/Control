#pragma once

namespace falcon::AftsBoard
{
	struct Inputs
	{
		float altitude;
		float climb;
		float pitch;
		float rate;
		float accel;
	};

	struct Outputs
	{
		bool destruct;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
