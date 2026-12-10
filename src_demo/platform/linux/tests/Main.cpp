#include "Asserts.h"
#include <cstdio>

void WireTests();
void FrameTests();
void CommandTests();
void FieldTests();
void MachineTests();
void CalcTests();
void NodeTests();
void TaskTests();
void RunTests();
void RoundTripTests();
void UdpTests();
void SharedTests();
void PadTests();
void ProgramTests();

int main()
{
	WireTests();
	FrameTests();
	CommandTests();
	FieldTests();
	MachineTests();
	CalcTests();
	NodeTests();
	TaskTests();
	RunTests();
	RoundTripTests();
	UdpTests();
	SharedTests();
	PadTests();
	ProgramTests();

	printf("tests: %d checks, %d failed\n", Tests::checks, Tests::failures);
	return Tests::failures == 0 ? 0 : 1;
}
