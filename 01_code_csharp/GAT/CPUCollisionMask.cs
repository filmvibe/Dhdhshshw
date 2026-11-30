using System;

namespace GAT
{
	[Flags]
	public enum CPUCollisionMask : ulong
	{
		NONE = 0uL,
		DEFAULT = 1uL,
		BUILD_PLAN = 2uL,
		GAT_STATION = 4uL
	}
}
