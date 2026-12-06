#include "Asserts.h"
#include <cstdio>

void WireTests();
void FrameTests();
void CommandTests();
void FieldTests();
void MachineTests();
void CalcTests();
void NodeTests();
void RoundTripTests();
void UdpTests();

int main()
{
	WireTests();
	FrameTests();
	CommandTests();
	FieldTests();
	MachineTests();
	CalcTests();
	NodeTests();
	RoundTripTests();
	UdpTests();

	printf("tests: %d checks, %d failed\n", tests::checks, tests::failures);
	return tests::failures == 0 ? 0 : 1;
}
