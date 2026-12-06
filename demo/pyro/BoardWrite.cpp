#include "demo/calc/BoardWrite.h"
#include "demo/pyro/Board.h"

void Demo::Calc::BoardWrite::Init(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Drive the board safe before the first cycle, the relay open and the igniter off, whatever it powered up in.
	 */
	out.Board.Out = { false, false };
	Demo::Board::Write(out.Board.Out);
}

void Demo::Calc::BoardWrite::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
{
	/*
	 * Step 1: Drive the board's hardware with what the node decided, keeping what it drove for the telemetry.
	 */
	out.Board.Out = { in.Arm, in.Fire };
	Demo::Board::Write(out.Board.Out);
}
