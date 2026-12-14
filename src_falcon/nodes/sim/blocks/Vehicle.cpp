#include "falcon/nodes/sim/blocks/Vehicle_block.h"
#include "runtime/Time.h"
#include <algorithm>
#include <cmath>

namespace
{
	constexpr int MERLINS = 9;

	constexpr int VACUUM = 9;

	constexpr int FINS = 4;

	constexpr double DEGREES = 57.29577951308232;

	constexpr double DENSITY = 1.225;

	constexpr double SCALE_HEIGHT = 500.0;

	constexpr double PUSH = 1.0;

	constexpr double LEG_SPEED = 6.0;

	constexpr double LEG_DRIFT = 2.0;

	constexpr double LEG_TILT = 10.0;

	constexpr double ORBIT_MARGIN = 5.0;

	constexpr double CUTOFF = 1000.0;

	struct body_t
	{
		double gyration;
		double lever;
		double area;
		double fins;
		double thrusters;
	};

	constexpr body_t STACK = { 6.0, 8.0, 3.0, 0.0, 0.0 };

	constexpr body_t BOOSTER = { 5.0, 7.0, 36.0, 32.0, 48750.0 };

	constexpr body_t UPPER = { 2.5, 3.0, 1.0, 0.0, 0.0 };

	struct forces_t
	{
		double mass;
		double thrust;
		double gimbal;
		double fin;
		double thrusters;
	};

	struct world_t
	{
		double dt;
		double g;
		double orbit;
	};

	template <typename T_stage>
	void Fly(const T_stage& stage, const body_t& body, const forces_t& forces, const world_t& world, const bool held)
	{
		const double pitch = stage.pitch / DEGREES;
		const double speed = std::hypot(stage.vx, stage.vz);
		const double q = 0.5 * DENSITY * std::exp(-std::max(stage.z, 0.0) / SCALE_HEIGHT) * speed * speed;
		const double drag = speed > 0.0 ? q * body.area / speed : 0.0;
		const double ax = (forces.thrust * std::sin(pitch) - drag * stage.vx) / forces.mass;
		const double az = (forces.thrust * std::cos(pitch) - drag * stage.vz) / forces.mass;
		stage.accel = static_cast<float>(std::hypot(ax, az));
		stage.q = static_cast<float>(q);
		if (held)
		{
			stage.vx = 0.0;
			stage.vz = 0.0;
			stage.rate = 0.0;
			return;
		}

		const double gravity = world.g * (1.0 - (stage.vx / world.orbit) * (stage.vx / world.orbit));
		const double torque = forces.thrust * body.lever * std::sin(forces.gimbal / DEGREES) + q * body.fins * forces.fin / DEGREES + body.thrusters * forces.thrusters;
		stage.vx += ax * world.dt;
		stage.vz += (az - gravity) * world.dt;
		stage.x += stage.vx * world.dt;
		stage.z += stage.vz * world.dt;
		stage.rate += torque / (forces.mass * body.gyration * body.gyration) * DEGREES * world.dt;
		stage.pitch += stage.rate * world.dt;
	}

	template <typename T_to, typename T_from>
	void Copy(const T_to& to, const T_from& from)
	{
		to.x = from.x;
		to.z = from.z;
		to.vx = from.vx;
		to.vz = from.vz;
		to.pitch = from.pitch;
		to.rate = from.rate;
		to.accel = from.accel;
		to.q = from.q;
	}
}

template <falcon::Block::Vehicle::Params param>
bool falcon::Block::Vehicle::Init(const Inputs&, const Outputs& out)
{
	out.s1.prop = param.BoostPropellant;
	out.s2.prop = param.UpperPropellant;
	return true;
}

template <falcon::Block::Vehicle::Params param>
void falcon::Block::Vehicle::Run(const Inputs& in, const Outputs& out)
{
	const world_t world = { static_cast<double>(param.Period) / Control::SECOND, param.G, param.OrbitSpeed };

	double boost = 0.0;
	double vectored = 0.0;
	double burned = 0.0;
	for (int i = 0; i < MERLINS; i++)
	{
		boost += in.engine.thrust[i];
		vectored += in.engine.thrust[i] * in.engine.gimbal[i];
		burned += in.engine.flow[i];
	}
	const double gimbal = boost > 0.0 ? vectored / boost : 0.0;

	double fin = 0.0;
	for (int i = 0; i < FINS; i++)
		fin += in.fin.angle[i] / FINS;

	out.s1.prop = std::max(out.s1.prop - burned * world.dt, 0.0);
	out.s2.prop = std::max(out.s2.prop - in.engine.flow[VACUUM] * world.dt, 0.0);
	if (in.act.destruct[0])
		out.s1.destroyed = true;
	if (in.act.destruct[1])
		out.s2.destroyed = true;
	if (in.act.release)
		out.flag.released = true;
	if (in.act.fairing)
		out.flag.fairing = true;

	const double upper = param.UpperDry + (out.flag.fairing ? 0.0 : param.FairingMass) + out.s2.prop;
	if (!out.flag.separated)
	{
		const double mass = param.BoostDry + out.s1.prop + upper;
		const bool held = !out.flag.liftoff && (!out.flag.released || boost <= mass * param.G);
		Fly(out.s1, STACK, { mass, boost, gimbal, 0.0, 0.0 }, world, held);
		Copy(out.s2, out.s1);
		if (!held)
			out.flag.liftoff = true;

		if (in.act.separate && out.flag.liftoff)
		{
			out.flag.separated = true;
			out.s2.vx += PUSH * std::sin(out.s2.pitch / DEGREES);
			out.s2.vz += PUSH * std::cos(out.s2.pitch / DEGREES);
		}
	}
	else
	{
		if (!out.flag.landed && !out.flag.crashed)
		{
			Fly(out.s1, BOOSTER, { param.BoostDry + out.s1.prop, boost, gimbal, fin, in.act.rcs[0] }, world, false);
			out.s1.maxq = std::max(out.s1.maxq, out.s1.q);
			if (out.s1.z <= 0.0)
			{
				out.touchdown.speed = static_cast<float>(-out.s1.vz);
				out.touchdown.drift = static_cast<float>(out.s1.vx);
				out.touchdown.tilt = static_cast<float>(std::remainder(out.s1.pitch, 360.0));
				out.flag.landed = in.legs.down && !out.s1.destroyed && out.touchdown.speed <= LEG_SPEED && std::fabs(out.touchdown.drift) <= LEG_DRIFT && std::fabs(out.touchdown.tilt) <= LEG_TILT;
				out.flag.crashed = !out.flag.landed;
				out.s1.z = 0.0;
				out.s1.vx = 0.0;
				out.s1.vz = 0.0;
				out.s1.rate = 0.0;
			}
		}

		if (out.s2.z > 0.0)
			Fly(out.s2, UPPER, { upper, in.engine.thrust[VACUUM], in.engine.gimbal[VACUUM], 0.0, in.act.rcs[1] }, world, false);
	}

	out.flag.orbit = out.flag.separated && out.s2.vx >= param.OrbitSpeed - ORBIT_MARGIN && in.engine.thrust[VACUUM] < CUTOFF;
	if (out.flag.liftoff)
		out.met += static_cast<float>(world.dt);
}

#include "falcon/nodes/sim/blocks/instances/Vehicle_block.h"
