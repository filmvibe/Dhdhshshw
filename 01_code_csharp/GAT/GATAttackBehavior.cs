using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class GATAttackBehavior : GATCommand
	{
		public sealed class AttackCommand
		{
			internal AttackSession session;

			internal bool combatStarted;

			internal bool cleaned;

			internal Handle[] freedAgentHandles = Array.Empty<Handle>();

			public Handle targetHandle
			{
				get
				{
					if (session == null)
					{
						return Handle.Null;
					}
					return session.TargetHandle;
				}
			}

			public Vector3? lastKnownTargetPosHint => session?.LastKnownTargetPosHint;

			internal Handle[] FreedAgentHandles => freedAgentHandles;

			public event Action onStopped;

			internal void InvokeStopped()
			{
				onStopped?.Invoke();
			}
		}

		private readonly GATSmartCombatBehavior _combatBehavior;

		private readonly List<AttackCommand> _activeCommands = new List<AttackCommand>();

		private readonly Dictionary<Handle, int> _targetAttackCounts = new Dictionary<Handle, int>();

		public GATAttackBehavior(GATSmartCombatBehavior combatBehavior)
		{
			_combatBehavior = combatBehavior;
		}

		public bool IsCommandActive(AttackCommand command)
		{
			if (command != null)
			{
				return _activeCommands.Contains(command);
			}
			return false;
		}

		public AttackCommand CommandAttack(Handle[] agents, Handle targetHandle, int templateIndex, Vector3? lastKnownTargetPosHint = null)
		{
			AttackCommand command = new AttackCommand();
			if (_combatBehavior == null || World.gat == null || !World.gat.IsHandleValid(targetHandle) || agents == null || agents.Length == 0)
			{
				return command;
			}
			_activeCommands.Add(command);
			AttackSession attackSession = _combatBehavior.Attack(agents, targetHandle, templateIndex, lastKnownTargetPosHint, (AttackSession createdSession, Handle[] readyAgents) =>
			{
				command.session = createdSession;
				OnReady(command, createdSession, readyAgents);
			}, (AttackSession stoppedSession) =>
			{
				command.session = stoppedSession;
				StopCommand(command, stopCombat: false);
			});
			if (attackSession == null)
			{
				StopCommand(command, stopCombat: false);
				return command;
			}
			command.session = attackSession;
			return command;
		}

		public void StopAllAttacks()
		{
			StopAllCommands();
		}

		public override void OnDisable()
		{
			StopAllCommands();
		}

		public override void OnDestroy()
		{
			StopAllCommands();
		}

		private void OnReady(AttackCommand command, AttackSession session, Handle[] readyAgents)
		{
			if (IsCommandActive(command) && command.session == session && readyAgents != null && readyAgents.Length != 0)
			{
				command.combatStarted = true;
				command.freedAgentHandles = readyAgents;
				World.gatUtilities?.SetInstancesScreenIconIndex(readyAgents, ScreenIcon.ATTACKING);
				AddTargetAttackIcon(command.targetHandle);
			}
		}

		private void StopCommand(AttackCommand command, bool stopCombat = true)
		{
			if (command == null || command.cleaned)
			{
				return;
			}
			command.cleaned = true;
			_activeCommands.Remove(command);
			if (command.combatStarted)
			{
				if (stopCombat && _combatBehavior != null && command.session != null)
				{
					_combatBehavior.StopAttackSession(command.session);
				}
				World.gatUtilities?.SetInstancesScreenIconIndex(command.freedAgentHandles, ScreenIcon.NONE);
				RemoveTargetAttackIcon(command.targetHandle);
			}
			command.InvokeStopped();
		}

		private void StopAllCommands()
		{
			AttackCommand[] array = _activeCommands.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				StopCommand(array[i]);
			}
			_activeCommands.Clear();
			_targetAttackCounts.Clear();
		}

		private void AddTargetAttackIcon(Handle targetHandle)
		{
			if (_targetAttackCounts.TryGetValue(targetHandle, out var value))
			{
				_targetAttackCounts[targetHandle] = value + 1;
				return;
			}
			_targetAttackCounts[targetHandle] = 1;
			World.gatUtilities?.SetInstancesScreenIconIndex(new Handle[1] { targetHandle }, ScreenIcon.ATTACKING);
		}

		private void RemoveTargetAttackIcon(Handle targetHandle)
		{
			if (_targetAttackCounts.TryGetValue(targetHandle, out var value))
			{
				if (value > 1)
				{
					_targetAttackCounts[targetHandle] = value - 1;
					return;
				}
				_targetAttackCounts.Remove(targetHandle);
				World.gatUtilities?.SetInstancesScreenIconIndex(new Handle[1] { targetHandle }, ScreenIcon.NONE);
			}
		}
	}
}
