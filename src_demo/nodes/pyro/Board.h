#pragma once

#include "demo/Types.h"

/**
 * The pyro board's hardware as its calcs reach it, as Nighthawk's flight_read and flight_write reach a board's, which each platform's boards/pyro defines: a simulated board on Linux, the board's drivers on the STM32H7.
 */
namespace Demo::Board
{
	/**
	 * Reads the board's hardware.
	 *
	 * @param[out] in What it reads.
	 *
	 * @return true when the reading is this cycle's.
	 */
	bool Read(BoardInputs& in);

	/**
	 * Drives the board's hardware.
	 *
	 * @param out What to drive it to.
	 *
	 * @return true when it was driven.
	 */
	bool Write(const BoardOutputs& out);
}
