using UnityEngine;

namespace GAT
{
	public class GATDumbCombatBehavior : GATCombatBaseBehavior
	{
		protected override string KernelName => "DumbCombat";

		protected override int CombatStatesBufferID => Constants.dumbCombatStatesID;

		protected override void OnSourcesAdded(Handle[] sources, Handle target, Vector3? lastKnownTargetPosHint)
		{
			World.gatUtilities?.SetInstancesFlowFieldIndex(sources, byte.MaxValue, null);
		}
	}
}
