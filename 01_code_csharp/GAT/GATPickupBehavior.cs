using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	public class GATPickupBehavior : GATGoToAndAct
	{
		public enum CommandShape
		{
			NONE = 0,
			SINGLE = 1,
			TWO = 2,
			THREE = 3,
			TWO_BY_TWO = 4,
			TWO_BY_THREE = 5
		}

		private readonly struct PropCell : IEquatable<PropCell>
		{
			private readonly int _worldX;

			private readonly int _worldZ;

			public PropCell(PropChunkManager.PropCollisionInstance prop)
			{
				_worldX = prop.worldX;
				_worldZ = prop.worldZ;
			}

			public bool Equals(PropCell other)
			{
				if (_worldX == other._worldX)
				{
					return _worldZ == other._worldZ;
				}
				return false;
			}

			public override bool Equals(object obj)
			{
				if (obj is PropCell other)
				{
					return Equals(other);
				}
				return false;
			}

			public override int GetHashCode()
			{
				return HashCode.Combine(_worldX, _worldZ);
			}
		}

		public class PickupCommand : Command
		{
			public CommandShape shape;

			public RigidTransform rigid;

			public GATBunch bunch;

			public Vector3 latestPosition;

			public Vector3 latestDirection;

			public bool receivedAverages;

			public float carryOffset;

			public ScreenIcon pickedUpScreenIcon;

			public Action onRigidGrabbed;

			public bool isCarrying;

			public PropChunkManager.PropCollisionInstance propTarget;

			public RigidTransform propRigidPrefab;

			public float carryLiftDelayRemaining;

			public bool carryLiftInProgress;

			public bool carryLiftCompleted;

			public Vector3 carryLiftStartPos;

			public Vector3 carryLiftTargetPos;

			public Vector3 carryLiftInitialVelocity;

			public float carryLiftElapsed;

			public float carryLiftDuration;

			public Quaternion carryLiftStartRotation;

			public Quaternion carryLiftTargetRotation;

			public event Action onCarryStarted;

			public event Action<RigidTransform> onPropConverted;

			internal void InvokeCarryStarted()
			{
				onCarryStarted?.Invoke();
			}

			internal void InvokePropConverted(RigidTransform rigid)
			{
				onPropConverted?.Invoke(rigid);
			}
		}

		private const float CarryStartDelaySeconds = 0.25f;

		private const float CarryLiftArcHeight = 0.3f;

		private readonly float _positionLerpSpeed;

		private readonly float _breakIgnoreStartupTime;

		private readonly Dictionary<RigidTransform, PickupCommand> _activeCommandsByRigid = new Dictionary<RigidTransform, PickupCommand>();

		private readonly Dictionary<PropCell, PickupCommand> _activeCommandsByProp = new Dictionary<PropCell, PickupCommand>();

		public static event Action<Handle[]> onWorkersReachRigidTransformPickup;

		public GATPickupBehavior(float positionLerpSpeed, float breakIgnoreStartupTime)
		{
			_positionLerpSpeed = Mathf.Max(0f, positionLerpSpeed);
			_breakIgnoreStartupTime = Mathf.Max(0f, breakIgnoreStartupTime);
		}

		protected override Command CreateCommand()
		{
			return new PickupCommand();
		}

		public static int RequiredAgents(CommandShape shape)
		{
			return shape switch
			{
				CommandShape.SINGLE => 1, 
				CommandShape.TWO => 2, 
				CommandShape.THREE => 3, 
				CommandShape.TWO_BY_TWO => 4, 
				CommandShape.TWO_BY_THREE => 6, 
				_ => 1, 
			};
		}

		public bool CancelExistingPickupCommand(RigidTransform targetRigid)
		{
			if (targetRigid == null)
			{
				return false;
			}
			if (_activeCommandsByRigid.TryGetValue(targetRigid, out var value) && value != null)
			{
				QueueFail(value, FailReason.Interrupted);
				return true;
			}
			return false;
		}

		public bool HasActivePickupCommand(RigidTransform targetRigid)
		{
			if (targetRigid != null && _activeCommandsByRigid.TryGetValue(targetRigid, out var value) && value != null)
			{
				return IsCommandActive(value);
			}
			return false;
		}

		public bool CancelExistingPickupCommand(PropChunkManager.PropCollisionInstance targetProp)
		{
			PropCell key = new PropCell(targetProp);
			if (_activeCommandsByProp.TryGetValue(key, out var value) && value != null)
			{
				QueueFail(value, FailReason.Interrupted);
				return true;
			}
			return false;
		}

		public bool HasActivePickupCommand(PropChunkManager.PropCollisionInstance targetProp)
		{
			if (_activeCommandsByProp.TryGetValue(new PropCell(targetProp), out var value) && value != null)
			{
				return IsCommandActive(value);
			}
			return false;
		}

		public PickupCommand CommandPickup(Handle[] agents, RigidTransform targetRigid, ScreenIcon pickedUpScreenIcon)
		{
			if (targetRigid == null)
			{
				return (PickupCommand)CreateFailedCommand(FailReason.NullTarget);
			}
			if (_activeCommandsByRigid.TryGetValue(targetRigid, out var value) && value != null)
			{
				QueueFail(value, FailReason.Interrupted);
				return (PickupCommand)CreateFailedCommand(FailReason.CreationFail);
			}
			if (targetRigid.IsCarried)
			{
				return (PickupCommand)CreateFailedCommand(FailReason.Interrupted);
			}
			PickupCommand cmd = BeginPickup(agents, targetRigid.CommandShape, targetRigid.position);
			if (!IsCommandActive(cmd))
			{
				return cmd;
			}
			cmd.shape = targetRigid.CommandShape;
			cmd.rigid = targetRigid;
			cmd.carryOffset = targetRigid.CarryOffset;
			cmd.pickedUpScreenIcon = pickedUpScreenIcon;
			cmd.onRigidGrabbed = () =>
			{
				QueueFail(cmd, FailReason.Interrupted);
			};
			targetRigid.onGrabbed += cmd.onRigidGrabbed;
			_activeCommandsByRigid[targetRigid] = cmd;
			return cmd;
		}

		public bool ReplaceCarriedRigid(PickupCommand command, RigidTransform source, RigidTransform replacement)
		{
			if (command == null || source == null || replacement == null || command.rigid != source || !command.isCarrying || !IsCommandActive(command) || !_activeCommandsByRigid.TryGetValue(source, out var value) || value != command)
			{
				return false;
			}
			_activeCommandsByRigid.Remove(source);
			if (command.onRigidGrabbed != null)
			{
				source.onGrabbed -= command.onRigidGrabbed;
			}
			command.rigid = replacement;
			command.shape = replacement.CommandShape;
			command.carryOffset = replacement.CarryOffset;
			if (command.onRigidGrabbed != null)
			{
				replacement.onGrabbed += command.onRigidGrabbed;
			}
			_activeCommandsByRigid[replacement] = command;
			return true;
		}

		public PickupCommand CommandPickup(Handle[] agents, PropChunkManager.PropCollisionInstance targetProp, RigidTransform targetPrefab, ScreenIcon pickedUpScreenIcon)
		{
			if (targetProp.prop == null || targetPrefab == null)
			{
				return (PickupCommand)CreateFailedCommand(FailReason.NullTarget);
			}
			PropCell key = new PropCell(targetProp);
			if (_activeCommandsByProp.TryGetValue(key, out var value) && value != null)
			{
				QueueFail(value, FailReason.Interrupted);
				return (PickupCommand)CreateFailedCommand(FailReason.CreationFail);
			}
			PickupCommand pickupCommand = BeginPickup(agents, targetPrefab.CommandShape, targetProp.rootPos);
			if (!IsCommandActive(pickupCommand))
			{
				return pickupCommand;
			}
			pickupCommand.shape = targetPrefab.CommandShape;
			pickupCommand.propTarget = targetProp;
			pickupCommand.propRigidPrefab = targetPrefab;
			pickupCommand.carryOffset = targetPrefab.CarryOffset;
			pickupCommand.pickedUpScreenIcon = pickedUpScreenIcon;
			_activeCommandsByProp.Add(key, pickupCommand);
			return pickupCommand;
		}

		private PickupCommand BeginPickup(Handle[] agents, CommandShape shape, Vector3 position)
		{
			if (agents == null)
			{
				return (PickupCommand)CreateFailedCommand(FailReason.NullAgents);
			}
			if (shape == CommandShape.NONE)
			{
				return (PickupCommand)CreateFailedCommand(FailReason.NotEnoughAgents);
			}
			return (PickupCommand)BeginGoTo(agents, RequiredAgents(shape), position, Mathf.Max(2, NavManager.GetMinGoalRadius(agents.Length)), ScreenIcon.NAVIGATING);
		}

		public void StopPickup(PickupCommand command)
		{
			StopCommand(command);
		}

		protected override void TickCommand(Command cmd)
		{
			PickupCommand pickupCommand = (PickupCommand)cmd;
			if (pickupCommand.rigid == null && pickupCommand.propTarget.prop == null)
			{
				QueueFail(cmd, FailReason.NullTarget);
				return;
			}
			if (pickupCommand.floodPathRequest != null && pickupCommand.floodPathRequest.lastTargetCount.HasValue && pickupCommand.floodPathRequest.lastTargetCount < pickupCommand.agentHandles.Length)
			{
				QueueFail(cmd, FailReason.NotEnoughAgents);
				return;
			}
			UpdatePathEnd(cmd, (pickupCommand.rigid != null) ? pickupCommand.rigid.position : pickupCommand.propTarget.rootPos);
			base.TickCommand(cmd);
			if (pickupCommand.receivedAverages)
			{
				Vector3 vector = pickupCommand.latestPosition + Vector3.up * pickupCommand.carryOffset;
				bool flag = TryGetCarryTargetRotation(pickupCommand, out var targetRotation);
				if (!pickupCommand.carryLiftCompleted)
				{
					TickCarryStartLift(pickupCommand, vector, flag, targetRotation);
				}
				else
				{
					pickupCommand.rigid.position = Vector3.Lerp(pickupCommand.rigid.position, vector, _positionLerpSpeed * Time.deltaTime);
				}
				pickupCommand.rigid.ZeroVelocities();
				if (pickupCommand.carryLiftCompleted & flag)
				{
					pickupCommand.rigid.rotation = targetRotation;
				}
			}
		}

		protected override void OnAllAgentsReachedDestination(Command cmd, FloodPathRequest request)
		{
			PickupCommand pcmd = (PickupCommand)cmd;
			if (pcmd.bunch != null)
			{
				return;
			}
			if (pcmd.rigid == null && !TryConvertPropTarget(pcmd))
			{
				QueueFail(pcmd, FailReason.CreationFail);
				return;
			}
			pcmd.bunch = World.gatBuncher.BuildBunch(pcmd.agentHandles, pcmd.shape, _breakIgnoreStartupTime);
			pcmd.bunch.onBunchAveragesReceived += (Vector3 pos, Vector3 dir) =>
			{
				pcmd.receivedAverages = true;
				pcmd.latestPosition = pos;
				pcmd.latestDirection = dir;
			};
			pcmd.bunch.onBreak += () =>
			{
				QueueFail(pcmd, FailReason.RestartRequired);
			};
			pcmd.isCarrying = true;
			pcmd.carryLiftDelayRemaining = 0.25f;
			pcmd.carryLiftInProgress = false;
			pcmd.carryLiftCompleted = false;
			pcmd.carryLiftElapsed = 0f;
			pcmd.carryLiftDuration = 0f;
			pcmd.rigid.SetFrozen(value: true);
			onWorkersReachRigidTransformPickup?.Invoke(pcmd.agentHandles);
			Template template = ((World.commandOwnershipService != null) ? World.gat.GetTemplate(World.commandOwnershipService.WorkerTemplateIndex) : null);
			GATAnimationManager gatAnimationManager = World.gatAnimationManager;
			Handle[] agentHandles = pcmd.agentHandles;
			int? motionSetFilterMatch = 0;
			Template templateHint = template;
			gatAnimationManager.PlayAnimations(agentHandles, AnimationEnum.PICKING_UP, motionSetFilterMatch, filterOnlyWhenIdling: true, null, templateHint);
			World.gatAnimationManager.SetInstanceMotionSets(pcmd.agentHandles, 1, 0, alsoAssignIdleAsAnimation: false);
			World.gatUtilities.SetInstancesScreenIconIndex(cmd.agentHandles, pcmd.pickedUpScreenIcon);
			pcmd.InvokeCarryStarted();
			Handle[] agentHandles2 = pcmd.agentHandles;
			foreach (Handle handle in agentHandles2)
			{
				ushort instanceHandle = World.gat.ResolveHandle(handle);
				World.gat.GetInstanceMatrixAsync(handle, (Matrix4x4? matrix) =>
				{
					if (matrix.HasValue)
					{
						World.speechManager.PlaySpeech(matrix.Value.GetPosition(), AudioGroupEnum.EFFORT, instanceHandle);
					}
				});
			}
		}

		protected override void OnCommandCleanup(Command cmd)
		{
			base.OnCommandCleanup(cmd);
			PickupCommand pickupCommand = (PickupCommand)cmd;
			if (pickupCommand.agentHandles != null && pickupCommand.agentHandles.Length != 0 && (bool)World.gatAnimationManager)
			{
				World.gatAnimationManager.SetInstanceMotionSets(pickupCommand.agentHandles, 0, 0, alsoAssignIdleAsAnimation: true);
			}
			if (pickupCommand.rigid != null && pickupCommand.onRigidGrabbed != null)
			{
				pickupCommand.rigid.onGrabbed -= pickupCommand.onRigidGrabbed;
			}
			if (pickupCommand.rigid != null && _activeCommandsByRigid.TryGetValue(pickupCommand.rigid, out var value) && value == pickupCommand)
			{
				_activeCommandsByRigid.Remove(pickupCommand.rigid);
			}
			if (pickupCommand.propTarget.prop != null)
			{
				PropCell key = new PropCell(pickupCommand.propTarget);
				if (_activeCommandsByProp.TryGetValue(key, out var value2) && value2 == pickupCommand)
				{
					_activeCommandsByProp.Remove(key);
				}
			}
			if (pickupCommand.rigid != null)
			{
				pickupCommand.rigid.SetFrozen(value: false);
			}
			pickupCommand.bunch?.Dispose();
			pickupCommand.bunch = null;
			pickupCommand.isCarrying = false;
		}

		private static bool TryConvertPropTarget(PickupCommand command)
		{
			if (command.propTarget.prop == null || command.propRigidPrefab == null)
			{
				return false;
			}
			PropChunkManager.PropCollisionInstance propTarget = command.propTarget;
			World.propChunkManager?.RemoveProp(new uint2((uint)propTarget.worldX, (uint)propTarget.worldZ));
			RigidTransform rigidTransform = World.rigidTransformManager?.Spawn(command.propRigidPrefab.gameObject, propTarget.rootPos, Quaternion.identity);
			if (rigidTransform == null)
			{
				return false;
			}
			command.rigid = rigidTransform;
			command.InvokePropConverted(rigidTransform);
			return true;
		}

		private void TickCarryStartLift(PickupCommand pcmd, Vector3 targetPos, bool hasCarryDirection, Quaternion carryTargetRotation)
		{
			if (pcmd.carryLiftDelayRemaining > 0f)
			{
				pcmd.carryLiftDelayRemaining -= Time.deltaTime;
				return;
			}
			if (!pcmd.carryLiftInProgress)
			{
				BeginCarryStartLift(pcmd, targetPos, hasCarryDirection, carryTargetRotation);
			}
			pcmd.carryLiftElapsed += Time.deltaTime;
			float num = Mathf.Min(pcmd.carryLiftElapsed, pcmd.carryLiftDuration);
			Vector3 vector = Vector3.down * GetCarryGravityMagnitude();
			pcmd.rigid.position = pcmd.carryLiftStartPos + pcmd.carryLiftInitialVelocity * num + 0.5f * vector * num * num;
			float t = ((pcmd.carryLiftDuration > 0.01f) ? Mathf.Clamp01(num / pcmd.carryLiftDuration) : 1f);
			pcmd.rigid.rotation = Quaternion.Slerp(pcmd.carryLiftStartRotation, pcmd.carryLiftTargetRotation, t);
			if (pcmd.carryLiftElapsed >= pcmd.carryLiftDuration)
			{
				pcmd.rigid.position = pcmd.carryLiftTargetPos;
				pcmd.rigid.rotation = pcmd.carryLiftTargetRotation;
				pcmd.carryLiftInProgress = false;
				pcmd.carryLiftCompleted = true;
			}
		}

		private void BeginCarryStartLift(PickupCommand pcmd, Vector3 targetPos, bool hasCarryDirection, Quaternion carryTargetRotation)
		{
			pcmd.carryLiftStartPos = pcmd.rigid.position;
			pcmd.carryLiftTargetPos = targetPos;
			pcmd.carryLiftStartRotation = pcmd.rigid.rotation;
			pcmd.carryLiftTargetRotation = (hasCarryDirection ? carryTargetRotation : pcmd.rigid.rotation);
			float carryGravityMagnitude = GetCarryGravityMagnitude();
			float num = Mathf.Max(pcmd.carryLiftStartPos.y, targetPos.y) + 0.3f;
			float num2 = Mathf.Max(0.01f, num - pcmd.carryLiftStartPos.y);
			float num3 = Mathf.Max(0.01f, num - targetPos.y);
			float num4 = Mathf.Sqrt(2f * carryGravityMagnitude * num2);
			float num5 = num4 / carryGravityMagnitude;
			float num6 = Mathf.Sqrt(2f * num3 / carryGravityMagnitude);
			pcmd.carryLiftDuration = Mathf.Max(0.01f, num5 + num6);
			Vector3 vector = new Vector3(targetPos.x - pcmd.carryLiftStartPos.x, 0f, targetPos.z - pcmd.carryLiftStartPos.z) / pcmd.carryLiftDuration;
			pcmd.carryLiftInitialVelocity = new Vector3(vector.x, num4, vector.z);
			pcmd.carryLiftElapsed = 0f;
			pcmd.carryLiftInProgress = true;
		}

		private static bool TryGetCarryTargetRotation(PickupCommand pcmd, out Quaternion targetRotation)
		{
			if (pcmd.latestDirection.sqrMagnitude > 0.001f)
			{
				Quaternion quaternion2 = Quaternion.LookRotation(pcmd.latestDirection);
				Quaternion quaternion3 = Quaternion.Euler(pcmd.rigid.CarryRotationOffset);
				targetRotation = quaternion2 * quaternion3;
				return true;
			}
			targetRotation = pcmd.rigid.rotation;
			return false;
		}

		private static float GetCarryGravityMagnitude()
		{
			float num = Mathf.Abs(Physics.gravity.y);
			if (!(num > 0.01f))
			{
				return 9.81f;
			}
			return num;
		}
	}
}
