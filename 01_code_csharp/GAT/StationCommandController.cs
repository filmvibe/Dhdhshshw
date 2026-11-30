using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class StationCommandController
	{
		private sealed class StationSession
		{
			public bool stopping;

			public bool ready;

			public GATStation station;

			public Action stationDisposedHandler;

			public CommandAgentGroup group;

			public GATStationBehavior.StationCommand command;
		}

		private readonly CommandOwnershipService _ownershipService;

		private readonly GATSmartCombatBehavior _combatBehavior;

		private readonly AudioGroup _commandStationAudio;

		private readonly AudioGroup _commandStopAudio;

		private readonly float _maxDistanceFromSourceCommand;

		private readonly List<StationSession> _sessions = new List<StationSession>();

		private readonly List<GATStation> _nearbyStations = new List<GATStation>();

		private bool _hasStartedCommand;

		public FollowController Follow { get; set; }

		public int SessionCount => _sessions.Count;

		public StationCommandController(GATSmartCombatBehavior combatBehavior, CommandOwnershipService ownershipService, AudioGroup commandStationAudio, AudioGroup commandStopAudio, float maxDistanceFromSourceCommand)
		{
			_combatBehavior = combatBehavior;
			_ownershipService = ownershipService;
			_commandStationAudio = commandStationAudio;
			_commandStopAudio = commandStopAudio;
			_maxDistanceFromSourceCommand = maxDistanceFromSourceCommand;
		}

		public bool CanStartStationCommand(GATStation sourceStation, int availableAgentCount)
		{
			if (sourceStation != null && !sourceStation.IsDisposed && availableAgentCount > 0 && World.gatCommandManager?.GetCommand<GATStationBehavior>() != null && sourceStation.AvailableSlotCount > 0)
			{
				CommandOwnershipService ownershipService = _ownershipService;
				Predicate<Handle> additionalFilter = IsAvailableForStation;
				return ownershipService.FindAvailableWorkers(1, null, -1f, additionalFilter).Length != 0;
			}
			return false;
		}

		public bool StartNearbyStationCommands(GATStation sourceStation, Vector3 sourcePosition)
		{
			if (sourceStation == null || World.gatCommandManager?.GetCommand<GATStationBehavior>() == null)
			{
				return false;
			}
			_nearbyStations.Clear();
			GATStation.GetStationsInSphere(sourcePosition, _maxDistanceFromSourceCommand, _nearbyStations);
			if (!_nearbyStations.Contains(sourceStation))
			{
				_nearbyStations.Add(sourceStation);
			}
			int num = 0;
			for (int i = 0; i < _nearbyStations.Count; i++)
			{
				GATStation gATStation = _nearbyStations[i];
				int num2 = gATStation?.AvailableSlotCount ?? 0;
				if (num2 > 0 && !HasSession(gATStation))
				{
					num += num2;
				}
			}
			if (num == 0)
			{
				return false;
			}
			Follow?.StopFollowing(playSound: false);
			CommandOwnershipService ownershipService = _ownershipService;
			int agentCount = num;
			Predicate<Handle> additionalFilter = IsAvailableForStation;
			Handle[] array = ownershipService.FindAvailableWorkers(agentCount, null, -1f, additionalFilter);
			if (World.isShuttingDown)
			{
				return false;
			}
			int num3 = 0;
			for (int j = 0; j < _nearbyStations.Count; j++)
			{
				if (num3 >= array.Length)
				{
					break;
				}
				GATStation gATStation2 = _nearbyStations[j];
				int num4 = gATStation2?.AvailableSlotCount ?? 0;
				if (num4 > 0 && !HasSession(gATStation2))
				{
					StationSession session = new StationSession
					{
						station = gATStation2
					};
					session.stationDisposedHandler = () =>
					{
						OnStationDisposed(session);
					};
					_sessions.Add(session);
					gATStation2.onDisposed += session.stationDisposedHandler;
					Handle[] array2 = new Handle[Mathf.Min(num4, array.Length - num3)];
					Array.Copy(array, num3, array2, 0, array2.Length);
					num3 += array2.Length;
					StartStationCommand(session, array2);
				}
			}
			return num3 > 0;
		}

		private void StartStationCommand(StationSession session, Handle[] agents)
		{
			GATStation gATStation = session?.station;
			if (gATStation == null || gATStation.IsDisposed || agents == null || agents.Length == 0)
			{
				StopStationSession(session, stopCommand: false);
				return;
			}
			CommandAgentGroup commandAgentGroup = CommandAgentGroup.CreateWithGhostTarget(CommandOwnershipKind.Station, agents, CommandGeometry.CreateTargetMatrix(gATStation.Position), (CommandAgentGroup readyGroup) =>
			{
				if (!session.stopping)
				{
					session.group = readyGroup;
					session.ready = true;
					TryStartPendingCommands();
				}
			}, () =>
			{
				StopStationSession(session, stopCommand: true);
			}, countsTowardWorkerAvailability: true);
			session.group = commandAgentGroup;
			if (session.stopping)
			{
				commandAgentGroup.Dispose();
			}
		}

		public void Tick()
		{
			TryStartPendingCommands();
		}

		private void TryStartPendingCommands()
		{
			GATStationBehavior gATStationBehavior = World.gatCommandManager?.GetCommand<GATStationBehavior>();
			if (gATStationBehavior == null || World.navManager == null)
			{
				return;
			}
			for (int i = 0; i < _sessions.Count; i++)
			{
				if (!World.navManager.HasAvailableFlowFieldSlot)
				{
					break;
				}
				StationSession session = _sessions[i];
				if (session.stopping || !session.ready || session.command != null)
				{
					continue;
				}
				GATStation station = session.station;
				if (station == null || station.IsDisposed || session.group == null || session.group.AgentCount == 0)
				{
					StopStationSession(session, stopCommand: false);
					i--;
					continue;
				}
				Handle[] agentSnapshot = session.group.GetAgentSnapshot();
				session.command = gATStationBehavior.CommandGoToStation(agentSnapshot, station);
				if (!gATStationBehavior.IsCommandActive(session.command) || session.command.floodPathRequest == null)
				{
					gATStationBehavior.StopGoToStation(session.command);
					session.command = null;
					continue;
				}
				if (!_hasStartedCommand)
				{
					_hasStartedCommand = true;
					CommandAudio.Play(_commandStationAudio);
				}
				World.gatUtilities?.SetInstancesScreenIconIndex(agentSnapshot, ScreenIcon.DELIVERING);
				GATStationBehavior.StationCommand startedCommand = session.command;
				startedCommand.onFail += (GATGoToAndAct.FailReason reason) =>
				{
					if (session.command == startedCommand)
					{
						session.command = null;
					}
					StopStationSession(session, stopCommand: false);
				};
				startedCommand.onComplete += () =>
				{
					if (session.command == startedCommand)
					{
						session.command = null;
					}
					StopStationSession(session, stopCommand: false);
				};
			}
		}

		private bool HasSession(GATStation station)
		{
			for (int i = 0; i < _sessions.Count; i++)
			{
				StationSession stationSession = _sessions[i];
				if (!stationSession.stopping && stationSession.station == station)
				{
					return true;
				}
			}
			return false;
		}

		private static bool IsAvailableForStation(Handle handle)
		{
			GATStationManager gatStationManager = World.gatStationManager;
			if ((object)gatStationManager == null)
			{
				return true;
			}
			return !gatStationManager.IsHandleAssignedToStation(handle);
		}

		private void OnStationDisposed(StationSession session)
		{
			if (session != null && !session.stopping)
			{
				StopStationSession(session, stopCommand: true);
			}
		}

		private void StopStationSession(StationSession session, bool stopCommand)
		{
			if (session != null && !session.stopping)
			{
				session.stopping = true;
				_sessions.Remove(session);
				if (_sessions.Count == 0)
				{
					_hasStartedCommand = false;
				}
				if (session.station != null && session.stationDisposedHandler != null)
				{
					session.station.onDisposed -= session.stationDisposedHandler;
					session.stationDisposedHandler = null;
				}
				if (_combatBehavior != null && session.group != null)
				{
					_combatBehavior.StopAttacking(session.group.Ownership);
				}
				GATStationBehavior gATStationBehavior = World.gatCommandManager?.GetCommand<GATStationBehavior>();
				if (stopCommand && session.command != null && gATStationBehavior != null && gATStationBehavior.IsCommandActive(session.command))
				{
					gATStationBehavior.StopGoToStation(session.command);
				}
				session.group?.Dispose();
				Follow?.ResumeFollowingIfIdle();
			}
		}

		public void StopAll()
		{
			StationSession[] array = _sessions.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				StopStationSession(array[i], stopCommand: true);
			}
			_sessions.Clear();
			_hasStartedCommand = false;
		}

		public void ClearForWorldLoad()
		{
			StopAll();
		}
	}
}
