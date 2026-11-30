namespace GAT
{
	public class GATStationBehavior : GATGoToAndAct
	{
		public class StationCommand : Command
		{
			public GATStation station;

			internal int nextSlotIdx;
		}

		protected override Command CreateCommand()
		{
			return new StationCommand();
		}

		public StationCommand CommandGoToStation(Handle[] agents, GATStation station)
		{
			if (station == null || station.IsDisposed)
			{
				return (StationCommand)CreateFailedCommand(FailReason.NullTarget);
			}
			StationCommand obj = (StationCommand)BeginGoTo(agents, 1, station.Position, 1, ScreenIcon.DELIVERING);
			obj.station = station;
			return obj;
		}

		public void StopGoToStation(StationCommand command)
		{
			StopCommand(command);
		}

		protected override void TickCommand(Command cmd)
		{
			StationCommand stationCommand = (StationCommand)cmd;
			if (stationCommand.station == null || stationCommand.station.IsDisposed)
			{
				QueueFail(cmd, FailReason.NullTarget);
				return;
			}
			UpdatePathEnd(cmd, stationCommand.station.Position);
			base.TickCommand(cmd);
		}

		protected override void OnAgentReachedDestination(Command cmd, Handle agentHandle)
		{
			StationCommand stationCommand = (StationCommand)cmd;
			if (stationCommand.station == null || stationCommand.station.IsDisposed)
			{
				QueueFail(cmd, FailReason.NullTarget);
				return;
			}
			if (stationCommand.station.TryGetSlotIndex(agentHandle, out var _))
			{
				CompleteAgentArrival(stationCommand, agentHandle);
				return;
			}
			while (stationCommand.nextSlotIdx < stationCommand.station.SlotCount)
			{
				if (stationCommand.station.AddInstance(agentHandle, stationCommand.nextSlotIdx++))
				{
					CompleteAgentArrival(stationCommand, agentHandle);
					break;
				}
			}
		}

		protected override void OnAllAgentsReachedDestination(Command cmd, FloodPathRequest request)
		{
			StationCommand stationCommand = (StationCommand)cmd;
			if (stationCommand.agentHandles != null)
			{
				for (int i = 0; i < stationCommand.agentHandles.Length; i++)
				{
					Handle handle = stationCommand.agentHandles[i];
					if (World.gat != null && World.gat.IsHandleValid(handle))
					{
						OnAgentReachedDestination(cmd, handle);
					}
				}
			}
			QueueComplete(cmd);
		}

		private void CompleteAgentArrival(StationCommand command, Handle agentHandle)
		{
			Handle[] handles = new Handle[1] { agentHandle };
			command.floodPathRequest?.RemoveFromFlowField(handles);
			World.gatUtilities?.SetInstancesScreenIconIndex(handles, ScreenIcon.NONE);
			if (AreAllAgentsAssigned(command))
			{
				QueueComplete(command);
			}
		}

		private static bool AreAllAgentsAssigned(StationCommand command)
		{
			if (command.station == null || command.agentHandles == null)
			{
				return true;
			}
			for (int i = 0; i < command.agentHandles.Length; i++)
			{
				if (!command.station.TryGetSlotIndex(command.agentHandles[i], out var _))
				{
					return false;
				}
			}
			return true;
		}
	}
}
