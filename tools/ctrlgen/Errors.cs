using System.Collections.Generic;
using ctrlgen.ParseConfig;

namespace ctrlgen
{
	public sealed record Problem(Source At, string Message)
	{
		public override string ToString() => At == null ? $"error: {Message}" : $"{At.File}:{At.Line}: error: {Message}";
	}

	public sealed class Errors
	{
		private readonly List<Problem> _list = [];

		public IReadOnlyList<Problem> List => _list;

		public bool Any => _list.Count > 0;

		public void Add(Source at, string message)
		{
			Problem problem = new(at, message);
			if (!_list.Contains(problem))
				_list.Add(problem);
		}
	}
}
