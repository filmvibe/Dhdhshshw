using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	[DefaultExecutionOrder(-1000)]
	public class HandService : MonoBehaviour
	{
		[Serializable]
		public class CarrySlot
		{
			public CarryInfo carryInfo;

			public Handle activeInstance = Handle.Null;

			public RigidTransform activeRigid;

			public bool mirrorCarryInfo;
		}

		public enum WorldCarryKind : byte
		{
			Empty = 0,
			GATInstance = 1,
			Rigid = 2
		}

		public struct WorldCarryAssignment
		{
			public WorldCarryKind kind;

			public Handle handle;

			public RigidTransform rigid;
		}

		public struct GrabCandidateData
		{
			public uint candidateData;

			public Vector3 candidateHeadPos;

			public ushort CandidateStableIndex => (ushort)(candidateData & 0xFFFF);

			public Faction CandidateFaction => (Faction)((candidateData >> 16) & 7);

			public bool IsBig => (candidateData & 0x80000) != 0;

			public Handle CandidateHandle
			{
				get
				{
					if (CandidateStableIndex != ushort.MaxValue)
					{
						return new Handle
						{
							stableIndex = CandidateStableIndex
						};
					}
					return Handle.Null;
				}
			}

			public bool IsValid => CandidateStableIndex != ushort.MaxValue;

			public static GrabCandidateData Invalid => new GrabCandidateData
			{
				candidateData = 65535u,
				candidateHeadPos = Vector3.zero
			};
		}

		private struct PendingGrabQuery
		{
			public Vector3 lineStart;

			public Vector3 nearLineEnd;

			public Vector3 farLineEnd;
		}

		private struct TransferPoseOverride
		{
			public Pose pose;

			public bool isCameraLocal;
		}

		[Header("References")]
		[SerializeField]
		protected Camera camera;

		[SerializeField]
		private PlayerController playerController;

		[SerializeField]
		private float farMaxDistance = 50f;

		[Header("GAT Carry Slots")]
		[SerializeField]
		protected CarrySlot handSlot = new CarrySlot();

		[SerializeField]
		private CarrySlot[] carrySlots = Array.Empty<CarrySlot>();

		[Header("Grab Query")]
		[SerializeField]
		private float grabQueryFrequency = 30f;

		[SerializeField]
		private Faction grabFactionFilter = Faction.PASSIVE;

		[Header("Carry Animation")]
		[SerializeField]
		private int grabbedMotionSetIndex = 2;

		[SerializeField]
		private float carryLerpDuration = 0.2f;

		[Header("Throw")]
		[SerializeField]
		private float pullbackStartDuration = 0.3f;

		[SerializeField]
		private float fullPullbackDuration = 1.3f;

		[SerializeField]
		private float maxThrowSpeed = 3f;

		[SerializeField]
		private float throwFOVMultiplier = 1.2f;

		[Header("Rigid Pull")]
		[SerializeField]
		[Min(0f)]
		private float rigidPullStrength = 100f;

		[SerializeField]
		[Min(0f)]
		private float rigidPullDamping = 10f;

		[SerializeField]
		[Min(0f)]
		private float rigidPullBreakForce = 1000f;

		private GrassHarvestController _grassHarvest;

		private bool _grabReadbackPending;

		private PendingGrabQuery _pendingGrabQuery;

		private int _pendingRigidCandidateId = -1;

		private float _pendingRigidCandidateT = float.MaxValue;

		private int _grabQueryVersion;

		private bool _propHoverReadbackPending;

		private int _propHoverQueryVersion;

		private float _nextPropHoverQueryTime;

		private PropChunkManager.PropCollisionInstance[] _propHoverCandidates = Array.Empty<PropChunkManager.PropCollisionInstance>();

		private PropChunkManager.PropCollisionInstance _hoveredProp;

		private readonly List<uint> _propHoverRayCells = new List<uint>(128);

		private readonly HashSet<uint> _propHoverRayCellSet = new HashSet<uint>();

		private Animator activeCarryProxy;

		private float activeCarryProxyYOffset;

		private GrabCandidateData _currentAvailableCandidate = GrabCandidateData.Invalid;

		private bool _hasCurrentAvailableCandidate;

		private RigidTransform _currentAvailableRigid;

		private World.GATInstanceRaycastCandidate _currentDistantHoverCandidate = World.GATInstanceRaycastCandidate.Invalid;

		private float _currentDistantHoverDistance = float.MaxValue;

		private bool _hasCurrentDistantHoverCandidate;

		private World.GATInstanceRaycastCandidate[] _distantHoverCandidateSnapshot = Array.Empty<World.GATInstanceRaycastCandidate>();

		private PendingGrabQuery _distantHoverCandidateQuery;

		private bool _hasDistantHoverCandidateSnapshot;

		private bool _isThrowCharging;

		private float _throwHoldElapsed;

		private float _throwPercent;

		private float _baseFOV;

		private float _nextGrabQueryTime;

		private bool _grabLocked;

		private bool _updateHandCarryTransformWhileGrabLocked;

		private RigidTransform _pulledRigid;

		private Vector3 _pullPointLocal;

		private float _pullRadius;

		private bool _pullOwnsGrabLock;

		private bool _hasLastWorldHit;

		private World.HitInfo _lastWorldHit;

		private bool _crosshairAnchorSuppressed;

		private bool _waterBucketCrosshairActive;

		private readonly float?[] _crosshairRotations = new float?[Enum.GetValues(typeof(CrosshairStyle)).Length];

		private readonly Dictionary<ushort, Coroutine> _transferCoroutines = new Dictionary<ushort, Coroutine>();

		private readonly Dictionary<ushort, TransferPoseOverride> _transferPoseOverrides = new Dictionary<ushort, TransferPoseOverride>();

		private readonly Dictionary<int, Coroutine> _rigidTransferCoroutines = new Dictionary<int, Coroutine>();

		private readonly Dictionary<int, TransferPoseOverride> _rigidTransferPoseOverrides = new Dictionary<int, TransferPoseOverride>();

		public Camera Camera => camera;

		public GrabCandidateData CurrentAvailableCandidate => _currentAvailableCandidate;

		public RigidTransform HandCarriedRigid
		{
			get
			{
				if (handSlot == null)
				{
					return null;
				}
				return handSlot.activeRigid;
			}
		}

		public Animator ActiveCarryProxy => activeCarryProxy;

		public bool HasCarriedGAT
		{
			get
			{
				if (handSlot != null)
				{
					return !handSlot.activeInstance.isNull;
				}
				return false;
			}
		}

		public bool IsHandCarrying => HasHandCarry();

		public bool IsGrabLocked => _grabLocked;

		public float ReachDistance => Mathf.Max(0f, (World.playerController != null) ? World.playerController.ReachDistance : 0f);

		public float FarMaxDistance => farMaxDistance;

		public bool HasLastWorldHit => _hasLastWorldHit;

		public World.HitInfo LastWorldHit => _lastWorldHit;

		public bool CanUseHandPrimary
		{
			get
			{
				if (!_grabLocked)
				{
					if (!HasHandCarry() && (!_hasLastWorldHit || _lastWorldHit.interactivityData == null) && !_hasCurrentAvailableCandidate)
					{
						return _currentAvailableRigid != null;
					}
					return true;
				}
				return HasHandCarry();
			}
		}

		public bool CanUseHandSecondary
		{
			get
			{
				if (!_grabLocked)
				{
					if (!HasHandCarry())
					{
						if (!_isThrowCharging && !HasOccupiedBodyCarry())
						{
							return _currentAvailableRigid != null;
						}
						return true;
					}
					return CanHolsterHandCarry();
				}
				return false;
			}
		}

		public int WorldCarrySlotCount => 1 + ((carrySlots != null) ? carrySlots.Length : 0);

		public event Action<GrabCandidateData> onGrabAvailableChange;

		public event Action<Handle, Handle> onHandGrabChange;

		public event Action<Handle> onGATInstanceGrabbed;

		public event Action<Handle> onGATInstanceReleased;

		public event Action<RigidTransform> onRigidHoverEnter;

		public event Action<RigidTransform> onRigidHoverExit;

		public event Action onWorldHitChanged;

		public event Action onDistantHoverChanged;

		public event Action onPropHoverChanged;

		public event Action<float> onThrowPercent;

		public event Action onHandCarryChanged;

		public event Action<bool> onHolsterChanged;

		public event Action<bool> onThrowCompleted;

		public event Action<RigidTransform> onRigidGrabAttempted;

		public bool IsHandCarryingGAT(Handle handle)
		{
			if (handSlot != null)
			{
				return handSlot.activeInstance == handle;
			}
			return false;
		}

		public bool TryGetHoveredProp(float maxDistance, EnvironmentMesh[] propFilter, float maxSurfaceDistance, out PropChunkManager.PropCollisionInstance prop, out float rayT, out float distanceSq)
		{
			prop = default;
			rayT = float.MaxValue;
			distanceSq = float.MaxValue;
			if (camera == null || maxDistance <= 0f)
			{
				return false;
			}
			Vector3 position = camera.transform.position;
			Vector3 vector = camera.transform.forward * maxDistance;
			Vector3 q = position + vector;
			float magnitude = vector.magnitude;
			float num = float.MaxValue;
			float num2 = float.MaxValue;
			bool flag = false;
			for (int i = 0; i < _propHoverCandidates.Length; i++)
			{
				PropChunkManager.PropCollisionInstance propCollisionInstance = _propHoverCandidates[i];
				if (propCollisionInstance.prop == null || propCollisionInstance.collisionRadius <= 0f || propCollisionInstance.collisionHeight <= 0f || (propFilter != null && Array.IndexOf(propFilter, propCollisionInstance.prop) < 0))
				{
					continue;
				}
				Vector3 q2 = propCollisionInstance.rootPos + Vector3.up * propCollisionInstance.collisionHeight;
				float num3 = Tools.DistanceSqSegmentSegment(position, q, propCollisionInstance.rootPos, q2, out var s, out var _);
				float num4 = propCollisionInstance.collisionRadius + Mathf.Max(0f, maxSurfaceDistance);
				if (!(num3 > num4 * num4))
				{
					float num5 = s * magnitude;
					if (!flag || num5 < num || (Mathf.Approximately(num5, num) && num3 < num2))
					{
						prop = propCollisionInstance;
						num = num5;
						num2 = num3;
						flag = true;
					}
				}
			}
			rayT = (flag ? (num / magnitude) : float.MaxValue);
			distanceSq = num2;
			return flag;
		}

		public bool TryGetHoveredPickupProp(float maxDistance, out PropChunkManager.PropCollisionInstance prop, out RigidTransform pickupPrefab)
		{
			pickupPrefab = null;
			if (!TryGetHoveredProp(maxDistance, null, 0f, out prop, out var _, out var _))
			{
				return false;
			}
			pickupPrefab = ((prop.prop != null) ? prop.prop.pickupRigidPrefab : null);
			if (pickupPrefab != null)
			{
				return pickupPrefab.CommandShape != GATPickupBehavior.CommandShape.NONE;
			}
			return false;
		}

		public void SetGrabLocked(bool locked)
		{
			if (_grabLocked == locked)
			{
				return;
			}
			_grabLocked = locked;
			if (locked)
			{
				if (_isThrowCharging)
				{
					ResetThrowCharge(notifyZero: true);
				}
				_grabReadbackPending = false;
				_grabQueryVersion++;
				ClearAvailableCandidate();
				ClearAvailableRigid();
			}
			UpdateCrosshair();
		}

		public void SetHandCarryTransformUpdateWhileGrabLocked(bool update)
		{
			_updateHandCarryTransformWhileGrabLocked = update;
		}

		public bool IsHoveringTemplate(GATTemplateRanges firstRanges, GATTemplateRanges secondRanges)
		{
			if (World.gat == null || !_hasCurrentAvailableCandidate)
			{
				return false;
			}
			Handle candidateHandle = _currentAvailableCandidate.CandidateHandle;
			if (candidateHandle.isNull || !World.gat.IsHandleValid(candidateHandle))
			{
				return false;
			}
			ushort tgtPhys = World.gat.ResolveHandle(candidateHandle);
			if (!firstRanges.IsWithinRange(tgtPhys))
			{
				return secondRanges.IsWithinRange(tgtPhys);
			}
			return true;
		}

		public bool TryGetWorldCarryAssignment(int slotIndex, out WorldCarryAssignment assignment)
		{
			assignment = new WorldCarryAssignment
			{
				kind = WorldCarryKind.Empty,
				handle = Handle.Null,
				rigid = null
			};
			CarrySlot worldCarrySlot = GetWorldCarrySlot(slotIndex);
			if (worldCarrySlot == null)
			{
				return true;
			}
			if (!worldCarrySlot.activeInstance.isNull)
			{
				assignment.kind = WorldCarryKind.GATInstance;
				assignment.handle = worldCarrySlot.activeInstance;
			}
			else if (worldCarrySlot.activeRigid != null)
			{
				assignment.kind = WorldCarryKind.Rigid;
				assignment.rigid = worldCarrySlot.activeRigid;
			}
			return true;
		}

		public bool RestoreWorldCarryAssignment(int slotIndex, WorldCarryAssignment assignment)
		{
			CarrySlot worldCarrySlot = GetWorldCarrySlot(slotIndex);
			if (worldCarrySlot == null)
			{
				return assignment.kind == WorldCarryKind.Empty;
			}
			Handle activeInstance = worldCarrySlot.activeInstance;
			worldCarrySlot.activeInstance = Handle.Null;
			worldCarrySlot.activeRigid = null;
			if (assignment.kind == WorldCarryKind.GATInstance)
			{
				if (World.gat == null || !World.gat.IsHandleValid(assignment.handle))
				{
					return false;
				}
				worldCarrySlot.activeInstance = assignment.handle;
				ApplyGrabState(assignment.handle);
			}
			else if (assignment.kind == WorldCarryKind.Rigid)
			{
				if (assignment.rigid == null)
				{
					return false;
				}
				worldCarrySlot.activeRigid = assignment.rigid;
				ApplyGrabState(assignment.rigid);
			}
			else if (assignment.kind != WorldCarryKind.Empty)
			{
				return false;
			}
			if (worldCarrySlot == handSlot && activeInstance != worldCarrySlot.activeInstance)
			{
				onHandGrabChange?.Invoke(activeInstance, worldCarrySlot.activeInstance);
			}
			SyncHeavyRigidSprintLimit();
			UpdateCrosshair();
			return true;
		}

		public void ClearForWorldLoad()
		{
			Handle arg = ((handSlot != null) ? handSlot.activeInstance : Handle.Null);
			StopRigidPull();
			_isThrowCharging = false;
			_throwHoldElapsed = 0f;
			SetThrowPercent(0f);
			_grabReadbackPending = false;
			_grabQueryVersion++;
			_pendingRigidCandidateId = -1;
			_pendingRigidCandidateT = float.MaxValue;
			_hasLastWorldHit = false;
			ClearDistantHover();
			ClearDistantHoverCandidateSnapshot();
			ClearAvailableCandidate();
			ClearAvailableRigid();
			_grassHarvest.ClearForWorldLoad();
			foreach (Coroutine value in _transferCoroutines.Values)
			{
				if (value != null)
				{
					StopCoroutine(value);
				}
			}
			_transferCoroutines.Clear();
			_transferPoseOverrides.Clear();
			foreach (Coroutine value2 in _rigidTransferCoroutines.Values)
			{
				if (value2 != null)
				{
					StopCoroutine(value2);
				}
			}
			_rigidTransferCoroutines.Clear();
			_rigidTransferPoseOverrides.Clear();
			if (handSlot != null)
			{
				handSlot.activeInstance = Handle.Null;
				handSlot.activeRigid = null;
			}
			if (carrySlots != null)
			{
				for (int i = 0; i < carrySlots.Length; i++)
				{
					if (carrySlots[i] != null)
					{
						carrySlots[i].activeInstance = Handle.Null;
						carrySlots[i].activeRigid = null;
					}
				}
			}
			if (!arg.isNull)
			{
				onHandGrabChange?.Invoke(arg, Handle.Null);
			}
			SyncHeavyRigidSprintLimit();
			UpdateCrosshair();
		}

		public bool TryGetLastWorldHit(out World.HitInfo hit)
		{
			return TryGetLastWorldHit(farMaxDistance, out hit);
		}

		public bool TryGetLastWorldHit(float maxDistance, out World.HitInfo hit)
		{
			hit = _lastWorldHit;
			if (_hasLastWorldHit)
			{
				return hit.distance <= Mathf.Max(0f, maxDistance);
			}
			return false;
		}

		public void SetCrosshairAnchorSuppressed(bool suppressed)
		{
			_crosshairAnchorSuppressed = suppressed;
		}

		public void SetToolCrosshair(CrosshairStyle style, float? rotationDegrees = 0f)
		{
			if (style >= CrosshairStyle.DEFAULT && (int)style < _crosshairRotations.Length)
			{
				_crosshairRotations[(int)style] = rotationDegrees;
				UpdateCrosshair();
			}
		}

		public void RefreshCrosshair()
		{
			UpdateCrosshair();
		}

		public void ReleaseCarriedRigid(RigidTransform rigid)
		{
			if (!(rigid == null))
			{
				StopTransferForHandle(rigid);
				if (handSlot != null && handSlot.activeRigid == rigid)
				{
					SetHandRigid(null);
				}
				else
				{
					RemoveFromAnyBodySlot(rigid);
				}
			}
		}

		public bool TryReplaceCarriedRigid(RigidTransform source, RigidTransform replacement)
		{
			if (source == null || replacement == null)
			{
				return false;
			}
			if (handSlot != null && handSlot.activeRigid == source)
			{
				if (IsPullingRigid(source))
				{
					StopRigidPull();
				}
				StopTransferForHandle(source);
				handSlot.activeRigid = replacement;
				onHandCarryChanged?.Invoke();
				SyncHeavyRigidSprintLimit();
				UpdateCrosshair();
				return true;
			}
			if (carrySlots == null)
			{
				return false;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && !(carrySlot.activeRigid != source))
				{
					StopTransferForHandle(source);
					carrySlot.activeRigid = replacement;
					SyncHeavyRigidSprintLimit();
					return true;
				}
			}
			return false;
		}

		public bool ReleaseCarriedGAT()
		{
			if (handSlot == null || handSlot.activeInstance.isNull || World.gat == null)
			{
				return false;
			}
			Handle activeInstance = handSlot.activeInstance;
			if (!World.gat.IsHandleValid(activeInstance))
			{
				return false;
			}
			ResetThrowCharge(notifyZero: true);
			StopTransferForHandle(activeInstance);
			SetHandHandle(Handle.Null);
			RestoreAfterDrop(activeInstance, actuallyThrowing: false);
			return true;
		}

		private void Awake()
		{
			_grassHarvest = GetComponent<GrassHarvestController>();
			if (playerController == null)
			{
				playerController = GetComponentInParent<PlayerController>();
			}
			onHandGrabChange += OnHandGrabChange;
			_baseFOV = ((camera != null) ? camera.fieldOfView : 60f);
			onThrowPercent += (float percent) =>
			{
				if ((bool)camera)
				{
					camera.fieldOfView = Mathf.LerpUnclamped(_baseFOV, _baseFOV * throwFOVMultiplier, percent);
				}
			};
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onBeforeRepulsionApplied += PrepareCarriedGATForRepulsion;
				World.gat.onAfterRepulsionApplied += RestoreCarriedGATVisualTransforms;
			}
			onGrabAvailableChange += UpdateCarryCrosshair;
			UpdateCarryCrosshair(_currentAvailableCandidate);
			SyncHeavyRigidSprintLimit();
			_nextGrabQueryTime = 0f;
			_nextPropHoverQueryTime = 0f;
		}

		private void OnDisable()
		{
			StopRigidPull();
			_grabLocked = false;
			_waterBucketCrosshairActive = false;
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onBeforeRepulsionApplied -= PrepareCarriedGATForRepulsion;
				World.gat.onAfterRepulsionApplied -= RestoreCarriedGATVisualTransforms;
			}
			onGrabAvailableChange -= UpdateCarryCrosshair;
			ResetThrowCharge(notifyZero: true);
			_grassHarvest.ClearForWorldLoad();
			ClearAvailableCandidate();
			ClearAvailableRigid();
			_grabReadbackPending = false;
			_grabQueryVersion++;
			_propHoverReadbackPending = false;
			_propHoverQueryVersion++;
			ClearPropHoverCandidates();
			_crosshairAnchorSuppressed = false;
			ResetCrosshairAnchor();
			Array.Clear(_crosshairRotations, 0, _crosshairRotations.Length);
			ClearDistantHover();
			ClearDistantHoverCandidateSnapshot();
			List<Handle> list = CollectAllCarriedHandles();
			for (int i = 0; i < list.Count; i++)
			{
				RestoreAfterDrop(list[i], actuallyThrowing: false);
			}
			List<RigidTransform> list2 = CollectAllCarriedRigids();
			for (int j = 0; j < list2.Count; j++)
			{
				RestoreAfterDrop(list2[j], actuallyThrowing: false);
			}
			SetHandHandle(Handle.Null);
			if (carrySlots != null)
			{
				for (int k = 0; k < carrySlots.Length; k++)
				{
					ClearSlot(carrySlots[k]);
				}
			}
			foreach (Coroutine value in _transferCoroutines.Values)
			{
				if (value != null)
				{
					StopCoroutine(value);
				}
			}
			_transferCoroutines.Clear();
			_transferPoseOverrides.Clear();
			foreach (Coroutine value2 in _rigidTransferCoroutines.Values)
			{
				if (value2 != null)
				{
					StopCoroutine(value2);
				}
			}
			_rigidTransferCoroutines.Clear();
			_rigidTransferPoseOverrides.Clear();
			if (playerController != null && playerController.preventSprinting != null)
			{
				playerController.preventSprinting.Remove(PlayerController.SlowPlayerReasons.HEAVY_RIGID_TRANSFORM);
			}
			World.crosshair?.SetCrosshair(CrosshairStyle.DEFAULT);
		}

		private void LateUpdate()
		{
			SampleWorldRaycast();
			_grassHarvest.UpdateGrassRip();
			if (camera == null || World.gat == null)
			{
				return;
			}
			UpdateThrowCharge();
			_grassHarvest.UpdateGrassAvailability();
			UpdateCrosshair();
			UpdateWaterSurfaceQuery();
			float num = Mathf.Max(0f, grabQueryFrequency);
			if (num <= 0f || Time.time >= _nextPropHoverQueryTime)
			{
				DispatchPropHoverQuery();
				if (num > 0f)
				{
					_nextPropHoverQueryTime = Time.time + 1f / num;
				}
			}
			if (!_grabLocked && !_grassHarvest.IsRipActive && !_grabReadbackPending)
			{
				if (num <= 0f || Time.time >= _nextGrabQueryTime)
				{
					DispatchGrabQuery();
					if (num > 0f)
					{
						_nextGrabQueryTime = Time.time + 1f / num;
					}
				}
			}
			else if (!_grabLocked && HasHandCarry())
			{
				_nextGrabQueryTime = 0f;
			}
			ApplyCarriedTransforms();
			SyncCrosshairAnchorToHandCarry();
			SyncLod0ModelToHandCarry();
		}

		private void FixedUpdate()
		{
			ApplyRigidPullForce();
		}

		private void DispatchPropHoverQuery()
		{
			if (_propHoverReadbackPending)
			{
				return;
			}
			if (World.propChunkManager == null)
			{
				ClearPropHoverCandidates();
				return;
			}
			ToolUtil.BuildRayCells(camera.transform.position, camera.transform.forward, farMaxDistance, _propHoverRayCells, _propHoverRayCellSet);
			if (_propHoverRayCells.Count == 0)
			{
				ClearPropHoverCandidates();
				return;
			}
			_propHoverReadbackPending = true;
			int queryVersion = _propHoverQueryVersion;
			World.propChunkManager.GetPropCollisionInstances(_propHoverRayCells, (PropChunkManager.PropCollisionInstance[] candidates) =>
			{
				OnPropHoverReadback(candidates, queryVersion);
			});
		}

		private void OnPropHoverReadback(PropChunkManager.PropCollisionInstance[] candidates, int queryVersion)
		{
			if (!(this == null) && queryVersion == _propHoverQueryVersion && base.isActiveAndEnabled)
			{
				_propHoverReadbackPending = false;
				_propHoverCandidates = candidates ?? Array.Empty<PropChunkManager.PropCollisionInstance>();
				bool flag = TryGetHoveredProp(farMaxDistance, null, 0f, out var prop, out var _, out var _);
				bool num = _hoveredProp.prop != null != flag || (flag && (_hoveredProp.worldX != prop.worldX || _hoveredProp.worldZ != prop.worldZ));
				_hoveredProp = (flag ? prop : default(PropChunkManager.PropCollisionInstance));
				if (num)
				{
					onPropHoverChanged?.Invoke();
				}
			}
		}

		private void ClearPropHoverCandidates()
		{
			_propHoverCandidates = Array.Empty<PropChunkManager.PropCollisionInstance>();
			ClearHoveredProp();
		}

		private void ClearHoveredProp()
		{
			if (!(_hoveredProp.prop == null))
			{
				_hoveredProp = default;
				onPropHoverChanged?.Invoke();
			}
		}

		private void OnHandGrabChange(Handle oldHandle, Handle newHandle)
		{
			SetActiveCarryProxy(animatorPrefab: (((bool)World.gat && !newHandle.isNull) ? World.gat.GetTemplateFromHandle(newHandle) : null)?.carryProxy, sourceHandle: newHandle);
		}

		private void SetActiveCarryProxy(Handle sourceHandle, Animator animatorPrefab)
		{
			World.gat?.SetActiveHideHandle(animatorPrefab ? sourceHandle : Handle.Null);
			if ((bool)activeCarryProxy)
			{
				UnityEngine.Object.Destroy(activeCarryProxy.gameObject);
				activeCarryProxy = null;
			}
			if ((bool)animatorPrefab)
			{
				activeCarryProxy = UnityEngine.Object.Instantiate(animatorPrefab);
				activeCarryProxyYOffset = activeCarryProxy.transform.position.y;
			}
		}

		private void SampleWorldRaycast()
		{
			bool hasLastWorldHit = _hasLastWorldHit;
			World.HitInfo lastWorldHit = _lastWorldHit;
			bool flag = _hasCurrentDistantHoverCandidate && IsDistantHoverUnblocked(_currentDistantHoverDistance);
			_hasLastWorldHit = false;
			_lastWorldHit = default;
			if (camera == null || World.Instance == null)
			{
				if (hasLastWorldHit)
				{
					onWorldHitChanged?.Invoke();
				}
				return;
			}
			_hasLastWorldHit = World.Raycast(camera.transform.position, camera.transform.forward, farMaxDistance, out _lastWorldHit, CPUCollisionMask.DEFAULT | CPUCollisionMask.GAT_STATION);
			bool flag2 = _hasCurrentDistantHoverCandidate && IsDistantHoverUnblocked(_currentDistantHoverDistance);
			if (HasWorldHitChanged(hasLastWorldHit, lastWorldHit) || flag != flag2)
			{
				onWorldHitChanged?.Invoke();
			}
		}

		private bool HasWorldHitChanged(bool previousHasWorldHit, World.HitInfo previousWorldHit)
		{
			if (previousHasWorldHit != _hasLastWorldHit)
			{
				return true;
			}
			if (!previousHasWorldHit)
			{
				return false;
			}
			if (previousWorldHit.interactivityData == _lastWorldHit.interactivityData && previousWorldHit.blockId == _lastWorldHit.blockId && previousWorldHit.rigidId == _lastWorldHit.rigidId && previousWorldHit.boxId == _lastWorldHit.boxId && previousWorldHit.cpuCollisionType == _lastWorldHit.cpuCollisionType)
			{
				return Vector3Int.FloorToInt(previousWorldHit.point) != Vector3Int.FloorToInt(_lastWorldHit.point);
			}
			return true;
		}

		public virtual void UseHandPrimary(bool started)
		{
			if (_grabLocked)
			{
				if (!started && HasCarriedGAT)
				{
					ReleaseCarriedGAT();
				}
				else if (!started && IsPullingRigid((handSlot != null) ? handSlot.activeRigid : null))
				{
					ReleaseCarriedRigid(handSlot.activeRigid);
				}
			}
			else
			{
				if (started && PlayerController.showCursor.value)
				{
					return;
				}
				if (started)
				{
					if (TryConvertCurrentTarget())
					{
						return;
					}
					if (_hasLastWorldHit && _lastWorldHit.interactivityData != null)
					{
						WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
						if ((object)waterWellLogicManager != null && waterWellLogicManager.TryFillPlayerBucket(_lastWorldHit.interactivityData))
						{
							return;
						}
					}
					WaterWellLogicManager waterWellLogicManager2 = World.waterWellLogicManager;
					if ((object)waterWellLogicManager2 != null && waterWellLogicManager2.TryFillPlayerBucket())
					{
						return;
					}
					if (HasHandCarry())
					{
						_isThrowCharging = true;
						_throwHoldElapsed = 0f;
						SetThrowPercent(0f);
						UpdateCrosshair();
						return;
					}
					if (_hasLastWorldHit && _lastWorldHit.interactivityData != null)
					{
						World.buildPartManager?.Interact(_lastWorldHit.interactivityData);
						return;
					}
					if (_currentAvailableRigid != null)
					{
						RigidTransform currentAvailableRigid = _currentAvailableRigid;
						if (currentAvailableRigid == null)
						{
							ClearAvailableRigid();
						}
						else
						{
							GrabRigid(currentAvailableRigid, (_lastWorldHit.rigidId == currentAvailableRigid.id) ? new Vector3?(_lastWorldHit.point) : ((Vector3?)null));
						}
						return;
					}
					if (World.gat != null && _hasCurrentAvailableCandidate)
					{
						Handle candidateHandle = _currentAvailableCandidate.CandidateHandle;
						if (World.gat.IsHandleValid(candidateHandle))
						{
							GrabHandle(candidateHandle);
							return;
						}
						ClearAvailableCandidate();
					}
					if (_grassHarvest.TryBeginGrassRip())
					{
						return;
					}
				}
				if (_grassHarvest.IsRipActive)
				{
					_grassHarvest.CancelGrassRip();
				}
				else
				{
					if (!_isThrowCharging)
					{
						return;
					}
					Handle handle = ((handSlot != null) ? handSlot.activeInstance : Handle.Null);
					RigidTransform rigidTransform = ((handSlot != null) ? handSlot.activeRigid : null);
					float throwPercent = _throwPercent;
					ResetThrowCharge(notifyZero: true);
					if (World.gat != null && World.gat.IsHandleValid(handle))
					{
						StopTransferForHandle(handle);
						SetHandHandle(Handle.Null);
						RestoreAfterDrop(handle, throwPercent > 0f);
						if (throwPercent > 0f)
						{
							World.soundManager?.PlayAudioGroup(World.gat?.GetTemplateFromHandle(handle)?.throwAudioGroup);
						}
						float t = ((throwPercent > 0f) ? Tools.GetClampedRatio(-0.1f, 0.2f, camera.transform.forward.y) : 0f);
						Quaternion a = Tools.SafeLookRotation(Tools.FlatForward(-camera.transform.forward), Vector3.up);
						Quaternion b = Tools.SafeLookRotation((camera.transform.forward.y > 0.75f) ? (-camera.transform.forward) : camera.transform.forward, camera.transform.up);
						Quaternion q = Quaternion.Slerp(a, b, t);
						Vector3? vector = (TryGetHandleWorldPose(handle, out var worldPose) ? new Vector3?(worldPose.position) : ((Vector3?)null));
						if (vector.HasValue)
						{
							Matrix4x4 matrix = Matrix4x4.TRS(vector.Value, q, Vector3.one);
							World.gat.SetInstanceMatrix(handle, matrix);
						}
						Vector3 vector2 = ((camera != null) ? camera.transform.forward : Vector3.forward);
						World.gat.SetInstanceVelocity(handle, vector2 * (throwPercent * maxThrowSpeed));
						onThrowCompleted?.Invoke(throwPercent > 0f);
					}
					else if (handle.isNull && !(rigidTransform == null))
					{
						StopTransferForHandle(rigidTransform);
						SetHandRigid(null);
						RestoreAfterDrop(rigidTransform, throwPercent > 0f);
						if (throwPercent > 0f)
						{
							float clampedRatio = Tools.GetClampedRatio(-0.1f, 0.2f, camera.transform.forward.y);
							Quaternion a2 = Tools.SafeLookRotation(Tools.FlatForward(-camera.transform.forward), Vector3.up);
							Quaternion b2 = Tools.SafeLookRotation((camera.transform.forward.y > 0.75f) ? (-camera.transform.forward) : camera.transform.forward, camera.transform.up);
							Quaternion rotation = Quaternion.Slerp(a2, b2, clampedRatio);
							rigidTransform.rotation = rotation;
							Vector3 vector3 = ((camera != null) ? camera.transform.forward : Vector3.forward) * (throwPercent * maxThrowSpeed);
							rigidTransform.SetLinearVelocity(vector3);
							SetRigidProxyPoseAndVelocity(rigidTransform, vector3);
						}
						onThrowCompleted?.Invoke(throwPercent > 0f);
					}
				}
			}
		}

		public virtual void UseHandSecondary(bool started)
		{
			if (!started || _grabLocked)
			{
				return;
			}
			if (_isThrowCharging)
			{
				ResetThrowCharge(notifyZero: true);
				UpdateCrosshair();
				return;
			}
			if (HasHandCarry())
			{
				CarrySlot carrySlot = FindFirstAvailableBodySlot();
				if (carrySlot != null)
				{
					if (!handSlot.activeInstance.isNull)
					{
						Handle activeInstance = handSlot.activeInstance;
						TransferBetweenSlots(handSlot, carrySlot, activeInstance);
						onHolsterChanged?.Invoke(obj: true);
					}
					else if (handSlot.activeRigid != null && !(handSlot.activeRigid.HolsterCarryInfo == null))
					{
						RigidTransform activeRigid = handSlot.activeRigid;
						TransferBetweenSlots(handSlot, carrySlot, activeRigid);
						ApplyGrabState(activeRigid);
						onHolsterChanged?.Invoke(obj: true);
					}
				}
				return;
			}
			CarrySlot carrySlot2 = FindFirstOccupiedBodySlot();
			if (carrySlot2 != null && !carrySlot2.activeInstance.isNull)
			{
				Handle activeInstance2 = carrySlot2.activeInstance;
				TransferBetweenSlots(carrySlot2, handSlot, activeInstance2);
				ApplyGrabState(activeInstance2);
				onHolsterChanged?.Invoke(obj: false);
			}
			else if (carrySlot2 != null && carrySlot2.activeRigid != null && carrySlot2.activeRigid.HandCarryInfo != null)
			{
				RigidTransform activeRigid2 = carrySlot2.activeRigid;
				TransferBetweenSlots(carrySlot2, handSlot, activeRigid2);
				ApplyGrabState(activeRigid2);
				onHolsterChanged?.Invoke(obj: false);
			}
			else if (_currentAvailableRigid != null)
			{
				RigidTransform currentAvailableRigid = _currentAvailableRigid;
				GATRigidTransformConversion gatRigidTransformConversion = World.gatRigidTransformConversion;
				if (gatRigidTransformConversion != null && gatRigidTransformConversion.ConvertToHandle(currentAvailableRigid))
				{
					ClearAvailableRigid();
					ClearAvailableCandidate();
				}
				else
				{
					NotifyPlayerHandSecondary(currentAvailableRigid);
				}
			}
		}

		private void ApplyGrabState(Handle handle)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return;
			}
			onGATInstanceGrabbed?.Invoke(handle);
			if (!_grabLocked && World.gatAnimationManager != null)
			{
				ushort num = World.gat.ResolveHandle(handle);
				if (num < ushort.MaxValue)
				{
					int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(num);
					if (templateIndexFromPhysical >= 0)
					{
						World.gatAnimationManager.SetInstanceMotionSets(new Handle[1] { handle }, grabbedMotionSetIndex, templateIndexFromPhysical, alsoAssignIdleAsAnimation: true);
					}
				}
			}
			if (!_grabLocked)
			{
				World.gat.SetInstanceFlag(handle, GAT.InstanceFlags.Collision, enable: false);
			}
			World.gatSightBehavior?.SetLookTarget(new Handle[1] { handle }, Handle.Null, null);
		}

		private void GrabHandle(Handle handle)
		{
			RemoveFromAnyBodySlot(handle);
			SetHandHandle(handle);
			World.soundManager?.PlayAudioGroup(World.gat?.GetTemplateFromHandle(handle)?.pickupAudioGroup);
			if (TryGetHandleWorldPose(handle, out var worldPose))
			{
				Pose fromCameraLocalPose = WorldToCameraLocalPose(worldPose);
				Pose cameraLocalPose = GetCameraLocalPose(handSlot, null);
				StartTransferAnimation(handle, fromCameraLocalPose, cameraLocalPose, easeIn: false);
			}
			ApplyGrabState(handle);
			ClearAvailableCandidate();
			ClearAvailableRigid();
		}

		private void GrabRigid(RigidTransform rigid, Vector3? grabPoint)
		{
			if (!(rigid == null) && !_grabLocked)
			{
				onRigidGrabAttempted?.Invoke(rigid);
				RemoveFromAnyBodySlot(rigid);
				SetHandRigid(rigid);
				if (rigid.HandCarryInfo != null && TryGetRigidWorldPose(rigid, out var worldPose))
				{
					Pose fromCameraLocalPose = WorldToCameraLocalPose(worldPose);
					Pose cameraLocalPose = GetCameraLocalPose(handSlot, rigid.HandCarryInfo);
					StartTransferAnimation(rigid, fromCameraLocalPose, cameraLocalPose, easeIn: false);
				}
				ApplyGrabState(rigid, grabPoint);
				NotifyPlayerGrabbed(rigid);
				ClearAvailableRigid();
				ClearAvailableCandidate();
			}
		}

		private void ApplyGrabState(RigidTransform rigid, Vector3? grabPoint = null)
		{
			if (rigid == null)
			{
				return;
			}
			if (handSlot != null && handSlot.activeRigid == rigid && rigid.HandCarryInfo == null)
			{
				rigid.NotifyGrabbed();
				BeginRigidPull(rigid, grabPoint);
				if (TryGetRigidProxyHandle(rigid, out var proxyHandle))
				{
					ApplyGrabState(proxyHandle);
				}
			}
			else
			{
				rigid.SetCarriedState(carried: true);
				if (TryGetRigidProxyHandle(rigid, out var proxyHandle2))
				{
					ApplyGrabState(proxyHandle2);
				}
			}
		}

		private static IPlayerCarriable GetPlayerCarriable(RigidTransform rigid)
		{
			if (!(rigid != null))
			{
				return null;
			}
			return rigid.GetComponent<IPlayerCarriable>();
		}

		private static void NotifyPlayerGrabbed(RigidTransform rigid)
		{
			GetPlayerCarriable(rigid)?.OnPlayerGrabbed();
		}

		private static void NotifyPlayerDropped(RigidTransform rigid)
		{
			GetPlayerCarriable(rigid)?.OnPlayerDropped();
		}

		private static void NotifyHolstered(RigidTransform rigid, bool rightSide)
		{
			GetPlayerCarriable(rigid)?.OnHolstered(rightSide);
		}

		private static void NotifyUnholstered(RigidTransform rigid)
		{
			GetPlayerCarriable(rigid)?.OnUnholstered();
		}

		private static void NotifyPlayerHandSecondary(RigidTransform rigid)
		{
			GetPlayerCarriable(rigid)?.OnHandSecondary();
		}

		private void RestoreAfterDrop(Handle handle, bool actuallyThrowing)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return;
			}
			World.fakeGATManager?.ClearImmediatePose(handle);
			if (!_grabLocked)
			{
				World.gat.SetInstanceFlag(handle, GAT.InstanceFlags.Collision, enable: true);
				ushort physicalIndex = World.gat.ResolveHandle(handle);
				int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(physicalIndex);
				if (templateIndexFromPhysical >= 0)
				{
					World.gatAnimationManager?.SetInstanceMotionSets(new Handle[1] { handle }, 0, templateIndexFromPhysical, !actuallyThrowing);
					if (actuallyThrowing)
					{
						GATAnimationManager gatAnimationManager = World.gatAnimationManager;
						if ((object)gatAnimationManager != null)
						{
							Handle[] handles = new Handle[1] { handle };
							Template templateHint = World.gat?.GetTemplate(templateIndexFromPhysical);
							gatAnimationManager.PlayAnimations(handles, AnimationEnum.THROW, null, filterOnlyWhenIdling: false, null, templateHint);
						}
					}
				}
			}
			onGATInstanceReleased?.Invoke(handle);
		}

		private void RestoreAfterDrop(RigidTransform rigid, bool actuallyThrowing)
		{
			if (!(rigid == null))
			{
				if (IsPullingRigid(rigid))
				{
					StopRigidPull();
				}
				rigid.SetCarriedState(carried: false);
				if (TryGetRigidProxyHandle(rigid, out var proxyHandle))
				{
					RestoreAfterDrop(proxyHandle, actuallyThrowing);
				}
				if (!actuallyThrowing)
				{
					rigid.ZeroVelocities();
				}
				NotifyPlayerDropped(rigid);
			}
		}

		private static bool TryGetRigidProxyHandle(RigidTransform rigid, out Handle proxyHandle)
		{
			proxyHandle = ((rigid != null) ? rigid.FakeGATHandle : Handle.Null);
			if (World.gat != null)
			{
				return World.gat.IsHandleValid(proxyHandle);
			}
			return false;
		}

		private void DispatchGrabQuery()
		{
			if (!(camera == null) && !(World.gat == null))
			{
				_pendingRigidCandidateId = -1;
				_pendingRigidCandidateT = float.MaxValue;
				if (TryGetLastWorldHit(ReachDistance, out var hit) && hit.rigidId.HasValue)
				{
					_pendingRigidCandidateId = hit.rigidId.Value;
					_pendingRigidCandidateT = hit.distance;
				}
				Vector3 position = camera.transform.position;
				_pendingGrabQuery = new PendingGrabQuery
				{
					lineStart = position,
					nearLineEnd = position + camera.transform.forward * ReachDistance,
					farLineEnd = position + camera.transform.forward * farMaxDistance
				};
				_grabReadbackPending = true;
				int queryVersion = _grabQueryVersion;
				if (!World.RaycastGATInstances(position, camera.transform.forward, farMaxDistance, (World.GATInstanceRaycastCandidate[] candidates) =>
				{
					OnGrabReadback(candidates, queryVersion);
				}))
				{
					OnGrabReadback(Array.Empty<World.GATInstanceRaycastCandidate>(), queryVersion);
				}
			}
		}

		private void OnGrabReadback(World.GATInstanceRaycastCandidate[] candidates, int queryVersion)
		{
			if (this == null || queryVersion != _grabQueryVersion || !base.isActiveAndEnabled)
			{
				return;
			}
			_grabReadbackPending = false;
			_distantHoverCandidateSnapshot = candidates ?? Array.Empty<World.GATInstanceRaycastCandidate>();
			_distantHoverCandidateQuery = _pendingGrabQuery;
			_hasDistantHoverCandidateSnapshot = true;
			UpdateDistantHover(candidates);
			if (World.isShuttingDown)
			{
				ClearAvailableCandidate();
				ClearAvailableRigid();
				return;
			}
			if (World.gat == null)
			{
				ClearDistantHover();
				ClearAvailableCandidate();
				if (_pendingRigidCandidateId >= 0 && RigidTransform.TryGetById(_pendingRigidCandidateId, out var rigid))
				{
					SetAvailableRigid(rigid);
				}
				else
				{
					ClearAvailableRigid();
				}
				return;
			}
			Vector3 lineStart = _pendingGrabQuery.lineStart + Vector3.down * 0.01f;
			bool hasHandCarry = HasHandCarry();
			GATRigidTransformConversion conversion = World.gatRigidTransformConversion;
			bool flag = World.TryFindClosestGATInstanceCandidate(candidates, lineStart, _pendingGrabQuery.nearLineEnd, Handle.Null, (World.GATInstanceRaycastCandidate candidate) =>
			{
				if (candidate.Faction != Faction.UNUSED_1)
				{
					bool num;
					if (!hasHandCarry)
					{
						num = (int)candidate.Faction <= (int)grabFactionFilter;
					}
					else
					{
						if (!(conversion != null))
						{
							goto IL_0067;
						}
						num = conversion.CanTieUp(candidate.Handle, HandCarriedRigid);
					}
					if (num)
					{
						return IsGATCandidateVisible(candidate);
					}
				}
				goto IL_0067;
				IL_0067:
				return false;
			}, null, out var closest, out var distance);
			GrabCandidateData availableCandidate = (flag ? new GrabCandidateData
			{
				candidateData = closest.candidateData,
				candidateHeadPos = closest.candidateHeadPos
			} : GrabCandidateData.Invalid);
			if (HasHandCarry())
			{
				if (flag)
				{
					SetAvailableCandidate(availableCandidate);
				}
				else
				{
					ClearAvailableCandidate();
				}
				ClearAvailableRigid();
				return;
			}
			RigidTransform rigid2 = null;
			if (_pendingRigidCandidateId >= 0 && RigidTransform.TryGetById(_pendingRigidCandidateId, out rigid2) && (!availableCandidate.IsValid || _pendingRigidCandidateT <= distance))
			{
				ClearAvailableCandidate();
				SetAvailableRigid(rigid2);
			}
			else if (availableCandidate.IsValid)
			{
				SetAvailableCandidate(availableCandidate);
				ClearAvailableRigid();
			}
			else
			{
				ClearAvailableCandidate();
				ClearAvailableRigid();
			}
		}

		private void UpdateDistantHover(World.GATInstanceRaycastCandidate[] candidates)
		{
			bool flag = false;
			World.GATInstanceRaycastCandidate closest = World.GATInstanceRaycastCandidate.Invalid;
			float distance = float.MaxValue;
			if (World.gat != null && !HasHandCarry())
			{
				Handle excludedHandle = ((World.playerController != null) ? World.playerController.PossessedHandle : Handle.Null);
				flag = World.TryFindClosestGATInstanceCandidate(candidates, _pendingGrabQuery.lineStart, _pendingGrabQuery.farLineEnd, excludedHandle, null, null, out closest, out distance);
			}
			bool num = _hasCurrentDistantHoverCandidate != flag || (flag && _currentDistantHoverCandidate.Handle != closest.Handle);
			_currentDistantHoverCandidate = (flag ? closest : World.GATInstanceRaycastCandidate.Invalid);
			_currentDistantHoverDistance = (flag ? distance : float.MaxValue);
			_hasCurrentDistantHoverCandidate = flag;
			if (num)
			{
				onDistantHoverChanged?.Invoke();
			}
			UpdateCrosshair();
		}

		public bool TryGetDistantHoverHandle(out Handle targetHandle, out Vector3 lastKnownTargetPosHint, out float targetDistance, Func<World.GATInstanceRaycastCandidate, bool> candidateFilter = null)
		{
			targetHandle = Handle.Null;
			lastKnownTargetPosHint = Vector3.zero;
			targetDistance = float.MaxValue;
			if (!_hasCurrentDistantHoverCandidate || World.gat == null || !World.gat.IsHandleValid(_currentDistantHoverCandidate.Handle) || (candidateFilter != null && !candidateFilter(_currentDistantHoverCandidate)) || !IsDistantHoverUnblocked(_currentDistantHoverDistance))
			{
				return false;
			}
			targetHandle = _currentDistantHoverCandidate.Handle;
			lastKnownTargetPosHint = _currentDistantHoverCandidate.candidateHeadPos;
			targetDistance = _currentDistantHoverDistance;
			return true;
		}

		public bool TryGetNextDistantHoverHandle(ISet<Handle> excludedTargets, out Handle targetHandle, out Vector3 lastKnownTargetPosHint, Func<World.GATInstanceRaycastCandidate, bool> candidateFilter = null)
		{
			targetHandle = Handle.Null;
			lastKnownTargetPosHint = Vector3.zero;
			if (!_hasDistantHoverCandidateSnapshot || World.gat == null || HasHandCarry())
			{
				return false;
			}
			Handle excludedHandle = ((playerController != null) ? playerController.PossessedHandle : Handle.Null);
			if (!World.TryFindClosestGATInstanceCandidate(_distantHoverCandidateSnapshot, _distantHoverCandidateQuery.lineStart, _distantHoverCandidateQuery.farLineEnd, excludedHandle, (World.GATInstanceRaycastCandidate candidate) => (candidateFilter == null || candidateFilter(candidate)) && (excludedTargets == null || !excludedTargets.Contains(candidate.Handle)) && IsGATCandidateVisible(candidate, _distantHoverCandidateQuery.lineStart), null, out var closest, out var _))
			{
				return false;
			}
			targetHandle = closest.Handle;
			lastKnownTargetPosHint = closest.candidateHeadPos;
			return true;
		}

		private bool IsDistantHoverUnblocked(float targetDistance)
		{
			if (_hasLastWorldHit)
			{
				return _lastWorldHit.distance + 0.01f >= targetDistance;
			}
			return true;
		}

		private void ClearDistantHover()
		{
			bool hasCurrentDistantHoverCandidate = _hasCurrentDistantHoverCandidate;
			_currentDistantHoverCandidate = World.GATInstanceRaycastCandidate.Invalid;
			_currentDistantHoverDistance = float.MaxValue;
			_hasCurrentDistantHoverCandidate = false;
			if (hasCurrentDistantHoverCandidate)
			{
				onDistantHoverChanged?.Invoke();
			}
		}

		private void ClearDistantHoverCandidateSnapshot()
		{
			_distantHoverCandidateSnapshot = Array.Empty<World.GATInstanceRaycastCandidate>();
			_distantHoverCandidateQuery = default;
			_hasDistantHoverCandidateSnapshot = false;
		}

		private bool IsGATCandidateVisible(World.GATInstanceRaycastCandidate candidate)
		{
			Vector3 sourcePosition = ((camera != null) ? camera.transform.position : _pendingGrabQuery.lineStart);
			return IsGATCandidateVisible(candidate, sourcePosition);
		}

		private static bool IsGATCandidateVisible(World.GATInstanceRaycastCandidate candidate, Vector3 sourcePosition)
		{
			Vector3 vector = sourcePosition - candidate.candidateHeadPos;
			float magnitude = vector.magnitude;
			World.HitInfo hitInfo;
			if (!(magnitude <= 0.0001f))
			{
				return !World.Raycast(candidate.candidateHeadPos, vector / magnitude, magnitude, out hitInfo, CPUCollisionMask.DEFAULT);
			}
			return true;
		}

		private void SetAvailableCandidate(GrabCandidateData candidate)
		{
			bool num = !_hasCurrentAvailableCandidate || _currentAvailableCandidate.CandidateStableIndex != candidate.CandidateStableIndex;
			_currentAvailableCandidate = candidate;
			_hasCurrentAvailableCandidate = true;
			if (num)
			{
				onGrabAvailableChange?.Invoke(candidate);
			}
		}

		private void SetAvailableRigid(RigidTransform rigid)
		{
			if (!(_currentAvailableRigid == rigid))
			{
				RigidTransform currentAvailableRigid = _currentAvailableRigid;
				_currentAvailableRigid = rigid;
				if (currentAvailableRigid != null)
				{
					onRigidHoverExit?.Invoke(currentAvailableRigid);
				}
				if (rigid != null)
				{
					onRigidHoverEnter?.Invoke(rigid);
				}
				UpdateCrosshair();
			}
		}

		private void ClearAvailableCandidate()
		{
			if (_hasCurrentAvailableCandidate)
			{
				_hasCurrentAvailableCandidate = false;
				_currentAvailableCandidate = GrabCandidateData.Invalid;
				onGrabAvailableChange?.Invoke(_currentAvailableCandidate);
			}
		}

		private void ClearAvailableRigid()
		{
			if (!(_currentAvailableRigid == null))
			{
				RigidTransform currentAvailableRigid = _currentAvailableRigid;
				_currentAvailableRigid = null;
				onRigidHoverExit?.Invoke(currentAvailableRigid);
				UpdateCrosshair();
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (!handle.isNull && _hasCurrentAvailableCandidate && _currentAvailableCandidate.CandidateHandle == handle)
			{
				ClearAvailableCandidate();
			}
			if (!handle.isNull && _hasCurrentDistantHoverCandidate && _currentDistantHoverCandidate.Handle == handle)
			{
				ClearDistantHover();
				UpdateCrosshair();
			}
			if (handle.isNull)
			{
				return;
			}
			if (handSlot.activeInstance == handle)
			{
				SetHandHandle(Handle.Null);
				if (_isThrowCharging)
				{
					ResetThrowCharge(notifyZero: true);
				}
			}
			if (carrySlots != null)
			{
				for (int i = 0; i < carrySlots.Length; i++)
				{
					if (carrySlots[i] != null && carrySlots[i].activeInstance == handle)
					{
						ClearSlot(carrySlots[i]);
					}
				}
			}
			if (_transferCoroutines.TryGetValue(handle.stableIndex, out var value) && value != null)
			{
				StopCoroutine(value);
			}
			_transferCoroutines.Remove(handle.stableIndex);
			_transferPoseOverrides.Remove(handle.stableIndex);
		}

		private void ApplyCarriedTransforms()
		{
			ApplySlotTransform(handSlot);
			if (carrySlots != null)
			{
				for (int i = 0; i < carrySlots.Length; i++)
				{
					ApplySlotTransform(carrySlots[i]);
				}
			}
		}

		private bool IsPullingRigid(RigidTransform rigid)
		{
			if (rigid != null && _pulledRigid == rigid && handSlot != null)
			{
				return handSlot.activeRigid == rigid;
			}
			return false;
		}

		private void ApplyRigidPullForce()
		{
			RigidTransform pulledRigid = _pulledRigid;
			if (!IsPullingRigid(pulledRigid) || camera == null || World.box3DManager == null)
			{
				return;
			}
			Vector3 vector = pulledRigid.position + pulledRigid.rotation * _pullPointLocal;
			Vector3 vector2 = camera.transform.position - vector;
			float magnitude = vector2.magnitude;
			float num = magnitude - _pullRadius;
			if (num <= 0f || magnitude <= 1E-05f)
			{
				return;
			}
			Vector3 vector3 = vector2 / magnitude;
			float num2 = Vector3.Dot(pulledRigid.LinearVelocity, vector3);
			float num3 = num * rigidPullStrength - num2 * rigidPullDamping;
			if (!(num3 <= 0f))
			{
				if (rigidPullBreakForce > 0f && num3 > rigidPullBreakForce)
				{
					ReleaseCarriedRigid(pulledRigid);
				}
				else
				{
					World.box3DManager.ApplyBoxForceAtPoint(pulledRigid.id, vector3 * num3, vector);
				}
			}
		}

		private void BeginRigidPull(RigidTransform rigid, Vector3? grabPoint)
		{
			if (!(rigid == null) && !(_pulledRigid == rigid))
			{
				if (_pulledRigid != null)
				{
					StopRigidPull();
				}
				Vector3 vector = grabPoint ?? rigid.position;
				_pulledRigid = rigid;
				_pullPointLocal = Quaternion.Inverse(rigid.rotation) * (vector - rigid.position);
				_pullRadius = Vector3.Distance((camera != null) ? camera.transform.position : vector, vector);
				_pullOwnsGrabLock = !_grabLocked;
				rigid.SetCarriedState(carried: false);
				rigid.SetFrozen(value: false);
				if (_pullOwnsGrabLock)
				{
					SetGrabLocked(locked: true);
				}
				SyncHeavyRigidSprintLimit();
			}
		}

		private void StopRigidPull()
		{
			if (!(_pulledRigid == null))
			{
				bool pullOwnsGrabLock = _pullOwnsGrabLock;
				_pulledRigid = null;
				_pullPointLocal = Vector3.zero;
				_pullRadius = 0f;
				_pullOwnsGrabLock = false;
				SyncHeavyRigidSprintLimit();
				if (pullOwnsGrabLock)
				{
					SetGrabLocked(locked: false);
				}
			}
		}

		private void PrepareCarriedGATForRepulsion()
		{
			if (playerController == null || !playerController.IsPossessing || World.gat == null)
			{
				return;
			}
			Vector3 cachedInstancePosition = playerController.CachedInstancePosition;
			cachedInstancePosition.y += 0.001f;
			PrepareCarriedGATForRepulsion(handSlot, cachedInstancePosition);
			if (carrySlots != null)
			{
				for (int i = 0; i < carrySlots.Length; i++)
				{
					PrepareCarriedGATForRepulsion(carrySlots[i], cachedInstancePosition);
				}
			}
		}

		private void PrepareCarriedGATForRepulsion(CarrySlot slot, Vector3 playerPosition)
		{
			if (TryGetCarriedGATVisualPose(slot, out var handle, out var _))
			{
				World.gat.InsertIntoRepulsionField(handle, playerPosition);
			}
		}

		private void RestoreCarriedGATVisualTransforms()
		{
			ApplyCarriedTransforms();
		}

		private void ApplySlotTransform(CarrySlot slot)
		{
			if (slot == null || camera == null)
			{
				return;
			}
			Handle handle;
			Pose pose;
			if (slot.activeRigid != null)
			{
				RigidTransform activeRigid = slot.activeRigid;
				if (activeRigid == null)
				{
					ClearSlot(slot);
					SyncHeavyRigidSprintLimit();
					return;
				}
				if (IsPullingRigid(activeRigid))
				{
					ApplyRigidProxyPose(activeRigid, new Pose(activeRigid.position, activeRigid.rotation));
					return;
				}
				Pose targetPose = ((!_rigidTransferPoseOverrides.TryGetValue(activeRigid.id, out var value)) ? GetWorldPose(slot, GetRigidCarryInfo(slot, activeRigid)) : (value.isCameraLocal ? CameraLocalToWorldPose(value.pose) : value.pose));
				activeRigid.position = targetPose.position;
				activeRigid.rotation = targetPose.rotation;
				activeRigid.ZeroVelocities();
				ApplyRigidProxyPose(activeRigid, targetPose);
			}
			else if (TryGetCarriedGATVisualPose(slot, out handle, out pose))
			{
				if (!_grabLocked || slot != handSlot || _updateHandCarryTransformWhileGrabLocked)
				{
					Matrix4x4 matrix = Matrix4x4.TRS(pose.position, pose.rotation, Vector3.one);
					World.gat.SetInstanceMatrix(handle, matrix);
					World.gat.SetInstanceVelocity(handle, Vector3.zero);
				}
				World.fakeGATManager?.SetImmediatePose(handle, pose.position, pose.rotation * Vector3.forward, camera.transform.up);
			}
		}

		private void ApplyRigidProxyPose(RigidTransform rigid, Pose targetPose)
		{
			if (TryGetRigidProxyHandle(rigid, out var proxyHandle))
			{
				SetRigidProxyPose(proxyHandle, targetPose);
				World.gat.SetInstanceVelocity(proxyHandle, Vector3.zero);
				World.fakeGATManager?.SetImmediatePose(proxyHandle, targetPose.position, targetPose.rotation * Vector3.forward, targetPose.rotation * Vector3.up);
			}
		}

		private void SetRigidProxyPoseAndVelocity(RigidTransform rigid, Vector3 velocity)
		{
			if (TryGetRigidProxyHandle(rigid, out var proxyHandle))
			{
				SetRigidProxyPose(proxyHandle, new Pose(rigid.position, rigid.rotation));
				World.gat.SetInstanceVelocity(proxyHandle, velocity);
			}
		}

		private static void SetRigidProxyPose(Handle proxyHandle, Pose pose)
		{
			World.gat.SetInstanceMatrix(proxyHandle, Matrix4x4.TRS(pose.position, pose.rotation, Vector3.one));
		}

		private bool TryGetCarriedGATVisualPose(CarrySlot slot, out Handle handle, out Pose pose)
		{
			handle = slot?.activeInstance ?? Handle.Null;
			pose = new Pose(Vector3.zero, Quaternion.identity);
			if (slot == null || camera == null || handle.isNull || World.gat == null || slot.carryInfo == null)
			{
				return false;
			}
			if (!World.gat.IsHandleValid(handle))
			{
				slot.activeInstance = Handle.Null;
				return false;
			}
			if (_transferPoseOverrides.TryGetValue(handle.stableIndex, out var value))
			{
				pose = (value.isCameraLocal ? CameraLocalToWorldPose(value.pose) : value.pose);
			}
			else
			{
				pose = GetWorldPose(slot, null);
			}
			return true;
		}

		private void TransferBetweenSlots(CarrySlot from, CarrySlot to, Handle handle)
		{
			if (from != null && to != null && !handle.isNull)
			{
				Pose cameraLocalPose = GetCameraLocalPose(from, null);
				Pose cameraLocalPose2 = GetCameraLocalPose(to, null);
				if (from == handSlot)
				{
					SetHandHandle(Handle.Null);
				}
				else
				{
					ClearSlot(from);
				}
				if (to == handSlot)
				{
					SetHandHandle(handle);
				}
				else
				{
					AssignToSlot(to, handle);
				}
				StartTransferAnimation(handle, cameraLocalPose, cameraLocalPose2, easeIn: true);
			}
		}

		private void TransferBetweenSlots(CarrySlot from, CarrySlot to, RigidTransform rigid)
		{
			if (from != null && to != null && !(rigid == null) && CanTransferRigidToSlot(to, rigid))
			{
				Pose fromCameraLocalPose = (IsPullingRigid(rigid) ? WorldToCameraLocalPose(new Pose(rigid.position, rigid.rotation)) : GetCameraLocalPose(from, GetRigidCarryInfo(from, rigid)));
				Pose cameraLocalPose = GetCameraLocalPose(to, GetRigidCarryInfo(to, rigid));
				if (from == handSlot)
				{
					SetHandRigid(null);
				}
				else
				{
					ClearSlot(from);
				}
				if (to == handSlot)
				{
					SetHandRigid(rigid);
				}
				else
				{
					AssignToSlot(to, rigid);
				}
				if (from == handSlot)
				{
					NotifyHolstered(rigid, to.mirrorCarryInfo);
				}
				else if (to == handSlot)
				{
					NotifyUnholstered(rigid);
				}
				StartTransferAnimation(rigid, fromCameraLocalPose, cameraLocalPose, easeIn: true);
			}
		}

		private void StartTransferAnimation(Handle handle, Pose fromCameraLocalPose, Pose toCameraLocalPose, bool easeIn)
		{
			if (!handle.isNull)
			{
				if (_transferCoroutines.TryGetValue(handle.stableIndex, out var value) && value != null)
				{
					StopCoroutine(value);
				}
				_transferPoseOverrides.Remove(handle.stableIndex);
				Coroutine value2 = StartCoroutine(AnimateTransfer(handle, fromCameraLocalPose, toCameraLocalPose, easeIn));
				_transferCoroutines[handle.stableIndex] = value2;
			}
		}

		private void StopTransferForHandle(Handle handle)
		{
			if (!handle.isNull)
			{
				if (_transferCoroutines.TryGetValue(handle.stableIndex, out var value) && value != null)
				{
					StopCoroutine(value);
				}
				_transferCoroutines.Remove(handle.stableIndex);
				_transferPoseOverrides.Remove(handle.stableIndex);
			}
		}

		private void StartTransferAnimation(RigidTransform rigid, Pose fromCameraLocalPose, Pose toCameraLocalPose, bool easeIn)
		{
			if (!(rigid == null))
			{
				if (_rigidTransferCoroutines.TryGetValue(rigid.id, out var value) && value != null)
				{
					StopCoroutine(value);
				}
				_rigidTransferPoseOverrides.Remove(rigid.id);
				Coroutine value2 = StartCoroutine(AnimateTransfer(rigid, fromCameraLocalPose, toCameraLocalPose, easeIn));
				_rigidTransferCoroutines[rigid.id] = value2;
			}
		}

		protected void StopTransferForHandle(RigidTransform rigid)
		{
			if (!(rigid == null))
			{
				if (_rigidTransferCoroutines.TryGetValue(rigid.id, out var value) && value != null)
				{
					StopCoroutine(value);
				}
				_rigidTransferCoroutines.Remove(rigid.id);
				_rigidTransferPoseOverrides.Remove(rigid.id);
			}
		}

		private IEnumerator AnimateTransfer(Handle handle, Pose fromPose, Pose toPose, bool easeIn)
		{
			if (!handle.isNull)
			{
				float duration = Mathf.Max(0.001f, carryLerpDuration);
				float t = 0f;
				while (t < duration && !(World.gat == null) && World.gat.IsHandleValid(handle))
				{
					float t2 = Mathf.Clamp01(t / duration);
					t2 = (easeIn ? Tools.EaseInOutQuad(t2) : Tools.EaseOutQuad(t2));
					Pose pose = new Pose(Vector3.Lerp(fromPose.position, toPose.position, t2), Quaternion.Slerp(fromPose.rotation, toPose.rotation, t2));
					_transferPoseOverrides[handle.stableIndex] = new TransferPoseOverride
					{
						pose = pose,
						isCameraLocal = true
					};
					t += Time.deltaTime;
					yield return null;
				}
				_transferPoseOverrides.Remove(handle.stableIndex);
				_transferCoroutines.Remove(handle.stableIndex);
			}
		}

		private IEnumerator AnimateTransfer(RigidTransform rigid, Pose fromPose, Pose toPose, bool easeIn)
		{
			if (!(rigid == null))
			{
				float duration = Mathf.Max(0.001f, carryLerpDuration);
				float t = 0f;
				while (t < duration && !(rigid == null))
				{
					float t2 = Mathf.Clamp01(t / duration);
					t2 = (easeIn ? Tools.EaseInOutQuad(t2) : Tools.EaseOutQuad(t2));
					Pose pose = new Pose(Vector3.Lerp(fromPose.position, toPose.position, t2), Quaternion.Slerp(fromPose.rotation, toPose.rotation, t2));
					_rigidTransferPoseOverrides[rigid.id] = new TransferPoseOverride
					{
						pose = pose,
						isCameraLocal = true
					};
					t += Time.deltaTime;
					yield return null;
				}
				if (rigid != null)
				{
					_rigidTransferPoseOverrides.Remove(rigid.id);
					_rigidTransferCoroutines.Remove(rigid.id);
				}
			}
		}

		private Pose GetWorldPose(CarrySlot slot, CarryInfo overrideInfo)
		{
			Pose cameraLocalPose = GetCameraLocalPose(slot, overrideInfo);
			return CameraLocalToWorldPose(cameraLocalPose);
		}

		private CarryInfo GetRigidCarryInfo(CarrySlot slot, RigidTransform rigid)
		{
			if (slot == null || rigid == null)
			{
				return null;
			}
			if (slot != handSlot)
			{
				return rigid.HolsterCarryInfo;
			}
			return rigid.HandCarryInfo;
		}

		private Pose GetCameraLocalPose(CarrySlot slot, CarryInfo overrideInfo)
		{
			CarryInfo carryInfo = ((overrideInfo != null) ? overrideInfo : slot?.carryInfo);
			if (slot == null || carryInfo == null)
			{
				return new Pose(Vector3.zero, Quaternion.identity);
			}
			Vector3 localPosition = carryInfo.localPosition;
			Vector3 localEulerAngles = carryInfo.localEulerAngles;
			if (slot.mirrorCarryInfo)
			{
				localPosition.x = 0f - localPosition.x;
				localEulerAngles.y = 0f - localEulerAngles.y;
				localEulerAngles.z = 0f - localEulerAngles.z;
			}
			if (carryInfo.scaleLocalXByAspectRatio)
			{
				localPosition.x *= Mathf.Abs(camera.aspect);
			}
			return new Pose(localPosition, Quaternion.Euler(localEulerAngles));
		}

		private Pose CameraLocalToWorldPose(Pose localPose)
		{
			if (camera == null)
			{
				return localPose;
			}
			return new Pose(camera.transform.TransformPoint(localPose.position), camera.transform.rotation * localPose.rotation);
		}

		private Pose WorldToCameraLocalPose(Pose worldPose)
		{
			if (camera == null)
			{
				return worldPose;
			}
			return new Pose(camera.transform.InverseTransformPoint(worldPose.position), Quaternion.Inverse(camera.transform.rotation) * worldPose.rotation);
		}

		private bool TryGetHandleWorldPose(Handle handle, out Pose worldPose)
		{
			worldPose = new Pose(Vector3.zero, Quaternion.identity);
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			Matrix4x4? instanceMatrixImmediate = World.gat.GetInstanceMatrixImmediate(handle);
			if (!instanceMatrixImmediate.HasValue)
			{
				return false;
			}
			Matrix4x4 value = instanceMatrixImmediate.Value;
			worldPose = new Pose(value.GetColumn(3), value.rotation);
			return true;
		}

		private bool TryGetRigidWorldPose(RigidTransform rigid, out Pose worldPose)
		{
			worldPose = new Pose(Vector3.zero, Quaternion.identity);
			if (rigid == null)
			{
				return false;
			}
			worldPose = new Pose(rigid.position, rigid.rotation);
			return true;
		}

		private void SyncLod0ModelToHandCarry()
		{
			if ((bool)activeCarryProxy && HasHandCarry() && (handSlot == null || !(handSlot.activeRigid != null)))
			{
				Handle activeInstance = handSlot.activeInstance;
				if (TryGetHandleWorldPose(activeInstance, out var worldPose))
				{
					activeCarryProxy.transform.SetPositionAndRotation(worldPose.position, worldPose.rotation);
				}
			}
		}

		protected virtual void SyncCrosshairAnchorToHandCarry()
		{
			if (_crosshairAnchorSuppressed || _waterBucketCrosshairActive || camera == null || World.crosshair == null)
			{
				return;
			}
			Transform crosshairAnchor = World.crosshair.CrosshairAnchor;
			if (crosshairAnchor == null || !HasHandCarry())
			{
				return;
			}
			Pose worldPose;
			if (handSlot != null && handSlot.activeRigid != null)
			{
				RigidTransform activeRigid = handSlot.activeRigid;
				if (!TryGetRigidWorldPose(activeRigid, out worldPose))
				{
					return;
				}
				if (IsPullingRigid(activeRigid))
				{
					worldPose.position += activeRigid.rotation * _pullPointLocal;
				}
			}
			else
			{
				if (!TryGetHandleWorldPose(handSlot.activeInstance, out worldPose))
				{
					return;
				}
				worldPose.position += camera.transform.up * activeCarryProxyYOffset;
			}
			Vector3 vector = camera.WorldToScreenPoint(worldPose.position);
			if (vector.z < 0f)
			{
				return;
			}
			RectTransform rectTransform = crosshairAnchor as RectTransform;
			RectTransform rectTransform2 = ((rectTransform != null) ? (rectTransform.parent as RectTransform) : null);
			if (rectTransform != null && rectTransform2 != null)
			{
				Canvas componentInParent = rectTransform.GetComponentInParent<Canvas>();
				Camera cam = ((componentInParent != null && componentInParent.renderMode != RenderMode.ScreenSpaceOverlay) ? componentInParent.worldCamera : null);
				if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform2, vector, cam, out var localPoint))
				{
					rectTransform.anchoredPosition = localPoint;
					return;
				}
			}
			crosshairAnchor.localPosition = vector - new Vector3((float)Screen.width * 0.5f, (float)Screen.height * 0.5f, 0f);
		}

		public void ResetCrosshairAnchor()
		{
			if (World.crosshair == null)
			{
				return;
			}
			Transform crosshairAnchor = World.crosshair.CrosshairAnchor;
			if (!(crosshairAnchor == null))
			{
				RectTransform rectTransform = crosshairAnchor as RectTransform;
				if (rectTransform != null)
				{
					rectTransform.anchoredPosition = Vector2.zero;
				}
				else
				{
					crosshairAnchor.localPosition = Vector3.zero;
				}
			}
		}

		private void UpdateThrowCharge()
		{
			if (!_isThrowCharging)
			{
				return;
			}
			if (!HasHandCarry())
			{
				ResetThrowCharge(notifyZero: true);
				return;
			}
			_throwHoldElapsed += Time.deltaTime;
			if (_throwHoldElapsed <= pullbackStartDuration)
			{
				SetThrowPercent(0f);
				return;
			}
			float num = Mathf.Max(0.001f, fullPullbackDuration - pullbackStartDuration);
			float throwPercent = Mathf.Clamp01((_throwHoldElapsed - pullbackStartDuration) / num);
			SetThrowPercent(throwPercent);
		}

		private void SetThrowPercent(float percent)
		{
			percent = Mathf.Clamp01(percent);
			if (!(Mathf.Abs(_throwPercent - percent) <= 0.0001f))
			{
				_throwPercent = percent;
				onThrowPercent?.Invoke(_throwPercent);
			}
		}

		private void ResetThrowCharge(bool notifyZero)
		{
			bool isThrowCharging = _isThrowCharging;
			_isThrowCharging = false;
			_throwHoldElapsed = 0f;
			if (notifyZero)
			{
				_throwPercent = 0f;
				onThrowPercent?.Invoke(0f);
			}
			else if (isThrowCharging)
			{
				SetThrowPercent(0f);
			}
		}

		private bool HasHandCarry()
		{
			if (handSlot != null)
			{
				if (handSlot.activeInstance.isNull)
				{
					return handSlot.activeRigid != null;
				}
				return true;
			}
			return false;
		}

		private bool CanHolsterHandCarry()
		{
			if (handSlot == null)
			{
				return false;
			}
			if (!handSlot.activeInstance.isNull)
			{
				return true;
			}
			if (handSlot.activeRigid != null)
			{
				return handSlot.activeRigid.HolsterCarryInfo != null;
			}
			return false;
		}

		private bool CanTransferRigidToSlot(CarrySlot slot, RigidTransform rigid)
		{
			if (slot == null || rigid == null)
			{
				return false;
			}
			if (slot != handSlot)
			{
				return rigid.HolsterCarryInfo != null;
			}
			return rigid.HandCarryInfo != null;
		}

		private bool TryConvertCurrentTarget()
		{
			if (!_hasCurrentAvailableCandidate)
			{
				return false;
			}
			Handle candidateHandle = _currentAvailableCandidate.CandidateHandle;
			RigidTransform handCarriedRigid = HandCarriedRigid;
			GATRigidTransformConversion gatRigidTransformConversion = World.gatRigidTransformConversion;
			if (gatRigidTransformConversion == null || !gatRigidTransformConversion.AttemptTieUp(candidateHandle, handCarriedRigid))
			{
				return false;
			}
			StopTransferForHandle(handCarriedRigid);
			SetHandRigid(null);
			ClearAvailableCandidate();
			ClearAvailableRigid();
			return true;
		}

		private bool HasOccupiedBodyCarry()
		{
			if (carrySlots == null)
			{
				return false;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && (!carrySlot.activeInstance.isNull || carrySlot.activeRigid != null))
				{
					return true;
				}
			}
			return false;
		}

		private void UpdateCarryCrosshair(GrabCandidateData _)
		{
			UpdateCrosshair();
		}

		private void UpdateWaterSurfaceQuery()
		{
			WaterManager waterManager = World.waterManager;
			WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
			RigidTransform handCarriedRigid = HandCarriedRigid;
			if (waterManager == null || waterWellLogicManager == null || camera == null || (!waterWellLogicManager.IsEmptyBucket(handCarriedRigid) && !waterWellLogicManager.IsFullBucket(handCarriedRigid)))
			{
				waterManager?.ClearWaterSurfaceQuery();
			}
			else
			{
				waterManager.RequestWaterSurfaceQuery(camera.transform.position, camera.transform.forward);
			}
		}

		internal void GrabRigidImmediately(RigidTransform rigid)
		{
			if (!(rigid == null) && !_grabLocked)
			{
				GrabRigid(rigid, null);
			}
		}

		protected virtual void UpdateCrosshair()
		{
			UpdateWaterWellCrosshairText();
			WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
			if ((object)waterWellLogicManager != null && waterWellLogicManager.CanDumpPlayerBucket())
			{
				_waterBucketCrosshairActive = true;
				ResetCrosshairAnchor();
				World.crosshair?.SetCrosshair(CrosshairStyle.EMPTY_WATER_BUCKET);
				return;
			}
			bool flag = (_waterBucketCrosshairActive = CanFillWaterBucket());
			if (_waterBucketCrosshairActive)
			{
				ResetCrosshairAnchor();
			}
			if (_grabLocked && HasHandCarry())
			{
				World.crosshair?.SetCrosshair(CrosshairStyle.GRABBING);
			}
			else
			{
				if (_grassHarvest.IsRipActive)
				{
					return;
				}
				_crosshairRotations[1] = ((_hasCurrentAvailableCandidate || _currentAvailableRigid != null) ? new float?(0f) : ((float?)null));
				_crosshairRotations[2] = (HasHandCarry() ? new float?(0f) : ((float?)null));
				_crosshairRotations[3] = ((_isThrowCharging && HasHandCarry()) ? new float?(0f) : ((float?)null));
				_crosshairRotations[9] = ((!HasHandCarry() && _hasLastWorldHit && _lastWorldHit.interactivityData != null && World.buildPartManager != null && World.buildPartManager.ShouldShowInteractCrosshair(_lastWorldHit.interactivityData)) ? new float?(0f) : ((float?)null));
				GATRigidTransformConversion gatRigidTransformConversion = World.gatRigidTransformConversion;
				_crosshairRotations[15] = ((gatRigidTransformConversion != null && _hasCurrentAvailableCandidate && gatRigidTransformConversion.CanTieUp(_currentAvailableCandidate.CandidateHandle, HandCarriedRigid)) ? new float?(0f) : ((float?)null));
				_crosshairRotations[16] = ((!HasHandCarry() && _currentAvailableRigid != null && gatRigidTransformConversion != null && gatRigidTransformConversion.CanConvert(_currentAvailableRigid)) ? new float?(0f) : ((float?)null));
				_crosshairRotations[14] = ((_grassHarvest.HasGrassAvailable && !HasHandCarry() && !_hasCurrentAvailableCandidate && _currentAvailableRigid == null) ? new float?(0f) : ((float?)null));
				_crosshairRotations[17] = (flag ? new float?(0f) : ((float?)null));
				CrosshairStyle style = CrosshairStyle.DEFAULT;
				float rotationDegrees = 0f;
				for (int num = _crosshairRotations.Length - 1; num >= 0; num--)
				{
					if (_crosshairRotations[num].HasValue)
					{
						style = (CrosshairStyle)num;
						rotationDegrees = _crosshairRotations[num].Value;
						break;
					}
				}
				World.crosshair?.SetCrosshair(style, rotationDegrees);
			}
		}

		private void UpdateWaterWellCrosshairText()
		{
			string crosshairText = string.Empty;
			if (_hasLastWorldHit && _lastWorldHit.interactivityData != null && World.waterWellLogicManager != null && World.waterWellLogicManager.TryGetWaterWellFillPercentage(_lastWorldHit.interactivityData, out var percentage))
			{
				crosshairText = $"{percentage}%";
			}
			World.crosshair?.SetCrosshairText(crosshairText);
		}

		private bool CanFillWaterBucket()
		{
			WaterWellLogicManager waterWellLogicManager = World.waterWellLogicManager;
			if (waterWellLogicManager == null || !waterWellLogicManager.IsEmptyBucket(HandCarriedRigid))
			{
				return false;
			}
			if (waterWellLogicManager.CanFillWaterBucketAtWaterSurface())
			{
				return true;
			}
			Vector3 position;
			int remainingExtractions;
			if (_hasLastWorldHit && _lastWorldHit.interactivityData != null)
			{
				return waterWellLogicManager.TryGetWaterCollectionTarget(_lastWorldHit.interactivityData, out position, out remainingExtractions);
			}
			return false;
		}

		private void SetHandHandle(Handle handle)
		{
			if (handSlot == null)
			{
				return;
			}
			if (_pulledRigid != null)
			{
				StopRigidPull();
			}
			Handle activeInstance = handSlot.activeInstance;
			if (!(activeInstance == handle) || !(handSlot.activeRigid == null))
			{
				handSlot.activeRigid = null;
				handSlot.activeInstance = handle;
				if (handle.isNull)
				{
					ResetCrosshairAnchor();
				}
				onHandGrabChange?.Invoke(activeInstance, handle);
				onHandCarryChanged?.Invoke();
				SyncHeavyRigidSprintLimit();
				UpdateCrosshair();
			}
		}

		protected void SetHandRigid(RigidTransform rigid)
		{
			if (handSlot != null)
			{
				if (_pulledRigid != null && _pulledRigid != rigid)
				{
					StopRigidPull();
				}
				Handle activeInstance = handSlot.activeInstance;
				handSlot.activeInstance = Handle.Null;
				handSlot.activeRigid = rigid;
				if (rigid == null)
				{
					ResetCrosshairAnchor();
				}
				onHandGrabChange?.Invoke(activeInstance, Handle.Null);
				onHandCarryChanged?.Invoke();
				SyncHeavyRigidSprintLimit();
				UpdateCrosshair();
			}
		}

		private void AssignToSlot(CarrySlot slot, Handle handle)
		{
			if (slot != null)
			{
				slot.activeRigid = null;
				slot.activeInstance = handle;
				SyncHeavyRigidSprintLimit();
			}
		}

		private void AssignToSlot(CarrySlot slot, RigidTransform rigid)
		{
			if (slot != null)
			{
				slot.activeInstance = Handle.Null;
				slot.activeRigid = rigid;
				SyncHeavyRigidSprintLimit();
			}
		}

		private void ClearSlot(CarrySlot slot)
		{
			if (slot != null)
			{
				slot.activeInstance = Handle.Null;
				slot.activeRigid = null;
				SyncHeavyRigidSprintLimit();
			}
		}

		private CarrySlot FindFirstAvailableBodySlot()
		{
			if (carrySlots == null)
			{
				return null;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && carrySlot.activeInstance.isNull && carrySlot.activeRigid == null)
				{
					return carrySlot;
				}
			}
			return null;
		}

		private CarrySlot FindFirstOccupiedBodySlot()
		{
			if (carrySlots == null)
			{
				return null;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && (!carrySlot.activeInstance.isNull || carrySlot.activeRigid != null))
				{
					return carrySlot;
				}
			}
			return null;
		}

		private void RemoveFromAnyBodySlot(Handle handle)
		{
			if (carrySlots == null || handle.isNull)
			{
				return;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && carrySlot.activeInstance == handle)
				{
					carrySlot.activeInstance = Handle.Null;
				}
			}
		}

		protected void RemoveFromAnyBodySlot(RigidTransform rigid)
		{
			if (carrySlots == null || rigid == null)
			{
				return;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && carrySlot.activeRigid == rigid)
				{
					carrySlot.activeRigid = null;
				}
			}
		}

		private List<Handle> CollectAllCarriedHandles()
		{
			List<Handle> list = new List<Handle>();
			if (handSlot != null && !handSlot.activeInstance.isNull)
			{
				list.Add(handSlot.activeInstance);
			}
			if (carrySlots != null)
			{
				for (int i = 0; i < carrySlots.Length; i++)
				{
					CarrySlot carrySlot = carrySlots[i];
					if (carrySlot != null && !carrySlot.activeInstance.isNull)
					{
						list.Add(carrySlot.activeInstance);
					}
				}
			}
			return list;
		}

		public List<RigidTransform> CollectAllCarriedRigids()
		{
			List<RigidTransform> list = new List<RigidTransform>();
			if (handSlot != null && handSlot.activeRigid != null)
			{
				list.Add(handSlot.activeRigid);
			}
			if (carrySlots != null)
			{
				for (int i = 0; i < carrySlots.Length; i++)
				{
					CarrySlot carrySlot = carrySlots[i];
					if (carrySlot != null && carrySlot.activeRigid != null)
					{
						list.Add(carrySlot.activeRigid);
					}
				}
			}
			return list;
		}

		private bool HasHeavyRigidCarry()
		{
			if (handSlot != null && handSlot.activeRigid != null && handSlot.activeRigid.PreventPlayerRunningWhileHolding)
			{
				return true;
			}
			if (carrySlots == null)
			{
				return false;
			}
			for (int i = 0; i < carrySlots.Length; i++)
			{
				CarrySlot carrySlot = carrySlots[i];
				if (carrySlot != null && carrySlot.activeRigid != null && carrySlot.activeRigid.PreventPlayerRunningWhileHolding)
				{
					return true;
				}
			}
			return false;
		}

		private void SyncHeavyRigidSprintLimit()
		{
			if (playerController == null)
			{
				return;
			}
			playerController.SetCarryingHeavy(IsPullingRigid((handSlot != null) ? handSlot.activeRigid : null));
			if (playerController.preventSprinting != null)
			{
				if (HasHeavyRigidCarry())
				{
					playerController.preventSprinting.Add(PlayerController.SlowPlayerReasons.HEAVY_RIGID_TRANSFORM);
				}
				else
				{
					playerController.preventSprinting.Remove(PlayerController.SlowPlayerReasons.HEAVY_RIGID_TRANSFORM);
				}
			}
		}

		private CarrySlot GetWorldCarrySlot(int slotIndex)
		{
			if (slotIndex == 0)
			{
				return handSlot;
			}
			if (carrySlots == null || slotIndex - 1 < 0 || slotIndex - 1 >= carrySlots.Length)
			{
				return null;
			}
			return carrySlots[slotIndex - 1];
		}
	}
}
