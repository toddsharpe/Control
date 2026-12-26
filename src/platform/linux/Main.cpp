#include "Program.h"
#include "ctrl_rt/Platform.h"
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <tuple>

namespace
{
	Control::node_id_t id = 0;
}

Control::node_id_t Platform::GetNodeId()
{
	return id;
}

int main(int argc, char** argv)
{
	char* end = nullptr;
	const unsigned long given = argc == 2 ? strtoul(argv[1], &end, 10) : 0;
	if (argc != 2 || end == argv[1] || *end != '\0' || given > UINT16_MAX)
	{
		fprintf(stderr, "usage: %s <node id>\n", argv[0]);
		return 2;
	}
	id = static_cast<Control::node_id_t>(given);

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
