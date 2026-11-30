using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GAT
{
	public sealed class FollowController
	{
		private sealed class FollowSession
		{
			public int agentCount;

			public CommandAgentGroup group;

			public CommandAgentGroup transferSource;
		}

		private readonly AttackCommandController _attack;

		private readonly StationCommandController _station;

		private readonly PickupWorkerScheduler _pickup;

		private readonly ConstructionScheduler _construction;

		private readonly CommandOwnershipService _ownershipService;

		private readonly Autonomy _autonomyManager;

		private readonly float _followPathRefreshTime;

		private readonly float _followCursorMaxDistance;

		private readonly float _followLongPressDuration;

		private readonly AudioGroup _followStartAudioGroup;

		private readonly AudioGroup _followEndAudioGroup;

		private readonly Camera _camera;

		private readonly List<FollowSession> _followSessions = new List<FollowSession>();

		private FloodPathRequest _followFlowFieldRequest;

		private bool _isFollowing;

		private float _nextFollowPathRefreshTime;

		private int _followAgentCount;

		private bool _followPressed;

		private bool _followLongPressTriggered;

		private float _followPressedTime;

		private bool _followCursorTargetActive;

		private bool _hasFollowCursorTarget;

		private Vector3Int _followCursorTargetCell;

		private Vector3 _followCursorTargetPosition;

		private Handle _wolfMamaHandle = Handle.Null;

		public bool IsFollowing => _isFollowing;

		public FloodPathRequest FollowFlowFieldRequest => _followFlowFieldRequest;

		public bool ShowFollowCursorHud
		{
			get
			{
				if (_followCursorTargetActive)
				{
					return _hasFollowCursorTarget;
				}
				return false;
			}
		}

		public Vector3 FollowCursorTargetPosition => _followCursorTargetPosition;

		public event Action onFollowingStarted;

		public event Action onFollowingAvailableAgentsStarted;

		public event Action onQuickFollowingStarted;

		public event Action onFollowingStopped;

		public event Action onGoToCommand;

		public event Action onDropoffCommand;

		public FollowController(AttackCommandController attack, StationCommandController station, PickupWorkerScheduler pickup, ConstructionScheduler construction, CommandOwnershipService ownershipService, Autonomy autonomyManager, float followPathRefreshTime, float followCursorMaxDistance, float followLongPressDuration, AudioGroup followStartAudioGroup, AudioGroup followEndAudioGroup, Camera camera)
		{
			_attack = attack;
			_station = station;
			_pickup = pickup;
			_construction = construction;
			_ownershipService = ownershipService;
			_autonomyManager = autonomyManager;
			_followPathRefreshTime = followPathRefreshTime;
			_followCursorMaxDistance = followCursorMaxDistance;
			_followLongPressDuration = followLongPressDuration;
			_followStartAudioGroup = followStartAudioGroup;
			_followEndAudioGroup = followEndAudioGroup;
			_camera = camera;
		}

		public void OnFollowInputStarted()
		{
			_followPressed = true;
			_followLongPressTriggered = false;
			_followPressedTime = Time.unscaledTime;
			_followCursorTargetActive = false;
			_hasFollowCursorTarget = false;
		}

		public void OnFollowInputCanceled()
		{
			if (!_followLongPressTriggered)
			{
				bool isFollowing = _isFollowing;
				ToggleFollowing();
				if (!isFollowing && _isFollowing)
				{
					onQuickFollowingStarted?.Invoke();
				}
			}
			else if (_followCursorTargetActive && _hasFollowCursorTarget)
			{
				if (_pickup.SelectedCount > 0)
				{
					if (_pickup.TryStartDropoffCommand(_followCursorTargetCell, _followCursorTargetPosition))
					{
						_pickup.ClearSelectedRigids();
						onDropoffCommand?.Invoke();
					}
				}
				else
				{
					onGoToCommand?.Invoke();
				}
			}
			_followPressed = false;
			_followLongPressTriggered = false;
		}

		public void UpdateFollow()
		{
			UpdateFollowLongPress();
			if (_isFollowing)
			{
				RefreshFollowPathIfNeeded();
			}
		}

		private void UpdateFollowLongPress()
		{
			if (!_followPressed)
			{
				return;
			}
			if (!_followLongPressTriggered)
			{
				if (Time.unscaledTime - _followPressedTime < Mathf.Max(0f, _followLongPressDuration))
				{
					return;
				}
				_followLongPressTriggered = true;
				if (!_isFollowing && _pickup.SelectedCount == 0)
				{
					StartFollowing();
				}
				_followCursorTargetActive = _isFollowing || _pickup.SelectedCount > 0;
			}
			if (_followCursorTargetActive)
			{
				UpdateFollowCursorTarget();
			}
		}

		public void ToggleFollowing()
		{
			if (_isFollowing)
			{
				StopFollowing(playSound: true);
			}
			else
			{
				StartFollowing();
			}
		}

		public void StartFollowing()
		{
			if (BeginFollowing())
			{
				StartFollowingAvailableAgents();
				CommandAudio.Play(_followStartAudioGroup);
			}
		}

		public void StartFollowing(Handle[] agents, bool playSound)
		{
			if (_isFollowing)
			{
				if (agents != null && agents.Length != 0)
				{
					StartFollowingAgents(agents);
				}
			}
			else if (BeginFollowing())
			{
				if (agents == null)
				{
					StartFollowingAvailableAgents();
				}
				else if (agents.Length != 0)
				{
					StartFollowingAgents(agents);
				}
				if (playSound)
				{
					CommandAudio.Play(_followStartAudioGroup);
				}
			}
		}

		public Handle[] StartFollowingNearby(Vector3 worldPosition, float maxDistance)
		{
			if (maxDistance < 0f || float.IsNaN(maxDistance))
			{
				return Array.Empty<Handle>();
			}
			if (!_isFollowing && !BeginFollowing())
			{
				return Array.Empty<Handle>();
			}
			Handle[] array = _ownershipService.FindAvailableWorkers(World.gat.instanceCount, worldPosition, maxDistance);
			if (array.Length != 0)
			{
				StartFollowingAgents(array);
			}
			List<Handle> list = new List<Handle>(array);
			_pickup.DropCarryingWorkersWithinDistance(worldPosition, maxDistance, list);
			return list.ToArray();
		}

		private bool BeginFollowing()
		{
			if (World.playerController == null || !World.playerController.IsPossessing || World.navManager == null || World.gatUtilities == null || World.gatSightBehavior == null)
			{
				return false;
			}
			_attack.CancelForExclusiveCommand();
			_autonomyManager?.SetEnableAutonomousSightBehaviors(enable: false);
			_construction.CancelForFollow();
			_pickup.PrepareCarryingWorkersForFollow();
			_station.StopAll();
			GATStation.RemoveInstancesFromAllStations();
			SuspendFollowing();
			_pickup.ClearSelectedRigids();
			_isFollowing = true;
			_followCursorTargetActive = false;
			_hasFollowCursorTarget = false;
			if (_followFlowFieldRequest == null || _followFlowFieldRequest.isDisposed)
			{
				_followFlowFieldRequest = World.navManager.CreateFloodPathRequest(Vector3Int.zero, 4, 2);
			}
			if (_followFlowFieldRequest == null)
			{
				_isFollowing = false;
				_autonomyManager?.SetEnableAutonomousSightBehaviors(enable: true);
				return false;
			}
			onFollowingStarted?.Invoke();
			_pickup.StartFollowSessionsForCarryingWorkers();
			return true;
		}

		private void AddAgentsToFollowFlowField(Handle[] agents, FloodPathRequest previousRequest = null)
		{
			FloodPathRequest request = _followFlowFieldRequest;
			if (request == null || request.isDisposed)
			{
				return;
			}
			Action onComplete = () =>
			{
				if (_isFollowing && !World.isShuttingDown && request == _followFlowFieldRequest)
				{
					RequestFollowFlowField(_followAgentCount);
				}
			};
			request.AssignAgents(agents, previousRequest, onComplete);
		}

		public void SuspendFollowing()
		{
			if (_isFollowing)
			{
				StopAvailableFollowSessions();
				_followAgentCount = 0;
				for (int i = 0; i < _followSessions.Count; i++)
				{
					_followAgentCount += _followSessions[i].agentCount;
				}
			}
		}

		public void ResumeFollowingIfIdle()
		{
			if (_isFollowing && _followSessions.Count == 0 && !_pickup.HasActivePickup() && _station.SessionCount == 0)
			{
				StartFollowingAvailableAgents();
			}
		}

		public void StopFollowing(bool playSound)
		{
			bool isFollowing = _isFollowing;
			_isFollowing = false;
			_followPressed = false;
			_followCursorTargetActive = false;
			_hasFollowCursorTarget = false;
			FollowSession[] array = _followSessions.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				CommandAgentGroup commandAgentGroup = array[i].group;
				if (commandAgentGroup != null)
				{
					bool num = _pickup.IsFollowingPickupGroup(array[i].transferSource);
					ScreenIcon screenIcon = (num ? ScreenIcon.CARRYING : ScreenIcon.NONE);
					commandAgentGroup.SetScreenIcon(screenIcon);
					if (num && array[i].transferSource != null && commandAgentGroup.AgentCount > 0)
					{
						commandAgentGroup.TransferAllAgentsTo(array[i].transferSource);
					}
				}
			}
			StopFollowSessions();
			StopFollowingWolfMama();
			_followAgentCount = 0;
			_followFlowFieldRequest?.Dispose();
			_followFlowFieldRequest = null;
			_pickup.ResetFollowingPickupFlags();
			_autonomyManager?.SetEnableAutonomousSightBehaviors(enable: true);
			if (isFollowing & playSound)
			{
				CommandAudio.Play(_followEndAudioGroup);
			}
			if (isFollowing)
			{
				onFollowingStopped?.Invoke();
			}
		}

		public void OnGATInstanceGrabbed(Handle handle)
		{
			StopFollowingAgent(handle);
		}

		public void OnGATInstanceReleased(Handle handle)
		{
			if (handle.isNull || !_isFollowing || World.isShuttingDown || World.gat == null || _attack.IsBusy || !World.gat.IsHandleValid(handle))
			{
				return;
			}
			WolfMama activeInstance = WolfMama.ActiveInstance;
			if (activeInstance != null && activeInstance.AllowFollow && activeInstance.TryGetHandle(out var handle2) && handle == handle2)
			{
				StartFollowingWolfMama(handle);
			}
			else
			{
				if (_autonomyManager == null || !_autonomyManager.IsInTemplate(handle))
				{
					return;
				}
				for (int i = 0; i < _followSessions.Count; i++)
				{
					if (_followSessions[i].group == null)
					{
						return;
					}
				}
				for (int j = 0; j < _followSessions.Count; j++)
				{
					FollowSession followSession = _followSessions[j];
					if (!_pickup.IsFollowingPickupGroup(followSession.transferSource))
					{
						Handle[] array = followSession.group.AddAgents(new Handle[1] { handle });
						if (array.Length != 0)
						{
							followSession.agentCount += array.Length;
							_followAgentCount += array.Length;
							AddAgentsToFollowFlowField(array);
							RequestFollowFlowField(_followAgentCount);
							return;
						}
					}
				}
				StartFollowingAgents(new Handle[1] { handle });
			}
		}

		public void StartFollowingAgents(Handle[] agents, FloodPathRequest previousRequest = null, CommandAgentGroup transferSource = null)
		{
			if (_isFollowing && !(World.playerController == null) && (transferSource != null || (agents != null && agents.Length != 0)))
			{
				FollowSession followSession = new FollowSession
				{
					transferSource = transferSource
				};
				_followSessions.Add(followSession);
				CreateFollowBehavior(followSession, agents, previousRequest);
			}
		}

		public void StartFollowingWolfMama(Handle handle)
		{
			if (_isFollowing && !handle.isNull && !(handle == _wolfMamaHandle) && !(World.gat == null) && World.gat.IsHandleValid(handle))
			{
				StopFollowingWolfMama();
				_wolfMamaHandle = handle;
				_followAgentCount++;
				Handle[] array = new Handle[1] { handle };
				World.gatUtilities?.SetInstancesScreenIconIndex(array, ScreenIcon.FOLLOWING);
				AddAgentsToFollowFlowField(array);
			}
		}

		public void AddAvailableAgentsToGoTo()
		{
			if (!_isFollowing || World.gat == null || _pickup.HasPendingClaims() || _pickup.AnyFollowingPickupWithoutSession(HasFollowSession) || _attack.IsBusy)
			{
				return;
			}
			Handle[] array = _ownershipService.FindAvailableWorkers(World.gat.instanceCount);
			if (array.Length == 0)
			{
				return;
			}
			for (int i = 0; i < _followSessions.Count; i++)
			{
				FollowSession followSession = _followSessions[i];
				if (followSession.group != null && !_pickup.IsFollowingPickupGroup(followSession.transferSource))
				{
					Handle[] array2 = followSession.group.AddAgents(array);
					if (array2.Length != 0)
					{
						followSession.agentCount += array2.Length;
						_followAgentCount += array2.Length;
						World.gatUtilities?.SetInstancesScreenIconIndex(array2, ScreenIcon.FOLLOWING);
						AddAgentsToFollowFlowField(array2);
						RequestFollowFlowField(_followAgentCount);
						return;
					}
				}
			}
			StartFollowingAgents(array);
		}

		public void StopFollowingAgent(Handle handle)
		{
			if (handle.isNull)
			{
				return;
			}
			if (handle == _wolfMamaHandle)
			{
				StopFollowingWolfMama();
				return;
			}
			for (int num = _followSessions.Count - 1; num >= 0; num--)
			{
				FollowSession followSession = _followSessions[num];
				if (followSession.group != null && followSession.group.Contains(handle))
				{
					Handle[] array = followSession.group.RemoveAgents(new Handle[1] { handle });
					if (array.Length != 0)
					{
						followSession.agentCount = Mathf.Max(0, followSession.agentCount - array.Length);
						_followAgentCount = Mathf.Max(0, _followAgentCount - array.Length);
						_followFlowFieldRequest?.RemoveFromFlowField(array);
						if (followSession.agentCount == 0)
						{
							followSession.group.Dispose();
						}
						if (_followAgentCount > 0)
						{
							RequestFollowFlowField(_followAgentCount);
						}
					}
					break;
				}
			}
		}

		public void StopFollowingWolfMama()
		{
			if (!_wolfMamaHandle.isNull)
			{
				Handle wolfMamaHandle = _wolfMamaHandle;
				_wolfMamaHandle = Handle.Null;
				_followAgentCount = Mathf.Max(0, _followAgentCount - 1);
				_followFlowFieldRequest?.RemoveFromFlowField(new Handle[1] { wolfMamaHandle });
				WolfMama.ActiveInstance?.RefreshFollowScreenIcon();
				if (_followAgentCount > 0)
				{
					RequestFollowFlowField(_followAgentCount);
				}
			}
		}

		public void OnHandleDeleted(Handle handle, DeletionReason _)
		{
			if (handle == _wolfMamaHandle)
			{
				StopFollowingWolfMama();
			}
		}

		public void AdoptCarryingAgents(CommandAgentGroup transferSource, FloodPathRequest previousRequest)
		{
			if (_isFollowing && transferSource != null)
			{
				StartFollowingAgents(null, previousRequest, transferSource);
				StartFollowingAvailableAgents();
			}
		}

		private void CreateFollowBehavior(FollowSession session, Handle[] agents, FloodPathRequest previousRequest = null)
		{
			CommandAgentGroup transferSource = session.transferSource;
			bool carryingPickup = _pickup.IsFollowingPickupGroup(transferSource);
			session.group = CommandAgentGroup.Create(CommandOwnershipKind.Follow, (transferSource != null) ? Array.Empty<Handle>() : agents, World.playerController.PossessedHandle, (CommandAgentGroup readyGroup) =>
			{
				if (_isFollowing && !World.isShuttingDown)
				{
					Handle[] agentSnapshot = readyGroup.GetAgentSnapshot();
					session.agentCount = agentSnapshot.Length;
					_followAgentCount += session.agentCount;
					GATStation.RemoveInstancesFromAllStations(agentSnapshot);
					if (!carryingPickup)
					{
						World.gatUtilities?.SetInstancesScreenIconIndex(agentSnapshot, ScreenIcon.FOLLOWING);
					}
					AddAgentsToFollowFlowField(agentSnapshot, previousRequest);
				}
			}, () =>
			{
				_followAgentCount -= session.agentCount;
				_followSessions.Remove(session);
			}, countsTowardWorkerAvailability: true, transferSource != null);
			if (transferSource != null && !transferSource.TransferAllAgentsTo(session.group))
			{
				session.group.Dispose();
				_followSessions.Remove(session);
			}
		}

		private void StopFollowSessions()
		{
			FollowSession[] array = _followSessions.ToArray();
			_followSessions.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				array[i].group?.Dispose();
			}
		}

		public void StopAvailableFollowSessions()
		{
			StopFollowingWolfMama();
			for (int num = _followSessions.Count - 1; num >= 0; num--)
			{
				FollowSession followSession = _followSessions[num];
				if (!_pickup.IsFollowingPickupGroup(followSession.transferSource))
				{
					followSession.group?.Dispose();
				}
			}
		}

		public void StartFollowingAvailableAgents()
		{
			if (!_isFollowing || World.gat == null || _pickup.HasPendingClaims() || _pickup.AnyFollowingPickupWithoutSession(HasFollowSession) || _attack.IsBusy || HasAvailableFollowSession())
			{
				onFollowingAvailableAgentsStarted?.Invoke();
				return;
			}
			FollowSession followSession = new FollowSession();
			_followSessions.Add(followSession);
			Handle[] array = _ownershipService.FindAvailableWorkers(World.gat.instanceCount);
			if (!_isFollowing || World.isShuttingDown || !_followSessions.Contains(followSession))
			{
				_followSessions.Remove(followSession);
				return;
			}
			if (array.Length == 0)
			{
				_followSessions.Remove(followSession);
				return;
			}
			CreateFollowBehavior(followSession, array);
			onFollowingAvailableAgentsStarted?.Invoke();
		}

		private bool HasAvailableFollowSession()
		{
			for (int i = 0; i < _followSessions.Count; i++)
			{
				if (!_pickup.IsFollowingPickupGroup(_followSessions[i].transferSource))
				{
					return true;
				}
			}
			return false;
		}

		public void StopFollowingAgents(CommandAgentGroup sourceGroup, CommandAgentGroup transferDestination = null)
		{
			if (sourceGroup == null)
			{
				return;
			}
			for (int num = _followSessions.Count - 1; num >= 0; num--)
			{
				FollowSession followSession = _followSessions[num];
				if (followSession.transferSource == sourceGroup)
				{
					if (transferDestination != null && !followSession.group.TransferAllAgentsTo(transferDestination))
					{
						break;
					}
					_followAgentCount -= followSession.agentCount;
					followSession.agentCount = 0;
					followSession.group.Dispose();
				}
			}
		}

		public bool HasFollowSession(CommandAgentGroup sourceGroup)
		{
			if (sourceGroup == null)
			{
				return false;
			}
			for (int i = 0; i < _followSessions.Count; i++)
			{
				if (_followSessions[i].transferSource == sourceGroup)
				{
					return true;
				}
			}
			return false;
		}

		private void RefreshFollowPathIfNeeded()
		{
			if (!(Time.time < _nextFollowPathRefreshTime) && _followFlowFieldRequest != null)
			{
				_nextFollowPathRefreshTime = Time.time + Mathf.Max(0.01f, _followPathRefreshTime);
				RequestFollowFlowField(_followAgentCount);
			}
		}

		public void UpdateFollowCursorTarget()
		{
			if (_camera == null || World.navManager == null)
			{
				return;
			}
			Vector2 vector = Mouse.current?.position.ReadValue() ?? new Vector2((float)Screen.width * 0.5f, (float)Screen.height * 0.5f);
			Ray ray = _camera.ScreenPointToRay(vector);
			if (!World.Raycast(ray.origin, ray.direction, _followCursorMaxDistance, out var hitInfo, CPUCollisionMask.DEFAULT))
			{
				return;
			}
			Vector3Int vector3Int = Vector3Int.FloorToInt(hitInfo.point);
			if (World.navManager.IsWalkableSurface(vector3Int))
			{
				bool flag = !_hasFollowCursorTarget || vector3Int != _followCursorTargetCell;
				_followCursorTargetCell = vector3Int;
				_followCursorTargetPosition = hitInfo.point;
				_hasFollowCursorTarget = true;
				if (_pickup.SelectedCount <= 0 && flag && _followAgentCount > 0)
				{
					RequestFollowFlowField(_followAgentCount);
				}
			}
		}

		public void RequestFollowFlowField(int followerCount)
		{
			if (_followFlowFieldRequest != null && !_followFlowFieldRequest.isDisposed && followerCount > 0)
			{
				Matrix4x4? matrix4x = World.gat?.GetInstanceMatrixImmediate(World.playerController.PossessedHandle);
				Vector3Int end = ((_followCursorTargetActive && _hasFollowCursorTarget) ? _followCursorTargetCell : Vector3Int.FloorToInt((matrix4x ?? _camera.transform.localToWorldMatrix).GetColumn(3)));
				_followFlowFieldRequest.SetEndRadius(4);
				_followFlowFieldRequest.SetEnd(end);
				_followFlowFieldRequest.RefreshTargets();
			}
		}

		public void ClearForWorldLoad()
		{
			StopFollowing(playSound: false);
		}
	}
}
