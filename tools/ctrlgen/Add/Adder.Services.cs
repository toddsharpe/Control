using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//What each node does on the services: the ones it listens and sends on, each service's longest frame, and its handler for each it listens on.
public sealed partial class Adder
{
	//Each node listens on every service carrying a frame for it and sends on every one it puts a frame on, and each service's longest frame is its messages' or commands' longest.
	private void Listens()
	{
		foreach (Node node in _model.Nodes)
		{
			IEnumerable<Service> carrying = node.Receives.Select(i => i.ServiceTo(node)).Append(node.CommandService).Where(i => i != null);
			node.Listens.AddRange(carrying.Distinct().OrderBy(i => i.Index));
			node.SendsOn.AddRange(node.Sends.SelectMany(i => i.Routes).Select(i => i.Service).Distinct().OrderBy(i => i.Index));
		}

		foreach (Service service in _model.Services)
		{
			IEnumerable<int> frames = _model.Messages.Where(i => i.Routes.Any(r => r.Service == service)).Select(i => i.FrameSize);
			if (_model.Nodes.Any(i => i.CommandService == service))
				frames = frames.Append(Frame.CommandSize);
			service.Longest = frames.DefaultIfEmpty(0).Max();
		}
	}

	//Gives each node a handler per service it listens on: what it takes there and what it leaves there.
	private void Handlers()
	{
		foreach (Node node in _model.Nodes)
		{
			foreach (Service service in node.Listens)
			{
				Handler handler = new()
				{
					Service = service,
					CarriesCommands = _model.Nodes.Any(i => i.CommandService == service),
					TakesCommands = service == node.CommandService && node.Commands.Count > 0
				};
				handler.Taken.AddRange(node.Receives.Where(i => i.ServiceTo(node) == service));
				handler.Left.AddRange(_model.Messages.Where(i => i.Routes.Any(r => r.Service == service) && !handler.Taken.Contains(i)));
				node.Handlers.Add(handler);
			}
		}
	}
}
