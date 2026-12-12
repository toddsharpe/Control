#pragma once

#include <cstddef>
#include <utility>

namespace Control
{
	/**
	 * One element of a tuple, held by its place.
	 *
	 * @tparam I The element's place.
	 * @tparam T The element's type, a reference in a view.
	 */
	template <size_t I, typename T>
	struct slot_t
	{
		T value;
	};

	/**
	 * A tuple as an aggregate of its elements, each a base by its place, so braces bind references to them in order as the program compiles.
	 *
	 * @tparam T_indices The places, as std::index_sequence gives them.
	 * @tparam T Each element's type.
	 */
	template <typename T_indices, typename... T>
	struct Slots;

	template <size_t... I, typename... T>
	struct Slots<std::index_sequence<I...>, T...> : slot_t<I, T>...
	{
		static constexpr size_t SIZE = sizeof...(T);
	};

	/**
	 * A tuple of elements read by place through Get, which a view generated code never names the members of is.
	 *
	 * @tparam T Each element's type.
	 */
	template <typename... T>
	using Tuple = Slots<std::index_sequence_for<T...>, T...>;

	/**
	 * Reaches a tuple's element by its place.
	 *
	 * @tparam I The element's place.
	 * @param slot The tuple.
	 *
	 * @return The element, the field itself when the tuple holds a reference to it.
	 */
	template <size_t I, typename T>
	constexpr T& Get(slot_t<I, T>& slot)
	{
		return slot.value;
	}

	template <size_t I, typename T>
	constexpr const T& Get(const slot_t<I, T>& slot)
	{
		return slot.value;
	}

	/**
	 * A list of types, which generated data names the fields of a view by.
	 *
	 * @tparam T Each type.
	 */
	template <typename... T>
	struct Types
	{
		static constexpr size_t SIZE = sizeof...(T);
	};

	/**
	 * Joins lists of types end to end, as its type member.
	 *
	 * @tparam T_lists Each list.
	 */
	template <typename... T_lists>
	struct Join;

	template <>
	struct Join<>
	{
		using type = Types<>;
	};

	template <typename... T>
	struct Join<Types<T...>>
	{
		using type = Types<T...>;
	};

	template <typename... T, typename... U, typename... T_rest>
	struct Join<Types<T...>, Types<U...>, T_rest...> : Join<Types<T..., U...>, T_rest...>
	{
	};

	/**
	 * Lists of types joined end to end.
	 *
	 * @tparam T_lists Each list.
	 */
	template <typename... T_lists>
	using Concat = typename Join<T_lists...>::type;

	/**
	 * A view reading a field per type of a list, each a reference bound once.
	 *
	 * @tparam T_types The fields' types.
	 */
	template <typename T_types>
	struct ReadsOf;

	template <typename... T>
	struct ReadsOf<Types<T...>>
	{
		using type = Tuple<const T&...>;
	};

	template <typename T_types>
	using Reads = typename ReadsOf<T_types>::type;

	/**
	 * A view writing a field per type of a list, each a reference bound once.
	 *
	 * @tparam T_types The fields' types.
	 */
	template <typename T_types>
	struct WritesOf;

	template <typename... T>
	struct WritesOf<Types<T...>>
	{
		using type = Tuple<T&...>;
	};

	template <typename T_types>
	using Writes = typename WritesOf<T_types>::type;
}
