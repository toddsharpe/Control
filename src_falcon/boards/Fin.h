#pragma once

namespace falcon::FinBoard
{
	struct Inputs
	{
		float position[2];
		bool deployed;
	};

	struct Outputs
	{
		bool deploy;
		float angle[2];
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
