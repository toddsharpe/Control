#pragma once

namespace demo
{
	struct board_inputs
	{
		float bus;
		float continuity;
	};

	struct board_outputs
	{
		bool arm;
		bool fire;
	};
}

/**
 * The pyro board's hardware as its blocks reach it, which each platform's boards/pyro defines: a simulated board on Linux, the board's drivers on the STM32H7.
 */
namespace demo::Board
{
	/**
	 * Reads the board's hardware.
	 *
	 * @param[out] in What it reads.
	 *
	 * @return true when the reading is this cycle's.
	 */
	bool Read(board_inputs& in);

	/**
	 * Drives the board's hardware.
	 *
	 * @param out What to drive it to.
	 *
	 * @return true when it was driven.
	 */
	bool Write(const board_outputs& out);
}
