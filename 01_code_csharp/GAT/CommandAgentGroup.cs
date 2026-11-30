using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class CommandAgentGroup : IDisposable
	{
		private readonly bool _createGhostTarget;

		private readonly bool _deferReadyUntilAgents;

		private readonly Action<CommandAgentGroup> _onReady;

		private readonly Action _onStopped;

		private Matrix4x4 _ghostMatrix;

		private Handle _ghostHandle = Handle.Null;

		private bool _targetReady;

		private bool _ready;

		private bool _stopped;

		private bool _stoppedNotified;

		public CommandOwnershipToken Ownership { get; private set; }

		public Handle TargetHandle { get; private set; }

		public int AgentCount
		{
			get
			{
				if (Ownership == null)
				{
					return 0;
				}
				return Ownership.AgentCount;
			}
		}

		private CommandAgentGroup(bool createGhostTarget, bool deferReadyUntilAgents, Handle targetHandle, Matrix4x4 ghostMatrix, Action<CommandAgentGroup> onReady, Action onStopped)
		{
			_createGhostTarget = createGhostTarget;
			_deferReadyUntilAgents = deferReadyUntilAgents;
			_onReady = onReady;
			_onStopped = onStopped;
			_ghostMatrix = ghostMatrix;
			TargetHandle = targetHandle;
		}

		public static CommandAgentGroup Create(CommandOwnershipKind ownershipKind, Handle[] agents, Handle target, Action<CommandAgentGroup> onReady, Action onStopped, bool countsTowardWorkerAvailability, bool deferReadyUntilAgents = false)
		{
			CommandAgentGroup commandAgentGroup = new CommandAgentGroup(createGhostTarget: false, deferReadyUntilAgents, target, Matrix4x4.identity, onReady, onStopped);
			commandAgentGroup.Begin(ownershipKind, agents, countsTowardWorkerAvailability);
			return commandAgentGroup;
		}

		public static CommandAgentGroup CreateWithGhostTarget(CommandOwnershipKind ownershipKind, Handle[] agents, Matrix4x4 targetMatrix, Action<CommandAgentGroup> onReady, Action onStopped, bool countsTowardWorkerAvailability)
		{
			CommandAgentGroup commandAgentGroup = new CommandAgentGroup(createGhostTarget: true, deferReadyUntilAgents: false, Handle.Null, targetMatrix, onReady, onStopped);
			commandAgentGroup.Begin(ownershipKind, agents, countsTowardWorkerAvailability);
			return commandAgentGroup;
		}

		public void SetScreenIcon(ScreenIcon icon)
		{
			if (!_stopped && Ownership != null)
			{
				World.gatUtilities?.SetInstancesScreenIconIndex(Ownership, icon);
			}
		}

		public Handle[] GetAgentSnapshot()
		{
			if (Ownership == null || Ownership.AgentCount == 0)
			{
				return Array.Empty<Handle>();
			}
			Handle[] array = new Handle[Ownership.AgentCount];
			CopyAgentSnapshotTo(array);
			return array;
		}

		public bool Contains(Handle handle)
		{
			if (handle.isNull || Ownership == null)
			{
				return false;
			}
			IReadOnlyList<ushort> stableIndices = Ownership.StableIndices;
			for (int i = 0; i < stableIndices.Count; i++)
			{
				if (stableIndices[i] == handle.stableIndex)
				{
					return true;
				}
			}
			return false;
		}

		internal void CopyAgentSnapshotTo(List<Handle> destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException("destination");
			}
			destination.Clear();
			if (Ownership != null)
			{
				IReadOnlyList<ushort> stableIndices = Ownership.StableIndices;
				for (int i = 0; i < stableIndices.Count; i++)
				{
					destination.Add(new Handle
					{
						stableIndex = stableIndices[i]
					});
				}
			}
		}

		private void CopyAgentSnapshotTo(Handle[] destination)
		{
			IReadOnlyList<ushort> stableIndices = Ownership.StableIndices;
			for (int i = 0; i < destination.Length; i++)
			{
				destination[i] = new Handle
				{
					stableIndex = stableIndices[i]
				};
			}
		}

		public Handle[] AddAgents(Handle[] handles)
		{
			if (_stopped || Ownership == null || handles == null || handles.Length == 0 || World.commandOwnershipService == null || !World.commandOwnershipService.TryAdd(Ownership, handles))
			{
				return Array.Empty<Handle>();
			}
			if (_targetReady)
			{
				GATSightBehavior gatSightBehavior = World.gatSightBehavior;
				if ((object)gatSightBehavior == null || !gatSightBehavior.SetLookTarget(handles, TargetHandle, true))
				{
					World.commandOwnershipService.TryRemove(Ownership, handles);
					return Array.Empty<Handle>();
				}
			}
			return handles;
		}

		public Handle[] RemoveAgents(Handle[] handles)
		{
			if (_stopped || Ownership == null || handles == null || handles.Length == 0 || World.commandOwnershipService == null || !World.commandOwnershipService.TryRemove(Ownership, handles))
			{
				return Array.Empty<Handle>();
			}
			World.gatSightBehavior?.SetLookTarget(handles, null, false);
			return handles;
		}

		public bool TransferAgentsTo(CommandAgentGroup destination, Handle[] handles)
		{
			if (_stopped || destination == null || destination._stopped || Ownership == null || destination.Ownership == null || handles == null || handles.Length == 0 || World.commandOwnershipService == null || !World.commandOwnershipService.TryTransfer(Ownership, destination.Ownership, handles))
			{
				return false;
			}
			if (destination._targetReady)
			{
				GATSightBehavior gatSightBehavior = World.gatSightBehavior;
				if ((object)gatSightBehavior == null || !gatSightBehavior.SetLookTarget(handles, destination.TargetHandle, true))
				{
					World.commandOwnershipService.TryTransfer(destination.Ownership, Ownership, handles);
					return false;
				}
			}
			destination.FinishReady();
			return true;
		}

		public bool TransferAllAgentsTo(CommandAgentGroup destination)
		{
			if (_stopped || destination == null || destination._stopped || Ownership == null || Ownership.AgentCount == 0 || destination.Ownership == null || destination.Ownership.AgentCount != 0)
			{
				return false;
			}
			if (World.commandOwnershipService == null || !World.commandOwnershipService.TryTransferAll(Ownership, destination.Ownership))
			{
				return false;
			}
			if (destination._targetReady)
			{
				GATSightBehavior gatSightBehavior = World.gatSightBehavior;
				if ((object)gatSightBehavior == null || !gatSightBehavior.SetLookTarget(destination.Ownership, destination.TargetHandle, true))
				{
					World.commandOwnershipService.TryTransferAll(destination.Ownership, Ownership);
					return false;
				}
			}
			destination.FinishReady();
			return true;
		}

		public bool ChangeTarget(Matrix4x4 ghostMatrix)
		{
			if (_stopped || !_createGhostTarget)
			{
				return false;
			}
			_ghostMatrix = ghostMatrix;
			if (_ghostHandle.isNull)
			{
				return true;
			}
			if (World.gat == null || !World.gat.IsHandleValid(_ghostHandle))
			{
				return false;
			}
			return World.gat.SetInstanceMatrix(_ghostHandle, _ghostMatrix, movementEnabled: false, collisionEnabled: false, rigidPushEnabled: false);
		}

		public void Dispose()
		{
			Stop();
		}

		private void Begin(CommandOwnershipKind ownershipKind, Handle[] agentHandles, bool countsTowardWorkerAvailability)
		{
			if (World.commandOwnershipService == null || World.gat == null || (!_createGhostTarget && !World.gat.IsHandleValid(TargetHandle)))
			{
				Stop();
				return;
			}
			if (!((agentHandles == null || agentHandles.Length == 0) ? World.commandOwnershipService.TryAcquireEmpty(ownershipKind, countsTowardWorkerAvailability, out var token) : World.commandOwnershipService.TryAcquire(ownershipKind, agentHandles, countsTowardWorkerAvailability, out token)))
			{
				Stop();
				return;
			}
			Ownership = token;
			World.commandOwnershipService.onOwnedHandlesDeleted += OnOwnedHandlesDeleted;
			World.commandOwnershipService.onCommandOwnershipLocked += OnCommandOwnershipLocked;
			if (_createGhostTarget)
			{
				int ghostTemplateIndex = World.gat.ghostTemplateIndex;
				if (ghostTemplateIndex < 0)
				{
					Stop();
				}
				else
				{
					_ghostHandle = World.gat.CreateInstance(_ghostMatrix, ghostTemplateIndex, OnGhostCreated);
				}
				return;
			}
			_targetReady = true;
			if (AgentCount > 0)
			{
				GATSightBehavior gatSightBehavior = World.gatSightBehavior;
				if ((object)gatSightBehavior == null || !gatSightBehavior.SetLookTarget(Ownership, TargetHandle, true))
				{
					Stop();
					return;
				}
			}
			FinishReady();
		}

		private void OnGhostCreated(Handle handle)
		{
			if (_stopped)
			{
				if (World.gat != null && !handle.isNull)
				{
					World.gat.DeleteInstance(handle);
				}
				return;
			}
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				Stop();
				return;
			}
			_ghostHandle = handle;
			TargetHandle = handle;
			if (World.gat.SetInstanceMatrix(_ghostHandle, _ghostMatrix, movementEnabled: false, collisionEnabled: false, rigidPushEnabled: false))
			{
				GATSightBehavior gatSightBehavior = World.gatSightBehavior;
				if ((object)gatSightBehavior != null && gatSightBehavior.SetLookTarget(Ownership, TargetHandle, true))
				{
					_targetReady = true;
					FinishReady();
					return;
				}
			}
			Stop();
		}

		private void FinishReady()
		{
			if (!_stopped && !_ready && _targetReady && (!_deferReadyUntilAgents || AgentCount != 0))
			{
				_ready = true;
				_onReady?.Invoke(this);
			}
		}

		private void OnOwnedHandlesDeleted(CommandOwnershipToken owner)
		{
			if (owner == Ownership)
			{
				Stop();
			}
		}

		private void Stop()
		{
			if (!_stopped)
			{
				_stopped = true;
				if (World.commandOwnershipService != null)
				{
					World.commandOwnershipService.onOwnedHandlesDeleted -= OnOwnedHandlesDeleted;
					World.commandOwnershipService.onCommandOwnershipLocked -= OnCommandOwnershipLocked;
				}
				if (_targetReady)
				{
					World.gatSightBehavior?.SetLookTarget(Ownership, null, false);
				}
				if (World.commandOwnershipService != null && Ownership != null)
				{
					World.commandOwnershipService.ReleaseCommandOwnership(Ownership);
				}
				if (!_ghostHandle.isNull && World.gat != null)
				{
					World.gat.DeleteInstance(_ghostHandle);
				}
				NotifyStopped();
			}
		}

		private void OnCommandOwnershipLocked(CommandOwnershipToken owner, Handle handle)
		{
			if (owner == Ownership && owner.Kind != CommandOwnershipKind.Follow)
			{
				Stop();
			}
		}

		private void NotifyStopped()
		{
			if (!_stoppedNotified)
			{
				_stoppedNotified = true;
				_onStopped?.Invoke();
			}
		}
	}
}
