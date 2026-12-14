#include "Program.h"
#include "platform/linux/Node.h"
#include "runtime/Platform.h"
#include <tuple>

const Control::node_name_t& Control::Linux::NodeName()
{
	return Program::NAME;
}

int main()
{
	Control::Platform::Init();

	if (!Program::node_t::Init())
		return 1;
	if (!std::apply([](auto... task) { return (task.Init() && ...); }, Program::tasks_t()))
		return 1;

	while (!Control::Platform::Stopping())
	{
		Control::Platform::PreCycle();
		Program::node_t::Dispatch();
		Control::Platform::PostCycle();
		std::apply([](auto... task) { (task.Dispatch(), ...); }, Program::tasks_t());
	}
	return 0;
}
