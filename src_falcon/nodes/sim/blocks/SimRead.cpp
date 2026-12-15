#include "falcon/nodes/sim/blocks/SimRead_block.h"
#include "boards/Sim.h"

bool falcon::Block::SimRead::Init(const Inputs&, const Outputs&)
{
	return falcon::SimBoard::Init();
}

void falcon::Block::SimRead::Run(const Inputs&, const Outputs& out)
{
	falcon::SimBoard::Inputs read;
	if (!falcon::SimBoard::Read(read))
		return;

	for (int i = 0; i < falcon::SimBoard::ENGINES; i++)
	{
		out.act.engine.valve[i] = read.engine[i].valve;
		out.act.engine.igniter[i] = read.engine[i].igniter;
		out.act.engine.throttle[i] = read.engine[i].throttle;
		out.act.engine.gimbal[i] = read.engine[i].gimbal;
	}
	for (int i = 0; i < falcon::SimBoard::FINS; i++)
	{
		out.act.fin.deploy[i] = read.fin[i].deploy;
		out.act.fin.angle[2 * i] = read.fin[i].angle[0];
		out.act.fin.angle[2 * i + 1] = read.fin[i].angle[1];
	}
	for (int i = 0; i < falcon::SimBoard::STAGES; i++)
	{
		out.act.rcs[i] = read.gnc[i].rcs;
		out.act.destruct[i] = read.afts[i].destruct;
	}
	out.act.separate = read.boost_mech.separate;
	out.act.legs = read.boost_mech.legs;
	out.act.fairing = read.upper_mech.jettison;
	out.act.release = read.pad.release;
}
