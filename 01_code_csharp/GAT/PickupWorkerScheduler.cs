using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class PickupWorkerScheduler
	{
		private enum ClaimKind
		{
			None = 0,
			Primary = 1
		}

		private sealed class PrimaryTarget
		{
			public RigidTransform rigid;

			private EnvironmentMesh propType;

			private Vector3 propPosition;

			public bool IsRigid => rigid != null;

			public bool IsProp => propType != null;

			public bool IsEmpty
			{
				get
				{
					if (rigid == null)
					{
						return propType == null;
					}
					return false;
				}
			}

			public Vector3 Position
			{
				get
				{
					if (!(rigid != null))
					{
						return propPosition;
					}
					return rigid.position;
				}
			}

			public PrimaryTarget(RigidTransform rigid)
			{
				this.rigid = rigid;
				propType = null;
				propPosition = Vector3.zero;
			}

			public PrimaryTarget(PropChunkManager.PropCollisionInstance prop)
			{
				rigid = null;
				propType = prop.prop;
				propPosition = prop.rootPos;
			}

			public void ReplaceWith(RigidTransform replacement)
			{
				rigid = replacement;
				propType = null;
				propPosition = Vector3.zero;
			}

			public PropChunkManager.PropCollisionInstance GetProp()
			{
				return new PropChunkManager.PropCollisionInstance
				{
					rootPos = propPosition,
					worldX = Mathf.FloorToInt(propPosition.x),
					worldZ = Mathf.FloorToInt(propPosition.z),
					prop = propType
				};
			}

			public bool MatchesProp(PropChunkManager.PropCollisionInstance prop)
			{
				if (IsProp && Mathf.FloorToInt(propPosition.x) == prop.worldX)
				{
					return Mathf.FloorToInt(propPosition.z) == prop.worldZ;
				}
				return false;
			}
		}

		private sealed class PickupWorker
		{
			public int creationGeneration;

			public int assignment;

			public int agentCount;

			public ClaimKind claim;

			public bool ready;

			public bool stopping;

			public bool followingPickup;

			public CommandAgentGroup group;

			public RigidTransform rigid;

			public PrimaryTarget primary;

			public PickupJobHandle job;

			public GATPickupBehavior.PickupCommand pickupCommand;

			public GATDropoffBehavior.DropoffCommand dropoffCommand;

			public Action carryStartedHandler;

			public Action<GATGoToAndAct.FailReason> pickupFailedHandler;

			public Action<RigidTransform> propConvertedHandler;

			public Action<GATGoToAndAct.FailReason> dropoffFailedHandler;

			public Action dropoffBeforeCompleteHandler;

			public Action dropoffCompletedHandler;

			public bool restartPending;
		}

		private readonly struct PendingClaim
		{
			public readonly int agentCount;

			public readonly ClaimKind claim;

			public readonly PrimaryTarget target;

			public readonly PickupJobHandle job;

			public PendingClaim(int agentCount, ClaimKind claim, PrimaryTarget target, PickupJobHandle job)
			{
				this.agentCount = agentCount;
				this.claim = claim;
				this.target = target;
				this.job = job;
			}
		}

		private readonly CommandOwnershipService _ownershipService;

		private readonly CommandVisuals _visuals;

		private readonly AudioGroup _commandStartAudio;

		private readonly AudioGroup _commandStopAudio;

		private readonly AudioGroup _dropOffStartAudio;

		private readonly AudioGroup _selectionAddAudio;

		private readonly AudioGroup _selectionRemoveAudio;

		private readonly List<PickupWorker> _workers = new List<PickupWorker>();

		private readonly List<PrimaryTarget> _activePickupTargets = new List<PrimaryTarget>();

		private readonly List<RigidTransform> _selectedRigids = new List<RigidTransform>();

		private readonly HashSet<RigidTransform> _selectedRigidSet = new HashSet<RigidTransform>();

		private readonly HashSet<RigidTransform> _continuousProcessed = new HashSet<RigidTransform>();

		private readonly List<CommandVisuals.PrimaryOutlineEntry> _outlineScratch = new List<CommandVisuals.PrimaryOutlineEntry>();

		private readonly List<RigidTransform> _jobRigidScratch = new List<RigidTransform>();

		private readonly List<PickupJobHandle> _jobHandleScratch = new List<PickupJobHandle>();

		private bool _primaryClaimPending;

		private bool _continuousActive;

		private bool _continuousAdds;

		public AttackCommandController Attack { get; set; }

		public FollowController Follow { get; set; }

		public bool PrimaryClaimPending => _primaryClaimPending;

		public int AvailableWorkerCount => _ownershipService.AvailableWorkerCount;

		public int SelectedCount => _selectedRigids.Count;

		public int ActivePickupTargetCount => _activePickupTargets.Count;

		public Vector3? ActiveDropoffHudPosition => FindActiveJobHudPosition(manualDropoff: true);

		public Vector3? ActiveWaterCollectionTargetPosition => FindActiveJobHudPosition(manualDropoff: false);

		public bool ContinuousSelectionActive => _continuousActive;

		public ICollection<RigidTransform> SelectedRigids => _selectedRigidSet;

		public event Action onManualDropoffCompleted;

		public event Action onStateChanged;

		public PickupWorkerScheduler(CommandOwnershipService ownershipService, CommandVisuals visuals, AudioGroup commandStartAudio, AudioGroup commandStopAudio, AudioGroup dropOffStartAudio, AudioGroup selectionAddAudio, AudioGroup selectionRemoveAudio)
		{
			_ownershipService = ownershipService;
			_visuals = visuals;
			_commandStartAudio = commandStartAudio;
			_commandStopAudio = commandStopAudio;
			_dropOffStartAudio = dropOffStartAudio;
			_selectionAddAudio = selectionAddAudio;
			_selectionRemoveAudio = selectionRemoveAudio;
		}

		public bool TryGetActivePickupTarget(int index, out Vector3 position)
		{
			position = Vector3.zero;
			if (index < 0 || index >= _activePickupTargets.Count)
			{
				return false;
			}
			position = _activePickupTargets[index].Position;
			return true;
		}

		public bool CanTogglePrimaryPickup(RigidTransform rigid, int availableAgentCount)
		{
			if (rigid == null || rigid.IsCarried)
			{
				return false;
			}
			if (_selectedRigidSet.Contains(rigid))
			{
				return true;
			}
			GATPickupBehavior gATPickupBehavior = World.gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATPickupBehavior == null)
			{
				return false;
			}
			if (gATPickupBehavior.HasActivePickupCommand(rigid))
			{
				return true;
			}
			if (IsRigidAssigned(rigid))
			{
				return false;
			}
			int num = GATPickupBehavior.RequiredAgents(rigid.CommandShape);
			if (rigid.CommandShape != GATPickupBehavior.CommandShape.NONE && num > 0)
			{
				return availableAgentCount >= num;
			}
			return false;
		}

		public bool CanTogglePrimaryPickup(PropChunkManager.PropCollisionInstance prop, RigidTransform pickupPrefab, int availableAgentCount)
		{
			if (pickupPrefab == null || pickupPrefab.CommandShape == GATPickupBehavior.CommandShape.NONE)
			{
				return false;
			}
			GATPickupBehavior gATPickupBehavior = World.gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATPickupBehavior == null)
			{
				return false;
			}
			if (gATPickupBehavior.HasActivePickupCommand(prop))
			{
				return true;
			}
			if (IsPropAssigned(prop))
			{
				return false;
			}
			int num = GATPickupBehavior.RequiredAgents(pickupPrefab.CommandShape);
			if (num > 0)
			{
				return availableAgentCount >= num;
			}
			return false;
		}

		public bool HasActivePickup()
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.stopping && (pickupWorker.rigid != null || pickupWorker.claim == ClaimKind.Primary))
				{
					return true;
				}
			}
			return false;
		}

		public bool HasPendingClaims()
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				if (!_workers[i].stopping && !_workers[i].ready)
				{
					return true;
				}
			}
			return false;
		}

		public bool IsFollowingPickupGroup(CommandAgentGroup group)
		{
			if (group == null)
			{
				return false;
			}
			for (int i = 0; i < _workers.Count; i++)
			{
				if (_workers[i].followingPickup && _workers[i].group == group)
				{
					return true;
				}
			}
			return false;
		}

		public void Tick()
		{
			PruneInvalidSelection();
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.restartPending)
				{
					continue;
				}
				pickupWorker.restartPending = false;
				RigidTransform rigid = pickupWorker.primary.rigid;
				if (IsCurrent(pickupWorker))
				{
					if (rigid == null)
					{
						StopPickupWorker(pickupWorker, disposeBehavior: true);
					}
					else if (rigid.IsCarried)
					{
						pickupWorker.rigid = rigid;
						FinishPickup(pickupWorker, pickupWorker.assignment, completed: false, GATGoToAndAct.FailReason.Interrupted);
					}
					else
					{
						StartPickup(pickupWorker, pickupWorker.primary, suppressStartAudio: true);
					}
				}
			}
		}

		private void PruneInvalidSelection()
		{
			bool flag = false;
			for (int num = _selectedRigids.Count - 1; num >= 0; num--)
			{
				RigidTransform rigidTransform = _selectedRigids[num];
				if (!(rigidTransform != null) || rigidTransform.CommandShape == GATPickupBehavior.CommandShape.NONE)
				{
					_selectedRigids.RemoveAt(num);
					_selectedRigidSet.Remove(rigidTransform);
					flag = true;
				}
			}
			if (flag)
			{
				_visuals.RefreshSelectionOutline(_selectedRigidSet);
				onStateChanged?.Invoke();
			}
		}

		public bool AnyFollowingPickupWithoutSession(Func<CommandAgentGroup, bool> hasFollowSession)
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (pickupWorker.followingPickup && !hasFollowSession(pickupWorker.group))
				{
					return true;
				}
			}
			return false;
		}

		public void ResetFollowingPickupFlags()
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (pickupWorker.followingPickup)
				{
					World.gatUtilities?.SetInstancesScreenIconIndex(pickupWorker.pickupCommand?.agentHandles, ScreenIcon.CARRYING);
				}
				pickupWorker.followingPickup = false;
			}
		}

		public void CollectUnassignedCarryingRigids(List<RigidTransform> results)
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.stopping && pickupWorker.job == null && pickupWorker.rigid != null && !pickupWorker.rigid.IsCarried && pickupWorker.pickupCommand != null)
				{
					results.Add(pickupWorker.rigid);
				}
			}
		}

		public bool TryReplaceCarriedRigid(RigidTransform source, RigidTransform replacement)
		{
			if (source == null || replacement == null)
			{
				return false;
			}
			GATPickupBehavior gATPickupBehavior = World.gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATPickupBehavior == null)
			{
				return false;
			}
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.stopping && !(pickupWorker.rigid != source) && pickupWorker.pickupCommand != null && gATPickupBehavior.ReplaceCarriedRigid(pickupWorker.pickupCommand, source, replacement))
				{
					pickupWorker.rigid = replacement;
					pickupWorker.primary.ReplaceWith(replacement);
					RefreshPrimaryOutline();
					onStateChanged?.Invoke();
					return true;
				}
			}
			return false;
		}

		public bool TryStartWaterCollection()
		{
			HandService hand = PlayerController.hand;
			WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
			if (hand == null || waterWellLogicManager == null || !hand.HasLastWorldHit || hand.LastWorldHit.interactivityData == null)
			{
				return false;
			}
			LogicData interactivityData = hand.LastWorldHit.interactivityData;
			if (!waterWellLogicManager.TryGetWaterCollectionTarget(interactivityData, out var position, out var remainingExtractions))
			{
				return false;
			}
			if (!waterWellLogicManager.TryGetWaterCollectionRouteTarget(interactivityData, out var position2))
			{
				return false;
			}
			bool flag = false;
			PickupWorker[] array = _workers.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				if (remainingExtractions <= 0)
				{
					break;
				}
				PickupWorker pickupWorker = array[i];
				RigidTransform item = ((pickupWorker?.rigid != null) ? pickupWorker.rigid : pickupWorker?.primary?.rigid);
				if ((_selectedRigids.Count <= 0 || _selectedRigidSet.Contains(item)) && TryConvertWorkerToWaterCollection(pickupWorker, waterWellLogicManager, interactivityData, position2, position))
				{
					flag = true;
					remainingExtractions--;
				}
			}
			_jobRigidScratch.Clear();
			_jobHandleScratch.Clear();
			for (int j = 0; j < _selectedRigids.Count; j++)
			{
				if (remainingExtractions <= 0)
				{
					break;
				}
				RigidTransform rigidTransform = _selectedRigids[j];
				if (rigidTransform != null && !IsRigidAssigned(rigidTransform) && waterWellLogicManager.IsEmptyBucket(rigidTransform))
				{
					_jobRigidScratch.Add(rigidTransform);
					_jobHandleScratch.Add(CreateWaterCollectionJob(waterWellLogicManager, interactivityData, position2, position));
					remainingExtractions--;
				}
			}
			if (_jobRigidScratch.Count > 0)
			{
				flag |= TryClaimNewWorkersForJobs(_jobRigidScratch, _jobHandleScratch) > 0;
			}
			if (flag)
			{
				RefreshPrimaryOutline();
				onStateChanged?.Invoke();
			}
			return flag;
		}

		private bool TryConvertWorkerToWaterCollection(PickupWorker worker, WaterWellLogicManager waterWell, LogicData wellData, Vector3 routePosition, Vector3 wellPosition)
		{
			if (worker.stopping || worker.job != null)
			{
				return false;
			}
			RigidTransform rigid = ((worker.rigid != null) ? worker.rigid : worker.primary?.rigid);
			if (!waterWell.IsEmptyBucket(rigid))
			{
				return false;
			}
			if (worker.dropoffCommand != null)
			{
				GATDropoffBehavior gATDropoffBehavior = World.gatCommandManager?.GetCommand<GATDropoffBehavior>();
				if (gATDropoffBehavior == null)
				{
					return false;
				}
				DetachDropoffEvents(worker);
				gATDropoffBehavior.StopDropoffAndKeepPickup(worker.dropoffCommand);
				worker.dropoffCommand = null;
			}
			worker.job = CreateWaterCollectionJob(waterWell, wellData, routePosition, wellPosition);
			if (worker.pickupCommand != null && worker.pickupCommand.isCarrying && !StartDropoff(worker, worker.assignment))
			{
				worker.job = null;
				return false;
			}
			return true;
		}

		private PickupJobHandle CreateWaterCollectionJob(WaterWellLogicManager waterWell, LogicData wellData, Vector3 routePosition, Vector3 wellPosition)
		{
			return new PickupJobHandle
			{
				IsWaterCollection = true,
				CarryIcon = ScreenIcon.CARRYING,
				DropoffPosition = routePosition,
				HudPosition = wellPosition,
				OnArrived = (RigidTransform rigid) => waterWell.TryFillBucket(wellData, rigid, (RigidTransform source, RigidTransform replacement) => TryReplaceCarriedRigid(source, replacement))
			};
		}

		public bool TryTogglePrimaryPickup(RigidTransform rigid)
		{
			if (rigid == null || rigid.IsCarried)
			{
				return false;
			}
			GATPickupBehavior gATPickupBehavior = World.gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATPickupBehavior == null)
			{
				return false;
			}
			if (_selectedRigidSet.Contains(rigid))
			{
				RemoveSelectedRigid(rigid);
				return false;
			}
			if (gATPickupBehavior.CancelExistingPickupCommand(rigid))
			{
				CommandAudio.Play(_commandStopAudio);
				onStateChanged?.Invoke();
				return false;
			}
			if (IsRigidAssigned(rigid))
			{
				return false;
			}
			GATPickupBehavior.CommandShape commandShape = rigid.CommandShape;
			int num = GATPickupBehavior.RequiredAgents(commandShape);
			if (commandShape == GATPickupBehavior.CommandShape.NONE || num <= 0)
			{
				return false;
			}
			return StartPrimaryClaim(num, new PrimaryTarget(rigid));
		}

		public bool TryTogglePrimaryPickup(PropChunkManager.PropCollisionInstance prop, RigidTransform pickupPrefab)
		{
			if (pickupPrefab == null || pickupPrefab.CommandShape == GATPickupBehavior.CommandShape.NONE)
			{
				return false;
			}
			GATPickupBehavior gATPickupBehavior = World.gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATPickupBehavior == null)
			{
				return false;
			}
			if (gATPickupBehavior.CancelExistingPickupCommand(prop))
			{
				CommandAudio.Play(_commandStopAudio);
				onStateChanged?.Invoke();
				return false;
			}
			if (IsPropAssigned(prop))
			{
				return false;
			}
			int agentCount = GATPickupBehavior.RequiredAgents(pickupPrefab.CommandShape);
			return StartPrimaryClaim(agentCount, new PrimaryTarget(prop));
		}

		public void ToggleSelectedRigid(RigidTransform rigid)
		{
			if (!(rigid == null))
			{
				if (_selectedRigidSet.Contains(rigid))
				{
					RemoveSelectedRigid(rigid);
					return;
				}
				_selectedRigidSet.Add(rigid);
				_selectedRigids.Add(rigid);
				CommandAudio.Play(_selectionAddAudio);
				_visuals.RefreshSelectionOutline(_selectedRigidSet);
				onStateChanged?.Invoke();
			}
		}

		public void RemoveSelectedRigid(RigidTransform rigid, bool playAudio = true)
		{
			if (!(rigid == null) && _selectedRigidSet.Remove(rigid))
			{
				_selectedRigids.Remove(rigid);
				_visuals.SuppressHover(rigid);
				if (playAudio)
				{
					CommandAudio.Play(_selectionRemoveAudio);
				}
				_visuals.RefreshSelectionOutline(_selectedRigidSet);
				onStateChanged?.Invoke();
			}
		}

		public void ClearSelectedRigids()
		{
			if (_selectedRigids.Count != 0)
			{
				_selectedRigids.Clear();
				_selectedRigidSet.Clear();
				_visuals.RefreshSelectionOutline(_selectedRigidSet);
				onStateChanged?.Invoke();
			}
		}

		public bool TryStartDropoffCommand(Vector3 dropoffPosition, Vector3 dropoffHudPosition)
		{
			bool flag = _selectedRigids.Count > 0;
			bool flag2 = false;
			PickupWorker[] array = _workers.ToArray();
			foreach (PickupWorker pickupWorker in array)
			{
				if (!pickupWorker.stopping && pickupWorker.job == null && !(pickupWorker.rigid == null) && pickupWorker.pickupCommand != null && (!flag || _selectedRigidSet.Contains(pickupWorker.rigid)))
				{
					pickupWorker.job = CreateManualDropoffJob(dropoffPosition, dropoffHudPosition);
					pickupWorker.pickupCommand.pickedUpScreenIcon = ScreenIcon.DELIVERING;
					if (pickupWorker.pickupCommand.isCarrying)
					{
						World.gatUtilities?.SetInstancesScreenIconIndex(pickupWorker.pickupCommand.agentHandles, ScreenIcon.DELIVERING);
						StartDropoff(pickupWorker, pickupWorker.assignment);
					}
					flag2 = true;
				}
			}
			_jobRigidScratch.Clear();
			_jobHandleScratch.Clear();
			if (flag)
			{
				for (int j = 0; j < _selectedRigids.Count; j++)
				{
					RigidTransform rigidTransform = _selectedRigids[j];
					if (!(rigidTransform == null) && !rigidTransform.IsCarried && !IsRigidAssigned(rigidTransform) && rigidTransform.CommandShape != GATPickupBehavior.CommandShape.NONE)
					{
						_jobRigidScratch.Add(rigidTransform);
						_jobHandleScratch.Add(CreateManualDropoffJob(dropoffPosition, dropoffHudPosition));
					}
				}
				flag2 |= TryClaimNewWorkersForJobs(_jobRigidScratch, _jobHandleScratch) > 0;
			}
			if (!flag2)
			{
				return false;
			}
			RefreshPrimaryOutline();
			onStateChanged?.Invoke();
			CommandAudio.Play(_dropOffStartAudio);
			return true;
		}

		private PickupJobHandle CreateManualDropoffJob(Vector3 dropoffPosition, Vector3 dropoffHudPosition)
		{
			return new PickupJobHandle
			{
				IsManualDropoff = true,
				DropoffPosition = dropoffPosition,
				HudPosition = dropoffHudPosition,
				OnArrived = (RigidTransform rigid) =>
				{
					World.waterWellLogicManager?.TryDumpBucket(rigid, dropoffPosition, (RigidTransform source, RigidTransform replacement) => TryReplaceCarriedRigid(source, replacement));
					return false;
				},
				OnDelivered = (RigidTransform _) =>
				{
					onManualDropoffCompleted?.Invoke();
				}
			};
		}

		public void BeginContinuousSelection(RigidTransform firstRigid)
		{
			_continuousActive = true;
			_continuousAdds = !_selectedRigidSet.Contains(firstRigid);
			_continuousProcessed.Clear();
			ApplyContinuousSelection(firstRigid);
		}

		public void UpdateContinuousSelection()
		{
			if (_continuousActive && TryGetNextContinuousSelectionRigid(out var rigid))
			{
				ApplyContinuousSelection(rigid);
			}
		}

		private bool TryGetNextContinuousSelectionRigid(out RigidTransform rigid)
		{
			rigid = null;
			HandService hand = PlayerController.hand;
			Camera camera = hand?.Camera;
			if (camera == null || !World.RaycastAll(camera.transform.position, camera.transform.forward, hand.FarMaxDistance, out var hitInfos))
			{
				return false;
			}
			for (int i = 0; i < hitInfos.Count; i++)
			{
				World.HitInfo hitInfo = hitInfos[i];
				if (hitInfo.rigidId.HasValue && RigidTransform.TryGetById(hitInfo.rigidId.Value, out var rigid2) && rigid2 != null && rigid2.CommandShape != GATPickupBehavior.CommandShape.NONE)
				{
					if (!_continuousProcessed.Contains(rigid2))
					{
						rigid = rigid2;
						return true;
					}
				}
				else if (hitInfo.blockId.HasValue || !hitInfo.cpuCollisionType.HasValue)
				{
					break;
				}
			}
			return false;
		}

		private void ApplyContinuousSelection(RigidTransform rigid)
		{
			if (rigid == null || !_continuousProcessed.Add(rigid))
			{
				return;
			}
			if (_continuousAdds)
			{
				if (!_selectedRigidSet.Contains(rigid))
				{
					ToggleSelectedRigid(rigid);
				}
			}
			else if (_selectedRigidSet.Contains(rigid))
			{
				ToggleSelectedRigid(rigid);
			}
		}

		public void StopContinuousSelection()
		{
			_continuousActive = false;
			_continuousProcessed.Clear();
		}

		private void ReleaseWorkerToFollow(PickupWorker worker)
		{
			CommandAgentGroup commandAgentGroup = worker?.group;
			StopPickupWorker(worker, disposeBehavior: false);
			if (Attack != null && Attack.HasActiveTargets)
			{
				commandAgentGroup?.Dispose();
				Attack.Rebalance();
			}
			else
			{
				Follow?.StartFollowingAgents(null, null, commandAgentGroup);
				commandAgentGroup?.Dispose();
			}
		}

		private bool StartPrimaryClaim(int agentCount, PrimaryTarget target)
		{
			if (agentCount <= 0)
			{
				return false;
			}
			_primaryClaimPending = true;
			return CreatePickupWorkers(new List<PendingClaim>
			{
				new PendingClaim(agentCount, ClaimKind.Primary, target, null)
			}) > 0;
		}

		private int CreatePickupWorkers(List<PendingClaim> claims)
		{
			if (claims == null || claims.Count == 0)
			{
				return 0;
			}
			int num = 0;
			for (int i = 0; i < claims.Count; i++)
			{
				PendingClaim pendingClaim = claims[i];
				if (pendingClaim.agentCount <= 0 || pendingClaim.target.IsEmpty || (pendingClaim.target.IsRigid && IsRigidAssigned(pendingClaim.target.rigid)) || (pendingClaim.target.IsProp && IsPropAssigned(pendingClaim.target.GetProp())))
				{
					CompletePendingClaim(pendingClaim.claim);
					continue;
				}
				Handle[] array = _ownershipService.FindAvailableWorkers(pendingClaim.agentCount, pendingClaim.target.Position);
				if (array.Length != pendingClaim.agentCount || World.isShuttingDown)
				{
					CompletePendingClaim(pendingClaim.claim);
					continue;
				}
				PickupWorker pickupWorker = new PickupWorker
				{
					creationGeneration = _ownershipService.Generation,
					agentCount = pendingClaim.agentCount,
					claim = pendingClaim.claim,
					primary = pendingClaim.target,
					job = pendingClaim.job
				};
				_activePickupTargets.Add(pickupWorker.primary);
				_workers.Add(pickupWorker);
				Follow?.SuspendFollowing();
				if (StartPickupWorkerBehavior(pickupWorker, array))
				{
					num++;
				}
				else if (!pickupWorker.stopping)
				{
					StopPickupWorker(pickupWorker, disposeBehavior: true);
				}
			}
			if (num > 0)
			{
				RefreshPrimaryOutline();
				onStateChanged?.Invoke();
			}
			return num;
		}

		private bool StartPickupWorkerBehavior(PickupWorker worker, Handle[] agents)
		{
			if (!IsCurrent(worker))
			{
				return false;
			}
			CommandAgentGroup commandAgentGroup = CommandAgentGroup.CreateWithGhostTarget(CommandOwnershipKind.PickupWorker, agents, CommandGeometry.CreateTargetMatrix(worker.primary.Position), (CommandAgentGroup _) =>
			{
				OnPickupWorkerReady(worker);
			}, () =>
			{
				OnPickupWorkerStopped(worker);
			}, countsTowardWorkerAvailability: true);
			worker.group = commandAgentGroup;
			if (worker.stopping)
			{
				commandAgentGroup.Dispose();
				return false;
			}
			if (commandAgentGroup.AgentCount != worker.agentCount)
			{
				commandAgentGroup.Dispose();
				if (!worker.stopping)
				{
					StopPickupWorker(worker, disposeBehavior: false);
				}
				return false;
			}
			return true;
		}

		private void OnPickupWorkerReady(PickupWorker worker)
		{
			if (IsCurrent(worker))
			{
				worker.ready = true;
				CompleteWorkerClaim(worker);
				StartPickup(worker, worker.primary);
				Follow?.StartFollowingAvailableAgents();
				onStateChanged?.Invoke();
			}
		}

		private void OnPickupWorkerStopped(PickupWorker worker)
		{
			if (worker.stopping)
			{
				return;
			}
			if (worker.followingPickup)
			{
				worker.group = null;
				return;
			}
			RigidTransform rigid = worker.primary.rigid;
			RigidTransform rigid2 = worker.rigid;
			PickupJobHandle job = worker.job;
			CompleteWorkerClaim(worker);
			if (job != null && rigid2 == null)
			{
				worker.job = null;
			}
			StopPickupWorker(worker, disposeBehavior: false);
			RigidTransform rigidTransform = ((rigid2 != null) ? rigid2 : rigid);
			if (job != null && rigidTransform != null && !rigidTransform.IsCarried)
			{
				job.OnCancelled?.Invoke(rigidTransform, arg2: false);
			}
			Follow?.StartFollowingAvailableAgents();
			onStateChanged?.Invoke();
		}

		private void CompleteWorkerClaim(PickupWorker worker)
		{
			CompletePendingClaim(worker.claim);
			worker.claim = ClaimKind.None;
		}

		private void CompletePendingClaim(ClaimKind claim)
		{
			if (claim == ClaimKind.Primary)
			{
				_primaryClaimPending = false;
			}
		}

		private bool IsCurrent(PickupWorker worker)
		{
			if (worker != null && !worker.stopping)
			{
				return worker.creationGeneration == _ownershipService.Generation;
			}
			return false;
		}

		private bool IsAssignmentCurrent(PickupWorker worker, int assignment)
		{
			if (IsCurrent(worker) && worker.assignment == assignment)
			{
				if (!(worker.rigid != null))
				{
					return worker.pickupCommand != null;
				}
				return true;
			}
			return false;
		}

		private void StartPickup(PickupWorker worker, PrimaryTarget target, bool suppressStartAudio = false)
		{
			if (!IsCurrent(worker) || !worker.ready || worker.rigid != null || worker.pickupCommand != null || worker.dropoffCommand != null)
			{
				return;
			}
			worker.assignment++;
			int assignment = worker.assignment;
			worker.rigid = target.rigid;
			RefreshPrimaryOutline();
			Vector3 position = target.Position;
			RigidTransform rigidTransform = ((target.rigid != null) ? target.rigid : target.GetProp().prop?.pickupRigidPrefab);
			if (rigidTransform == null)
			{
				FinishPickup(worker, assignment, completed: false, GATGoToAndAct.FailReason.NullTarget);
				return;
			}
			ScreenIcon pickedUpScreenIcon = ((worker.job != null) ? worker.job.CarryIcon : ScreenIcon.CARRYING);
			if (!worker.group.ChangeTarget(CommandGeometry.CreateTargetMatrix(position)))
			{
				FinishPickup(worker, assignment, completed: false, GATGoToAndAct.FailReason.Interrupted);
				return;
			}
			GATPickupBehavior gATPickupBehavior = World.gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATPickupBehavior == null)
			{
				FinishPickup(worker, assignment, completed: false, GATGoToAndAct.FailReason.CreationFail);
				return;
			}
			Handle[] agentSnapshot = worker.group.GetAgentSnapshot();
			GATPickupBehavior.PickupCommand pickupCommand = (target.IsRigid ? gATPickupBehavior.CommandPickup(agentSnapshot, target.rigid, pickedUpScreenIcon) : gATPickupBehavior.CommandPickup(agentSnapshot, target.GetProp(), rigidTransform, pickedUpScreenIcon));
			worker.pickupCommand = pickupCommand;
			if (!gATPickupBehavior.IsCommandActive(pickupCommand))
			{
				FinishPickup(worker, assignment, completed: false, GATGoToAndAct.FailReason.CreationFail);
				return;
			}
			worker.carryStartedHandler = () =>
			{
				OnCarryStarted(worker, assignment);
			};
			worker.pickupFailedHandler = (GATGoToAndAct.FailReason reason) =>
			{
				FinishPickup(worker, assignment, completed: false, reason);
			};
			worker.propConvertedHandler = (RigidTransform converted) =>
			{
				OnPropConverted(worker, assignment, converted);
			};
			pickupCommand.onCarryStarted += worker.carryStartedHandler;
			pickupCommand.onFail += worker.pickupFailedHandler;
			pickupCommand.onPropConverted += worker.propConvertedHandler;
			if (!suppressStartAudio && worker.job == null)
			{
				CommandAudio.Play(_commandStartAudio);
			}
			onStateChanged?.Invoke();
		}

		private void OnPropConverted(PickupWorker worker, int assignment, RigidTransform rigid)
		{
			if (IsCurrent(worker) && worker.assignment == assignment && !(rigid == null))
			{
				worker.rigid = rigid;
				worker.primary.ReplaceWith(rigid);
				RefreshPrimaryOutline();
				onStateChanged?.Invoke();
			}
		}

		private void OnCarryStarted(PickupWorker worker, int assignment)
		{
			if (IsAssignmentCurrent(worker, assignment))
			{
				_activePickupTargets.Remove(worker.primary);
				if (worker.job != null)
				{
					StartDropoff(worker, assignment);
				}
				else if (Follow != null && Follow.IsFollowing)
				{
					worker.followingPickup = true;
					TransferCarryingPickupToFollow(worker, assignment);
				}
			}
		}

		private void TransferCarryingPickupToFollow(PickupWorker worker, int assignment)
		{
			FloodPathRequest previousRequest = worker.pickupCommand?.floodPathRequest;
			if (IsAssignmentCurrent(worker, assignment) && worker.followingPickup)
			{
				Follow?.AdoptCarryingAgents(worker.group, previousRequest);
			}
		}

		private bool StartDropoff(PickupWorker worker, int assignment)
		{
			if (!IsAssignmentCurrent(worker, assignment))
			{
				return false;
			}
			if (worker.job == null)
			{
				return false;
			}
			Vector3 dropoffPosition = worker.job.DropoffPosition;
			int? dropoffGoalRadius = worker.job.DropoffGoalRadius;
			FloodPathRequest previousRequest = worker.pickupCommand?.floodPathRequest;
			if (worker.followingPickup)
			{
				previousRequest = Follow?.FollowFlowFieldRequest;
				Follow?.StopFollowingAgents(worker.group, worker.group);
				worker.followingPickup = false;
			}
			GATDropoffBehavior gATDropoffBehavior = World.gatCommandManager?.GetCommand<GATDropoffBehavior>();
			if (gATDropoffBehavior == null)
			{
				FinishPickup(worker, assignment, completed: false, GATGoToAndAct.FailReason.CreationFail);
				return false;
			}
			GATDropoffBehavior.DropoffCommand dropoffCommand = gATDropoffBehavior.CommandDropoff(worker.pickupCommand, dropoffPosition, dropoffGoalRadius, previousRequest);
			worker.dropoffCommand = dropoffCommand;
			if (!gATDropoffBehavior.IsCommandActive(dropoffCommand))
			{
				FinishPickup(worker, assignment, completed: false, GATGoToAndAct.FailReason.CreationFail);
				return false;
			}
			worker.dropoffFailedHandler = (GATGoToAndAct.FailReason reason) =>
			{
				FinishPickup(worker, assignment, completed: false, reason);
			};
			bool flag = worker.job.OnArrived != null;
			worker.dropoffBeforeCompleteHandler = (flag ? ((Action)(() =>
			{
				OnJobArrived(worker, assignment);
			})) : null);
			worker.dropoffCompletedHandler = ((!flag) ? ((Action)(() =>
			{
				OnJobDelivered(worker, assignment);
			})) : null);
			dropoffCommand.onFail += worker.dropoffFailedHandler;
			if (worker.dropoffBeforeCompleteHandler != null)
			{
				dropoffCommand.onBeforeComplete = (Action)Delegate.Combine(dropoffCommand.onBeforeComplete, worker.dropoffBeforeCompleteHandler);
			}
			dropoffCommand.onComplete += worker.dropoffCompletedHandler;
			ScreenIcon carryIcon = worker.job.CarryIcon;
			bool num = worker.pickupCommand.pickedUpScreenIcon != carryIcon;
			if (num)
			{
				worker.pickupCommand.pickedUpScreenIcon = carryIcon;
				World.gatUtilities?.SetInstancesScreenIconIndex(worker.pickupCommand.agentHandles, carryIcon);
			}
			if (num)
			{
				RefreshPrimaryOutline();
			}
			onStateChanged?.Invoke();
			return true;
		}

		private void OnJobArrived(PickupWorker worker, int assignment)
		{
			if (IsAssignmentCurrent(worker, assignment) && worker.job?.OnArrived != null)
			{
				PickupJobHandle job = worker.job;
				RigidTransform rigid = worker.rigid;
				if (job.OnArrived(rigid))
				{
					worker.dropoffCommand.keepPickupOnCleanup = true;
					DetachDropoffEvents(worker);
					worker.dropoffCommand = null;
					worker.job = null;
					worker.pickupCommand.pickedUpScreenIcon = ScreenIcon.CARRYING;
					World.gatUtilities?.SetInstancesScreenIconIndex(worker.pickupCommand.agentHandles, ScreenIcon.CARRYING);
					RefreshPrimaryOutline();
					onStateChanged?.Invoke();
				}
				else
				{
					DetachDropoffEvents(worker);
					worker.dropoffCommand = null;
					FinishPickup(worker, assignment, completed: true, null);
					job.OnDelivered?.Invoke(rigid);
				}
			}
		}

		private void OnJobDelivered(PickupWorker worker, int assignment)
		{
			if (IsAssignmentCurrent(worker, assignment) && worker.job != null)
			{
				PickupJobHandle job = worker.job;
				RigidTransform rigid = worker.rigid;
				FinishPickup(worker, assignment, completed: true, null);
				job.OnDelivered?.Invoke(rigid);
			}
		}

		private void FinishPickup(PickupWorker worker, int assignment, bool completed, GATGoToAndAct.FailReason? reason)
		{
			if (!IsAssignmentCurrent(worker, assignment))
			{
				return;
			}
			if (!completed && reason == GATGoToAndAct.FailReason.RestartRequired && worker.rigid != null && !worker.rigid.IsCarried)
			{
				RestartPickup(worker);
				return;
			}
			RigidTransform rigid = worker.rigid;
			PickupJobHandle job = worker.job;
			bool flag = !completed && job != null && rigid != null && rigid.IsCarried;
			if (worker.followingPickup)
			{
				Follow?.StopFollowingAgents(worker.group);
			}
			DetachWorkerEvents(worker);
			StopWorkerCommands(worker);
			worker.dropoffCommand = null;
			worker.pickupCommand = null;
			worker.rigid = null;
			_activePickupTargets.Remove(worker.primary);
			worker.primary = null;
			worker.followingPickup = false;
			worker.job = null;
			RefreshPrimaryOutline();
			onStateChanged?.Invoke();
			if (!completed)
			{
				job?.OnCancelled?.Invoke(rigid, flag);
			}
			if (flag)
			{
				if (IsCurrent(worker) && worker.rigid == null)
				{
					ReleaseWorkerToFollow(worker);
				}
			}
			else
			{
				ReleaseWorkerToFollow(worker);
			}
		}

		private void RestartPickup(PickupWorker worker)
		{
			if (worker.followingPickup)
			{
				Follow?.StopFollowingAgents(worker.group, worker.group);
			}
			DetachWorkerEvents(worker);
			StopWorkerCommands(worker);
			worker.dropoffCommand = null;
			worker.pickupCommand = null;
			worker.rigid = null;
			worker.followingPickup = false;
			worker.restartPending = true;
			RefreshPrimaryOutline();
			onStateChanged?.Invoke();
		}

		private void DetachWorkerEvents(PickupWorker worker)
		{
			if (worker.pickupCommand != null)
			{
				if (worker.carryStartedHandler != null)
				{
					worker.pickupCommand.onCarryStarted -= worker.carryStartedHandler;
				}
				if (worker.pickupFailedHandler != null)
				{
					worker.pickupCommand.onFail -= worker.pickupFailedHandler;
				}
				if (worker.propConvertedHandler != null)
				{
					worker.pickupCommand.onPropConverted -= worker.propConvertedHandler;
				}
			}
			DetachDropoffEvents(worker);
			worker.carryStartedHandler = null;
			worker.pickupFailedHandler = null;
			worker.propConvertedHandler = null;
		}

		private static void DetachDropoffEvents(PickupWorker worker)
		{
			if (worker.dropoffCommand != null)
			{
				if (worker.dropoffFailedHandler != null)
				{
					worker.dropoffCommand.onFail -= worker.dropoffFailedHandler;
				}
				if (worker.dropoffBeforeCompleteHandler != null)
				{
					GATDropoffBehavior.DropoffCommand dropoffCommand = worker.dropoffCommand;
					dropoffCommand.onBeforeComplete = (Action)Delegate.Remove(dropoffCommand.onBeforeComplete, worker.dropoffBeforeCompleteHandler);
				}
				if (worker.dropoffCompletedHandler != null)
				{
					worker.dropoffCommand.onComplete -= worker.dropoffCompletedHandler;
				}
			}
			worker.dropoffFailedHandler = null;
			worker.dropoffBeforeCompleteHandler = null;
			worker.dropoffCompletedHandler = null;
		}

		private static void StopWorkerCommands(PickupWorker worker)
		{
			GATCommandManager gatCommandManager = World.gatCommandManager;
			GATDropoffBehavior gATDropoffBehavior = gatCommandManager?.GetCommand<GATDropoffBehavior>();
			GATPickupBehavior gATPickupBehavior = gatCommandManager?.GetCommand<GATPickupBehavior>();
			if (gATDropoffBehavior != null && gATDropoffBehavior.IsCommandActive(worker.dropoffCommand))
			{
				gATDropoffBehavior.StopDropoff(worker.dropoffCommand);
			}
			if (gATPickupBehavior != null && gATPickupBehavior.IsCommandActive(worker.pickupCommand))
			{
				gATPickupBehavior.StopPickup(worker.pickupCommand);
			}
		}

		private void StopPickupWorker(PickupWorker worker, bool disposeBehavior)
		{
			if (!worker.stopping)
			{
				worker.stopping = true;
				CompleteWorkerClaim(worker);
				DetachWorkerEvents(worker);
				StopWorkerCommands(worker);
				_activePickupTargets.Remove(worker.primary);
				worker.primary = null;
				_workers.Remove(worker);
				RefreshPrimaryOutline();
				onStateChanged?.Invoke();
				if (disposeBehavior)
				{
					worker.group?.Dispose();
				}
			}
		}

		public void StopAllPickupWorkers()
		{
			PickupWorker[] array = _workers.ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				StopPickupWorker(array[i], disposeBehavior: true);
			}
			_workers.Clear();
		}

		public void PrepareCarryingWorkersForFollow()
		{
			PickupWorker[] array = _workers.ToArray();
			foreach (PickupWorker pickupWorker in array)
			{
				if (pickupWorker.pickupCommand == null || !pickupWorker.pickupCommand.isCarrying)
				{
					StopPickupWorker(pickupWorker, disposeBehavior: true);
					continue;
				}
				if (pickupWorker.dropoffCommand != null)
				{
					GATDropoffBehavior obj = World.gatCommandManager?.GetCommand<GATDropoffBehavior>();
					DetachDropoffEvents(pickupWorker);
					obj?.StopDropoffAndKeepPickup(pickupWorker.dropoffCommand);
					pickupWorker.dropoffCommand = null;
				}
				pickupWorker.pickupCommand.pickedUpScreenIcon = ScreenIcon.CARRYING;
				World.gatUtilities?.SetInstancesScreenIconIndex(pickupWorker.pickupCommand.agentHandles, ScreenIcon.CARRYING);
				pickupWorker.job = null;
				pickupWorker.followingPickup = true;
			}
			RefreshPrimaryOutline();
			onStateChanged?.Invoke();
		}

		public void DropCarryingWorkersWithinDistance(Vector3 worldPosition, float maxDistance, List<Handle> startledHandles)
		{
			if (startledHandles == null || maxDistance < 0f || float.IsNaN(maxDistance))
			{
				return;
			}
			PickupWorker[] array = _workers.ToArray();
			foreach (PickupWorker pickupWorker in array)
			{
				Handle[] array2 = pickupWorker.pickupCommand?.agentHandles;
				if (pickupWorker.stopping || pickupWorker.pickupCommand == null || !pickupWorker.pickupCommand.isCarrying || array2 == null)
				{
					continue;
				}
				bool flag = false;
				foreach (Handle handle in array2)
				{
					if (_ownershipService.IsHandleWithinDistance(handle, worldPosition, maxDistance))
					{
						flag = true;
						if (!startledHandles.Contains(handle))
						{
							startledHandles.Add(handle);
						}
					}
				}
				if (flag)
				{
					StopPickupWorker(pickupWorker, disposeBehavior: true);
				}
			}
		}

		public void StartFollowSessionsForCarryingWorkers()
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (pickupWorker.followingPickup)
				{
					FollowController follow = Follow;
					if (follow == null || !follow.HasFollowSession(pickupWorker.group))
					{
						TransferCarryingPickupToFollow(pickupWorker, pickupWorker.assignment);
					}
				}
			}
		}

		public bool TryAttachJobToActiveWorker(RigidTransform material, PickupJobHandle job)
		{
			if (material == null || job == null)
			{
				return false;
			}
			PickupWorker pickupWorker = FindAttachableWorker(material);
			if (pickupWorker == null)
			{
				return false;
			}
			pickupWorker.job = job;
			pickupWorker.pickupCommand.pickedUpScreenIcon = job.CarryIcon;
			if (pickupWorker.pickupCommand.isCarrying)
			{
				World.gatUtilities?.SetInstancesScreenIconIndex(pickupWorker.pickupCommand.agentHandles, job.CarryIcon);
			}
			RefreshPrimaryOutline();
			if (pickupWorker.pickupCommand.isCarrying)
			{
				StartDropoff(pickupWorker, pickupWorker.assignment);
			}
			return true;
		}

		public bool CanAssignCompleteJob(IReadOnlyList<RigidTransform> materials, ref int availableAgentCount)
		{
			if (materials == null)
			{
				return false;
			}
			int num = 0;
			for (int i = 0; i < materials.Count; i++)
			{
				RigidTransform rigidTransform = materials[i];
				if (rigidTransform == null)
				{
					return false;
				}
				if (FindAttachableWorker(rigidTransform) == null)
				{
					if (IsRigidAssigned(rigidTransform))
					{
						return false;
					}
					int num2 = GATPickupBehavior.RequiredAgents(rigidTransform.CommandShape);
					if (num2 <= 0)
					{
						return false;
					}
					num += num2;
				}
			}
			if (num > availableAgentCount)
			{
				return false;
			}
			availableAgentCount -= num;
			return true;
		}

		private PickupWorker FindAttachableWorker(RigidTransform material)
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.stopping && pickupWorker.job == null && pickupWorker.dropoffCommand == null && pickupWorker.rigid == material && pickupWorker.pickupCommand != null)
				{
					return pickupWorker;
				}
			}
			return null;
		}

		private bool IsRigidAssigned(RigidTransform rigid)
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.stopping && (pickupWorker.rigid == rigid || pickupWorker.primary?.rigid == rigid))
				{
					return true;
				}
			}
			return false;
		}

		private bool IsPropAssigned(PropChunkManager.PropCollisionInstance prop)
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (!pickupWorker.stopping && pickupWorker.primary != null && pickupWorker.primary.MatchesProp(prop))
				{
					return true;
				}
			}
			return false;
		}

		public int TryClaimNewWorkersForJobs(IReadOnlyList<RigidTransform> materials, IReadOnlyList<PickupJobHandle> jobs)
		{
			if (materials == null || jobs == null || materials.Count != jobs.Count || materials.Count == 0)
			{
				return 0;
			}
			List<PendingClaim> list = new List<PendingClaim>(materials.Count);
			for (int i = 0; i < materials.Count; i++)
			{
				RigidTransform rigidTransform = materials[i];
				PickupJobHandle pickupJobHandle = jobs[i];
				if (!(rigidTransform == null) && pickupJobHandle != null)
				{
					list.Add(new PendingClaim(GATPickupBehavior.RequiredAgents(rigidTransform.CommandShape), ClaimKind.None, new PrimaryTarget(rigidTransform), pickupJobHandle));
				}
			}
			return CreatePickupWorkers(list);
		}

		public void CancelWorkersForJob(PickupJobHandle job, GATGoToAndAct.FailReason reason)
		{
			if (job == null)
			{
				return;
			}
			PickupWorker[] array = _workers.ToArray();
			foreach (PickupWorker pickupWorker in array)
			{
				if (pickupWorker.job == job)
				{
					RigidTransform rigid = pickupWorker.rigid;
					pickupWorker.job = null;
					if (rigid != null)
					{
						FinishPickup(pickupWorker, pickupWorker.assignment, completed: false, reason);
					}
					else
					{
						StopPickupWorker(pickupWorker, disposeBehavior: true);
					}
				}
			}
		}

		public void DetachJob(PickupJobHandle job)
		{
			if (job == null)
			{
				return;
			}
			for (int i = 0; i < _workers.Count; i++)
			{
				if (_workers[i].job == job)
				{
					_workers[i].job = null;
				}
			}
		}

		private Vector3? FindActiveJobHudPosition(bool manualDropoff)
		{
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				PickupJobHandle job = pickupWorker.job;
				if (!pickupWorker.stopping && job != null && (manualDropoff ? job.IsManualDropoff : job.IsWaterCollection))
				{
					return job.HudPosition;
				}
			}
			return null;
		}

		private void RefreshPrimaryOutline()
		{
			_outlineScratch.Clear();
			for (int i = 0; i < _workers.Count; i++)
			{
				PickupWorker pickupWorker = _workers[i];
				if (pickupWorker.stopping || pickupWorker.primary == null)
				{
					continue;
				}
				RigidTransform rigid = pickupWorker.primary.rigid;
				if (!(rigid == null))
				{
					Transform transform = rigid.transform;
					if (!(transform == null))
					{
						CommandVisuals.PrimaryOutlineKind kind = ((pickupWorker.job != null) ? pickupWorker.job.OutlineKind : ((pickupWorker.dropoffCommand != null || (pickupWorker.pickupCommand != null && pickupWorker.pickupCommand.pickedUpScreenIcon == ScreenIcon.DELIVERING)) ? CommandVisuals.PrimaryOutlineKind.Dropoff : CommandVisuals.PrimaryOutlineKind.Primary));
						_outlineScratch.Add(new CommandVisuals.PrimaryOutlineEntry(transform, kind));
					}
				}
			}
			_visuals.RefreshPrimaryOutline(_outlineScratch);
		}

		public void ClearForWorldLoad()
		{
			_primaryClaimPending = false;
			StopAllPickupWorkers();
			ClearSelectedRigids();
			StopContinuousSelection();
			onStateChanged?.Invoke();
		}
	}
}
