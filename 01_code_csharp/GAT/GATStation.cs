using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATStation
	{
		public struct SlotAssignment
		{
			public Handle handle;

			public int slotIndex;
		}

		private struct JumpTransition
		{
			public Vector3 worldStart;

			public Vector3 worldEnd;

			public Quaternion worldStartRotation;

			public Quaternion worldEndRotation;

			public float delayRemaining;

			public float elapsed;
		}

		private readonly GATStationTemplate.Slot[] slots;

		private readonly Handle[] occupants;

		private readonly JumpTransition[] jumpTransitions;

		private readonly bool[] activeJumpTransitions;

		private readonly Vector3 position;

		private readonly Quaternion rotation;

		private readonly int setAnimationMotionSet;

		private readonly bool alsoAssignAsIdleAnimation;

		private readonly AnimationEnum? playAnimationWhenReached;

		private readonly float delayJumpAnimationTime;

		private readonly float jumpTransitionTime;

		private int assignedCount;

		private int activeJumpTransitionCount;

		private bool disposed;

		public int SlotCount => slots.Length;

		public int AssignedCount => assignedCount;

		public int AvailableSlotCount => slots.Length - assignedCount;

		public Vector3 Position => position;

		public Quaternion Rotation => rotation;

		public bool IsSleepStation => playAnimationWhenReached == AnimationEnum.SLEEP_START;

		public bool IsDisposed => disposed;

		public static event Action<Handle, Template> onStationAssignmentChange;

		public event Action onDisposed;

		public GATStation(Vector3 position, Quaternion rotation, GATStationTemplate template)
		{
			this.position = position;
			this.rotation = rotation;
			setAnimationMotionSet = ((template != null) ? template.setAnimationMotionSet : (-1));
			alsoAssignAsIdleAnimation = template != null && template.alsoAssignAsIdleAnimation;
			playAnimationWhenReached = template?.playAnimationWhenReached;
			delayJumpAnimationTime = ((template != null) ? Mathf.Max(0f, template.delayJumpAnimationTime) : 0f);
			jumpTransitionTime = ((template != null) ? template.jumpTransitionTime : 0f);
			slots = ((template?.slots != null) ? template.slots.ToArray() : Array.Empty<GATStationTemplate.Slot>());
			occupants = new Handle[slots.Length];
			Array.Fill(occupants, Handle.Null);
			jumpTransitions = new JumpTransition[slots.Length];
			activeJumpTransitions = new bool[slots.Length];
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += RemoveDeletedInstance;
			}
		}

		public static void GetStationsInSphere(Vector3 center, float radius, List<GATStation> results)
		{
			results.Clear();
			World.box3DManager?.SphereOverlapEntities(center, radius, CPUCollisionMask.GAT_STATION, results);
		}

		public static void RemoveInstancesFromAllStations(Handle[] handles)
		{
			if (handles == null || handles.Length == 0)
			{
				return;
			}
			GATStationManager gatStationManager = World.gatStationManager;
			foreach (Handle handle in handles)
			{
				if (gatStationManager != null && gatStationManager.TryGetAssignedStation(handle, out var station))
				{
					station.RemoveInstance(handle);
				}
			}
		}

		public static void RemoveInstancesFromAllStations()
		{
			List<GATStation> list = new List<GATStation>();
			World.box3DManager?.GetStations(list);
			for (int i = 0; i < list.Count; i++)
			{
				GATStation gATStation = list[i];
				for (int num = gATStation.SlotCount - 1; num >= 0; num--)
				{
					Handle assignedHandle = gATStation.GetAssignedHandle(num);
					if (!assignedHandle.isNull)
					{
						gATStation.RemoveInstance(assignedHandle);
					}
				}
			}
		}

		public bool AddInstance(Handle handle, int slotIndex)
		{
			if (disposed)
			{
				return false;
			}
			if (slotIndex < 0 || slotIndex >= slots.Length)
			{
				return false;
			}
			if (TryGetSlotIndex(handle, out var slotIndex2))
			{
				if (slotIndex2 == slotIndex)
				{
					return true;
				}
				if (!occupants[slotIndex].isNull)
				{
					return false;
				}
				ClearSlot(slotIndex2);
				occupants[slotIndex] = handle;
				ApplyArrivalAnimation(handle);
				StartJumpTransition(handle, slotIndex);
				NotifyAssignmentChanged(handle);
				World.gatStationManager?.OnInstanceHandlesChanged();
				return true;
			}
			if (!occupants[slotIndex].isNull)
			{
				return false;
			}
			Faction valueOrDefault = (World.gat?.GetTemplateFromHandle(handle)?.faction).GetValueOrDefault();
			if (World.gatStationManager != null && !World.gatStationManager.TryRegisterAssignment(this, handle, valueOrDefault))
			{
				return false;
			}
			occupants[slotIndex] = handle;
			assignedCount++;
			if (World.gat != null)
			{
				World.gat.SetInstanceFlag(handle, GAT.InstanceFlags.Collision, enable: false);
			}
			ApplyArrivalAnimation(handle);
			StartJumpTransition(handle, slotIndex);
			NotifyAssignmentChanged(handle);
			return true;
		}

		public bool TryGetSlotIndex(Handle handle, out int slotIndex)
		{
			slotIndex = 0;
			while (slotIndex < occupants.Length)
			{
				if (occupants[slotIndex] == handle)
				{
					return true;
				}
				slotIndex++;
			}
			slotIndex = -1;
			return false;
		}

		public Handle GetAssignedHandle(int slotIndex)
		{
			if (slotIndex < 0 || slotIndex >= occupants.Length)
			{
				return Handle.Null;
			}
			return occupants[slotIndex];
		}

		public void GetSlotAssignments(List<SlotAssignment> assignments)
		{
			if (assignments == null)
			{
				return;
			}
			assignments.Clear();
			for (int i = 0; i < occupants.Length; i++)
			{
				Handle handle = occupants[i];
				if (!handle.isNull)
				{
					assignments.Add(new SlotAssignment
					{
						handle = handle,
						slotIndex = i
					});
				}
			}
		}

		public void ClearAssignmentsForRestore()
		{
			for (int i = 0; i < occupants.Length; i++)
			{
				Handle handle = occupants[i];
				if (!handle.isNull)
				{
					ClearAssignment(i, handle);
					NotifyAssignmentRemoved(handle);
				}
			}
		}

		public bool RestoreAssignment(Handle handle, int slotIndex)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			if (slotIndex < 0 || slotIndex >= slots.Length || !occupants[slotIndex].isNull)
			{
				return false;
			}
			if (TryGetSlotIndex(handle, out var _))
			{
				return false;
			}
			Faction faction = World.gat.GetTemplateFromHandle(handle)?.faction ?? Faction.UNUSED_1;
			if (World.gatStationManager != null && !World.gatStationManager.TryRegisterAssignment(this, handle, faction))
			{
				return false;
			}
			occupants[slotIndex] = handle;
			assignedCount++;
			World.gat.SetInstanceFlag(handle, GAT.InstanceFlags.Collision, enable: false);
			NotifyAssignmentChanged(handle);
			return true;
		}

		public void RemoveInstance(Handle handle)
		{
			if (TryGetSlotIndex(handle, out var slotIndex))
			{
				RestoreDefaultMotionSet(handle);
				ClearAssignment(slotIndex, handle);
				if (World.gat != null)
				{
					World.gat.SetInstanceFlag(handle, GAT.InstanceFlags.Collision, enable: true);
				}
				NotifyAssignmentRemoved(handle);
			}
		}

		public bool Tick()
		{
			if (activeJumpTransitionCount == 0)
			{
				return false;
			}
			for (int i = 0; i < jumpTransitions.Length; i++)
			{
				if (!activeJumpTransitions[i])
				{
					continue;
				}
				JumpTransition jumpTransition = jumpTransitions[i];
				if (jumpTransition.delayRemaining > 0f)
				{
					jumpTransition.delayRemaining -= Time.deltaTime;
					jumpTransitions[i] = jumpTransition;
					continue;
				}
				float num = Mathf.Min(jumpTransition.elapsed, jumpTransitionTime);
				float t = Mathf.Clamp01(num / jumpTransitionTime);
				Vector3 vector = Vector3.Lerp(jumpTransition.worldStart, jumpTransition.worldEnd, t);
				Vector3 vector2 = new Vector3(0f, -4.905f, 0f) * num * (num - jumpTransitionTime);
				Quaternion quaternion = Quaternion.Lerp(jumpTransition.worldStartRotation, jumpTransition.worldEndRotation, t);
				GATStationTemplate.Slot slot = slots[i];
				slot.position = Quaternion.Inverse(rotation) * (vector + vector2 - position);
				slot.rotation = (Quaternion.Inverse(rotation) * quaternion).eulerAngles;
				slots[i] = slot;
				jumpTransition.elapsed += Time.deltaTime;
				if (jumpTransition.elapsed >= jumpTransitionTime)
				{
					slot.position = Quaternion.Inverse(rotation) * (jumpTransition.worldEnd - position);
					slot.rotation = (Quaternion.Inverse(rotation) * jumpTransition.worldEndRotation).eulerAngles;
					slots[i] = slot;
					activeJumpTransitions[i] = false;
					activeJumpTransitionCount--;
				}
				else
				{
					jumpTransitions[i] = jumpTransition;
				}
			}
			return true;
		}

		public (Vector3 worldPos, Quaternion worldRot) GetWorldSlot(Handle handle)
		{
			if (TryGetSlotIndex(handle, out var slotIndex))
			{
				if (activeJumpTransitions[slotIndex])
				{
					JumpTransition jumpTransition = jumpTransitions[slotIndex];
					float num = ((jumpTransition.delayRemaining > 0f) ? 0f : Mathf.Min(jumpTransition.elapsed, jumpTransitionTime));
					float t = ((jumpTransitionTime > 0f) ? Mathf.Clamp01(num / jumpTransitionTime) : 1f);
					Vector3 vector = Vector3.Lerp(jumpTransition.worldStart, jumpTransition.worldEnd, t);
					Vector3 vector2 = new Vector3(0f, -4.905f, 0f) * num * (num - jumpTransitionTime);
					return (worldPos: vector + vector2, worldRot: Quaternion.Lerp(jumpTransition.worldStartRotation, jumpTransition.worldEndRotation, t));
				}
				GATStationTemplate.Slot slot = slots[slotIndex];
				return (worldPos: position + rotation * slot.position, worldRot: rotation * Quaternion.Euler(slot.rotation));
			}
			return (worldPos: position, worldRot: rotation);
		}

		public void Dispose()
		{
			if (disposed)
			{
				return;
			}
			disposed = true;
			onDisposed?.Invoke();
			onDisposed = null;
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= RemoveDeletedInstance;
			}
			for (int num = occupants.Length - 1; num >= 0; num--)
			{
				Handle handle = occupants[num];
				if (!handle.isNull)
				{
					RemoveInstance(handle);
				}
			}
		}

		private void RemoveDeletedInstance(Handle handle, DeletionReason reason)
		{
			if (TryGetSlotIndex(handle, out var slotIndex))
			{
				ClearAssignment(slotIndex, handle);
				NotifyAssignmentRemoved(handle);
			}
		}

		private void StartJumpTransition(Handle handle, int slotIndex)
		{
			if (jumpTransitionTime <= 0f || World.gat == null)
			{
				return;
			}
			Matrix4x4? instanceMatrixImmediate = World.gat.GetInstanceMatrixImmediate(handle);
			if (instanceMatrixImmediate.HasValue)
			{
				GATStationTemplate.Slot slot = slots[slotIndex];
				jumpTransitions[slotIndex] = new JumpTransition
				{
					worldStart = instanceMatrixImmediate.Value.GetPosition(),
					worldStartRotation = instanceMatrixImmediate.Value.rotation,
					worldEnd = position + rotation * slot.position,
					worldEndRotation = rotation * Quaternion.Euler(slot.rotation),
					delayRemaining = delayJumpAnimationTime
				};
				if (!activeJumpTransitions[slotIndex])
				{
					activeJumpTransitions[slotIndex] = true;
					activeJumpTransitionCount++;
				}
			}
		}

		private void ClearSlot(int slotIndex)
		{
			occupants[slotIndex] = Handle.Null;
			if (activeJumpTransitions[slotIndex])
			{
				activeJumpTransitions[slotIndex] = false;
				activeJumpTransitionCount--;
			}
		}

		private void ClearAssignment(int slotIndex, Handle handle)
		{
			ClearSlot(slotIndex);
			assignedCount--;
			World.gatStationManager?.UnregisterAssignment(this, handle);
		}

		private void ApplyArrivalAnimation(Handle handle)
		{
			if (World.gat == null || World.gatAnimationManager == null)
			{
				return;
			}
			if (setAnimationMotionSet >= 0)
			{
				ushort num = World.gat.ResolveHandle(handle);
				if (num != ushort.MaxValue)
				{
					int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(num);
					if (templateIndexFromPhysical >= 0)
					{
						World.gatAnimationManager.SetInstanceMotionSets(new Handle[1] { handle }, setAnimationMotionSet, templateIndexFromPhysical, alsoAssignAsIdleAnimation);
					}
				}
			}
			if (playAnimationWhenReached.HasValue)
			{
				GATAnimationManager gatAnimationManager = World.gatAnimationManager;
				Handle[] handles = new Handle[1] { handle };
				AnimationEnum value = playAnimationWhenReached.Value;
				Template templateFromHandle = World.gat.GetTemplateFromHandle(handle);
				gatAnimationManager.PlayAnimations(handles, value, null, filterOnlyWhenIdling: false, null, templateFromHandle);
			}
		}

		private void RestoreDefaultMotionSet(Handle handle)
		{
			if (World.gat == null || World.gatAnimationManager == null)
			{
				return;
			}
			ushort num = World.gat.ResolveHandle(handle);
			if (num != ushort.MaxValue)
			{
				int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(num);
				if (templateIndexFromPhysical >= 0)
				{
					World.gatAnimationManager.SetInstanceMotionSets(new Handle[1] { handle }, 0, templateIndexFromPhysical, alsoAssignIdleAsAnimation: true);
				}
			}
		}

		private void NotifyAssignmentChanged(Handle handle)
		{
			onStationAssignmentChange?.Invoke(handle, World.gat?.GetTemplateFromHandle(handle));
		}

		private static void NotifyAssignmentRemoved(Handle handle)
		{
			onStationAssignmentChange?.Invoke(handle, null);
		}
	}
}
