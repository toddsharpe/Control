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
	Demo::BoardOutputs driven;

	/**
	 * How many cycles the igniter has carried current.
	 */
	int fired = 0;
}

bool Demo::Board::Read(BoardInputs& in)
{
	/*
	 * Step 1: Read the bus, sagging while the igniter draws, and continuity across the bridge wire until it burns through.
	 */
	const bool whole = fired < BURN;
	in.Bus = driven.Arm && driven.Fire && whole ? BUS - SAG : BUS;
	in.Continuity = whole ? SENSE : 0.0f;
	return true;
}

bool Demo::Board::Write(const BoardOutputs& out)
{
	/*
	 * Step 1: Drive the relay and the switch, current flowing through the igniter only while both are closed.
	 */
	driven = out;
	if (out.Arm && out.Fire)
		fired++;
	return true;
}
