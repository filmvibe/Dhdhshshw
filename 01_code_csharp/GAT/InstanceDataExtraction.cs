namespace GAT
{
	public readonly struct InstanceDataExtraction
	{
		public readonly uint stableAndFlowFieldIndex;

		public readonly uint cellPacked;

		public byte flowFieldIndex => (byte)(stableAndFlowFieldIndex & 0xFF);

		public Faction faction => (Faction)((stableAndFlowFieldIndex >> 8) & 0xFF);

		public ushort stableIndex => (ushort)((stableAndFlowFieldIndex >> 16) & 0xFFFF);

		public Handle stableHandle => new Handle
		{
			stableIndex = stableIndex
		};

		public InstanceDataExtraction(uint stableAndFlowFieldIndex, uint cellPacked)
		{
			this.stableAndFlowFieldIndex = stableAndFlowFieldIndex;
			this.cellPacked = cellPacked;
		}
	}
}
