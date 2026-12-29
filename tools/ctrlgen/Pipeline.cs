using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace ctrlgen
{
	public enum Side { Tx, Rx }

	public sealed record Result(BuildModel.Vehicle Vehicle, Dictionary<string, string> Files, IReadOnlyList<Problem> Problems, string Failed, string Alone, string Folder);

	public static class Pipeline
	{
		public static Result Run(string file, string ns, string service, Side? side, ILogger log)
		{
			Errors errors = new();
			string failed = null;

			T Phase<T>(string name, Func<T> run) where T : class
			{
				if (failed != null)
					return null;
				log?.LogInformation("{Phase}", name);
				T result = null;
				try
				{
					result = run();
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException)
				{
					errors.Add(null, $"the model cannot be read: {e.Message}");
				}
				if (errors.Any)
					failed = name;
				return errors.Any ? null : result;
			}

			FindDeps.Files files = Phase("FindDeps", () =>
			{
				FindDeps.Files found = Phases.FindDeps.Run(file, service != null, errors);
				string refusal = found == null ? null : Phases.Lower.Refusal(found.Root, service, side);
				if (refusal != null)
					errors.Add(new ParseConfig.Source(found.Root.Path, 1), refusal);
				return found;
			});
			(string File, string Service, bool Loose)? rides = files == null || service == null ? null : (files.Root.Path, service, files.Loose);
			string root = files == null ? null : Phases.Lower.Root(files, ns);
			GatherTypes.Symbols symbols = Phase("GatherTypes", () => Phases.GatherTypes.Run(files, errors));
			CreateNodes.Vehicle nodes = Phase("CreateNodes", () => Phases.CreateNodes.Run(symbols, errors));
			EvalExpressions.Vehicle expanded = Phase("EvalExpressions", () => Phases.EvalExpressions.Run(nodes, errors));
			CreateBlocks.Vehicle created = Phase("CreateBlocks", () => Phases.CreateBlocks.Run(expanded, rides, errors));
			CreateBlocks.Vehicle transformed = Phase("TransformInputs", () => Phases.TransformInputs.Run(created, symbols, errors));
			BuildModel.Vehicle built = Phase("BuildModel", () => Phases.BuildModel.Run(transformed, errors));
			BuildModel.Vehicle checkedVehicle = Phase("CheckModel", () => Phases.CheckModel.Run(built, errors));
			Dictionary<string, string> outputs = Phase("OutputArtifacts", () => Phases.OutputArtifacts.Run(checkedVehicle, root));
			Lower.Code code = Phase("Lower", () => Phases.Lower.Run(checkedVehicle, files, ns, side));
			Dictionary<string, string> text = Phase("Emit", () => Phases.Emit.Run(code));
			if (text == null || files.Manifest != null)
			{
				Dictionary<string, string> placed = text?.ToDictionary(i => Phases.Lower.Place(i.Key, root), i => i.Value);
				foreach ((string path, string content) in placed == null ? [] : outputs)
					placed[path] = content;
				return new Result(checkedVehicle, placed, errors.List, failed, null, root);
			}
			string alone = Phases.Lower.Header(files.Root, ns, side);
			return new Result(checkedVehicle, new Dictionary<string, string> { [alone] = text[alone] }, errors.List, failed, alone, root);
		}
	}
}
