using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using family;

namespace GAT
{
	public class CommandService : MonoBehaviour
	{
		private const float HudVerticalOffset = 1.5f;

		[SerializeField]
		private Camera camera;

		[SerializeField]
		private AudioGroup commandStartAudioGroup;

		[SerializeField]
		private AudioGroup commandStopAudioGroup;

		[SerializeField]
		private AudioGroup dropOffStartAudioGroup;

		[SerializeField]
		private AudioGroup queueAddAudioGroup;

		[SerializeField]
		private AudioGroup queueRemoveAudioGroup;

		[SerializeField]
		private AudioGroup commandConstructionAudioGroup;

		[SerializeField]
		private AudioGroup commandAttackAudioGroup;

		[SerializeField]
		private AudioGroup commandStationAudioGroup;

		[SerializeField]
		private Autonomy autonomyManager;

		[SerializeField]
		private Template commandTemplate;

		[Header("Construction")]
		[SerializeField]
		private float maxDistanceFromSourceCommand = 20f;

		[Header("Follow")]
		[SerializeField]
		private float followPathRefreshTime = 1f;

		[SerializeField]
		private float followCursorMaxDistance = 40f;

		[SerializeField]
		private float followLongPressDuration = 0.2f;

		[SerializeField]
		private AudioGroup followStartAudioGroup;

		[SerializeField]
		private AudioGroup followEndAudioGroup;

		[SerializeField]
		private AudioGroup lockAudioGroup;

		[SerializeField]
		private AudioGroup unlockAudioGroup;

		[SerializeField]
		private Color pickupHoverColor = new Color(1f, 0.6f, 0f, 1f);

		[SerializeField]
		private Color queuedPickupColor = new Color(0.1f, 0.9f, 0.3f, 1f);

		[SerializeField]
		private Color constructionColor = new Color(0.2f, 0.65f, 1f, 1f);

		[SerializeField]
		private Color insufficientPickupColor = Color.red;

		[SerializeField]
		private Color sufficientPickupColor = Color.green;

		[SerializeField]
		private Mesh quadMesh;

		[SerializeField]
		private Material dropoffHudMaterial;

		[SerializeField]
		private Material gotoHudMaterial;

		[SerializeField]
		private Material constructionHudMaterial;

		[SerializeField]
		private Material attackHudMaterial;

		[SerializeField]
		private Material pickupHudMaterial;

		[SerializeField]
		private Material lockedHudMaterial;

		private UserInput _input;

		private CommandVisuals _visuals;

		private AttackCommandController _attack;

		private StationCommandController _station;

		private PickupWorkerScheduler _pickup;

		private ConstructionScheduler _construction;

		private FollowController _follow;

		private CommandOwnershipService _ownershipService;

		private CrosshairStyle? _continuousSelectionCrosshair;

		private FloodPathRequest _goToRequest;

		private CommandAgentGroup _wolfMamaMoveGroup;

		private GATMoveBehavior.MoveCommand _wolfMamaMoveCommand;

		private readonly HashSet<Handle> _commandLockProcessed = new HashSet<Handle>();

		private bool _indicatorStateInitialized;

		private int? _lastPickupCounter;

		private Color _lastPickupCounterColor;

		private bool _lastShowInteract;

		private bool _followInputAccepted;

		private bool _commandLockInputActive;

		private bool _commandLockValue;

		public Autonomy AutonomyManager => autonomyManager;

		public Template CommandTemplate => commandTemplate;

		private float CommandReachDistance
		{
			get
			{
				if (!(commandTemplate != null))
				{
					return 30f;
				}
				return commandTemplate.maxCommandDistance;
			}
		}

		public event Action onFollowStarted;

		public event Action onQuickFollowStarted;

		public event Action onFollowStopped;

		public event Action onGoToCommand;

		public event Action<RigidTransform> onPickupCommand;

		public event Action onDropoffCommand;

		public event Action onDropoffCompleted;

		public event Action onAttackCommand;

		public event Action onAutoBuildCommand;

		private void Awake()
		{
			_input = new UserInput();
			World.commandInputActions = _input.asset;
			LoadSavedInputSettings();
			_ownershipService = World.commandOwnershipService;
			_ownershipService.ConfigureWorkerTemplate(commandTemplate);
			float commandReachDistance = CommandReachDistance;
			_visuals = new CommandVisuals(base.gameObject, camera, commandReachDistance, quadMesh, dropoffHudMaterial, gotoHudMaterial, constructionHudMaterial, attackHudMaterial, pickupHudMaterial, lockedHudMaterial, pickupHoverColor, queuedPickupColor, constructionColor);
			_attack = new AttackCommandController(_ownershipService, commandAttackAudioGroup, queueAddAudioGroup, queueRemoveAudioGroup);
			_station = new StationCommandController(World.gatSmartCombatBehavior, _ownershipService, commandStationAudioGroup, commandStopAudioGroup, maxDistanceFromSourceCommand);
			_pickup = new PickupWorkerScheduler(_ownershipService, _visuals, commandStartAudioGroup, commandStopAudioGroup, dropOffStartAudioGroup, queueAddAudioGroup, queueRemoveAudioGroup);
			_pickup.onManualDropoffCompleted += OnManualDropoffCompleted;
			_construction = new ConstructionScheduler(_pickup, camera, commandConstructionAudioGroup, commandReachDistance, maxDistanceFromSourceCommand);
			_follow = new FollowController(_attack, _station, _pickup, _construction, _ownershipService, autonomyManager, followPathRefreshTime, followCursorMaxDistance, followLongPressDuration, followStartAudioGroup, followEndAudioGroup, camera);
			_attack.Follow = _follow;
			_station.Follow = _follow;
			_pickup.Attack = _attack;
			_pickup.Follow = _follow;
			_construction.Follow = _follow;
			_follow.onFollowingStarted += OnFollowingStarted;
			_follow.onFollowingAvailableAgentsStarted += OnFollowingAvailableAgentsStarted;
			_follow.onQuickFollowingStarted += OnQuickFollowingStarted;
			_follow.onFollowingStopped += OnFollowingStopped;
			_follow.onGoToCommand += OnGoToCommand;
			_follow.onDropoffCommand += OnFollowDropoffCommand;
		}

		private void LoadSavedInputSettings()
		{
			if (PlayerPrefs.HasKey("GAT.Input.CommandBindingOverrides"))
			{
				string text = PlayerPrefs.GetString("GAT.Input.CommandBindingOverrides", string.Empty);
				if (!string.IsNullOrEmpty(text))
				{
					_input.asset.LoadBindingOverridesFromJson(text);
				}
			}
		}

		private void OnBuildPlanChanged(BuildPlanManager.BuildPlan _)
		{
			RefreshCrosshairIndicators();
		}

		private void OnStationAssignmentChanged(Handle _, Template __)
		{
			RefreshCrosshairIndicators();
		}

		private void RefreshCrosshairIndicators()
		{
			Crosshair crosshair = World.crosshair;
			if (!(crosshair == null))
			{
				RigidTransform rigidTransform = ((_visuals != null) ? _visuals.HoveredRigid : null);
				int availableWorkerCount = _ownershipService.AvailableWorkerCount;
				bool flag = World.gatSightBehavior != null;
				int? num = null;
				Color color = insufficientPickupColor;
				bool flag2 = false;
				HandService hand = PlayerController.hand;
				PropChunkManager.PropCollisionInstance prop;
				RigidTransform pickupPrefab;
				if (rigidTransform != null)
				{
					int num2 = GATPickupBehavior.RequiredAgents(rigidTransform.CommandShape);
					num = num2;
					color = ((availableWorkerCount >= num2) ? sufficientPickupColor : insufficientPickupColor);
					flag2 = ((_pickup != null) & flag) && _pickup.CanTogglePrimaryPickup(rigidTransform, availableWorkerCount);
				}
				else if (hand != null && hand.TryGetHoveredPickupProp(CommandReachDistance, out prop, out pickupPrefab))
				{
					int num3 = GATPickupBehavior.RequiredAgents(pickupPrefab.CommandShape);
					num = num3;
					color = ((availableWorkerCount >= num3) ? sufficientPickupColor : insufficientPickupColor);
					flag2 = ((_pickup != null) & flag) && _pickup.CanTogglePrimaryPickup(prop, pickupPrefab, availableWorkerCount);
				}
				bool flag3 = hand != null && hand.ActiveCarryProxy != null && hand.ActiveCarryProxy.GetComponent<HeadpatSetup>()?.headpatSphere != null;
				flag2 |= flag3;
				bool flag4 = flag && World.gatCommandManager?.GetCommand<GATAttackBehavior>() != null && _attack != null && _attack.TryGetAttackCommandTarget(out var _, out var _);
				flag2 |= flag4;
				if (!flag2 && _pickup != null && !_pickup.PrimaryClaimPending && _construction != null && _construction.CanStartConstructionCommand(_visuals?.HoveredBuildPlan))
				{
					flag2 = true;
				}
				if (!flag2 && _visuals != null && _visuals.HoveredBoxId.HasValue && World.box3DManager != null && World.box3DManager.TryGetStation(_visuals.HoveredBoxId.Value, out var station))
				{
					flag2 = flag && _station != null && _station.CanStartStationCommand(station, availableWorkerCount);
				}
				if (!flag2 && CanStartDropoffCommand())
				{
					flag2 = true;
				}
				if (!_indicatorStateInitialized || _lastPickupCounter != num || _lastPickupCounterColor != color)
				{
					crosshair.SetRigidTransformPickupCounter(num, color);
					_lastPickupCounter = num;
					_lastPickupCounterColor = color;
				}
				if (!_indicatorStateInitialized || _lastShowInteract != flag2)
				{
					crosshair.ShowInteract(flag2);
					_lastShowInteract = flag2;
				}
				_indicatorStateInitialized = true;
			}
		}

		private bool CanStartDropoffCommand()
		{
			if (_pickup == null || World.gatCommandManager == null || (_pickup.SelectedCount == 0 && !_pickup.HasActivePickup()))
			{
				return false;
			}
			if (_visuals != null && _visuals.HoveredRigidId.HasValue)
			{
				return false;
			}
			HandService hand = PlayerController.hand;
			if (hand == null || !hand.TryGetLastWorldHit(out var hit) || World.navManager == null)
			{
				return false;
			}
			return World.navManager.IsWalkableSurface(Vector3Int.FloorToInt(hit.point));
		}

		private void ClearCrosshairIndicators()
		{
			_indicatorStateInitialized = false;
			_lastPickupCounter = null;
			_lastShowInteract = false;
			World.crosshair?.SetRigidTransformPickupCounter(null, insufficientPickupColor);
			World.crosshair?.ShowInteract(show: false);
		}

		private void Update()
		{
			_visuals.UpdateHoverOutline(_pickup.SelectedRigids);
			_pickup.Tick();
			_station.Tick();
			UpdateContinuousSelection();
			_follow.UpdateFollow();
			_construction.ResumeAfterDeletedBuildPlan();
		}

		private void LateUpdate()
		{
			if (_pickup.ActiveDropoffHudPosition.HasValue)
			{
				_visuals.DrawHud(CommandVisuals.HudKind.Dropoff, _pickup.ActiveDropoffHudPosition.Value);
			}
			if (_follow.ShowFollowCursorHud)
			{
				_visuals.DrawHud(CommandVisuals.HudKind.Goto, _follow.FollowCursorTargetPosition);
			}
			if (_construction.SourceHudPosition.HasValue)
			{
				_visuals.DrawHud(CommandVisuals.HudKind.Construction, _construction.SourceHudPosition.Value);
			}
			if (_pickup.ActiveWaterCollectionTargetPosition.HasValue)
			{
				_visuals.DrawHud(CommandVisuals.HudKind.Construction, _pickup.ActiveWaterCollectionTargetPosition.Value + Vector3.up * 1.5f);
			}
			for (int i = 0; i < _pickup.ActivePickupTargetCount; i++)
			{
				if (_pickup.TryGetActivePickupTarget(i, out var position))
				{
					_visuals.DrawHud(CommandVisuals.HudKind.Pickup, position + Vector3.up * 1.5f);
				}
			}
			WolfMama activeInstance = WolfMama.ActiveInstance;
			if (activeInstance != null && !activeInstance.AllowFollow)
			{
				_visuals.DrawHud(CommandVisuals.HudKind.Locked, activeInstance.transform.position + Vector3.up * 2f);
			}
			if (World.fakeGATManager == null)
			{
				return;
			}
			for (int j = 0; j < _attack.ActiveTargetCount; j++)
			{
				if (_attack.TryGetActiveTarget(j, out var targetHandle) && World.fakeGATManager.TryGetPosition(targetHandle, out var position2))
				{
					_visuals.DrawHud(CommandVisuals.HudKind.Attack, position2 + Vector3.up * 1.5f);
				}
			}
		}

		private void OnEnable()
		{
			if (_visuals != null)
			{
				_visuals.onHoverChanged += RefreshCrosshairIndicators;
			}
			_ownershipService.onAvailableWorkerCountChanged += RefreshCrosshairIndicators;
			_ownershipService.onCommandOwnershipLocked += OnCommandOwnershipLocked;
			if (World.buildPlanManager != null)
			{
				World.buildPlanManager.onBuildPlanCreated += OnBuildPlanChanged;
				World.buildPlanManager.onBuildPlanRemoved += OnBuildPlanChanged;
				World.buildPlanManager.onBuildPlanConstructed += OnBuildPlanChanged;
			}
			GATStation.onStationAssignmentChange += OnStationAssignmentChanged;
			if (_pickup != null)
			{
				_pickup.onStateChanged += RefreshCrosshairIndicators;
			}
			if (PlayerController.hand != null)
			{
				PlayerController.hand.onWorldHitChanged += RefreshCrosshairIndicators;
				PlayerController.hand.onDistantHoverChanged += RefreshCrosshairIndicators;
				PlayerController.hand.onPropHoverChanged += RefreshCrosshairIndicators;
				PlayerController.hand.onHandCarryChanged += RefreshCrosshairIndicators;
			}
			_indicatorStateInitialized = false;
			RefreshCrosshairIndicators();
			_input.User.Enable();
			_input.User.Follow.started += OnFollowStarted;
			_input.User.Follow.canceled += OnFollowCanceled;
			WolfMama.onAllowFollowChanged += OnWolfMamaAllowFollowChanged;
			if (PlayerController.hand != null && _follow != null)
			{
				PlayerController.hand.onGATInstanceGrabbed += _follow.OnGATInstanceGrabbed;
				PlayerController.hand.onGATInstanceReleased += _follow.OnGATInstanceReleased;
			}
			if (World.gat != null && _follow != null)
			{
				World.gat.onHandleDeleted += _follow.OnHandleDeleted;
			}
			if (World.playerController != null)
			{
				World.playerController.onInteract += OnInteract;
				World.playerController.onLongPressInteract += OnLongPressInteract;
				World.playerController.onCommandLockClick += OnCommandLockClick;
				World.playerController.onLongPressSecondary += OnLongPressSecondary;
			}
		}

		private void OnDisable()
		{
			if (_visuals != null)
			{
				_visuals.onHoverChanged -= RefreshCrosshairIndicators;
			}
			_ownershipService.onAvailableWorkerCountChanged -= RefreshCrosshairIndicators;
			_ownershipService.onCommandOwnershipLocked -= OnCommandOwnershipLocked;
			if (World.buildPlanManager != null)
			{
				World.buildPlanManager.onBuildPlanCreated -= OnBuildPlanChanged;
				World.buildPlanManager.onBuildPlanRemoved -= OnBuildPlanChanged;
				World.buildPlanManager.onBuildPlanConstructed -= OnBuildPlanChanged;
			}
			GATStation.onStationAssignmentChange -= OnStationAssignmentChanged;
			if (_pickup != null)
			{
				_pickup.onStateChanged -= RefreshCrosshairIndicators;
			}
			if (PlayerController.hand != null)
			{
				PlayerController.hand.onWorldHitChanged -= RefreshCrosshairIndicators;
				PlayerController.hand.onDistantHoverChanged -= RefreshCrosshairIndicators;
				PlayerController.hand.onPropHoverChanged -= RefreshCrosshairIndicators;
				PlayerController.hand.onHandCarryChanged -= RefreshCrosshairIndicators;
			}
			_input.User.Follow.started -= OnFollowStarted;
			_input.User.Follow.canceled -= OnFollowCanceled;
			WolfMama.onAllowFollowChanged -= OnWolfMamaAllowFollowChanged;
			_input.User.Disable();
			if (PlayerController.hand != null && _follow != null)
			{
				PlayerController.hand.onGATInstanceGrabbed -= _follow.OnGATInstanceGrabbed;
				PlayerController.hand.onGATInstanceReleased -= _follow.OnGATInstanceReleased;
			}
			if (World.gat != null && _follow != null)
			{
				World.gat.onHandleDeleted -= _follow.OnHandleDeleted;
			}
			if (World.playerController != null)
			{
				World.playerController.onInteract -= OnInteract;
				World.playerController.onLongPressInteract -= OnLongPressInteract;
				World.playerController.onCommandLockClick -= OnCommandLockClick;
				World.playerController.onLongPressSecondary -= OnLongPressSecondary;
			}
			ClearForWorldLoad();
		}

		public void ClearForWorldLoad()
		{
			StopTrackingGoToRequest();
			_attack?.ClearForWorldLoad();
			_pickup?.ClearForWorldLoad();
			_station?.ClearForWorldLoad();
			_follow?.ClearForWorldLoad();
			_construction?.ClearForWorldLoad();
			World.playerController?.ModalTool?.Stop();
			World.mapManager?.ResetForWorldLoad();
			_ownershipService.ResetForWorldLoad();
			StopContinuousSelection();
			_visuals.ClearOutline();
			ClearCrosshairIndicators();
		}

		public void StopAllGATStations()
		{
			_station?.StopAll();
			GATStation.RemoveInstancesFromAllStations();
		}

		public void StartleChildren(float distance)
		{
			if (_follow != null && !(World.gat == null) && !(distance < 0f) && !float.IsNaN(distance))
			{
				Camera camera = ((this.camera != null) ? this.camera : Camera.main);
				if (!(camera == null))
				{
					Vector3 position = camera.transform.position;
					_follow.StartFollowingNearby(position, distance);
					World.gatAnimationManager?.PlayAnimationsWithinDistance(position, distance, AnimationEnum.STARTLE, _ownershipService.WorkerTemplateIndex, null, filterOnlyWhenIdling: true);
				}
			}
		}

		public void MoveUnassignedAgentsTo(Handle targetHandle, Vector3 targetPosition, float maxDistanceFromWorldPosition)
		{
			if (World.gat == null || !World.gat.IsHandleValid(targetHandle))
			{
				return;
			}
			GATMoveBehavior moveBehavior = World.gatCommandManager?.GetCommand<GATMoveBehavior>();
			if (moveBehavior == null)
			{
				return;
			}
			StopWolfMamaMove();
			Handle[] array = _ownershipService.FindAvailableWorkers(World.gat.instanceCount, targetPosition, maxDistanceFromWorldPosition);
			if (array.Length == 0)
			{
				return;
			}
			CommandAgentGroup commandAgentGroup = CommandAgentGroup.Create(CommandOwnershipKind.Follow, array, targetHandle, (CommandAgentGroup readyGroup) =>
			{
				Handle[] agentSnapshot = readyGroup.GetAgentSnapshot();
				_wolfMamaMoveCommand = moveBehavior.CommandMove(agentSnapshot, targetPosition);
				if (!moveBehavior.IsCommandActive(_wolfMamaMoveCommand))
				{
					readyGroup.Dispose();
				}
				else
				{
					_wolfMamaMoveCommand.onComplete += readyGroup.Dispose;
					_wolfMamaMoveCommand.onFail += (GATGoToAndAct.FailReason _) =>
					{
						readyGroup.Dispose();
					};
				}
			}, StopWolfMamaMove, countsTowardWorkerAvailability: true);
			if (_wolfMamaMoveCommand != null && moveBehavior.IsCommandActive(_wolfMamaMoveCommand))
			{
				_wolfMamaMoveGroup = commandAgentGroup;
			}
			else
			{
				commandAgentGroup.Dispose();
			}
		}

		private void StopWolfMamaMove()
		{
			GATMoveBehavior gATMoveBehavior = World.gatCommandManager?.GetCommand<GATMoveBehavior>();
			GATMoveBehavior.MoveCommand wolfMamaMoveCommand = _wolfMamaMoveCommand;
			CommandAgentGroup wolfMamaMoveGroup = _wolfMamaMoveGroup;
			_wolfMamaMoveCommand = null;
			_wolfMamaMoveGroup = null;
			if (gATMoveBehavior != null && wolfMamaMoveCommand != null && gATMoveBehavior.IsCommandActive(wolfMamaMoveCommand))
			{
				gATMoveBehavior.StopMove(wolfMamaMoveCommand);
			}
			wolfMamaMoveGroup?.Dispose();
		}

		private void OnDestroy()
		{
			StopWolfMamaMove();
			if (_follow != null)
			{
				_follow.onFollowingStarted -= OnFollowingStarted;
				_follow.onFollowingAvailableAgentsStarted -= OnFollowingAvailableAgentsStarted;
				_follow.onQuickFollowingStarted -= OnQuickFollowingStarted;
				_follow.onFollowingStopped -= OnFollowingStopped;
				_follow.onGoToCommand -= OnGoToCommand;
				_follow.onDropoffCommand -= OnFollowDropoffCommand;
			}
			if (_pickup != null)
			{
				_pickup.onManualDropoffCompleted -= OnManualDropoffCompleted;
			}
			StopTrackingGoToRequest();
			if (World.commandInputActions == _input?.asset)
			{
				World.commandInputActions = null;
			}
			_input?.Dispose();
		}

		private void OnFollowingStarted()
		{
			onFollowStarted?.Invoke();
		}

		private void OnFollowingAvailableAgentsStarted()
		{
			StartFollowingWolfMama();
		}

		private void OnWolfMamaAllowFollowChanged(WolfMama wolfMama)
		{
			if (wolfMama == null)
			{
				return;
			}
			wolfMama.RefreshFollowScreenIcon();
			CommandAudio.Play(wolfMama.AllowFollow ? unlockAudioGroup : lockAudioGroup);
			if (_follow != null && _follow.IsFollowing)
			{
				if (wolfMama.AllowFollow)
				{
					StartFollowingWolfMama(wolfMama);
				}
				else
				{
					_follow.StopFollowingWolfMama();
				}
			}
		}

		private void OnCommandOwnershipLocked(CommandOwnershipToken owner, Handle handle)
		{
			if (owner != null && owner.Kind == CommandOwnershipKind.Follow)
			{
				if (_wolfMamaMoveGroup?.Ownership == owner)
				{
					StopWolfMamaMove();
				}
				else
				{
					_follow?.StopFollowingAgent(handle);
				}
			}
		}

		private void StartFollowingWolfMama(WolfMama wolfMama = null)
		{
			if ((object)wolfMama == null)
			{
				wolfMama = WolfMama.ActiveInstance;
			}
			if (_attack != null && !_attack.IsBusy && !(wolfMama == null) && wolfMama.AllowFollow && wolfMama.TryGetHandle(out var handle))
			{
				_follow.StartFollowingWolfMama(handle);
			}
		}

		private void OnQuickFollowingStarted()
		{
			onQuickFollowStarted?.Invoke();
		}

		private void OnFollowingStopped()
		{
			StopTrackingGoToRequest();
			WolfMama.ActiveInstance?.RefreshFollowScreenIcon();
			onFollowStopped?.Invoke();
		}

		private void OnGoToCommand()
		{
			StopTrackingGoToRequest();
			_pickup.PrepareCarryingWorkersForFollow();
			_pickup.StartFollowSessionsForCarryingWorkers();
			_follow.AddAvailableAgentsToGoTo();
			FloodPathRequest followFlowFieldRequest = _follow.FollowFlowFieldRequest;
			if (_follow.IsFollowing && followFlowFieldRequest != null && !followFlowFieldRequest.isDisposed && followFlowFieldRequest.HasAssignedAgents)
			{
				_goToRequest = followFlowFieldRequest;
				_goToRequest.OnAgentReachedEnd += OnGoToAgentReachedEnd;
			}
			onGoToCommand?.Invoke();
		}

		private void OnFollowDropoffCommand()
		{
			onDropoffCommand?.Invoke();
		}

		private void StopTrackingGoToRequest()
		{
			if (_goToRequest != null)
			{
				_goToRequest.OnAgentReachedEnd -= OnGoToAgentReachedEnd;
				_goToRequest = null;
			}
		}

		private void OnGoToAgentReachedEnd(Handle handle)
		{
			if (_goToRequest == null || _goToRequest.isDisposed || _goToRequest != _follow.FollowFlowFieldRequest)
			{
				StopTrackingGoToRequest();
				return;
			}
			_follow.StopFollowingAgent(handle);
			World.gatUtilities?.SetInstancesScreenIconIndex(new Handle[1] { handle }, ScreenIcon.NONE);
			if (!_goToRequest.HasAssignedAgents)
			{
				StopTrackingGoToRequest();
				_follow.StopFollowing(playSound: false);
			}
		}

		private void OnManualDropoffCompleted()
		{
			onDropoffCompleted?.Invoke();
		}

		private void OnFollowStarted(InputAction.CallbackContext context)
		{
			_followInputAccepted = !PlayerController.IsTypingInInputField;
			if (_followInputAccepted)
			{
				_follow?.OnFollowInputStarted();
			}
		}

		private void OnFollowCanceled(InputAction.CallbackContext context)
		{
			if (_followInputAccepted)
			{
				_followInputAccepted = false;
				_follow?.OnFollowInputCanceled();
			}
		}

		private void OnInteract(bool started)
		{
			HeadpatTool headpatTool = World.playerController?.HeadpatTool;
			if ((!started || !(headpatTool != null) || !headpatTool.TryToggle()) && started && _attack != null)
			{
				if (_attack.TryStartAttackCommand())
				{
					_pickup.ClearSelectedRigids();
					onAttackCommand?.Invoke();
				}
				else
				{
					ContinueInteractAfterAttack();
				}
			}
		}

		private void CancelAttacksForExclusiveCommand()
		{
			_attack.CancelForExclusiveCommand();
			autonomyManager?.SetEnableAutonomousSightBehaviors(enable: false);
		}

		private void ContinueInteractAfterAttack()
		{
			if (_attack == null || _pickup.PrimaryClaimPending)
			{
				return;
			}
			CancelAttacksForExclusiveCommand();
			if (_pickup.TryStartWaterCollection())
			{
				_pickup.ClearSelectedRigids();
				CommandAudio.Play(commandStartAudioGroup);
			}
			else if (_construction.TryStartConstructionCommand())
			{
				_pickup.ClearSelectedRigids();
				onAutoBuildCommand?.Invoke();
			}
			else
			{
				if (World.gat == null || World.gatSightBehavior == null)
				{
					return;
				}
				if (_visuals.HoveredBoxId.HasValue && World.box3DManager != null && World.box3DManager.TryGetStation(_visuals.HoveredBoxId.Value, out var station))
				{
					if (_station.StartNearbyStationCommands(station, station.Position))
					{
						_pickup.ClearSelectedRigids();
					}
				}
				else if (_visuals.HoveredRigidId.HasValue)
				{
					RigidTransform rigid = _visuals.HoveredRigid;
					if ((!(rigid == null) || RigidTransform.TryGetById(_visuals.HoveredRigidId.Value, out rigid)) && _pickup.TryTogglePrimaryPickup(rigid))
					{
						_pickup.ClearSelectedRigids();
						onPickupCommand?.Invoke(rigid);
					}
				}
				else
				{
					HandService hand = PlayerController.hand;
					if (hand != null && hand.TryGetHoveredPickupProp(CommandReachDistance, out var prop, out var pickupPrefab) && _pickup.TryTogglePrimaryPickup(prop, pickupPrefab))
					{
						_pickup.ClearSelectedRigids();
						onPickupCommand?.Invoke(pickupPrefab);
					}
					else
					{
						TryStartQuickDropoffCommand();
					}
				}
			}
		}

		private void OnLongPressInteract(bool started)
		{
			if (!started)
			{
				StopContinuousSelection();
			}
			else
			{
				if (_attack == null || _pickup == null)
				{
					return;
				}
				StopContinuousSelection();
				HandService hand = PlayerController.hand;
				if (!(hand == null) && (!hand.TryGetLastWorldHit(out var hit) || !(World.buildPartManager != null) || !World.buildPartManager.TryGetBuildPart(hit, out var _, out var _, out var _)) && !(World.gatCommandManager == null))
				{
					RigidTransform rigid;
					if (World.gatCommandManager.GetCommand<GATAttackBehavior>() != null && _attack.TryGetAttackCommandTarget(out var targetHandle, out var lastKnownTargetPosHint))
					{
						_pickup.ClearSelectedRigids();
						BeginContinuousAttackSelection(targetHandle, lastKnownTargetPosHint);
						onAttackCommand?.Invoke();
					}
					else if (_visuals.HoveredRigidId.HasValue && RigidTransform.TryGetById(_visuals.HoveredRigidId.Value, out rigid) && rigid != null && rigid.CommandShape != GATPickupBehavior.CommandShape.NONE)
					{
						CancelAttacksForExclusiveCommand();
						BeginContinuousRigidSelection(rigid);
					}
				}
			}
		}

		private bool TryStartQuickDropoffCommand()
		{
			if (!CanStartDropoffCommand())
			{
				return false;
			}
			HandService hand = PlayerController.hand;
			if (hand == null || hand.TryGetHoveredPickupProp(CommandReachDistance, out var _, out var _))
			{
				return false;
			}
			if (!hand.TryGetLastWorldHit(out var hit))
			{
				return false;
			}
			Vector3Int vector3Int = Vector3Int.FloorToInt(hit.point);
			if (!_pickup.TryStartDropoffCommand(vector3Int, hit.point))
			{
				return false;
			}
			_pickup.ClearSelectedRigids();
			onDropoffCommand?.Invoke();
			return true;
		}

		public bool CanStartCommandLockSelection()
		{
			HandService hand = PlayerController.hand;
			if (_ownershipService != null)
			{
				if (!(hand != null) || !hand.TryGetDistantHoverHandle(out var _, out var _, out var _, IsCommandLockCandidate))
				{
					WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
					if ((object)waterWellLogicManager == null || !waterWellLogicManager.CanDumpPlayerBucket())
					{
						return hand?.HandCarriedRigid?.HolsterCarryInfo != null;
					}
				}
				return true;
			}
			return false;
		}

		private void OnCommandLockClick()
		{
			HandService hand = PlayerController.hand;
			if (hand != null && hand.TryGetDistantHoverHandle(out var targetHandle, out var _, out var _, IsCommandLockCandidate))
			{
				StopContinuousSelection();
				BeginCommandLockSelection(targetHandle);
				StopCommandLockSelection();
				return;
			}
			WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
			if (((object)waterWellLogicManager == null || !waterWellLogicManager.TryDumpPlayerBucket()) && hand?.HandCarriedRigid?.HolsterCarryInfo != null)
			{
				hand.UseHandSecondary(started: true);
			}
		}

		private void OnLongPressSecondary(bool started)
		{
			if (!started)
			{
				StopCommandLockSelection();
				return;
			}
			StopContinuousSelection();
			HandService hand = PlayerController.hand;
			if (hand != null && hand.TryGetDistantHoverHandle(out var targetHandle, out var _, out var _, IsCommandLockCandidate))
			{
				BeginCommandLockSelection(targetHandle);
			}
		}

		private void BeginContinuousRigidSelection(RigidTransform firstRigid)
		{
			_continuousSelectionCrosshair = CrosshairStyle.SELECT_HOLD;
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.SELECT_HOLD, 0f);
			_pickup.BeginContinuousSelection(firstRigid);
		}

		private void BeginContinuousAttackSelection(Handle firstTarget, Vector3 lastKnownTargetPosHint)
		{
			_continuousSelectionCrosshair = CrosshairStyle.ATTACK_HOLD;
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.ATTACK_HOLD, 0f);
			_attack.BeginContinuousSelection(firstTarget, lastKnownTargetPosHint);
		}

		private void UpdateContinuousSelection()
		{
			if (_commandLockInputActive)
			{
				UpdateCommandLockSelection();
			}
			else if (_attack.ContinuousSelectionActive)
			{
				_attack.UpdateContinuousSelection();
			}
			else
			{
				_pickup.UpdateContinuousSelection();
			}
		}

		private void StopContinuousSelection()
		{
			StopCommandLockSelection();
			_pickup.StopContinuousSelection();
			_attack.StopContinuousSelection();
			if (_continuousSelectionCrosshair.HasValue)
			{
				PlayerController.hand?.SetToolCrosshair(_continuousSelectionCrosshair.Value, null);
				_continuousSelectionCrosshair = null;
			}
		}

		private void StopCommandLockSelection()
		{
			_commandLockInputActive = false;
			_commandLockProcessed.Clear();
		}

		private bool IsCommandLockCandidate(World.GATInstanceRaycastCandidate candidate)
		{
			if (_ownershipService != null)
			{
				return _ownershipService.IsCommandLockCandidate(candidate.Handle);
			}
			return false;
		}

		private void BeginCommandLockSelection(Handle handle)
		{
			_commandLockInputActive = true;
			_commandLockValue = !_ownershipService.IsCommandLocked(handle);
			_commandLockProcessed.Clear();
			ApplyCommandLock(handle);
		}

		private void UpdateCommandLockSelection()
		{
			HandService hand = PlayerController.hand;
			if (_commandLockInputActive && !(hand == null) && hand.TryGetNextDistantHoverHandle(_commandLockProcessed, out var targetHandle, out var _, IsCommandLockCandidate))
			{
				ApplyCommandLock(targetHandle);
			}
		}

		private void ApplyCommandLock(Handle handle)
		{
			if (_commandLockProcessed.Add(handle) && _ownershipService.SetCommandLocked(handle, _commandLockValue))
			{
				CommandAudio.Play(_commandLockValue ? lockAudioGroup : unlockAudioGroup);
			}
		}
	}
}
