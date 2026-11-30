namespace GAT
{
	public struct GATTemplateRanges
	{
		public GATTemplateEntry[] entries;

		public bool IsWithinRange(ushort tgtPhys)
		{
			if (entries == null)
			{
				return false;
			}
			for (int i = 0; i < entries.Length; i++)
			{
				if (entries[i] != null && entries[i].IsWithinRange(tgtPhys))
				{
					return true;
				}
			}
			return false;
		}

		public GATTemplateEntry GetEntryForPhysical(ushort physicalIndex)
		{
			if (entries == null)
			{
				return null;
			}
			for (int i = 0; i < entries.Length; i++)
			{
				if (entries[i] != null && entries[i].IsWithinRange(physicalIndex))
				{
					return entries[i];
				}
			}
			return null;
		}
	}
}
