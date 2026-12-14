#pragma once

namespace falcon::UpperMechBoard
{
	struct Inputs
	{
		bool fairing_gone;
	};

	struct Outputs
	{
		bool jettison;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
