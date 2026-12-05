#pragma once

#include <cstddef>
#include <cstring>

namespace control
{
	/**
	 * A model's nodes as one type, so a platform's main can pick the node it runs by name and build it on its own link.
	 *
	 * @tparam T_nodes Each node's generated Node.
	 */
	template <class... T_nodes>
	struct NodeList
	{
		/**
		 * How many nodes the model has.
		 */
		static constexpr size_t COUNT = sizeof...(T_nodes);

		/**
		 * Every node's name, in the model's order.
		 */
		static constexpr const char* NAMES[] = { T_nodes::NAME... };

		/**
		 * Calls a visitor with the node of a name as its template argument, as visitor.template operator()<T_node>().
		 *
		 * @param name The node's name.
		 * @param visitor The visitor.
		 *
		 * @return false when no node has the name.
		 */
		template <typename T_visitor>
		static bool With(const char* const name, T_visitor&& visitor)
		{
			return ((strcmp(name, T_nodes::NAME) == 0 && (visitor.template operator()<T_nodes>(), true)) || ...);
		}
	};
}
