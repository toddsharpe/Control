#include "nighthawk/rocket/blocks/Mux_block.h"

template <typename T>
bool nighthawk::Mux::Init(const Inputs<T>& in, const Outputs<T>& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
	return true;
}

template <typename T>
void nighthawk::Mux::Run(const Inputs<T>& in, const Outputs<T>& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}

#include "nighthawk/rocket/blocks/instances/Mux_block.h"
