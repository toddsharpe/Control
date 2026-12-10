using System.Collections.Generic;

namespace Ctrlgen;

//Where something in a model was written: the file, as an error names it, and the line in it.
public sealed record Location(string File, int Line)
{
	public override string ToString() => $"{File}:{Line}";
}

//One problem in a model, printed as file:line: error: message.
public sealed record Diagnostic(Location Location, string Message)
{
	public override string ToString() => Location == null ? $"error: {Message}" : $"{Location}: error: {Message}";
}

//Every problem a run finds, so one run reports them all rather than stopping at the first.
public sealed class Diagnostics
{
	private readonly List<Diagnostic> _errors = new();

	public IReadOnlyList<Diagnostic> Errors => _errors;

	public bool Failed => _errors.Count > 0;

	//Records a problem once, however many physical nodes the line it is on serves.
	public void Error(Location location, string message)
	{
		Diagnostic diagnostic = new(location, message);
		if (!_errors.Contains(diagnostic))
			_errors.Add(diagnostic);
	}
}
