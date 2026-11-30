using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class AttackCommandController
	{
		private sealed class AttackTarget
		{
			public Handle handle;

			public Vector3 lastKnownTargetPosHint;
		}

		private readonly CommandOwnershipService _ownershipService;

		private readonly AudioGroup _commandAttackAudio;

		private readonly AudioGroup _queueAddAudio;

		private readonly AudioGroup _queueRemoveAudio;

		private readonly List<AttackTarget> _targets = new List<AttackTarget>();

		private readonly List<GATAttackBehavior.AttackCommand> _sessions = new List<GATAttackBehavior.AttackCommand>();

		private readonly HashSet<Handle> _continuousProcessed = new HashSet<Handle>();

		private readonly HashSet<Handle> _positionRegisteredTargets = new HashSet<Handle>();

		private bool _rebalancing;

		private bool _hasStartedCommand;

		private bool _continuousActive;

		private bool _continuousAdds;

		public FollowController Follow { get; set; }

		public bool HasActiveTargets => _targets.Count > 0;

		public bool IsBusy
		{
			get
			{
				if (_targets.Count <= 0)
				{
					return _sessions.Count > 0;
				}
				return true;
			}
		}

		public bool ContinuousSelectionActive => _continuousActive;

		public int ActiveTargetCount => _targets.Count;

		public AttackCommandController(CommandOwnershipService ownershipService, AudioGroup commandAttackAudio, AudioGroup queueAddAudio, AudioGroup queueRemoveAudio)
		{
			_ownershipService = ownershipService;
			_commandAttackAudio = commandAttackAudio;
			_queueAddAudio = queueAddAudio;
			_queueRemoveAudio = queueRemoveAudio;
		}

		public bool TryGetActiveTarget(int index, out Handle targetHandle)
		{
			targetHandle = Handle.Null;
			if (index < 0 || index >= _targets.Count)
			{
				return false;
			}
			AttackTarget attackTarget = _targets[index];
			targetHandle = attackTarget.handle;
			RegisterTargetPosition(targetHandle);
			return !targetHandle.isNull;
		}

		public bool TryGetAttackCommandTarget(out Handle targetHandle, out Vector3 lastKnownTargetPosHint)
		{
			targetHandle = Handle.Null;
			lastKnownTargetPosHint = Vector3.zero;
			HandService hand = PlayerController.hand;
			float targetDistance;
			if (hand != null)
			{
				return hand.TryGetDistantHoverHandle(out targetHandle, out lastKnownTargetPosHint, out targetDistance, IsAttackableCandidate);
			}
			return false;
		}

		public bool TryStartAttackCommand()
		{
			if (World.gat == null || World.gatSightBehavior == null || !TryGetAttackCommandTarget(out var targetHandle, out var lastKnownTargetPosHint))
			{
				return false;
			}
			if (World.gatCommandManager?.GetCommand<GATAttackBehavior>() == null)
			{
				return false;
			}
			ToggleTarget(targetHandle, lastKnownTargetPosHint);
			Follow?.StopAvailableFollowSessions();
			Rebalance();
			return true;
		}

		private int FindTarget(Handle targetHandle)
		{
			for (int i = 0; i < _targets.Count; i++)
			{
				if (_targets[i].handle == targetHandle)
				{
					return i;
				}
			}
			return -1;
		}

		private bool RemoveTarget(Handle targetHandle)
		{
			int num = FindTarget(targetHandle);
			if (num < 0)
			{
				return false;
			}
			_targets.RemoveAt(num);
			UnregisterTargetPosition(targetHandle);
			return true;
		}

		private void ToggleTarget(Handle targetHandle, Vector3 lastKnownTargetPosHint)
		{
			int num = FindTarget(targetHandle);
			if (num >= 0)
			{
				_targets.RemoveAt(num);
				CommandAudio.Play(_queueRemoveAudio);
				return;
			}
			bool num2 = _targets.Count > 0;
			_targets.Add(new AttackTarget
			{
				handle = targetHandle,
				lastKnownTargetPosHint = lastKnownTargetPosHint
			});
			RegisterTargetPosition(targetHandle);
			if (num2 || _hasStartedCommand)
			{
				CommandAudio.Play(_queueAddAudio);
			}
		}

		public void Rebalance()
		{
			int generation = _ownershipService.Generation;
			StopAll();
			RemoveInvalidTargets();
			if (_targets.Count == 0)
			{
				_hasStartedCommand = false;
				Follow?.StartFollowingAvailableAgents();
				return;
			}
			Follow?.StopAvailableFollowSessions();
			Handle[] claimedAgents = _ownershipService.FindAvailableWorkers(World.gat.instanceCount);
			if (!World.isShuttingDown)
			{
				StartAttackCommands(claimedAgents, generation);
			}
		}

		private void StartAttackCommands(Handle[] claimedAgents, int generation)
		{
			GATAttackBehavior gATAttackBehavior = World.gatCommandManager?.GetCommand<GATAttackBehavior>();
			if (gATAttackBehavior == null || claimedAgents == null || claimedAgents.Length == 0)
			{
				Follow?.StartFollowingAvailableAgents();
				return;
			}
			int count = _targets.Count;
			if (count == 0)
			{
				Follow?.StartFollowingAvailableAgents();
				return;
			}
			int num = claimedAgents.Length / count;
			int num2 = claimedAgents.Length % count;
			int num3 = 0;
			bool flag = false;
			for (int i = 0; i < count; i++)
			{
				int num4 = num + ((i < num2) ? 1 : 0);
				if (num4 <= 0)
				{
					continue;
				}
				AttackTarget attackTarget = _targets[i];
				if (!World.gat.IsHandleValid(attackTarget.handle))
				{
					continue;
				}
				Handle[] array = new Handle[num4];
				Array.Copy(claimedAgents, num3, array, 0, num4);
				num3 += num4;
				GATAttackBehavior.AttackCommand command = gATAttackBehavior.CommandAttack(array, attackTarget.handle, _ownershipService.WorkerTemplateIndex, attackTarget.lastKnownTargetPosHint);
				if (gATAttackBehavior.IsCommandActive(command))
				{
					_sessions.Add(command);
					command.onStopped += () =>
					{
						OnAttackCommandStopped(command, generation);
					};
					flag = true;
				}
			}
			if (!flag)
			{
				Follow?.StartFollowingAvailableAgents();
			}
			else if (!_hasStartedCommand)
			{
				_hasStartedCommand = true;
				CommandAudio.Play(_commandAttackAudio);
			}
		}

		private void OnAttackCommandStopped(GATAttackBehavior.AttackCommand command, int generation)
		{
			if (command == null)
			{
				return;
			}
			_sessions.Remove(command);
			if (!_rebalancing && generation == _ownershipService.Generation && !World.isShuttingDown)
			{
				if (World.gat == null || !World.gat.IsHandleValid(command.targetHandle))
				{
					RemoveTarget(command.targetHandle);
				}
				ReassignFreedAgents(command.FreedAgentHandles, generation);
			}
		}

		private void ReassignFreedAgents(Handle[] freedAgents, int generation)
		{
			RemoveInvalidTargets();
			if (_targets.Count == 0)
			{
				_hasStartedCommand = false;
				Follow?.StopFollowing(playSound: false);
			}
			else if (freedAgents != null && freedAgents.Length != 0)
			{
				StartAttackCommands(freedAgents, generation);
			}
		}

		private void RemoveInvalidTargets()
		{
			for (int num = _targets.Count - 1; num >= 0; num--)
			{
				if (World.gat == null || !World.gat.IsHandleValid(_targets[num].handle))
				{
					UnregisterTargetPosition(_targets[num].handle);
					_targets.RemoveAt(num);
				}
			}
		}

		private void RegisterTargetPosition(Handle targetHandle)
		{
			if (!targetHandle.isNull && !_positionRegisteredTargets.Contains(targetHandle) && World.fakeGATManager != null && World.fakeGATManager.RegisterHandle(targetHandle))
			{
				_positionRegisteredTargets.Add(targetHandle);
			}
		}

		private void UnregisterTargetPosition(Handle targetHandle)
		{
			if (_positionRegisteredTargets.Remove(targetHandle))
			{
				World.fakeGATManager?.UnregisterHandle(targetHandle);
			}
		}

		public void StopAll()
		{
			GATAttackBehavior obj = World.gatCommandManager?.GetCommand<GATAttackBehavior>();
			_rebalancing = true;
			obj?.StopAllAttacks();
			_sessions.Clear();
			_rebalancing = false;
		}

		public void CancelForExclusiveCommand()
		{
			StopAll();
			_hasStartedCommand = false;
			_targets.Clear();
		}

		public void BeginContinuousSelection(Handle firstTarget, Vector3 lastKnownTargetPosHint)
		{
			_continuousActive = true;
			_continuousAdds = FindTarget(firstTarget) < 0;
			_continuousProcessed.Clear();
			ApplyContinuousSelection(firstTarget, lastKnownTargetPosHint);
		}

		public void UpdateContinuousSelection()
		{
			if (_continuousActive)
			{
				HandService hand = PlayerController.hand;
				if (!(hand == null) && hand.TryGetNextDistantHoverHandle(_continuousProcessed, out var targetHandle, out var lastKnownTargetPosHint, IsAttackableCandidate))
				{
					ApplyContinuousSelection(targetHandle, lastKnownTargetPosHint);
				}
			}
		}

		private static bool IsAttackableCandidate(World.GATInstanceRaycastCandidate candidate)
		{
			return (int)candidate.Faction > 4;
		}

		private void ApplyContinuousSelection(Handle targetHandle, Vector3 lastKnownTargetPosHint)
		{
			if (targetHandle.isNull || !_continuousProcessed.Add(targetHandle))
			{
				return;
			}
			if (_continuousAdds)
			{
				if (FindTarget(targetHandle) < 0)
				{
					bool num = _targets.Count > 0;
					_targets.Add(new AttackTarget
					{
						handle = targetHandle,
						lastKnownTargetPosHint = lastKnownTargetPosHint
					});
					if (num || _hasStartedCommand)
					{
						CommandAudio.Play(_queueAddAudio);
					}
					Rebalance();
				}
			}
			else if (RemoveTarget(targetHandle))
			{
				CommandAudio.Play(_queueRemoveAudio);
				Rebalance();
			}
		}

		public void StopContinuousSelection()
		{
			_continuousActive = false;
			_continuousProcessed.Clear();
		}

		public void ClearForWorldLoad()
		{
			StopAll();
			for (int i = 0; i < _targets.Count; i++)
			{
				UnregisterTargetPosition(_targets[i].handle);
			}
			_hasStartedCommand = false;
			_targets.Clear();
			_sessions.Clear();
		}
	}
}
