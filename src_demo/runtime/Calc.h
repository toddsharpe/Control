#pragma once

#include "runtime/Time.h"
#include <cstddef>
#include <cstdint>
#include <iterator>
#include <span>

namespace Control
{
	/**
	 * The cycle a calc runs in: its time, the period of the node running it and its count.
	 */
	struct cycle_t
	{
		/**
		 * The cycle's time.
		 */
		nano_t now;

		/**
		 * The time between the node's cycles.
		 */
		nano_t period;

		/**
		 * How many cycles the node ran before this one, which says what is due on it.
		 */
		uint64_t count = 0;

		/**
		 * Gives the period in seconds, which a calc integrating over a cycle steps by.
		 *
		 * @return The period, in seconds.
		 */
		constexpr float Dt() const
		{
			return static_cast<float>(period) / SECOND;
		}
	};

	/**
	 * A list input as a calc reads it: the fields its instance names, each through the address its node bound once as it started, so reading one reads the field as it stands.
	 *
	 * @tparam T The fields' type.
	 */
	template <typename T>
	class List
	{
	public:
		/**
		 * Walks a list's fields in the order its instance names them, giving each one's value.
		 */
		class Iterator
		{
		public:
			using iterator_concept = std::forward_iterator_tag;
			using value_type = T;
			using difference_type = std::ptrdiff_t;

			constexpr Iterator() = default;

			/**
			 * Starts at one of a list's addresses.
			 *
			 * @param at The address of the field's address.
			 */
			constexpr explicit Iterator(const T* const* at) :
				at(at)
			{
			}

			/**
			 * Gives the field it is at.
			 *
			 * @return The field.
			 */
			constexpr const T& operator*() const
			{
				return **at;
			}

			/**
			 * Steps to the next field.
			 *
			 * @return The iterator, stepped.
			 */
			constexpr Iterator& operator++()
			{
				at++;
				return *this;
			}

			/**
			 * Steps to the next field, giving where it was.
			 *
			 * @return The iterator before it stepped.
			 */
			constexpr Iterator operator++(int)
			{
				const Iterator was = *this;
				at++;
				return was;
			}

			/**
			 * Compares two iterators by the field each is at.
			 *
			 * @param other The other iterator.
			 *
			 * @return Whether both are at one field of one list.
			 */
			constexpr bool operator==(const Iterator& other) const = default;

		private:
			const T* const* at = nullptr;
		};

		/**
		 * Reads the fields whose addresses a table holds, which outlives the list.
		 *
		 * @tparam N How many fields it reads.
		 * @param fields Each field's address, in the order its instance names them.
		 */
		template <size_t N>
		constexpr List(const T* const (&fields)[N]) :
			fields(fields)
		{
		}

		/**
		 * Counts the fields.
		 *
		 * @return How many fields its instance names.
		 */
		constexpr size_t size() const
		{
			return fields.size();
		}

		/**
		 * Gives one field.
		 *
		 * @param index Its place in the list.
		 *
		 * @return The field.
		 */
		constexpr const T& operator[](const size_t index) const
		{
			return *fields[index];
		}

		/**
		 * Starts a walk of the fields.
		 *
		 * @return An iterator at the first field.
		 */
		constexpr Iterator begin() const
		{
			return Iterator(fields.data());
		}

		/**
		 * Ends a walk of the fields.
		 *
		 * @return An iterator past the last field.
		 */
		constexpr Iterator end() const
		{
			return Iterator(fields.data() + fields.size());
		}

	private:
		std::span<const T* const> fields;
	};
}
