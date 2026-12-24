#pragma once

namespace Control
{
	/**
	 * Checks a message's gates, which ctrlgen renders as Gate for a message whose file lists any; a message with none is always open.
	 *
	 * @tparam M The message as ctrlgen renders it.
	 * @param in The fields the message's sender reads.
	 *
	 * @return true when every gate is true.
	 */
	template <typename M>
	inline bool Gate(const typename M::Inputs& in)
	{
		if constexpr (requires { M::Gate(in); })
			return M::Gate(in);
		else
			return true;
	}
}
