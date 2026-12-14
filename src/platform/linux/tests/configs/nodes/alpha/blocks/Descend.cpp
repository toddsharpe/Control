#include "check/nodes/alpha/blocks/Descend_block.h"

bool check::Block::Descend::Init(const Inputs&, const Outputs& out)
{
	/*
	 * Step 1: Start each output from a value of its own, which it holds until the first cycle.
	 */
	out.all.b = true;
	out.all.u8 = 0xff;
	out.all.u16 = 65535;
	out.all.u32 = 7;
	out.all.u64 = 18446744073709551615u;
	out.all.i8 = -128;
	out.all.i16 = -2;
	out.all.i32 = INT32_MIN;
	out.all.i64 = INT64_MIN;
	out.all.f32 = 1.5f;
	out.all.f64 = -0.25;
	out.alpha.mode = alpha::Mode::Run;
	for (int row = 0; row < 2; row++)
	{
		for (int column = 0; column < 3; column++)
			out.Grid[row][column] = static_cast<float>(row * 3 + column + 1);
	}
	out.Modes[0] = alpha::Mode::Halt;
	out.Modes[1] = alpha::Mode::Idle;
	for (uint16_t& ramp : out.Ramp)
		ramp = 9;
	out.all.pose.height = 2.5f;
	out.all.pose.tilt[0] = 1.0f;
	out.all.pose.tilt[1] = -1.0f;
	out.all.pose.level = band::High;
	out.all.pose.pair.low = 1;
	out.all.pose.pair.count = -3;
	out.Pairs.low[0] = 2;
	out.Pairs.count[0] = 5;
	out.Pairs.low[1] = 3;
	out.Pairs.count[1] = -6;
	out.Level = 100;
	return true;
}

void check::Block::Descend::Run(const Inputs& in, const Outputs& out)
{
	/*
	 * Step 1: Count cycles in All.U32, descend Level by five a cycle, take Go from the operator's command, and copy what Trim had counted by last cycle.
	 */
	out.all.u32++;
	out.Level = out.Level > 5 ? out.Level - 5 : 0;
	out.Go = in.cmd.go;
	out.Lag = in.trim.count;
}
