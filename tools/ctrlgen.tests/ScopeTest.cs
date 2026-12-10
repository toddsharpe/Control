using System;
using System.Linq;
using Ctrlgen.Cpp;

namespace Ctrlgen.Tests;

//Where C++ is written decides how it is written, so no header chooses line by line: a generated name is bare only at the namespace scope of its own namespace, what is declared in a type is a static member, a parameter is unused exactly when its body never reads it, and a switch's arm breaks unless it leaves the function.
[TestClass]
public class ScopeTest
{
	private static readonly Node Fc1 = new() { Name = "fc1", Period = 10_000_000 };
	private static readonly Node Pyro1 = new() { Name = "pyro1", Period = 10_000_000 };

	//The namespace scope of one of fc1's headers, as a model named Demo writes it.
	private static Scope Fc1Scope() => new(new Header("demo/fc1/Messages.h", "Demo::fc1"), "Demo", Speller.Space(Fc1));

	[TestMethod]
	public void ANameIsBareOnlyAtTheNamespaceScopeOfItsOwnNamespace()
	{
		Scope ns = Fc1Scope();
		Assert.AreEqual("Receive", ns.Names.Of(Fc1, "Receive"));
		Assert.AreEqual("::Demo::pyro1::NODE_NAME", ns.Names.Of(Pyro1, "NODE_NAME"));
		Assert.AreEqual("::Demo::SERVICES", ns.Names.Model("SERVICES"));
		Assert.AreEqual("::Demo::Message::At::Inputs", ns.Names.Message("At", "Inputs"));

		//A header in the model's own namespace leaves the model's names bare, and one outside it leaves none.
		Scope model = new(new Header("demo/RoundTrip.h", "Demo"), "Demo", "");
		Assert.AreEqual("Service::radio", model.Names.Model("Service::radio"));
		Assert.AreEqual("::Demo::fc1::Receive", model.Names.Of(Fc1, "Receive"));
		Scope program = new(new Header("demo/fc1/Program.h", "Program"), "Demo", null);
		Assert.AreEqual("::Demo::fc1::Node", program.Names.Of(Fc1, "Node"));
		Assert.AreEqual("::Demo::SERVICES", program.Names.Model("SERVICES"));
	}

	[TestMethod]
	public void EveryNameInsideATypeIsSpelledInFullSoNoMemberHidesIt()
	{
		//struct Node declares a Receive of its own, so a bare Receive inside it would be the member calling itself.
		Scope ns = Fc1Scope();
		string member = null, nested = null, tagged = null;
		CppStruct node = ns.Struct("Node", "fc1 as the runtime runs it.", type =>
		{
			Assert.IsTrue(type.InType);
			member = type.Names.Of(Fc1, "Receive");
			type.Add(type.Struct("Inner", null, inner => nested = inner.Names.Of(Fc1, "Receive")));
		}, ns.Names.Of(Fc1, "Base"));
		Assert.AreEqual("::Demo::fc1::Receive", member);
		Assert.AreEqual("::Demo::fc1::Receive", nested);

		//Its base is spelled where the struct is declared, outside it.
		Assert.AreEqual("Base", node.Base);

		//A namespace inside the node's finds what the node's declares, and a type inside that is a type all the same.
		ns.Namespace("Field", "A tag per field.", tags =>
		{
			Assert.IsFalse(tags.InType);
			Assert.AreEqual("State", tags.Names.Of(Fc1, "State"));
			tags.Add(tags.Struct("Count", null, tag => tagged = tag.Names.Of(Fc1, "State")));
		});
		Assert.AreEqual("::Demo::fc1::State", tagged);

		//An explicit instantiation names its template in full though it is declared at namespace scope.
		Assert.AreEqual("::Demo::fc1::Receive", ns.Qualified().Names.Of(Fc1, "Receive"));
		Assert.IsFalse(ns.Qualified().InType);
	}

	[TestMethod]
	public void WhatATypeDeclaresIsAStaticMemberAndWhatANamespaceDeclaresIsInline()
	{
		Scope ns = Fc1Scope();
		Stmt[] nothing = Array.Empty<Stmt>();
		TypeParam[] generic = { new("typename T_links", "T_links", "The links' type.") };
		Assert.AreEqual("inline void Send()", ns.Function("void", "Send", Array.Empty<Param>(), nothing, "Sends.").Signature);
		Assert.AreEqual("constexpr void Send()", ns.Function("void", "Send", Array.Empty<Param>(), nothing, "Sends.", constant: true).Signature);
		Assert.AreEqual("void Send()", ns.Function("void", "Send", Array.Empty<Param>(), nothing, "Sends.", typeParams: generic).Signature);
		Assert.AreEqual("inline constexpr size_t INDEX = 1", ns.Constant("size_t", "INDEX", "1").Text);
		Assert.AreEqual("void Run()", ns.Declared("void", "Run", Array.Empty<Param>(), "Runs.").Signature);

		ns.Struct("Node", null, type =>
		{
			Assert.AreEqual("static void Send()", type.Function("void", "Send", Array.Empty<Param>(), nothing, "Sends.").Signature);
			Assert.AreEqual("static constexpr void Send()", type.Function("void", "Send", Array.Empty<Param>(), nothing, "Sends.", constant: true).Signature);
			Assert.AreEqual("static void Send()", type.Function("void", "Send", Array.Empty<Param>(), nothing, "Sends.", typeParams: generic).Signature);
			Assert.AreEqual("static constexpr size_t INDEX = 1", type.Constant("size_t", "INDEX", "1").Text);
			Assert.AreEqual("static void Run()", type.Declared("void", "Run", Array.Empty<Param>(), "Runs.").Signature);
		});
	}

	[TestMethod]
	public void AParameterIsUnusedExactlyWhenItsBodyNeverReadsIt()
	{
		Scope ns = Fc1Scope();
		Param frame = Param.Of("const uint8_t* const", "frame", "The frame."), now = Param.Of("const Control::nano_t", "now", "When it came.");

		//A message named now is named in the body, and the parameter now is not read: only naming the parameter itself reads it.
		FunctionDecl leaves = ns.Function("bool", "Leaves", new[] { frame, now }, new Stmt[] { new If($"Control::Matches({frame}, now::SPEC)", new Return("true")), new Line("now::Count++;"), new Return("false") }, "Leaves a frame.");
		Assert.AreEqual("inline bool Leaves(const uint8_t* const frame, [[maybe_unused]] const Control::nano_t now)", leaves.Signature);

		//What the header gets names each parameter by its name alone.
		Assert.AreEqual("Control::Matches(frame, now::SPEC)", ((If)leaves.Body[0]).Condition);
		Assert.AreEqual("return true;", ((Line)((If)leaves.Body[0]).Then[0]).Text);

		//A parameter read anywhere in the body is read: in an arm of a switch under an if, in a label, in a clause, in what is returned.
		FunctionDecl deep = ns.Function("void", "Takes", new[] { frame, now }, new Stmt[] { new Switch("kind", new[] { new Case("1", new If("due", new Line($"Stamp({now});"))) }, true) }, "Takes a frame.");
		Assert.AreEqual("inline void Takes([[maybe_unused]] const uint8_t* const frame, const Control::nano_t now)", deep.Signature);
		Assert.IsFalse(ns.Function("int", "F", new[] { now }, new Stmt[] { new Return($"{now}") }, null).Signature.Contains("maybe_unused"));
		Assert.IsFalse(ns.Function("int", "F", new[] { now }, new Stmt[] { new Switch(now, Array.Empty<Case>(), true) }, null).Signature.Contains("maybe_unused"));
		Assert.IsFalse(ns.Function("int", "F", new[] { now }, new Stmt[] { new Switch("kind", new[] { new Case(now) }, true) }, null).Signature.Contains("maybe_unused"));

		//A comment that mentions a parameter's name reads nothing, and neither does a string.
		Assert.IsTrue(ns.Function("void", "F", new[] { now }, new Stmt[] { new Note("Stamp it with now."), new Line("Control::PrintText(\"now\");") }, null).Signature.Contains("[[maybe_unused]] const Control::nano_t now"));

		//A constructor's parameters are read by its initializers.
		ConstructorDecl binds = ns.Constructor("Views", new[] { frame, now }, new[] { $"At_in{{ {now}.Count }}" }, "Binds each view.");
		Assert.AreEqual("constexpr Views([[maybe_unused]] const uint8_t* const frame, const Control::nano_t now)", binds.Head);
		Assert.AreEqual("At_in{ now.Count }", binds.Initializers.Single());
	}

	[TestMethod]
	public void AParametersMarkNeverReachesAHeader()
	{
		//Read where no function takes the body, a parameter would be named with nothing knowing it was read, so the header is refused rather than written.
		Scope ns = Fc1Scope();
		Param now = Param.Of("const Control::nano_t", "now", "When.");
		ns.Add(ns.Function("void", "Stamps", new[] { now }, new Stmt[] { new Line($"Stamp({now});") }, "Stamps."));
		StringAssert.Contains(Printer.Print(ns.Header), "\tinline void Stamps(const Control::nano_t now)\n\t{\n\t\tStamp(now);\n\t}\n");

		ns.Add(new LineDecl($"inline constexpr int COPY = {now}"));
		Assert.ThrowsException<InvalidOperationException>(() => Printer.Print(ns.Header));
	}

	[TestMethod]
	public void ASwitchsArmBreaksUnlessItLeavesTheFunction()
	{
		Assert.IsFalse(new Case("1", new Line("count++;"), new Return("count")).Breaks);
		Assert.IsFalse(new Case("1", new Return()).Breaks);
		Assert.IsTrue(new Case("1", new If("due", new Return("count"))).Breaks);
		Assert.IsTrue(new Case("1").Breaks);

		//What leaves is a Return, not a line that happens to be spelled like one.
		Assert.IsTrue(new Case("1", new Line("return_count++;")).Breaks);
		Assert.IsTrue(new Case("1", new Line("return count;")).Breaks);

		Scope ns = Fc1Scope();
		ns.Add(ns.Function("int", "Routes", Array.Empty<Param>(), new Stmt[]
		{
			new Switch("service", new[] { new Case("1", new Return("Take()")), new Case("2", new If("due", new Return("0"))) }, true),
			new Return("-1")
		}, "Routes a frame."));
		StringAssert.Contains(Printer.Print(ns.Header), "\t\t\tcase 1:\n\t\t\t\treturn Take();\n\t\t\tcase 2:\n\t\t\t\tif (due)\n\t\t\t\t\treturn 0;\n\t\t\t\tbreak;\n\t\t\tdefault:\n\t\t\t\tbreak;\n\t\t}\n\t\treturn -1;\n");
	}

	//a takes its commands on S, where it also sends b a share named now, so a's handler for S leaves its own share and takes nothing that needs the time.
	private static readonly (string, string)[] SharesAName = Harness.Model("share_tx: [{ node: b1, share: now }]\n", "share_rx: [{ node: a1, share: now }]\n",
		Harness.Share("now", "20_000_000", "{ name: Count, type: u8 }"), ("ac_cmd.yaml", "name: ac\nservice: S\ncommands: [{ name: Cmd.Go, type: bool }]\n"));

	[TestMethod]
	public void AMessageNamedAsAParameterDoesNotReadTheParameter()
	{
		string messages = Harness.Clean(SharesAName).Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "Control::Matches(frame, length, now::SPEC)");
		StringAssert.Contains(messages, "inline Control::rx_e Receive_S(const uint8_t* const frame, const size_t length, const Views& views, [[maybe_unused]] const Control::nano_t now)");

		//Where the parameter is read beside the message of its name, it is not marked.
		StringAssert.Contains(messages, "Control::WriteHeader(frame, now::SPEC, now, sequence);");
		StringAssert.Contains(messages, "inline void Packnow(uint8_t (&frame)[now::SIZE], const ::t::Message::now::Inputs& in, const Control::nano_t now, const uint64_t sequence)");
	}

	[TestMethod]
	public void AHeaderSpellsANodesNamesByWhereItWritesThem()
	{
		GeneratorResult result = Harness.Clean(SharesAName);

		//At the node's namespace scope its own names are bare, and another node's are in full.
		string messages = result.Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "\t\t\tPacknow(frame, views.now_in, now, cycle / now::DIVIDER);\n");
		StringAssert.Contains(messages, "\t\t\treturn ReceiveCommand(frame, views.ac_out);\n");
		StringAssert.Contains(messages, "\t\t\t\treturn Receive_S(frame, length, views, now);\n");
		StringAssert.Contains(result.Files["t/b1/Messages.h"], "if (Control::Matches(frame, length, ::t::a1::now::SPEC))");

		//Inside struct Node, which declares a Receive, a Send, a Run and an Init of its own, the node's functions are named in full.
		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "\t\t\treturn ::t::a1::Receive(frame, length, service, views, now);\n");
		StringAssert.Contains(node, "\t\t\t::t::a1::Send(transport, cycle, now, views);\n");
		StringAssert.Contains(node, "\t\t\t::t::a1::RunA(views, memory, cycle);\n");
		foreach (string hidden in new[] { "return Receive(", "\tSend(transport", "\tRunA(", "= INDEX;", "= LISTENS;", "= SERVICES;", " Views& views", " Memory& memory" })
			Assert.IsFalse(node.Contains(hidden), $"struct Node names '{hidden}' bare");

		//A spec's struct names its node's name and its service in full, and its base, declared outside it, as its namespace scope does.
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "\tstruct now : ::t::Message::now\n");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "static constexpr Control::frame_spec_t SPEC = { ::t::a1::NODE_NAME, HASH, SCHEMA, FRAGMENTS, SIZE };");
	}
}
