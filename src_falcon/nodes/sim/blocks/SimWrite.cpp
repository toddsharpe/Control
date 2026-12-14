#include "falcon/nodes/sim/blocks/SimWrite_block.h"
#include "boards/Sim.h"

namespace
{
	constexpr int VACUUM = falcon::SimBoard::ENGINES - 1;
}

template <falcon::Block::SimWrite::Params>
bool falcon::Block::SimWrite::Init(const Inputs&, const Outputs&)
{
	return true;
}

template <falcon::Block::SimWrite::Params param>
void falcon::Block::SimWrite::Run(const Inputs& in, const Outputs&)
{
	falcon::SimBoard::Outputs write = {};
	for (int i = 0; i < falcon::SimBoard::ENGINES; i++)
	{
		const float full = i == VACUUM ? param.VacuumThrust : param.MerlinThrust;
		write.engine[i] = { param.ChamberPressure * in.engine.thrust[i] / full, in.engine.gimbal[i] };
	}
	for (int i = 0; i < falcon::SimBoard::FINS; i++)
		write.fin[i] = { { in.fin.angle[2 * i], in.fin.angle[2 * i + 1] }, in.fin.deployed[i] };

	write.gnc[0] = { static_cast<float>(in.s1.x), static_cast<float>(in.s1.z), static_cast<float>(in.s1.vx), static_cast<float>(in.s1.vz), static_cast<float>(in.s1.pitch), static_cast<float>(in.s1.rate), in.s1.accel, static_cast<float>(in.s1.prop) };
	write.gnc[1] = { static_cast<float>(in.s2.x), static_cast<float>(in.s2.z), static_cast<float>(in.s2.vx), static_cast<float>(in.s2.vz), static_cast<float>(in.s2.pitch), static_cast<float>(in.s2.rate), in.s2.accel, static_cast<float>(in.s2.prop) };
	write.afts[0] = { static_cast<float>(in.s1.z), static_cast<float>(in.s1.vz), static_cast<float>(in.s1.pitch), static_cast<float>(in.s1.rate), in.s1.accel };
	write.afts[1] = { static_cast<float>(in.s2.z), static_cast<float>(in.s2.vz), static_cast<float>(in.s2.pitch), static_cast<float>(in.s2.rate), in.s2.accel };
	write.boost_mech = { in.flag.separated, in.legs.down, in.flag.landed };
	write.upper_mech = { in.flag.fairing };
	write.pad = { in.flag.released };
	falcon::SimBoard::Write(write);
}

#include "falcon/nodes/sim/blocks/instances/SimWrite_block.h"
