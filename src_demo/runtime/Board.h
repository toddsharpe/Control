#pragma once

/**
 * What a node's board does around each of its cycles, which the loop running the node calls; each platform's board defines these.
 */
namespace Control::Board
{
	/**
	 * Readies the board for a node's cycle, before the node runs it.
	 */
	void PreCycle();

	/**
	 * Finishes the board's part of a node's cycle, after the node ran it.
	 */
	void PostCycle();
}
