using System.Collections.Generic;

namespace Ctrlgen;

//A trigger's conditions as its file writes them, which wait for every field: the machine reading them, the trigger's name and the list its trigger reads them from once each is made.
public sealed record Waiting(Machine Machine, string Trigger, IReadOnlyList<ConditionDecl> Declared, List<Condition> Conditions);

//What Build hands Add: the model as the files declare it, and what they write of fields no file declares, a receiver's copies among them, which only Add can connect once it has made them.
public sealed class Draft
{
	public Model Model { get; init; }

	//What evaluates the values the waiting conditions and binds give.
	public Evaluator Evaluator { get; init; }

	//Each calc instance's bind by local name, which its inputs are wired by once every field exists.
	public Dictionary<CalcUse, Dictionary<string, BindDecl>> Binds { get; } = new();

	//Each trigger's conditions, which are read from fields once every field exists.
	public List<Waiting> Conditions { get; } = new();
}
