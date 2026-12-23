namespace ctrlgen.Lower
{
	//The runtime's headers, which the generated code includes under the runtime's folder, as ctrl_rt/Link.h; a build puts the folder's parent on its include path.
	public static class CtrlRt
	{
		public const string Folder = "ctrl_rt";

		public static string Header(string name) => $"{Folder}/{name}";
	}
}
