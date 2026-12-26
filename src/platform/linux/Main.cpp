#include "Program.h"
#include "ctrl_rt/Platform.h"
#include <tuple>

Control::node_id_t Platform::GetNodeId()
{
	return CONTROL_NODE::NODE_ID;
}

int main()
{
	Platform::Init();

	if (!CONTROL_NODE::Node::Init())
		return 1;
	if (!std::apply([](auto... task) { return (task.Init() && ...); }, CONTROL_NODE::tasks_t()))
		return 1;

	while (!Platform::Stopping())
	{
		CONTROL_NODE::Node::Dispatch();
		std::apply([](auto... task) { (task.Dispatch(), ...); }, CONTROL_NODE::tasks_t());
	}
	return 0;
}
