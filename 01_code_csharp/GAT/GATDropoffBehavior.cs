using System;
using UnityEngine;

namespace GAT
{
	public class GATDropoffBehavior : GATGoToAndAct
	{
		public class DropoffCommand : Command
		{
			public GATPickupBehavior.PickupCommand pickupCommand;

			public Vector3 dropoffPosition;

			internal bool keepPickupOnCleanup;

			internal Action onBeforeComplete;
		}

		private readonly GATPickupBehavior _pickupBehavior;

		public GATDropoffBehavior(GATPickupBehavior pickupBehavior)
		{
			_pickupBehavior = pickupBehavior;
		}

		protected override Command CreateCommand()
		{
			return new DropoffCommand();
		}

		public DropoffCommand CommandDropoff(GATPickupBehavior.PickupCommand pickupCommand, Vector3 dropoffPosition, int? goalRadius = null, FloodPathRequest previousRequest = null)
		{
			if (_pickupBehavior == null || pickupCommand == null)
			{
				return (DropoffCommand)CreateFailedCommand(FailReason.NullTarget);
			}
			if (pickupCommand.agentHandles == null || pickupCommand.agentHandles.Length == 0)
			{
				return (DropoffCommand)CreateFailedCommand(FailReason.NullAgents);
			}
			if (!_pickupBehavior.IsCommandActive(pickupCommand))
			{
				return (DropoffCommand)CreateFailedCommand(FailReason.Interrupted);
			}
			DropoffCommand dropoffCommand = (DropoffCommand)BeginGoTo(pickupCommand.agentHandles, pickupCommand.agentHandles.Length, dropoffPosition, Mathf.Max(2, goalRadius ?? NavManager.GetMinGoalRadius(pickupCommand.agentHandles.Length)), null, previousRequest ?? pickupCommand.floodPathRequest);
			if (!IsCommandActive(dropoffCommand))
			{
				return dropoffCommand;
			}
			dropoffCommand.pickupCommand = pickupCommand;
			dropoffCommand.dropoffPosition = dropoffPosition;
			return dropoffCommand;
		}

		public void StopDropoff(DropoffCommand command)
		{
			StopCommand(command);
		}

		public void StopDropoffAndKeepPickup(DropoffCommand command)
		{
			if (IsCommandActive(command))
			{
				command.keepPickupOnCleanup = true;
				StopCommand(command);
			}
		}

		protected override void TickCommand(Command cmd)
		{
			DropoffCommand dropoffCommand = (DropoffCommand)cmd;
			if (dropoffCommand.pickupCommand == null || !_pickupBehavior.IsCommandActive(dropoffCommand.pickupCommand))
			{
				QueueFail(cmd, FailReason.Interrupted);
				return;
			}
			UpdatePathEnd(cmd, dropoffCommand.dropoffPosition);
			base.TickCommand(cmd);
		}

		protected override void OnAllAgentsReachedDestination(Command cmd, FloodPathRequest request)
		{
			((DropoffCommand)cmd).onBeforeComplete?.Invoke();
			QueueComplete(cmd);
		}

		protected override void OnCommandCleanup(Command cmd)
		{
			base.OnCommandCleanup(cmd);
			DropoffCommand dropoffCommand = (DropoffCommand)cmd;
			if (!dropoffCommand.keepPickupOnCleanup && dropoffCommand.pickupCommand != null && _pickupBehavior.IsCommandActive(dropoffCommand.pickupCommand))
			{
				_pickupBehavior.StopPickup(dropoffCommand.pickupCommand);
			}
		}
	}
}
