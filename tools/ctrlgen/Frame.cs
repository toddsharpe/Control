namespace ctrlgen
{
	public static class Frame
	{
		public const int HeaderSize = 64;
		public const int FragmentSize = 16;
		public const int MaxFragments = 4096;
		public const int CommandSize = 40;
		public const int FileHeaderSize = 64;
		public const int Mtu = 1400;
		public const int MaxParts = 255;
		public const int MaxNodes = 65536;
		public const string NodeIds = "node_id";
	}
}
