#pragma once

namespace falcon::PadBoard
{
	struct Inputs
	{
		bool clamps_open;
	};

	struct Outputs
	{
		bool release;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
