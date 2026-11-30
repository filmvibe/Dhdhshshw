using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "New GAT Station Template", menuName = "Building/GAT Station Template", order = 1)]
	public class GATStationTemplate : ScriptableObject
	{
		[Serializable]
		public struct Slot
		{
			public Vector3 position;

			public Vector3 rotation;
		}

		public List<Slot> slots = new List<Slot>();

		public int setAnimationMotionSet = -1;

		public bool alsoAssignAsIdleAnimation;

		public AnimationEnum playAnimationWhenReached = AnimationEnum.SLEEP_START;

		public float delayJumpAnimationTime;

		public float jumpTransitionTime;
	}
}
