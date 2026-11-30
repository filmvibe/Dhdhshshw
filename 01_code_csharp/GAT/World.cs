using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.VFX;

namespace GAT
{
	[DefaultExecutionOrder(-11000)]
	public class World : MonoBehaviour
	{
		public struct GATInstanceRaycastCandidate
		{
			public uint candidateData;

			public Vector3 candidateHeadPos;

			public ushort StableIndex => (ushort)(candidateData & 0xFFFF);

			public Faction Faction => (Faction)((candidateData >> 16) & 7);

			public bool IsBig => (candidateData & 0x80000) != 0;

			public Handle Handle
			{
				get
				{
					if (StableIndex != ushort.MaxValue)
					{
						return new Handle
						{
							stableIndex = StableIndex
						};
					}
					return Handle.Null;
				}
			}

			public bool IsValid => StableIndex != ushort.MaxValue;

			public static GATInstanceRaycastCandidate Invalid => new GATInstanceRaycastCandidate
			{
				candidateData = 65535u,
				candidateHeadPos = Vector3.zero
			};
		}

		private sealed class GATInstanceRaycastRequest
		{
			public ComputeBuffer resultCandidatesBuffer;

			public ComputeBuffer resultCountBuffer;

			public int maxCandidateCount;

			public Action<GATInstanceRaycastCandidate[]> callback;
		}

		public struct HitInfo
		{
			public Vector3 point;

			public Vector3 normal;

			public int? blockId;

			public LogicData interactivityData;

			public int? rigidId;

			public int? boxId;

			public CPUCollisionType? cpuCollisionType;

			public float distance;
		}

		[Serializable]
		private class ParticlePoolEntry
		{
			public string type;

			public InstancePool pool;
		}

		private const int GATInstanceRaycastCandidateStrideBytes = 16;

		public static bool isShuttingDown;

		[SerializeField]
		private List<ParticlePoolEntry> particlePools = new List<ParticlePoolEntry>();

		[SerializeField]
		private Heightfield _heightfield;

		[SerializeField]
		private HeightfieldMeshes _heightFieldMeshes;

		[SerializeField]
		private PropChunkManager _propChunkManager;

		[SerializeField]
		private WaterManager _waterManager;

		[SerializeField]
		private WaterWellLogicManager _waterWellLogicManager;

		[SerializeField]
		private BlockManager _blockManager;

		[SerializeField]
		private Box3DManager _box3DManager;

		[SerializeField]
		private RigidTransformManager _rigidTransformManager;

		[SerializeField]
		private GATRigidTransformConversion _gatRigidTransformConversion;

		[SerializeField]
		private WorldSerializer _worldSerializer;

		[SerializeField]
		private GAT _gat;

		[SerializeField]
		private GATChunkManager _gatChunkManager;

		[SerializeField]
		private ComputeShader _gatInstanceRaycastShader;

		[SerializeField]
		private GATAnimationManager _gatAnimationManager;

		[SerializeField]
		private GATSmartCombatBehavior _gatSmartCombatBehavior;

		[SerializeField]
		private NavManager _navManager;

		[SerializeField]
		private WeatherManager _weatherManager;

		[SerializeField]
		private SkyManager _skyManager;

		[SerializeField]
		private GATStationManager _gatStationManager;

		[SerializeField]
		private GATSightBehavior _gatSightBehavior;

		[SerializeField]
		private GATUtilities _gatUtilities;

		[SerializeField]
		private MapManager _mapManager;

		[SerializeField]
		private GATRunRandomlyBehavior _gatRunRandomlyBehavior;

		[SerializeField]
		private GATSharedCollisionsBerserkBehavior _gatSharedCollisionsBerserkBehavior;

		[SerializeField]
		private GATDumbFleeHuddleBehavior _gatFleeHuddleBehavior;

		[SerializeField]
		private GATCommandManager _gatCommandManager;

		[SerializeField]
		private StaticRenderer _staticRenderer;

		[SerializeField]
		private GATBuncher _gatBuncher;

		[SerializeField]
		private GATSpeechManager _speechManager;

		[SerializeField]
		private GATSoundManager _soundManager;

		[SerializeField]
		private BufferRelayoutUtil _bufferRelayoutUtil;

		[SerializeField]
		private PlayerController _playerController;

		[SerializeField]
		private FakeGATManager _fakeGATManager;

		[SerializeField]
		private GATNames _gatNames;

		[SerializeField]
		private BuildPartManager _buildPartManager;

		[SerializeField]
		private BuildPlanManager _buildPlanManager;

		[SerializeField]
		private CommandService _commandService;

		[SerializeField]
		private CommandOwnershipService _commandOwnershipService;

		[SerializeField]
		private DayManager _dayManager;

		[SerializeField]
		private TutorialManager _tutorialManager;

		[SerializeField]
		private Singleplayer _singleplayer;

		[SerializeField]
		private GATHungerBehavior _gatHungerBehavior;

		[Header("UI")]
		[SerializeField]
		private Crosshair _crosshair;

		[SerializeField]
		private BuildPartIcons _buildPartIcons;

		[SerializeField]
		private BuildPartUI _buildPartUI;

		[SerializeField]
		private PromptUI _promptUI;

		[SerializeField]
		private GATStateDisplayUI _stateDisplayUI;

		[SerializeField]
		private FadeUI _fadeUI;

		[SerializeField]
		private Movie2DManager _movie2DManager;

		[SerializeField]
		private Movie3DManager _movie3DManager;

		[SerializeField]
		private VFXBurstSpawner _vfxBurstSpawner;

		private Dictionary<string, InstancePool> _particlePoolMap;

		private readonly List<HitInfo> _raycastAllBuffer = new List<HitInfo>();

		private readonly List<Box3DManager.Hit> _boxRaycastAllBuffer = new List<Box3DManager.Hit>();

		private readonly List<GATInstanceRaycastRequest> _gatInstanceRaycastRequests = new List<GATInstanceRaycastRequest>();

		private readonly List<GATInstanceRaycastRequest> _gatInstanceRaycastRequestPool = new List<GATInstanceRaycastRequest>();

		private readonly ComputeBufferPool _gatInstanceRaycastCandidatesPool = ComputeBufferPool.GetShared(16, ComputeBufferType.Append);

		private readonly ComputeBufferPool _gatInstanceRaycastCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private int _gatInstanceRaycastKernel = -1;

		public static World Instance { get; private set; }

		public static Heightfield heightfield
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._heightfield;
			}
		}

		public static HeightfieldMeshes heightfieldMeshes
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._heightFieldMeshes;
			}
		}

		public static PropChunkManager propChunkManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._propChunkManager;
			}
		}

		public static WaterManager waterManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._waterManager;
			}
		}

		public static WaterWellLogicManager waterWellLogicManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._waterWellLogicManager;
			}
		}

		public static BlockManager blockManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._blockManager;
			}
		}

		public static Box3DManager box3DManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._box3DManager;
			}
		}

		public static RigidTransformManager rigidTransformManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._rigidTransformManager;
			}
		}

		public static GATRigidTransformConversion gatRigidTransformConversion
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatRigidTransformConversion;
			}
		}

		public static WorldSerializer worldSerializer
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._worldSerializer;
			}
		}

		public static GAT gat
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gat;
			}
		}

		public static GATChunkManager gatChunkManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatChunkManager;
			}
		}

		public static GATAnimationManager gatAnimationManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatAnimationManager;
			}
		}

		public static GATSmartCombatBehavior gatSmartCombatBehavior
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatSmartCombatBehavior;
			}
		}

		public static NavManager navManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._navManager;
			}
		}

		public static WeatherManager weatherManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._weatherManager;
			}
		}

		public static SkyManager skyManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._skyManager;
			}
		}

		public static GATStationManager gatStationManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatStationManager;
			}
		}

		public static GATSightBehavior gatSightBehavior
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatSightBehavior;
			}
		}

		public static GATUtilities gatUtilities
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatUtilities;
			}
		}

		public static MapManager mapManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._mapManager;
			}
		}

		public static GATRunRandomlyBehavior gatRunRandomlyBehavior
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatRunRandomlyBehavior;
			}
		}

		public static GATSharedCollisionsBerserkBehavior gatSharedCollisionsBerserkBehavior
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatSharedCollisionsBerserkBehavior;
			}
		}

		public static GATDumbFleeHuddleBehavior gatFleeHuddleBehavior
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatFleeHuddleBehavior;
			}
		}

		public static GATCommandManager gatCommandManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatCommandManager;
			}
		}

		public static StaticRenderer staticRenderer
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._staticRenderer;
			}
		}

		public static GATBuncher gatBuncher
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatBuncher;
			}
		}

		public static GATSpeechManager speechManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._speechManager;
			}
		}

		public static GATSoundManager soundManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._soundManager;
			}
		}

		public static BufferRelayoutUtil bufferRelayoutUtil
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._bufferRelayoutUtil;
			}
		}

		public static Crosshair crosshair
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._crosshair;
			}
		}

		public static PlayerController playerController
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._playerController;
			}
		}

		public static InputActionAsset commandInputActions { get; internal set; }

		public static FakeGATManager fakeGATManager
		{
			get
			{
				if (!(Instance != null) || !(Instance._fakeGATManager != null))
				{
					return FakeGATManager.ActiveInstance;
				}
				return Instance._fakeGATManager;
			}
		}

		public static GATNames gatNames
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatNames;
			}
		}

		public static BuildPartManager buildPartManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._buildPartManager;
			}
		}

		public static BuildPartIcons buildPartIcons
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._buildPartIcons;
			}
		}

		public static BuildPartUI buildPartUI
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._buildPartUI;
			}
		}

		public static BuildPlanManager buildPlanManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._buildPlanManager;
			}
		}

		public static CommandService commandService
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._commandService;
			}
		}

		public static CommandOwnershipService commandOwnershipService
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._commandOwnershipService;
			}
		}

		public static DayManager dayManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._dayManager;
			}
		}

		public static Singleplayer singleplayer
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._singleplayer;
			}
		}

		public static PromptUI promptUI
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._promptUI;
			}
		}

		public static TutorialManager tutorialManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._tutorialManager;
			}
		}

		public static GATStateDisplayUI stateDisplayUI
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._stateDisplayUI;
			}
		}

		public static FadeUI fadeUI
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._fadeUI;
			}
		}

		public static Movie2DManager movie2DManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._movie2DManager;
			}
		}

		public static Movie3DManager movie3DManager
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._movie3DManager;
			}
		}

		public static VFXBurstSpawner vfxBurstSpawner
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._vfxBurstSpawner;
			}
		}

		public static GATHungerBehavior gatHungerBehavior
		{
			get
			{
				if (!(Instance != null))
				{
					return null;
				}
				return Instance._gatHungerBehavior;
			}
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetShutdownFlag()
		{
			isShuttingDown = false;
		}

		private void OnEnable()
		{
			isShuttingDown = false;
			GraphicsMenu.LoadSavedSettings();
		}

		private void OnDisable()
		{
		}

		private void OnApplicationQuit()
		{
			isShuttingDown = true;
		}

		private void Awake()
		{
			FileLogHandler.Initialize();
			Debug.Log("[World] Graphics device: " + SystemInfo.graphicsDeviceName + "; driver: " + SystemInfo.graphicsDeviceVersion + "; " + $"API: {SystemInfo.graphicsDeviceType}; " + $"shader level: {SystemInfo.graphicsShaderLevel}; " + $"compute shaders: {SystemInfo.supportsComputeShaders}; " + $"max texture size: {SystemInfo.maxTextureSize}");
			if (Instance != null && Instance != this)
			{
				Debug.LogWarning("[World] Multiple instances detected; the previous one will be replaced.");
			}
			Instance = this;
			_commandOwnershipService.Initialize();
			if (_gatInstanceRaycastShader != null)
			{
				_gatInstanceRaycastKernel = _gatInstanceRaycastShader.FindKernel("QueryGrabCandidates");
			}
			if (_box3DManager == null)
			{
				GameObject gameObject = new GameObject("Box3D Manager");
				_box3DManager = gameObject.AddComponent<Box3DManager>();
			}
			if (_buildPlanManager == null)
			{
				GameObject gameObject2 = new GameObject("Build Plan Manager");
				_buildPlanManager = gameObject2.AddComponent<BuildPlanManager>();
			}
			_particlePoolMap = new Dictionary<string, InstancePool>(particlePools.Count);
			foreach (ParticlePoolEntry particlePool in particlePools)
			{
				if (!(particlePool.pool == null))
				{
					_particlePoolMap[particlePool.type] = particlePool.pool;
				}
			}
		}

		private void OnDestroy()
		{
			_commandOwnershipService?.Shutdown();
			for (int i = 0; i < _gatInstanceRaycastRequests.Count; i++)
			{
				ReleaseGATInstanceRaycastRequestBuffers(_gatInstanceRaycastRequests[i]);
			}
			_gatInstanceRaycastRequests.Clear();
			for (int j = 0; j < _gatInstanceRaycastRequestPool.Count; j++)
			{
				ReleaseGATInstanceRaycastRequestBuffers(_gatInstanceRaycastRequestPool[j]);
			}
			_gatInstanceRaycastRequestPool.Clear();
			if (Instance == this)
			{
				Instance = null;
			}
			ComputeBufferPool.DisposeAllShared();
		}

		public static bool RaycastGATInstances(Vector3 origin, Vector3 direction, float maxDistance, Action<GATInstanceRaycastCandidate[]> callback)
		{
			if (Instance == null)
			{
				return false;
			}
			return Instance.DispatchGATInstanceRaycast(origin, direction, maxDistance, callback);
		}

		private bool DispatchGATInstanceRaycast(Vector3 origin, Vector3 direction, float maxDistance, Action<GATInstanceRaycastCandidate[]> callback)
		{
			if (_gatInstanceRaycastShader == null || _gatInstanceRaycastKernel < 0 || _gat == null)
			{
				return false;
			}
			float magnitude = direction.magnitude;
			maxDistance = Mathf.Max(0f, maxDistance);
			if (magnitude < 1E-06f || maxDistance <= 0f)
			{
				return false;
			}
			if (Raycast(origin, direction, maxDistance, out var hitInfo, CPUCollisionMask.DEFAULT))
			{
				maxDistance = Mathf.Min(maxDistance, hitInfo.distance);
			}
			if (maxDistance <= 0f)
			{
				return false;
			}
			ComputeBuffer instanceInfoBuffer = _gat.GetInstanceInfoBuffer();
			ComputeBuffer instanceMatricesBuffer = _gat.GetInstanceMatricesBuffer();
			if (instanceInfoBuffer == null || instanceMatricesBuffer == null || _gat.instanceCount <= 0)
			{
				return false;
			}
			direction /= magnitude;
			int instanceCount = _gat.instanceCount;
			int candidateCapacity = Mathf.NextPowerOfTwo(Mathf.Max(1, instanceCount));
			GATInstanceRaycastRequest request = AcquireGATInstanceRaycastRequest(candidateCapacity);
			request.maxCandidateCount = instanceCount;
			request.callback = callback;
			_gatInstanceRaycastRequests.Add(request);
			request.resultCandidatesBuffer.SetCounterValue(0u);
			_gatInstanceRaycastShader.SetInt(Constants.instanceCountID, instanceCount);
			_gatInstanceRaycastShader.SetInt(Constants.largeObjectPhysIndexID, _gat.largeObjectPhysIndex);
			_gatInstanceRaycastShader.SetInt(Constants.wolfMamaIndexID, WolfMama.GetHandlePhysicalIndex());
			_gatInstanceRaycastShader.SetVector(Constants.grabRayOriginID, new Vector4(origin.x, origin.y, origin.z, 0f));
			_gatInstanceRaycastShader.SetVector(Constants.grabRayDirectionID, new Vector4(direction.x, direction.y, direction.z, 0f));
			_gatInstanceRaycastShader.SetFloat(Constants.grabMaxDistanceID, maxDistance);
			_gatInstanceRaycastShader.SetFloat(Constants.smallRepulsionRangeID, _gat.SmallRepulsionRange);
			_gatInstanceRaycastShader.SetFloat(Constants.bigRepulsionRangeID, _gat.BigRepulsionRange);
			_gatInstanceRaycastShader.SetBuffer(_gatInstanceRaycastKernel, Constants.grabResultCandidatesID, request.resultCandidatesBuffer);
			_gatInstanceRaycastShader.SetBuffer(_gatInstanceRaycastKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			_gatInstanceRaycastShader.SetBuffer(_gatInstanceRaycastKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			_gatInstanceRaycastShader.Dispatch(_gatInstanceRaycastKernel, (instanceCount + 63) / 64, 1, 1);
			ComputeBuffer.CopyCount(request.resultCandidatesBuffer, request.resultCountBuffer, 0);
			AsyncGPUReadback.Request(request.resultCountBuffer, 4, 0, (AsyncGPUReadbackRequest readback) =>
			{
				OnGATInstanceRaycastCountReadback(request, readback);
			});
			return true;
		}

		private void OnGATInstanceRaycastCountReadback(GATInstanceRaycastRequest request, AsyncGPUReadbackRequest readback)
		{
			if (!_gatInstanceRaycastRequests.Contains(request))
			{
				return;
			}
			if (readback.hasError)
			{
				CompleteGATInstanceRaycast(request, Array.Empty<GATInstanceRaycastCandidate>());
				return;
			}
			NativeArray<uint> data = readback.GetData<uint>();
			int candidateCount = ((data.Length > 0) ? Mathf.Min((int)data[0], request.maxCandidateCount) : 0);
			if (candidateCount <= 0)
			{
				CompleteGATInstanceRaycast(request, Array.Empty<GATInstanceRaycastCandidate>());
				return;
			}
			AsyncGPUReadback.Request(request.resultCandidatesBuffer, 16 * candidateCount, 0, (AsyncGPUReadbackRequest candidateReadback) =>
			{
				OnGATInstanceRaycastCandidatesReadback(request, candidateReadback, candidateCount);
			});
		}

		private void OnGATInstanceRaycastCandidatesReadback(GATInstanceRaycastRequest request, AsyncGPUReadbackRequest readback, int expectedCount)
		{
			if (!_gatInstanceRaycastRequests.Contains(request))
			{
				return;
			}
			if (readback.hasError)
			{
				CompleteGATInstanceRaycast(request, Array.Empty<GATInstanceRaycastCandidate>());
				return;
			}
			NativeArray<GATInstanceRaycastCandidate> data = readback.GetData<GATInstanceRaycastCandidate>();
			int num = Mathf.Min(expectedCount, data.Length);
			GATInstanceRaycastCandidate[] array = new GATInstanceRaycastCandidate[num];
			for (int i = 0; i < num; i++)
			{
				array[i] = data[i];
			}
			CompleteGATInstanceRaycast(request, array);
		}

		private void CompleteGATInstanceRaycast(GATInstanceRaycastRequest request, GATInstanceRaycastCandidate[] candidates)
		{
			if (_gatInstanceRaycastRequests.Remove(request))
			{
				Action<GATInstanceRaycastCandidate[]> callback = request.callback;
				request.callback = null;
				ReturnGATInstanceRaycastRequestBuffers(request);
				_gatInstanceRaycastRequestPool.Add(request);
				callback?.Invoke(candidates);
			}
		}

		private GATInstanceRaycastRequest AcquireGATInstanceRaycastRequest(int candidateCapacity)
		{
			GATInstanceRaycastRequest gATInstanceRaycastRequest;
			if (_gatInstanceRaycastRequestPool.Count > 0)
			{
				int index = _gatInstanceRaycastRequestPool.Count - 1;
				gATInstanceRaycastRequest = _gatInstanceRaycastRequestPool[index];
				_gatInstanceRaycastRequestPool.RemoveAt(index);
			}
			else
			{
				gATInstanceRaycastRequest = new GATInstanceRaycastRequest();
			}
			gATInstanceRaycastRequest.resultCandidatesBuffer = _gatInstanceRaycastCandidatesPool.Rent(candidateCapacity);
			gATInstanceRaycastRequest.resultCountBuffer = _gatInstanceRaycastCountPool.Rent(1);
			return gATInstanceRaycastRequest;
		}

		private void ReturnGATInstanceRaycastRequestBuffers(GATInstanceRaycastRequest request)
		{
			if (request != null)
			{
				_gatInstanceRaycastCandidatesPool.Return(request.resultCandidatesBuffer);
				_gatInstanceRaycastCountPool.Return(request.resultCountBuffer);
				request.resultCandidatesBuffer = null;
				request.resultCountBuffer = null;
			}
		}

		private void ReleaseGATInstanceRaycastRequestBuffers(GATInstanceRaycastRequest request)
		{
			if (request != null)
			{
				_gatInstanceRaycastCandidatesPool.Release(request.resultCandidatesBuffer);
				_gatInstanceRaycastCountPool.Release(request.resultCountBuffer);
				request.resultCandidatesBuffer = null;
				request.resultCountBuffer = null;
			}
		}

		public static bool TryFindClosestGATInstanceCandidate(GATInstanceRaycastCandidate[] candidates, Vector3 lineStart, Vector3 lineEnd, Handle excludedHandle, Predicate<GATInstanceRaycastCandidate> additionalFilter, Action<GATInstanceRaycastCandidate, float, float> onCandidateEvaluated, out GATInstanceRaycastCandidate closest, out float distance)
		{
			closest = GATInstanceRaycastCandidate.Invalid;
			distance = float.MaxValue;
			if (candidates == null || gat == null)
			{
				return false;
			}
			float num = float.MaxValue;
			float num2 = Vector3.Distance(lineStart, lineEnd);
			for (int i = 0; i < candidates.Length; i++)
			{
				GATInstanceRaycastCandidate gATInstanceRaycastCandidate = candidates[i];
				if (gATInstanceRaycastCandidate.IsValid && gat.IsHandleValid(gATInstanceRaycastCandidate.Handle) && (excludedHandle.isNull || !(gATInstanceRaycastCandidate.Handle == excludedHandle)) && (additionalFilter == null || additionalFilter(gATInstanceRaycastCandidate)))
				{
					float num3 = ToolUtil.DistanceSqPointToSegment(gATInstanceRaycastCandidate.candidateHeadPos, lineStart, lineEnd, out var t);
					onCandidateEvaluated?.Invoke(gATInstanceRaycastCandidate, num3, t);
					float num4 = (gATInstanceRaycastCandidate.IsBig ? gat.BigRepulsionRange : gat.SmallRepulsionRange);
					if (!(num3 > num4 * num4) && !(t >= num))
					{
						num = t;
						closest = gATInstanceRaycastCandidate;
					}
				}
			}
			if (!closest.IsValid)
			{
				return false;
			}
			distance = num * num2;
			return true;
		}

		public static bool TryFindClosestGATInstanceCandidate(GATInstanceRaycastCandidate[] candidates, Vector3 lineStart, Vector3 lineEnd, Handle excludedHandle, out GATInstanceRaycastCandidate closest, out float distance)
		{
			return TryFindClosestGATInstanceCandidate(candidates, lineStart, lineEnd, excludedHandle, null, null, out closest, out distance);
		}

		public void SpawnParticles(Vector3 position, Vector3 normal, string type)
		{
			if (string.IsNullOrEmpty(type))
			{
				return;
			}
			if (!_particlePoolMap.TryGetValue(type, out var value))
			{
				Debug.LogWarning("[World] No particle pool registered for type '" + type + "'.");
				return;
			}
			Quaternion rotation = ((normal.sqrMagnitude > 1E-06f) ? Quaternion.LookRotation(normal) : Quaternion.identity);
			VisualEffect component = value.Get(position, rotation).GetComponent<VisualEffect>();
			if (component != null)
			{
				component.Play();
			}
		}

		public static bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out HitInfo hitInfo, CPUCollisionMask cpuCollisionMask = CPUCollisionMask.DEFAULT)
		{
			hitInfo = default;
			if (Instance == null)
			{
				return false;
			}
			float magnitude = direction.magnitude;
			if (magnitude < 1E-06f)
			{
				return false;
			}
			Vector3 vector = direction / magnitude;
			bool flag = false;
			float num = maxDistance;
			Vector3 normal = Vector3.up;
			int? blockId = null;
			int? rigidId = null;
			int? boxId = null;
			CPUCollisionType? cpuCollisionType = null;
			LogicData interactivityData = null;
			if (Instance._blockManager != null && Instance._blockManager.Raycast(origin, vector, num, out var blockId2, out var tHit, out var normal2) && tHit < num)
			{
				num = tHit;
				normal = normal2;
				blockId = blockId2;
				rigidId = null;
				boxId = null;
				cpuCollisionType = null;
				interactivityData = ((Instance._buildPartManager != null && Instance._buildPartManager.TryGetInteractivityData(blockId2, out var data)) ? data : null);
				flag = true;
			}
			if (Instance._heightfield != null && Instance._heightfield.RaycastRay(origin, vector, num, out var tHit2, out var normal3) && tHit2 < num)
			{
				num = tHit2;
				normal = normal3;
				blockId = null;
				rigidId = null;
				boxId = null;
				cpuCollisionType = null;
				interactivityData = null;
				flag = true;
			}
			if (cpuCollisionMask != CPUCollisionMask.NONE && Instance._box3DManager != null && Instance._box3DManager.TryRaycast(origin, vector * num, cpuCollisionMask, out var hit))
			{
				float num2 = num * hit.fraction;
				if (num2 <= num)
				{
					num = num2;
					normal = hit.normal;
					rigidId = ((hit.entity is RigidTransform rigidTransform) ? new int?(rigidTransform.id) : ((int?)null));
					boxId = hit.shapeId;
					cpuCollisionType = hit.type;
					blockId = null;
					interactivityData = ((Instance._buildPartManager != null && Instance._buildPartManager.TryGetCpuInteractivityData(hit.shapeId, out var data2)) ? data2 : null);
					flag = true;
				}
			}
			if (flag)
			{
				hitInfo.point = origin + vector * num;
				hitInfo.normal = normal;
				hitInfo.blockId = blockId;
				hitInfo.interactivityData = interactivityData;
				hitInfo.rigidId = rigidId;
				hitInfo.boxId = boxId;
				hitInfo.cpuCollisionType = cpuCollisionType;
				hitInfo.distance = num;
				return true;
			}
			return false;
		}

		public static bool RaycastAll(Vector3 origin, Vector3 direction, float maxDistance, out IReadOnlyList<HitInfo> hitInfos)
		{
			if (Instance == null)
			{
				hitInfos = Array.Empty<HitInfo>();
				return false;
			}
			float magnitude = direction.magnitude;
			if (magnitude < 1E-06f)
			{
				hitInfos = Array.Empty<HitInfo>();
				return false;
			}
			Vector3 vector = direction / magnitude;
			Instance._raycastAllBuffer.Clear();
			if (Instance._blockManager != null && Instance._blockManager.Raycast(origin, vector, maxDistance, out var blockId, out var tHit, out var normal))
			{
				LogicData data = null;
				if (Instance._buildPartManager != null)
				{
					Instance._buildPartManager.TryGetInteractivityData(blockId, out data);
				}
				Instance._raycastAllBuffer.Add(new HitInfo
				{
					point = origin + vector * tHit,
					normal = normal,
					blockId = blockId,
					interactivityData = data,
					rigidId = null,
					boxId = null,
					cpuCollisionType = null,
					distance = tHit
				});
			}
			if (Instance._box3DManager != null)
			{
				Instance._boxRaycastAllBuffer.Clear();
				Instance._box3DManager.RaycastAll(origin, vector * maxDistance, CPUCollisionMask.DEFAULT, Instance._boxRaycastAllBuffer);
				for (int i = 0; i < Instance._boxRaycastAllBuffer.Count; i++)
				{
					Box3DManager.Hit hit = Instance._boxRaycastAllBuffer[i];
					LogicData data2 = null;
					if (Instance._buildPartManager != null)
					{
						Instance._buildPartManager.TryGetCpuInteractivityData(hit.shapeId, out data2);
					}
					Instance._raycastAllBuffer.Add(new HitInfo
					{
						point = hit.point,
						normal = hit.normal,
						blockId = null,
						interactivityData = data2,
						rigidId = ((hit.entity is RigidTransform rigidTransform) ? new int?(rigidTransform.id) : ((int?)null)),
						boxId = hit.shapeId,
						cpuCollisionType = hit.type,
						distance = maxDistance * hit.fraction
					});
				}
			}
			if (Instance._heightfield != null && Instance._heightfield.RaycastRay(origin, vector, maxDistance, out var tHit2, out var normal2))
			{
				Instance._raycastAllBuffer.Add(new HitInfo
				{
					point = origin + vector * tHit2,
					normal = normal2,
					blockId = null,
					interactivityData = null,
					rigidId = null,
					boxId = null,
					cpuCollisionType = null,
					distance = tHit2
				});
			}
			Instance._raycastAllBuffer.Sort((HitInfo left, HitInfo right) => left.distance.CompareTo(right.distance));
			hitInfos = Instance._raycastAllBuffer;
			return Instance._raycastAllBuffer.Count > 0;
		}
	}
}
