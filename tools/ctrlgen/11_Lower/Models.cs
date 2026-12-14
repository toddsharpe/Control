using System.Collections.Generic;

namespace ctrlgen.Lower
{
	/*
	 * Text.
	 */
	public abstract record Item;
	public record Line(string Text) : Item;
	public record Blank : Item;
	public record Indent(List<Item> Body) : Item;
	public record Label(string Text) : Item;
	public record Braces(string Head, List<Item> Body, string Tail = "") : Item;

	/*
	 * Files.
	 */
	public record Unit(string Path, bool Header, List<string> Includes, List<string> System, List<Item> Body);
	public record Code(List<Unit> Units);
}
