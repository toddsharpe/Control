#include "Asserts.h"
#include "demo/motor2/Program.h"
#include <cstring>
#include <type_traits>

void ProgramTests()
{
	/*
	 * Step 1: Fix a node's identity when its exe builds: motor2's program is motor2, the second motor the rocket manifest lists.
	 */
	static_assert(std::is_same_v<Program::node_t, Demo::motor2::Node>);
	AssertEqual(strcmp(Program::node_t::NAME, "motor2"), 0);
	AssertEqual(Program::node_t::PERIOD, 10 * Control::MILLISECOND);
	AssertEqual(Program::node_t::RATE, 100.0);
	Assert(Demo::motor2::NODE_NAME[5] == '2' && Demo::motor2::NODE_NAME[6] == 0);
}
