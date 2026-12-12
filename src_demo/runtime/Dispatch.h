#pragma once

#include "runtime/Calc.h"
#include "runtime/Frame.h"
#include "runtime/Message.h"
#include "runtime/Place.h"
#include "runtime/Receive.h"
#include "runtime/Time.h"
#include "runtime/Transport.h"
#include "runtime/TripleBuffer.h"
#include "runtime/Tuple.h"
#include <cstddef>
#include <cstdint>
#include <type_traits>
#include <utility>

namespace Control
{
	/**
	 * What a node's steps start on: its views and what its calcs keep.
	 *
	 * @tparam T_views The node's views.
	 * @tparam T_memory What the node's calcs keep between cycles.
	 */
	template <class T_views, class T_memory>
	struct init_context_t
	{
		const T_views& views;
		T_memory& memory;
	};

	/**
	 * What a task's steps run on a cycle: the links to its host, its views, what its calcs keep and the cycle.
	 *
	 * @tparam T_links The links' type.
	 * @tparam T_views The task's views.
	 * @tparam T_memory What the task's calcs keep between cycles.
	 */
	template <class T_links, class T_views, class T_memory>
	struct task_context_t
	{
		T_links& links;
		const T_views& views;
		T_memory& memory;
		const cycle_t& cycle;
	};

	/**
	 * What a node's steps run on a cycle: its link, the links to its tasks, the frames it holds, its views, what its calcs keep and the cycle.
	 *
	 * @tparam T_transport The link's type.
	 * @tparam T_links The links' type.
	 * @tparam T_inbox The frames the node holds until the steps taking them.
	 * @tparam T_views The node's views.
	 * @tparam T_memory What the node's calcs keep between cycles.
	 */
	template <class T_transport, class T_links, class T_inbox, class T_views, class T_memory>
	struct node_context_t
	{
		T_transport& transport;
		T_links& links;
		T_inbox& inbox;
		const T_views& views;
		T_memory& memory;
		const cycle_t& cycle;
	};

	/**
	 * The triple buffer of one share between a node and a task, as a step's end.
	 *
	 * @tparam T_message The share.
	 */
	template <class T_message>
	struct link_end_t
	{
		/**
		 * Reaches the share's triple buffer among the links.
		 *
		 * @param context What the step runs on.
		 *
		 * @return The triple buffer.
		 */
		template <typename T_context>
		constexpr auto& Of(const T_context& context) const
		{
			return context.links.template Get<T_message>();
		}
	};

	/**
	 * The triple buffer of a share, which generated data names a step's end by.
	 *
	 * @tparam T_message The share.
	 */
	template <class T_message>
	inline constexpr link_end_t<T_message> LINK = {};

	/**
	 * A service on the node's link, as a step's end.
	 */
	struct frame_end_t
	{
		size_t service;

		/**
		 * Gives the node's link and the service on it.
		 *
		 * @param context What the step runs on.
		 *
		 * @return The link and the service.
		 */
		template <typename T_context>
		constexpr auto Of(const T_context& context) const
		{
			return port_t<std::remove_reference_t<decltype(context.transport)>>{ context.transport, service };
		}
	};

	/**
	 * A service on the node's link, which generated data names a step's end by.
	 *
	 * @tparam SERVICE The service's index.
	 */
	template <size_t SERVICE>
	inline constexpr frame_end_t FRAME = { SERVICE };

	/**
	 * Resolves one end of a step to what its calc takes: a view, what the calc keeps, a held frame, a triple buffer or a service on the link.
	 *
	 * @tparam END A pointer to a member of the node's views, memory or inbox, or a LINK or FRAME.
	 * @param context What the step runs on.
	 *
	 * @return The end, by reference unless it is a service on the link.
	 */
	template <auto END, typename T_context>
	constexpr decltype(auto) Resolve(const T_context& context)
	{
		if constexpr (std::is_member_object_pointer_v<decltype(END)>)
		{
			using class_t = typename ClassOf<decltype(END)>::type;
			if constexpr (std::is_base_of_v<class_t, std::remove_cvref_t<decltype(context.views)>>)
				return (context.views.*END);
			else if constexpr (std::is_same_v<class_t, std::remove_cvref_t<decltype(context.memory)>>)
				return (context.memory.*END);
			else
				return (context.inbox.*END);
		}
		else
		{
			return END.Of(context);
		}
	}

	/**
	 * One step of a node's dispatch as generated data lists it: a calc and the ends it runs on, in the order its Run takes them.
	 *
	 * @tparam T_calc The calc: a model's own, or the runtime's for a machine, an override, or a message sent or taken.
	 * @tparam ENDS Each end, as Resolve takes it.
	 */
	template <class T_calc, auto... ENDS>
	struct Step
	{
		/**
		 * Starts the calc on its ends.
		 *
		 * @param context What the step starts on.
		 */
		template <typename T_context>
		static void Init([[maybe_unused]] const T_context& context)
		{
			T_calc::Init(Resolve<ENDS>(context)...);
		}

		/**
		 * Runs the calc on its ends for a cycle.
		 *
		 * @param context What the step runs on.
		 */
		template <typename T_context>
		static void Run(const T_context& context)
		{
			T_calc::Run(Resolve<ENDS>(context)..., context.cycle);
		}
	};

	/**
	 * A calc with the parameters one instance gives it, fixed as the program compiles.
	 *
	 * @tparam T_calc The calc.
	 * @tparam PARAMS The instance's parameters.
	 */
	template <class T_calc, auto PARAMS>
	struct With
	{
		template <typename... T_ends>
		static void Init(T_ends&&... ends)
		{
			T_calc::template Init<PARAMS>(std::forward<T_ends>(ends)...);
		}

		template <typename... T_ends>
		static void Run(T_ends&&... ends)
		{
			T_calc::template Run<PARAMS>(std::forward<T_ends>(ends)...);
		}
	};

	/**
	 * A step that runs only while a machine's phase enables it, though it starts regardless.
	 *
	 * @tparam VIEW The machine's view of what it writes, a member of the node's views.
	 * @tparam FLAG The place of the step's flag in that view.
	 * @tparam T_step The step.
	 */
	template <auto VIEW, size_t FLAG, class T_step>
	struct Gated
	{
		template <typename T_context>
		static void Init(const T_context& context)
		{
			T_step::Init(context);
		}

		template <typename T_context>
		static void Run(const T_context& context)
		{
			if (Get<FLAG>(context.views.*VIEW))
				T_step::Run(context);
		}
	};

	/**
	 * A node's steps, in the order they run.
	 *
	 * @tparam T_steps Each step.
	 */
	template <class... T_steps>
	struct Steps
	{
		/**
		 * Starts each step, in order.
		 *
		 * @param context What the steps start on.
		 */
		template <typename T_context>
		static void Init([[maybe_unused]] const T_context& context)
		{
			(T_steps::Init(context), ...);
		}

		/**
		 * Runs each step for a cycle, in order.
		 *
		 * @param context What the steps run on.
		 */
		template <typename T_context>
		static void Run([[maybe_unused]] const T_context& context)
		{
			(T_steps::Run(context), ...);
		}
	};

	/**
	 * The calc writing each field a step writes that the operator may override: the operator's value while they override it, else what the step wrote.
	 */
	struct Override
	{
		/**
		 * Writes each field before the first cycle.
		 *
		 * @param mux For each field in turn, the field, what its step wrote, whether the operator overrides it, and the operator's value.
		 */
		template <typename T_mux>
		static constexpr void Init(const T_mux& mux)
		{
			static_assert(T_mux::SIZE % 4 == 0, "an override's view holds four fields per field overridden");
			Mux(mux, std::make_index_sequence<T_mux::SIZE / 4>());
		}

		/**
		 * Writes each field after its step ran.
		 *
		 * @param mux For each field in turn, the field, what its step wrote, whether the operator overrides it, and the operator's value.
		 */
		template <typename T_mux>
		static constexpr void Run(const T_mux& mux, const cycle_t&)
		{
			Init(mux);
		}

	private:
		template <typename T_mux, size_t... I>
		static constexpr void Mux(const T_mux& mux, std::index_sequence<I...>)
		{
			((Get<4 * I>(mux) = Get<4 * I + 2>(mux) ? Get<4 * I + 3>(mux) : Get<4 * I + 1>(mux)), ...);
		}
	};

	/**
	 * One triple buffer of a node's links, holding a share's devices and when they were published.
	 *
	 * @tparam T_buffer The platform's triple buffer, a template on what it holds.
	 * @tparam T_message The share.
	 */
	template <template <typename> class T_buffer, class T_message>
	struct link_t
	{
		T_buffer<stamped_t<typename T_message::Payload>> buffer = {};
	};

	/**
	 * The triple buffers a node and its tasks share through, one per share between them, reached by the share.
	 *
	 * @tparam T_buffer The platform's triple buffer, a template on what it holds.
	 * @tparam T_messages Each share.
	 */
	template <template <typename> class T_buffer, class... T_messages>
	struct Links : link_t<T_buffer, T_messages>...
	{
		/**
		 * Reaches a share's triple buffer.
		 *
		 * @tparam T_message The share.
		 *
		 * @return The triple buffer.
		 */
		template <class T_message>
		constexpr T_buffer<stamped_t<typename T_message::Payload>>& Get()
		{
			return static_cast<link_t<T_buffer, T_message>&>(*this).buffer;
		}
	};

	/**
	 * A node's or task's generated data put to work: its steps started, its frames received and its dispatch run.
	 *
	 * @tparam T_node The node's or task's data: its types, PERIOD, init_t, run_t and, for a node, receive_t.
	 */
	template <class T_node>
	struct Dispatch
	{
		using views_t = typename T_node::views_t;
		using memory_t = typename T_node::memory_t;

		/**
		 * Starts each calc instance, in the node's order, before its first cycle, then writes each field it writes that the operator may override.
		 *
		 * @param views The node's views.
		 * @param[in,out] memory What the node's calcs keep between cycles.
		 */
		static void Init(const views_t& views, memory_t& memory)
		{
			const init_context_t<views_t, memory_t> context = { views, memory };
			T_node::init_t::Init(context);
		}

		/**
		 * Takes one frame that came in on a service, a command into the node's fields through its views and a message's held until the step taking it.
		 *
		 * @param frame The frame.
		 * @param length The frame's length in bytes.
		 * @param service The index of the service it came in on.
		 * @param[in,out] inbox The frames the node holds until the steps taking them.
		 * @param views The node's views.
		 *
		 * @return Accepted when a message or command took it, Ignored when it was for another node, Rejected when nothing in the model sends it there.
		 */
		template <typename T_inbox>
		static rx_e Receive(const uint8_t* const frame, const size_t length, const size_t service, T_inbox& inbox, const views_t& views)
		{
			return T_node::receive_t::Receive(frame, length, service, inbox, views);
		}

		/**
		 * Runs a node's dispatch for a cycle, each step in the order the node lists them.
		 *
		 * @param transport The link the frames go out on.
		 * @param[in,out] links The triple buffers the node and its tasks share through.
		 * @param[in,out] inbox The frames the node holds until the steps taking them.
		 * @param views The node's views.
		 * @param[in,out] memory What the node's calcs keep between cycles.
		 * @param count The node's cycle count, which says what is due.
		 * @param now The cycle's time.
		 */
		template <Transport T_transport, typename T_links, typename T_inbox>
		static void Run(T_transport& transport, T_links& links, T_inbox& inbox, const views_t& views, memory_t& memory, const uint64_t count, const nano_t now)
		{
			const cycle_t cycle = { now, T_node::PERIOD, count };
			const node_context_t<T_transport, T_links, T_inbox, views_t, memory_t> context = { transport, links, inbox, views, memory, cycle };
			T_node::run_t::Run(context);
		}

		/**
		 * Runs a task's dispatch for a cycle, each step in the order the task lists them.
		 *
		 * @param[in,out] links The triple buffers the task and its host share through.
		 * @param views The task's views.
		 * @param[in,out] memory What the task's calcs keep between cycles.
		 * @param count The task's cycle count, which says what is due.
		 * @param now The cycle's time.
		 */
		template <typename T_links>
		static void Run(T_links& links, const views_t& views, memory_t& memory, const uint64_t count, const nano_t now)
		{
			const cycle_t cycle = { now, T_node::PERIOD, count };
			const task_context_t<T_links, views_t, memory_t> context = { links, views, memory, cycle };
			T_node::run_t::Run(context);
		}
	};
}
