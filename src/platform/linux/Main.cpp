#include "Program.h"
#include "ctrl_rt/Platform.h"
#include <tuple>

int main()
{
	Control::Platform::Init();

	if (!Program::node_t::Init())
		return 1;
	if (!std::apply([](auto... task) { return (task.Init() && ...); }, Program::tasks_t()))
		return 1;

	while (!Control::Platform::Stopping())
	{
		Program::node_t::Dispatch();
		std::apply([](auto... task) { (task.Dispatch(), ...); }, Program::tasks_t());
	}
	return 0;
}
