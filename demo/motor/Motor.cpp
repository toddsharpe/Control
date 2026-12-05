#include "demo/motor/Motor.h"
#include "demo/motor1/Node.h"
#include "demo/motor2/Node.h"

void demo::motor1::Step(const Inputs& in, State& state, const control::nano_t)
{
	motor::Step<0>(in, state, static_cast<float>(Node::PERIOD) / control::SECOND);
}

void demo::motor2::Step(const Inputs& in, State& state, const control::nano_t)
{
	motor::Step<1>(in, state, static_cast<float>(Node::PERIOD) / control::SECOND);
}
