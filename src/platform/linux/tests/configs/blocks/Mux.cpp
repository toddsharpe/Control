#include "check/blocks/Mux_block.h"

template <typename T>
bool check::Block::Mux<T>::Init(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
	return true;
}

template <typename T>
void check::Block::Mux<T>::Run(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}

#include "check/blocks/instances/Mux_block.h"
