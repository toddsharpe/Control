#pragma once

#include "runtime/Time.h"
#include <cstddef>
#include <cstdint>

namespace Control
{
	/**
	 * A generated task as it runs beside its node: its fields, what its calcs keep, the views they and its shares read and write its fields through, and the triple buffers it shares with its node through, run a cycle at a time by whatever its platform drives it with, a timer's interrupt or a thread.
	 *
	 * @tparam T_task The task's generated Task, which supplies its types, period, Init, Take, Expect, Run and Publish.
	 * @tparam T_links The node's Links on the platform's triple buffer, which the node holds too.
	 */
	template <class T_task, class T_links>
	class Task
	{
	public:
		using state_t = typename T_task::state_t;
		using inputs_t = typename T_task::inputs_t;
		using memory_t = typename T_task::memory_t;
		using views_t = typename T_task::views_t;

		/**
		 * The time between cycles, which whatever drives the task, a timer or a loop, keeps.
		 */
		static constexpr nano_t PERIOD = T_task::PERIOD;

		/**
		 * Starts every field, and what each calc keeps, at its default, binds each calc instance's and share's views to its fields, then runs each calc instance's Init in the task's order.
		 *
		 * @param links The triple buffers the task shares with its node through.
		 */
		explicit Task(T_links& links) :
			state(),
			inputs(),
			memory(),
			views(state, inputs),
			links(links),
			cycle()
		{
			T_task::Init(views, memory);
		}

		/**
		 * Refuses a copy, whose views would still name the original's fields.
		 */
		Task(const Task&) = delete;

		/**
		 * Runs one cycle: takes the newest of what its node shared with it, clears the connected of each share whose slot was due and did not come, runs its machines and calcs, then publishes what its node takes from it when its period comes round; the generated code neither waits, prints nor allocates, so an interrupt can run it.
		 *
		 * @param now The cycle's time.
		 */
		void Cycle(const nano_t now)
		{
			T_task::Take(links, views, now);
			T_task::Expect(views, now);
			T_task::Run(views, memory, now);
			T_task::Publish(links, cycle, now, views);
			cycle++;
		}

		/**
		 * Gives the fields the task's calcs write.
		 *
		 * @return The state.
		 */
		const state_t& State() const
		{
			return state;
		}

		/**
		 * Gives the fields generated code writes, its copies of what its node shares with it among them.
		 *
		 * @return The inputs.
		 */
		const inputs_t& Inputs() const
		{
			return inputs;
		}

		/**
		 * Counts the cycles run.
		 *
		 * @return The count.
		 */
		uint64_t Cycles() const
		{
			return cycle;
		}

	private:
		state_t state;
		inputs_t inputs;
		memory_t memory;
		const views_t views;
		T_links& links;
		uint64_t cycle;
	};

	/**
	 * Makes a generated task on its node's links, the links' type taken from the links.
	 *
	 * @tparam T_task The task's generated Task.
	 * @param links The triple buffers the task shares with its node through.
	 *
	 * @return The task.
	 */
	template <class T_task, class T_links>
	Task<T_task, T_links> MakeTask(T_links& links)
	{
		return Task<T_task, T_links>(links);
	}

	/**
	 * The tasks a node runs beside it as one type, which a platform's main walks to start each.
	 *
	 * @tparam T_tasks Each task's generated Task.
	 */
	template <class... T_tasks>
	struct TaskList
	{
		static constexpr size_t COUNT = sizeof...(T_tasks);

		/**
		 * Calls a visitor once per task, the task's generated Task its template argument, in the node's order.
		 *
		 * @tparam T_visitor What takes each task, a lambda with a template parameter list.
		 * @param visitor The visitor.
		 */
		template <typename T_visitor>
		static void Each(T_visitor&& visitor)
		{
			(visitor.template operator()<T_tasks>(), ...);
		}
	};
}
