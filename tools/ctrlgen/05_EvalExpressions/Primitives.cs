using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace ctrlgen.EvalExpressions
{
	public static class Primitives
	{
		public static readonly Dictionary<string, Primitive> ByName = Enum.GetValues<Primitive>().ToDictionary(Name);

		public static string Name(Primitive primitive) => primitive.ToString().ToLowerInvariant();

		public static int Size(Primitive primitive) => primitive switch
		{
			Primitive.Bool or Primitive.U8 or Primitive.I8 => 1,
			Primitive.U16 or Primitive.I16 => 2,
			Primitive.U32 or Primitive.I32 or Primitive.F32 => 4,
			_ => 8
		};
	}
}
