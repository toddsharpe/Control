using System.Collections.Generic;

namespace Ctrlgen;

//The third phase: adds to the model everything it holds that no file writes, a step to each Adder.<Step>.cs, reporting only where a file's name for a field finds none once the copies are made.
public sealed partial class Adder
{
	private readonly Diagnostics _d;
	private readonly Model _model;

	//What evaluates the values the waiting conditions and binds give.
	private readonly Evaluator _evaluator;

	//Each calc instance's bind by local name, which its inputs are wired by once every field exists.
	private readonly Dictionary<CalcUse, Dictionary<string, BindDecl>> _binds;

	//Each trigger's conditions, which are read from fields once every field exists.
	private readonly List<Waiting> _conditions;

	//Each copy and receipt made for a node, by name, which a later pass reuses.
	private readonly Dictionary<(Node, string), Field> _derived = new();

	//Whether every message found each field and gate it names, without which a node's views cannot be bound.
	private bool _bound = true;

	private Adder(Draft draft, Diagnostics diagnostics)
	{
		_d = diagnostics;
		_model = draft.Model;
		_evaluator = draft.Evaluator;
		_binds = draft.Binds;
		_conditions = draft.Conditions;
	}

	//Adds to a whole vehicle's model: its frames' schemas, the fields no file declares, what reads fields, and how each node reaches the services and its fields.
	public static void Vehicle(Draft draft, Diagnostics diagnostics)
	{
		Adder a = new(draft, diagnostics);

		//Each frame's schema, and each physical node's fields that no file declares: its machines', its overrides' and its cycle figures.
		a.Schemas();
		a.MachineFields();
		a.Overrides();
		a.CycleFields();
		a.Gates();

		//What travels, now that every sender's fields exist: what each message carries, and its receivers' copies and receipts.
		a.Settle();

		//What reads fields, now that every field exists, a receiver's copies among them.
		a.Conditions();
		a.CalcInputs();

		//Each node's listens and handlers, and the views everything generated reaches its fields through, which only a whole model has.
		a.Listens();
		a.Handlers();
		if (!diagnostics.Failed && a._bound)
			a.Views();
	}

	//Adds to the model of the files a render reads, which has no physical node: its frames' schemas.
	public static void Standalone(Draft draft, Diagnostics diagnostics)
	{
		Adder a = new(draft, diagnostics);
		a.Schemas();
	}
}
