using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class AttackSession
	{
		private readonly Handle _targetHandle;

		private readonly Vector3? _lastKnownTargetPosHint;

		private CommandAgentGroup _group;

		private bool _stopped;

		public Vector3? LastKnownTargetPosHint => _lastKnownTargetPosHint;

		public Handle TargetHandle
		{
			get
			{
				if (_group == null)
				{
					return _targetHandle;
				}
				return _group.TargetHandle;
			}
		}

		public int AgentCount
		{
			get
			{
				if (_group == null)
				{
					return 0;
				}
				return _group.AgentCount;
			}
		}

		public bool IsStopped => _stopped;

		internal CommandAgentGroup Group => _group;

		public event Action<AttackSession> onStopped;

		public AttackSession(Handle targetHandle, Vector3? lastKnownTargetPosHint)
		{
			_targetHandle = targetHandle;
			_lastKnownTargetPosHint = lastKnownTargetPosHint;
		}

		internal void CopyAgentSnapshotTo(List<Handle> destination)
		{
			if (destination == null)
			{
				throw new ArgumentNullException("destination");
			}
			_group?.CopyAgentSnapshotTo(destination);
			if (_group == null)
			{
				destination.Clear();
			}
		}

		internal void AttachGroup(CommandAgentGroup group)
		{
			if (_group != null)
			{
				throw new InvalidOperationException("AttackSession already has a command group.");
			}
			_group = group;
			if (_stopped)
			{
				_group.Dispose();
			}
		}

		internal void MarkStopped()
		{
			_stopped = true;
		}

		internal void NotifyStopped()
		{
			_stopped = true;
			onStopped?.Invoke(this);
		}
	}
}
