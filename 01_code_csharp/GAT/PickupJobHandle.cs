using System;
using UnityEngine;

namespace GAT
{
	public sealed class PickupJobHandle
	{
		public bool IsWaterCollection;

		public bool IsManualDropoff;

		public ScreenIcon CarryIcon = ScreenIcon.DELIVERING;

		public Vector3 DropoffPosition;

		public Vector3 HudPosition;

		public int? DropoffGoalRadius;

		public CommandVisuals.PrimaryOutlineKind OutlineKind = CommandVisuals.PrimaryOutlineKind.Dropoff;

		public Func<RigidTransform, bool> OnArrived;

		public Action<RigidTransform> OnDelivered;

		public Action<RigidTransform, bool> OnCancelled;
	}
}
