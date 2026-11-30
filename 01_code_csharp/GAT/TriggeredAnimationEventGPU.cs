using UnityEngine;

namespace GAT
{
	public struct TriggeredAnimationEventGPU
	{
		public Vector3 instancePosition;

		public uint eventInfo;

		public uint lookInfo;

		public ushort EventIndex => (ushort)(eventInfo >> 16);

		public Handle SourceStableHandle => new Handle
		{
			stableIndex = (ushort)(eventInfo & 0xFFFF)
		};

		public Handle LookTargetStableHandle => new Handle
		{
			stableIndex = (ushort)(lookInfo & 0xFFFF)
		};
	}
}
