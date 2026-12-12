#pragma once

#include "runtime/Calc.h"
#include "runtime/Place.h"
#include "runtime/Print.h"
#include "runtime/Time.h"
#include "runtime/Tuple.h"
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <utility>

namespace Control
{
	/**
	 * Where a machine's view of what it writes holds each field every machine has, its outputs coming after them.
	 */
	namespace MachineSlot
	{
		inline constexpr size_t CURRENT_STATE = 0;
		inline constexpr size_t PREVIOUS_STATE = 1;
		inline constexpr size_t PENDING = 2;
		inline constexpr size_t TICK = 3;
		inline constexpr size_t STATE_ENTRY_TIME = 4;
		inline constexpr size_t CURRENT_PHASE = 5;
		inline constexpr size_t ENABLED = 6;
	}

	/**
	 * A condition of a trigger: a field the machine reads is equal to a threshold.
	 *
	 * @tparam POS The field's place in the machine's view of what it reads.
	 * @tparam VALUE The threshold.
	 */
	template <size_t POS, auto VALUE>
	struct Eq
	{
		template <typename T_in>
		static constexpr bool Holds(const T_in& in)
		{
			return Get<POS>(in) == VALUE;
		}
	};

	/**
	 * A condition of a trigger: a field the machine reads is not equal to a threshold.
	 *
	 * @tparam POS The field's place in the machine's view of what it reads.
	 * @tparam VALUE The threshold.
	 */
	template <size_t POS, auto VALUE>
	struct Ne
	{
		template <typename T_in>
		static constexpr bool Holds(const T_in& in)
		{
			return Get<POS>(in) != VALUE;
		}
	};

	/**
	 * A condition of a trigger: a field the machine reads is less than a threshold.
	 *
	 * @tparam POS The field's place in the machine's view of what it reads.
	 * @tparam VALUE The threshold.
	 */
	template <size_t POS, auto VALUE>
	struct Lt
	{
		template <typename T_in>
		static constexpr bool Holds(const T_in& in)
		{
			return Get<POS>(in) < VALUE;
		}
	};

	/**
	 * A condition of a trigger: a field the machine reads is at most a threshold.
	 *
	 * @tparam POS The field's place in the machine's view of what it reads.
	 * @tparam VALUE The threshold.
	 */
	template <size_t POS, auto VALUE>
	struct Le
	{
		template <typename T_in>
		static constexpr bool Holds(const T_in& in)
		{
			return Get<POS>(in) <= VALUE;
		}
	};

	/**
	 * A condition of a trigger: a field the machine reads is greater than a threshold.
	 *
	 * @tparam POS The field's place in the machine's view of what it reads.
	 * @tparam VALUE The threshold.
	 */
	template <size_t POS, auto VALUE>
	struct Gt
	{
		template <typename T_in>
		static constexpr bool Holds(const T_in& in)
		{
			return Get<POS>(in) > VALUE;
		}
	};

	/**
	 * A condition of a trigger: a field the machine reads is at least a threshold.
	 *
	 * @tparam POS The field's place in the machine's view of what it reads.
	 * @tparam VALUE The threshold.
	 */
	template <size_t POS, auto VALUE>
	struct Ge
	{
		template <typename T_in>
		static constexpr bool Holds(const T_in& in)
		{
			return Get<POS>(in) >= VALUE;
		}
	};

	/**
	 * A trigger of a machine: the command it raises while every one of its conditions holds.
	 *
	 * @tparam COMMAND The command it raises.
	 * @tparam T_conditions Each condition.
	 */
	template <auto COMMAND, class... T_conditions>
	struct Trigger
	{
		static constexpr auto RAISES = COMMAND;

		/**
		 * Says whether every condition holds.
		 *
		 * @param in The machine's view of what it reads.
		 *
		 * @return Whether the trigger raises its command.
		 */
		template <typename T_in>
		static constexpr bool Holds([[maybe_unused]] const T_in& in)
		{
			return (T_conditions::Holds(in) && ...);
		}
	};

	/**
	 * A machine's triggers, in the order the model lists them, the first to hold being the one raised.
	 *
	 * @tparam T_triggers Each trigger.
	 */
	template <class... T_triggers>
	struct Triggers
	{
		/**
		 * Raises the first trigger holding of those a state moves on, while no command is pending.
		 *
		 * @tparam T_moves The state's moves, which say the commands it moves on.
		 * @tparam NONE The command standing for none pending.
		 * @param in The machine's view of what it reads.
		 * @param out The machine's view of what it writes.
		 */
		template <class T_moves, auto NONE, typename T_in, typename T_out>
		static constexpr void Raise([[maybe_unused]] const T_in& in, [[maybe_unused]] const T_out& out)
		{
			(RaiseOne<T_triggers, T_moves, NONE>(in, out), ...);
		}

	private:
		template <class T_trigger, class T_moves, auto NONE, typename T_in, typename T_out>
		static constexpr void RaiseOne([[maybe_unused]] const T_in& in, [[maybe_unused]] const T_out& out)
		{
			if constexpr (T_moves::template TAKES<T_trigger::RAISES>)
			{
				if (Get<MachineSlot::PENDING>(out) == NONE && T_trigger::Holds(in))
					Get<MachineSlot::PENDING>(out) = T_trigger::RAISES;
			}
		}
	};

	/**
	 * A move of a state: the state a command takes the machine to from it.
	 *
	 * @tparam COMMAND The command.
	 * @tparam TARGET The state it moves to.
	 */
	template <auto COMMAND, auto TARGET>
	struct Move
	{
		static constexpr auto ON = COMMAND;

		/**
		 * Moves the machine when the move's command is pending, restarting its tick.
		 *
		 * @param out The machine's view of what it writes.
		 * @param now The cycle's time, which the machine enters the state at.
		 */
		template <typename T_out>
		static constexpr void Apply(const T_out& out, const nano_t now)
		{
			if (Get<MachineSlot::PENDING>(out) == COMMAND)
			{
				Get<MachineSlot::PREVIOUS_STATE>(out) = Get<MachineSlot::CURRENT_STATE>(out);
				Get<MachineSlot::CURRENT_STATE>(out) = TARGET;
				Get<MachineSlot::TICK>(out) = 0u;
				Get<MachineSlot::STATE_ENTRY_TIME>(out) = now;
			}
		}
	};

	/**
	 * A state's moves, in the order the model lists them.
	 *
	 * @tparam T_moves Each move.
	 */
	template <class... T_moves>
	struct Moves
	{
		/**
		 * Whether the state moves on a command.
		 *
		 * @tparam COMMAND The command.
		 */
		template <auto COMMAND>
		static constexpr bool TAKES = ((COMMAND == T_moves::ON) || ...);

		/**
		 * Makes the move whose command is pending, if any.
		 *
		 * @param out The machine's view of what it writes.
		 * @param now The cycle's time.
		 */
		template <typename T_out>
		static constexpr void Apply([[maybe_unused]] const T_out& out, [[maybe_unused]] const nano_t now)
		{
			(T_moves::Apply(out, now), ...);
		}
	};

	/**
	 * The phase a state is in: which of the machine's gated blocks run while it is the state.
	 *
	 * @tparam PHASE The phase, the machine's None for a state in none.
	 * @tparam ENABLED Whether each block runs, in the order the machine's view holds their flags.
	 */
	template <auto PHASE, bool... ENABLED>
	struct Phase
	{
		/**
		 * Sets each block's flag and the machine's phase.
		 *
		 * @param out The machine's view of what it writes.
		 */
		template <typename T_out>
		static constexpr void Apply(const T_out& out)
		{
			Apply(out, std::make_index_sequence<sizeof...(ENABLED)>());
		}

	private:
		template <typename T_out, size_t... I>
		static constexpr void Apply(const T_out& out, std::index_sequence<I...>)
		{
			((Get<MachineSlot::ENABLED + I>(out) = ENABLED), ...);
			Get<MachineSlot::CURRENT_PHASE>(out) = PHASE;
		}
	};

	/**
	 * The phase of a state of a machine with no phases, which gates nothing.
	 */
	struct NoPhase
	{
		template <typename T_out>
		static constexpr void Apply(const T_out&)
		{
		}
	};

	/**
	 * What an event does: sets an output of the machine, or one scalar of it.
	 *
	 * @tparam POS The output's place in the machine's view of what it writes.
	 * @tparam VALUE The value.
	 * @tparam HOPS The path into the output to the scalar set, each step a pointer to a member or an index, none for a scalar output.
	 */
	template <size_t POS, auto VALUE, auto... HOPS>
	struct Set
	{
		template <typename T_out>
		static constexpr void Apply(const T_out& out)
		{
			Reach<HOPS...>(Get<POS>(out)) = VALUE;
		}
	};

	/**
	 * What an event does: leaves a command pending, which the machine moves on next cycle.
	 *
	 * @tparam COMMAND The command.
	 */
	template <auto COMMAND>
	struct Raise
	{
		template <typename T_out>
		static constexpr void Apply(const T_out& out)
		{
			Get<MachineSlot::PENDING>(out) = COMMAND;
		}
	};

	/**
	 * The events of a state on one tick: what the machine does that many cycles after it entered the state.
	 *
	 * @tparam TICK The tick, counted from zero as the machine enters the state.
	 * @tparam T_actions What it does, in the order the model lists them, each a Set or a Raise.
	 */
	template <uint32_t TICK, class... T_actions>
	struct On
	{
		template <typename T_out>
		static constexpr void Apply(const T_out& out)
		{
			if (Get<MachineSlot::TICK>(out) == TICK)
			{
				(T_actions::Apply(out), ...);
			}
		}
	};

	/**
	 * A state's events, by tick.
	 *
	 * @tparam T_ticks Each tick's events.
	 */
	template <class... T_ticks>
	struct Events
	{
		template <typename T_out>
		static constexpr void Apply([[maybe_unused]] const T_out& out)
		{
			(T_ticks::Apply(out), ...);
		}
	};

	/**
	 * A state of a machine: its phase, the moves out of it and its events.
	 *
	 * @tparam STATE The state.
	 * @tparam T_phase Its phase, a Phase, or NoPhase in a machine with none.
	 * @tparam T_moves Its moves, a Moves.
	 * @tparam T_events Its events, an Events.
	 */
	template <auto STATE, class T_phase, class T_moves, class T_events>
	struct State
	{
		static constexpr auto VALUE = STATE;
		using phase_t = T_phase;
		using moves_t = T_moves;
		using events_t = T_events;
	};

	/**
	 * A machine's states, in the order the model lists them, each step of the machine running the part of the one it is in.
	 *
	 * @tparam T_states Each state.
	 */
	template <class... T_states>
	struct States
	{
		/**
		 * Raises a trigger of the state the machine is in.
		 *
		 * @tparam T_machine The machine's data.
		 * @param in The machine's view of what it reads.
		 * @param out The machine's view of what it writes.
		 */
		template <class T_machine, typename T_in, typename T_out>
		static constexpr void Raise(const T_in& in, const T_out& out)
		{
			const auto state = Get<MachineSlot::CURRENT_STATE>(out);
			(void)((state == T_states::VALUE && (T_machine::triggers_t::template Raise<typename T_states::moves_t, T_machine::NONE>(in, out), true)) || ...);
		}

		/**
		 * Makes the pending command's move out of the state the machine is in.
		 *
		 * @param out The machine's view of what it writes.
		 * @param now The cycle's time.
		 */
		template <typename T_out>
		static constexpr void Move(const T_out& out, const nano_t now)
		{
			const auto state = Get<MachineSlot::CURRENT_STATE>(out);
			(void)((state == T_states::VALUE && (T_states::moves_t::Apply(out, now), true)) || ...);
		}

		/**
		 * Sets the phase of the state the machine is in.
		 *
		 * @param out The machine's view of what it writes.
		 */
		template <typename T_out>
		static constexpr void Gate(const T_out& out)
		{
			const auto state = Get<MachineSlot::CURRENT_STATE>(out);
			(void)((state == T_states::VALUE && (T_states::phase_t::Apply(out), true)) || ...);
		}

		/**
		 * Runs this tick's events of the state the machine is in.
		 *
		 * @param out The machine's view of what it writes.
		 */
		template <typename T_out>
		static constexpr void Fire(const T_out& out)
		{
			const auto state = Get<MachineSlot::CURRENT_STATE>(out);
			(void)((state == T_states::VALUE && (T_states::events_t::Apply(out), true)) || ...);
		}
	};

	/**
	 * The calc stepping a machine a cycle, from the data generated for it: its triggers and its states.
	 *
	 * @tparam T_machine The machine's data: its views, triggers_t, states_t, NONE, NAME, TRACE and OUTPUTS.
	 */
	template <class T_machine>
	struct Machine
	{
		using inputs_t = typename T_machine::Inputs;
		using outputs_t = typename T_machine::Outputs;

		/**
		 * Steps the machine: raises a trigger, moves on the pending command, sets its phase, runs its events, then counts the tick.
		 *
		 * @param in The machine's view of what it reads.
		 * @param out The machine's view of what it writes.
		 * @param cycle The cycle.
		 */
		static void Run(const inputs_t& in, const outputs_t& out, const cycle_t& cycle)
		{
			using states_t = typename T_machine::states_t;

			// Step 1: Raise the first trigger that holds, while no command is pending.
			states_t::template Raise<T_machine>(in, out);

			// Step 2: Move on the pending command, then clear it.
			states_t::Move(out, cycle.now);
			Get<MachineSlot::PENDING>(out) = T_machine::NONE;

			// Step 3: Set the phase of the state it is now in.
			states_t::Gate(out);

			// Step 4: Run the state's events on this tick.
			states_t::Fire(out);

			// Step 5: Print the state and outputs, when the machine is traced.
			if constexpr (T_machine::TRACE)
				Trace(out, std::make_index_sequence<T_machine::OUTPUTS.size()>());

			// Step 6: Count the tick.
			Get<MachineSlot::TICK>(out)++;
		}

		/**
		 * Steps a machine that reads no field.
		 *
		 * @param out The machine's view of what it writes.
		 * @param cycle The cycle.
		 */
		static void Run(const outputs_t& out, const cycle_t& cycle)
		{
			Run(inputs_t{}, out, cycle);
		}

	private:
		template <size_t... I>
		static void Trace(const outputs_t& out, std::index_sequence<I...>)
		{
			constexpr size_t FIRST = outputs_t::SIZE - sizeof...(I);
			std::printf("%s state=", T_machine::NAME);
			Print(Get<MachineSlot::CURRENT_STATE>(out));
			((std::printf(" %s=", T_machine::OUTPUTS[I]), Print(Get<FIRST + I>(out))), ...);
			std::printf("\n");
		}
	};
}
