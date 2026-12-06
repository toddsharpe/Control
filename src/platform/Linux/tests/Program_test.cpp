#include "Asserts.h"
#include "demo/motor2/Program.h"
#include <cstring>
#include <type_traits>

void ProgramTests()
{
	/*
	 * Step 1: Fix a node's identity when its exe builds: motor2's program is motor2, the second Motor the Rocket manifest lists.
	 */
	static_assert(std::is_same_v<program::node_t, demo::motor2::Node>);
	AssertEqual(strcmp(program::node_t::NAME, "motor2"), 0);
	AssertEqual(program::node_t::RATE, 100u);
	Assert(demo::motor2::NODE_NAME[5] == '2' && demo::motor2::NODE_NAME[6] == 0);
}
