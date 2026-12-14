#pragma once

namespace falcon::BoostMechBoard
{
	struct Inputs
	{
		bool separated;
		bool legs_down;
		bool contact;
	};

	struct Outputs
	{
		bool separate;
		bool legs;
	};

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
