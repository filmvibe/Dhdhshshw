using UnityEngine;

namespace GAT
{
	public sealed class GATMoveBehavior : GATGoToAndAct
	{
		public sealed class MoveCommand : Command
		{
		}

		public MoveCommand CommandMove(Handle[] agents, Vector3 targetPosition)
		{
			return (MoveCommand)BeginGoTo(agents, 1, targetPosition, Mathf.Max(2, NavManager.GetMinGoalRadius((agents == null) ? 1 : agents.Length)), ScreenIcon.NAVIGATING);
		}

		public void StopMove(MoveCommand command)
		{
			StopCommand(command);
		}

		protected override Command CreateCommand()
		{
			return new MoveCommand();
		}

		protected override void OnAllAgentsReachedDestination(Command cmd, FloodPathRequest request)
		{
			QueueComplete(cmd);
		}
	}
}
