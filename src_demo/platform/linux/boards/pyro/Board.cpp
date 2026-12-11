#include "runtime/Board.h"
#include "nodes/pyro/Board.h"

namespace
{
	/**
	 * The pyro bus's volts at rest.
	 */
	constexpr float BUS = 7.4f;

	/**
	 * How far the bus sags while the igniter draws current, in volts.
	 */
	constexpr float SAG = 0.9f;

	/**
	 * The volts the continuity sense reads across a whole bridge wire.
	 */
	constexpr float SENSE = 2.5f;

	/**
	 * How many cycles of current the bridge wire carries before it burns through: 100 ms at the pyro board's 50 Hz.
	 */
	constexpr int BURN = 5;

	/**
	 * What the board was last driven to.
	 */
	demo::board_outputs driven;

	/**
	 * How many cycles the igniter has carried current.
	 */
	int fired = 0;
}

bool demo::Board::Read(board_inputs& in)
{
	/*
	 * Step 1: Read the bus, sagging while the igniter draws, and continuity across the bridge wire until it burns through.
	 */
	const bool whole = fired < BURN;
	in.bus = driven.arm && driven.fire && whole ? BUS - SAG : BUS;
	in.continuity = whole ? SENSE : 0.0f;
	return true;
}

bool demo::Board::Write(const board_outputs& out)
{
	/*
	 * Step 1: Drive the relay and the switch, current flowing through the igniter only while both are closed.
	 */
	driven = out;
	if (out.arm && out.fire)
		fired++;
	return true;
}

void Control::Board::PreCycle()
{
	/*
	 * Step 1: Ready nothing: the simulated board reads and drives only when its calcs ask.
	 */
}

void Control::Board::PostCycle()
{
	/*
	 * Step 1: Finish nothing, as it readied nothing.
	 */
}
