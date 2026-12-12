using System;
using System.Linq;
using Ctrlgen.Cpp;

namespace Ctrlgen.Tests;

//Where C++ is written decides how it is written, so no header chooses line by line: a generated name is bare only at the namespace scope of its own namespace, and what is declared in a type is a static member.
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
		Assert.AreEqual("inline constexpr size_t INDEX = 1", ns.Constant("size_t", "INDEX", "1").Text);
		Assert.AreEqual("void Run()", ns.Declared("void", "Run", Array.Empty<Param>(), "Runs.").Signature);

		ns.Struct("Node", null, type =>
		{
			Assert.AreEqual("static constexpr size_t INDEX = 1", type.Constant("size_t", "INDEX", "1").Text);
			Assert.AreEqual("static void Run()", type.Declared("void", "Run", Array.Empty<Param>(), "Runs.").Signature);
		});
	}

	//a takes its commands on a1_to_b1, where it also sends b a share named now, so a's handler for it leaves its own share and takes nothing that needs the time.
	private static readonly (string, string)[] SharesAName = Harness.Model("dispatch: [{ share_tx: { node: b1, share: now } }]\n", "dispatch: [{ share_rx: { node: a1, share: now } }]\n",
		Harness.Share("now", "20_000_000", "{ name: Count, type: u8 }"), ("ac_cmd.yaml", "name: ac\nservice: a1_to_b1\ncommands: [{ name: Cmd.Go, type: bool }]\n"));

	[TestMethod]
	public void AHeaderSpellsANodesNamesByWhereItWritesThem()
	{
		GeneratorResult result = Harness.Clean(SharesAName);

		//Inside struct Node, which declares an INDEX, a views_t and more of its own, the node's names are in full, as another node's are anywhere.
		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "static constexpr size_t INDEX = ::t::a1::INDEX;");
		StringAssert.Contains(node, "Control::Step<Control::Send<::t::a1::now>, &::t::a1::Views::now_in, Control::FRAME<::t::Service::a1_to_b1>>");
		StringAssert.Contains(node, "Control::Left<::t::a1::now>");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "Control::Held<::t::a1::now, &::t::b1::Inbox::a1_now>");
		foreach (string hidden in new[] { "= INDEX;", "= LISTENS;", "= SERVICES;", "= Views;", "= Memory;", "&Views::", "<now>", "&NODE_NAME" })
			Assert.IsFalse(node.Contains(hidden), $"struct Node names '{hidden}' bare");

		//A spec's struct names its node's name and its service in full, and its base, declared outside it, as its namespace scope does.
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "\tstruct now : ::t::Message::now\n");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "static constexpr Control::frame_spec_t SPEC = { ::t::a1::NODE_NAME, HASH, SCHEMA, FRAGMENTS, SIZE };");
	}
}
