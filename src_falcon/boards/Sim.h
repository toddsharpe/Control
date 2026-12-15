#pragma once

#include "boards/Afts.h"
#include "boards/BoostMech.h"
#include "boards/Engine.h"
#include "boards/Fin.h"
#include "boards/Gnc.h"
#include "boards/Pad.h"
#include "boards/UpperMech.h"

namespace falcon::SimBoard
{
	inline constexpr int ENGINES = 10;

	inline constexpr int FINS = 2;

	inline constexpr int STAGES = 2;

	struct Inputs
	{
		EngineBoard::Outputs engine[ENGINES];
		FinBoard::Outputs fin[FINS];
		GncBoard::Outputs gnc[STAGES];
		BoostMechBoard::Outputs boost_mech;
		UpperMechBoard::Outputs upper_mech;
		AftsBoard::Outputs afts[STAGES];
		PadBoard::Outputs pad;
	};

	struct Outputs
	{
		EngineBoard::Inputs engine[ENGINES];
		FinBoard::Inputs fin[FINS];
		GncBoard::Inputs gnc[STAGES];
		BoostMechBoard::Inputs boost_mech;
		UpperMechBoard::Inputs upper_mech;
		AftsBoard::Inputs afts[STAGES];
		PadBoard::Inputs pad;
	};

	bool Init();

	bool Read(Inputs& in);

	bool Write(const Outputs& out);
}
