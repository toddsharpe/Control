#pragma once

/**
 * What Linux's platform adds to Control::Platform: a console that can keep a copy of what it writes, as a board without a terminal of its own sends its console.
 */
namespace Control::Platform
{
	/**
	 * Has the console keep a copy of what it writes, for a node's console frames to take, or stop and drop what it kept.
	 *
	 * @param keep Whether to keep a copy.
	 */
	void KeepConsole(const bool keep);
}
