#pragma once

#include <cstddef>
#include <type_traits>

namespace Control
{
	/**
	 * The class a pointer to a member is a member of, as its type member.
	 *
	 * @tparam T The pointer's type.
	 */
	template <typename T>
	struct ClassOf;

	template <typename T_member, class T_class>
	struct ClassOf<T_member T_class::*>
	{
		using type = T_class;
	};

	/**
	 * Takes one step into an object: a member by a pointer to it, or an element by its index.
	 *
	 * @tparam STEP The pointer to the member or the index.
	 * @param object The object.
	 *
	 * @return The member or element.
	 */
	template <auto STEP, typename T>
	constexpr auto& Follow(T& object)
	{
		if constexpr (std::is_member_object_pointer_v<decltype(STEP)>)
			return object.*STEP;
		else
			return object[STEP];
	}

	/**
	 * Follows a path of members and indices into an object, each step into what the last reached.
	 *
	 * @tparam PATH Each step, a pointer to a member or an index.
	 * @param object The object.
	 *
	 * @return What the path reaches, the object itself when it is empty.
	 */
	template <typename T>
	constexpr T& Reach(T& object)
	{
		return object;
	}

	template <auto STEP, auto... REST, typename T>
	constexpr auto& Reach(T& object)
	{
		return Reach<REST...>(Follow<STEP>(object));
	}

	/**
	 * A field as a wire gives it to a view, which binds only a reference to the field itself, so a view of another type does not compile where a conversion would have bound it to a temporary.
	 *
	 * @tparam T The field's type.
	 */
	template <typename T>
	struct exact_t
	{
		T& field;

		constexpr operator T&() const
		{
			return field;
		}

		template <typename U>
			requires (std::is_convertible_v<T, U> && !std::is_convertible_v<T*, U*>)
		operator U&() const = delete;
	};

	/**
	 * Gives a field as a wire gives it to a view.
	 *
	 * @param field The field.
	 *
	 * @return The field, which only a reference to it binds.
	 */
	template <typename T>
	constexpr exact_t<T> Exact(T& field)
	{
		return { field };
	}

	/**
	 * A place in a record, as the path of members and indices reaching it, which generated data names a field by.
	 *
	 * @tparam FIRST The first step, a member of the record.
	 * @tparam REST Each step after it.
	 */
	template <auto FIRST, auto... REST>
	struct At
	{
		using root_t = typename ClassOf<decltype(FIRST)>::type;

		/**
		 * Reaches the place in a record.
		 *
		 * @param root The record.
		 *
		 * @return The field there.
		 */
		template <typename T_root>
		static constexpr auto& Of(T_root& root)
		{
			return Reach<FIRST, REST...>(root);
		}

		/**
		 * Reaches the place in whichever of a node's records it is a place in.
		 *
		 * @param state The node's own fields.
		 * @param in The node's inputs.
		 *
		 * @return The field there.
		 */
		template <typename T_state, typename T_inputs, typename T_views>
		static constexpr auto& Bind(T_state& state, T_inputs& in, T_views&)
		{
			if constexpr (std::is_same_v<root_t, std::remove_const_t<T_state>>)
				return Of(state);
			else
				return Of(in);
		}

		/**
		 * Gives a view the field at the place.
		 *
		 * @param state The node's own fields.
		 * @param in The node's inputs.
		 * @param views The node's views.
		 *
		 * @return The field, which only a reference to it binds.
		 */
		template <typename T_state, typename T_inputs, typename T_views>
		static constexpr auto Wire(T_state& state, T_inputs& in, T_views& views)
		{
			return Exact(Bind(state, in, views));
		}
	};

	/**
	 * A wire to a constant a node's views hold, which an instance gives an input in place of a field.
	 *
	 * @tparam VALUE The constant's address.
	 */
	template <auto VALUE>
	struct Fixed
	{
		template <typename T_state, typename T_inputs, typename T_views>
		static constexpr auto& Bind(T_state&, T_inputs&, T_views&)
		{
			return *VALUE;
		}

		template <typename T_state, typename T_inputs, typename T_views>
		static constexpr auto Wire(T_state& state, T_inputs& in, T_views& views)
		{
			return Exact(Bind(state, in, views));
		}
	};

	/**
	 * A wire to the address of what another reaches, as a list input's table holds each of its fields.
	 *
	 * @tparam T_wire The wire to what is addressed.
	 */
	template <class T_wire>
	struct AddressOf
	{
		template <typename T_state, typename T_inputs, typename T_views>
		static constexpr auto* Wire(T_state& state, T_inputs& in, T_views& views)
		{
			return &T_wire::Bind(state, in, views);
		}
	};

	/**
	 * A wire to a table of addresses the views themselves hold, which a list input reads its fields through.
	 *
	 * @tparam TABLE The table, a member of the views.
	 */
	template <auto TABLE>
	struct Table
	{
		template <typename T_state, typename T_inputs, typename T_views>
		static constexpr auto& Wire(T_state&, T_inputs&, T_views& views)
		{
			return views.*TABLE;
		}
	};

	/**
	 * What a node's views are bound to, a wire per reference and table entry they hold, in the order they declare them.
	 *
	 * @tparam T_wires Each wire.
	 */
	template <class... T_wires>
	struct Wires
	{
	};

// Each wire initializes the next reference of the views, whichever view holds it, so the braces around each view are left out.
#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Wmissing-braces"

	/**
	 * A node's generated views bound to its fields: each reference to the place its wire names, once, as the program compiles when the fields are static.
	 *
	 * @tparam T_views The generated views, an aggregate whose wires_t lists a wire per reference.
	 */
	template <class T_views>
	struct Bound : T_views
	{
		/**
		 * Binds each view to the fields it is wired to.
		 *
		 * @param state The node's own fields.
		 * @param in The node's inputs.
		 */
		template <typename T_state, typename T_inputs>
		constexpr Bound(T_state& state, T_inputs& in) :
			Bound(state, in, static_cast<typename T_views::wires_t*>(nullptr))
		{
		}

		/**
		 * Refuses a copy, whose list inputs would still read through the original's tables.
		 */
		Bound(const Bound&) = delete;

	private:
		template <typename T_state, typename T_inputs, class... T_wires>
		constexpr Bound(T_state& state, T_inputs& in, Wires<T_wires...>*) :
			T_views{ T_wires::Wire(state, in, static_cast<T_views&>(*this))... }
		{
		}
	};

#pragma GCC diagnostic pop
}
