using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public abstract class GATGoToAndAct : GATCommand
	{
		public enum FailReason
		{
			NotEnoughAgents = 0,
			PathfindingFailed = 1,
			NullTarget = 2,
			NullAgents = 3,
			Interrupted = 4,
			CreationFail = 5,
			PathfindingStateFailed = 6,
			RestartRequired = 7
		}

		public class Command
		{
			public Handle[] agentHandles;

			public int minAgents;

			internal FloodPathRequest floodPathRequest;

			internal bool allAgentsReachedNotified;

			internal Action<Handle> onAgentReachedEndHandler;

			internal bool rigidPushDisabled;

			internal bool terminalQueued;

			public event Action<FailReason> onFail;

			public event Action onComplete;

			internal void InvokeFail(FailReason r)
			{
				onFail?.Invoke(r);
			}

			internal void InvokeComplete()
			{
				onComplete?.Invoke();
			}
		}

		private readonly List<Command> _activeCommands = new List<Command>();

		private readonly List<(Command cmd, FailReason reason)> _pendingFails = new List<(Command, FailReason)>();

		private readonly List<Command> _pendingCompletions = new List<Command>();

		private readonly ConcurrentQueue<(Command cmd, Handle agentHandle)> _pendingArrivals = new ConcurrentQueue<(Command, Handle)>();

		protected Command BeginGoTo(Handle[] agents, int minAgents, Vector3 targetPos, int goalRadius, ScreenIcon? screenIcon = ScreenIcon.NAVIGATING, FloodPathRequest previousRequest = null)
		{
			Command cmd = CreateCommand();
			cmd.agentHandles = agents;
			cmd.minAgents = minAgents;
			if (agents == null || agents.Length < minAgents)
			{
				QueueFail(cmd, FailReason.NotEnoughAgents);
				return cmd;
			}
			_activeCommands.Add(cmd);
			Vector3Int end = Vector3Int.FloorToInt(targetPos);
			cmd.floodPathRequest = World.navManager?.CreateFloodPathRequest(end, goalRadius, 3, (FlowField flowField) =>
			{
				if (_activeCommands.Contains(cmd) && flowField == null)
				{
					QueueFail(cmd, FailReason.PathfindingFailed);
				}
			});
			if (cmd.floodPathRequest == null)
			{
				QueueFail(cmd, FailReason.CreationFail);
				return cmd;
			}
			TryBindFloodPathRequest(cmd);
			Action onComplete = () =>
			{
				if (_activeCommands.Contains(cmd) && screenIcon.HasValue)
				{
					World.gatUtilities?.SetInstancesScreenIconIndex(agents, screenIcon.Value);
				}
			};
			cmd.floodPathRequest.AssignAgents(agents, previousRequest, onComplete);
			return cmd;
		}

		public bool IsCommandActive(Command cmd)
		{
			if (cmd != null)
			{
				return _activeCommands.Contains(cmd);
			}
			return false;
		}

		private void TryBindFloodPathRequest(Command cmd)
		{
			if (cmd == null)
			{
				return;
			}
			FloodPathRequest floodPathRequest = cmd.floodPathRequest;
			if (floodPathRequest == null)
			{
				return;
			}
			if (cmd.onAgentReachedEndHandler == null)
			{
				cmd.onAgentReachedEndHandler = (Handle handle) =>
				{
					if (_activeCommands.Contains(cmd))
					{
						_pendingArrivals.Enqueue((cmd, handle));
					}
				};
				floodPathRequest.OnAgentReachedEnd += cmd.onAgentReachedEndHandler;
			}
			if (cmd.rigidPushDisabled || cmd.agentHandles == null)
			{
				return;
			}
			for (int num = 0; num < cmd.agentHandles.Length; num++)
			{
				if (World.gat != null && World.gat.IsHandleValid(cmd.agentHandles[num]))
				{
					World.gat.SetInstanceFlag(cmd.agentHandles[num], GAT.InstanceFlags.RigidPush, enable: false);
				}
			}
			cmd.rigidPushDisabled = true;
		}

		protected Command CreateFailedCommand(FailReason reason)
		{
			Command command = CreateCommand();
			QueueFail(command, reason);
			return command;
		}

		protected virtual Command CreateCommand()
		{
			return new Command();
		}

		protected void QueueFail(Command cmd, FailReason reason)
		{
			if (cmd != null && !cmd.terminalQueued)
			{
				cmd.terminalQueued = true;
				_pendingFails.Add((cmd, reason));
			}
		}

		protected void QueueComplete(Command cmd)
		{
			if (cmd != null && !cmd.terminalQueued)
			{
				cmd.terminalQueued = true;
				_pendingCompletions.Add(cmd);
			}
		}

		protected void UpdatePathEnd(Command cmd, Vector3 worldPos)
		{
			if (cmd.floodPathRequest != null)
			{
				Vector3Int vector3Int = Vector3Int.FloorToInt(worldPos);
				if (!(vector3Int == cmd.floodPathRequest.end) || cmd.floodPathRequest.HasPendingEnd)
				{
					cmd.floodPathRequest.SetEnd(vector3Int);
				}
			}
		}

		protected virtual void OnAllAgentsReachedDestination(Command cmd, FloodPathRequest request)
		{
		}

		protected virtual void OnAgentReachedDestination(Command cmd, Handle agentHandle)
		{
		}

		protected virtual void TickCommand(Command cmd)
		{
			if (cmd.floodPathRequest == null)
			{
				TryBindFloodPathRequest(cmd);
			}
			if (cmd.floodPathRequest == null)
			{
				return;
			}
			if (cmd.floodPathRequest.state == FloodPathRequest.State.FAILURE)
			{
				QueueFail(cmd, FailReason.PathfindingStateFailed);
			}
			else if (cmd.floodPathRequest.allAgentsFinished)
			{
				if (!cmd.allAgentsReachedNotified)
				{
					cmd.allAgentsReachedNotified = true;
					OnAllAgentsReachedDestination(cmd, cmd.floodPathRequest);
				}
			}
			else
			{
				cmd.allAgentsReachedNotified = false;
			}
		}

		protected virtual void OnCommandCleanup(Command cmd)
		{
			if (World.isShuttingDown)
			{
				cmd.floodPathRequest = null;
				cmd.allAgentsReachedNotified = false;
				cmd.rigidPushDisabled = false;
				cmd.onAgentReachedEndHandler = null;
				return;
			}
			if (cmd.agentHandles != null)
			{
				World.gatUtilities?.SetInstancesScreenIconIndex(cmd.agentHandles, ScreenIcon.NONE);
				for (int i = 0; i < cmd.agentHandles.Length; i++)
				{
					if (World.gat != null && World.gat.IsHandleValid(cmd.agentHandles[i]))
					{
						World.gat.SetInstanceFlag(cmd.agentHandles[i], GAT.InstanceFlags.RigidPush, enable: true);
					}
				}
			}
			if (cmd.onAgentReachedEndHandler != null && cmd.floodPathRequest != null)
			{
				cmd.floodPathRequest.OnAgentReachedEnd -= cmd.onAgentReachedEndHandler;
				cmd.onAgentReachedEndHandler = null;
			}
			cmd.floodPathRequest?.Dispose();
			cmd.floodPathRequest = null;
			cmd.allAgentsReachedNotified = false;
			cmd.rigidPushDisabled = false;
		}

		public void StopCommand(Command command)
		{
			if (command != null)
			{
				int num = _activeCommands.IndexOf(command);
				if (num >= 0)
				{
					RemovePendingTerminal(command);
					OnCommandCleanup(command);
					_activeCommands.RemoveAt(num);
				}
			}
		}

		private void RemovePendingTerminal(Command cmd)
		{
			for (int num = _pendingCompletions.Count - 1; num >= 0; num--)
			{
				if (_pendingCompletions[num] == cmd)
				{
					_pendingCompletions.RemoveAt(num);
				}
			}
			for (int num2 = _pendingFails.Count - 1; num2 >= 0; num2--)
			{
				if (_pendingFails[num2].cmd == cmd)
				{
					_pendingFails.RemoveAt(num2);
				}
			}
		}

		public override void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
		}

		public override void OnDisable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
		}

		public override void Tick()
		{
			(Command, Handle) result;
			while (_pendingArrivals.TryDequeue(out result))
			{
				if (_activeCommands.Contains(result.Item1) && CommandContainsAgent(result.Item1, result.Item2) && World.gat != null && World.gat.IsHandleValid(result.Item2))
				{
					OnAgentReachedDestination(result.Item1, result.Item2);
				}
			}
			if (_pendingCompletions.Count > 0)
			{
				Command[] array = _pendingCompletions.ToArray();
				_pendingCompletions.Clear();
				foreach (Command command in array)
				{
					OnCommandCleanup(command);
					_activeCommands.Remove(command);
					command.InvokeComplete();
				}
			}
			if (_pendingFails.Count > 0)
			{
				(Command, FailReason)[] array2 = _pendingFails.ToArray();
				_pendingFails.Clear();
				for (int j = 0; j < array2.Length; j++)
				{
					var (command2, r) = array2[j];
					OnCommandCleanup(command2);
					_activeCommands.Remove(command2);
					command2.InvokeFail(r);
				}
			}
			for (int k = 0; k < _activeCommands.Count; k++)
			{
				TickCommand(_activeCommands[k]);
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			for (int num = _activeCommands.Count - 1; num >= 0; num--)
			{
				Command command = _activeCommands[num];
				if (command.agentHandles != null && CommandContainsAgent(command, handle))
				{
					List<Handle> list = new List<Handle>(command.agentHandles.Length - 1);
					for (int i = 0; i < command.agentHandles.Length; i++)
					{
						Handle handle2 = command.agentHandles[i];
						if (!(handle2 == handle) && (!(World.gat != null) || World.gat.IsHandleValid(handle2)))
						{
							list.Add(handle2);
						}
					}
					command.agentHandles = list.ToArray();
					if (command.agentHandles.Length < command.minAgents)
					{
						QueueFail(command, FailReason.NotEnoughAgents);
					}
				}
			}
		}

		private static bool CommandContainsAgent(Command cmd, Handle handle)
		{
			if (cmd?.agentHandles == null)
			{
				return false;
			}
			for (int i = 0; i < cmd.agentHandles.Length; i++)
			{
				if (cmd.agentHandles[i] == handle)
				{
					return true;
				}
			}
			return false;
		}

		public override void OnDestroy()
		{
			for (int i = 0; i < _activeCommands.Count; i++)
			{
				OnCommandCleanup(_activeCommands[i]);
			}
			_activeCommands.Clear();
			_pendingFails.Clear();
			_pendingCompletions.Clear();
			(Command, Handle) result;
			while (_pendingArrivals.TryDequeue(out result))
			{
			}
		}
	}
}
