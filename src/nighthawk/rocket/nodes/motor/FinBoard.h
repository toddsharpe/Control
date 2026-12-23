#pragma once

namespace nighthawk::FinBoard
{
	struct Inputs
	{
		float position[2];
		float current[2];
	};

	struct Outputs
	{
		bool powered;
		float target[2];
	};

	bool Init();

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
