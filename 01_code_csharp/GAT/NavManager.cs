using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class NavManager : MonoBehaviour
	{
		private sealed class WaterNavigationSnapshot
		{
			public static readonly WaterNavigationSnapshot Empty = new WaterNavigationSnapshot(new Dictionary<uint, WaterNavChunkData>(), new Dictionary<uint, uint>(), 0, 0u);

			public readonly Dictionary<uint, WaterNavChunkData> chunks;

			public readonly Dictionary<uint, uint> revisions;

			public readonly int verticalTolerance;

			public readonly uint configurationRevision;

			public WaterNavigationSnapshot(Dictionary<uint, WaterNavChunkData> chunks, Dictionary<uint, uint> revisions, int verticalTolerance, uint configurationRevision)
			{
				this.chunks = chunks;
				this.revisions = revisions;
				this.verticalTolerance = verticalTolerance;
				this.configurationRevision = configurationRevision;
			}

			public uint GetRevision(uint chunkKey)
			{
				if (!revisions.TryGetValue(chunkKey, out var value))
				{
					return 0u;
				}
				return value;
			}
		}

		internal readonly struct ChunkTopologyVersion
		{
			public readonly uint geometryRevision;

			public readonly uint waterRevision;

			public readonly uint waterConfigurationRevision;

			public readonly bool wasCurrent;

			public ChunkTopologyVersion(uint geometryRevision, uint waterRevision, uint waterConfigurationRevision, bool wasCurrent = true)
			{
				this.geometryRevision = geometryRevision;
				this.waterRevision = waterRevision;
				this.waterConfigurationRevision = waterConfigurationRevision;
				this.wasCurrent = wasCurrent;
			}

			public bool Matches(ChunkTopologyVersion other)
			{
				if (geometryRevision == other.geometryRevision && waterRevision == other.waterRevision)
				{
					return waterConfigurationRevision == other.waterConfigurationRevision;
				}
				return false;
			}
		}

		private sealed class NavPreventHeightTracker
		{
			public readonly int[] countsByLocalY = new int[8];

			public int maxLocalY = -1;
		}

		private sealed class RainRoofChunk
		{
			public readonly byte[] maxRoofCellY = new byte[64];

			public uint roofMaskLow;

			public uint roofMaskHigh;
		}

		private readonly struct MatchEntry
		{
			public readonly uint group;

			public readonly uint faceIdx;

			public MatchEntry(uint _group, uint _faceIdx)
			{
				group = _group;
				faceIdx = _faceIdx;
			}
		}

		internal sealed class Chunk
		{
			public const int FaceArea = 64;

			public const ushort NoFaceEntry = ushort.MaxValue;

			public readonly byte[] floodGroupSideBitmasks;

			public readonly ushort[] cellFaceSides;

			public readonly ushort[] cellFloodGroups;

			public readonly ChunkTopologyVersion version;

			public Chunk(byte[] floodGroupSideBitmasks, ushort[] cellFaceSides, ushort[] cellFloodGroups, ChunkTopologyVersion version)
			{
				this.floodGroupSideBitmasks = floodGroupSideBitmasks;
				this.cellFaceSides = cellFaceSides;
				this.cellFloodGroups = cellFloodGroups;
				this.version = version;
			}
		}

		public readonly struct FlowFieldSearchResult
		{
			public readonly uint flowFieldIndex;

			public readonly uint avgSideCoordPacked;

			public FlowFieldSearchResult(uint _flowFieldIndex, uint _avgSideCoordPacked)
			{
				flowFieldIndex = _flowFieldIndex;
				avgSideCoordPacked = _avgSideCoordPacked;
			}
		}

		private static readonly List<FlowFieldSearchResult> emptyTransitionList = new List<FlowFieldSearchResult>(0);

		internal static readonly NativeArrayPool<int3> CellsPool = new NativeArrayPool<int3>();

		internal static readonly NativeArrayPool<float3> FlowsPool = new NativeArrayPool<float3>();

		[SerializeField]
		private ComputeShader flowFieldShader;

		[SerializeField]
		private float encapsulateCheckInterval = 1f;

		[SerializeField]
		private float flowFieldRefreshInterval = 0.5f;

		[Min(1f)]
		[SerializeField]
		private int maxChunkFloodGroupResolvesPerFrame = 16;

		[SerializeField]
		private GAT gat;

		[Header("Debug")]
		[Range(-1f, 7f)]
		[SerializeField]
		private int gizmoIndex;

		[SerializeField]
		private bool showPrevents;

		[SerializeField]
		private bool showSearchCells;

		[SerializeField]
		private bool showSearchChunks;

		[SerializeField]
		private bool showChunks;

		[SerializeField]
		private bool printSearchTime;

		public const int MAX_FLOW_FIELDS = 255;

		private const int INITIAL_FLOW_FIELD_CAPACITY = 10;

		private const float dropDownTolerance = 1f;

		private const float minAllowedWalkableDot = 0.707f;

		private const float maxWalkableNormalLengthSq = 2.0006042f;

		private const float platformEdgeFlushTolerance = 0.01f;

		private const byte RainRoofSideMask = 16;

		private ComputeBuffer debugBuffer;

		private readonly ComputeBufferPool _flowUploadBufferPool = ComputeBufferPool.GetShared(12, ComputeBufferType.Default);

		private ComputeBuffer flowBucketCountsBuffer;

		private ComputeBuffer flowKeysBuffer;

		private ComputeBuffer flowValuesBuffer;

		private int flowFieldCapacity;

		private byte nextNewFlowFieldSlot;

		private readonly Stack<byte> freeFlowFieldSlots = new Stack<byte>();

		private readonly bool[] reservedFlowFieldSlots = new bool[255];

		private NativeHashMap<uint, byte> cellInfos;

		private readonly Dictionary<BuildPart.NavEdge, byte> navPreventOverlapCounts = new Dictionary<BuildPart.NavEdge, byte>();

		private readonly Dictionary<uint, NavPreventHeightTracker> navPreventHeightsByChunk = new Dictionary<uint, NavPreventHeightTracker>();

		private readonly Dictionary<uint, RainRoofChunk> rainRoofHeightsByChunk = new Dictionary<uint, RainRoofChunk>();

		private readonly List<FloodPathRequest> floodPathRequests = new List<FloodPathRequest>();

		private readonly Dictionary<byte, FlowField> activeFlowFields = new Dictionary<byte, FlowField>();

		private readonly ConcurrentDictionary<uint, Chunk> chunks = new ConcurrentDictionary<uint, Chunk>();

		private readonly HashSet<uint> chunkCoordsNeedingConnectionUpdate = new HashSet<uint>();

		private readonly ConcurrentDictionary<uint, uint> chunkGeometryRevisions = new ConcurrentDictionary<uint, uint>();

		private readonly ConcurrentDictionary<uint, byte> requestedChunkResolutions = new ConcurrentDictionary<uint, byte>();

		private readonly ConcurrentQueue<uint> chunkResolutionQueue = new ConcurrentQueue<uint>();

		private NativeHashMap<uint, bool> fastCellTransitionCache;

		private volatile WaterNavigationSnapshot waterNavigation = WaterNavigationSnapshot.Empty;

		private uint nextWaterTopologyRevision;

		private int topologyEpoch;

		[ThreadStatic]
		private static List<MatchEntry> threadMatchScratch;

		private readonly List<FloodPathRequest> pendingDisposals = new List<FloodPathRequest>();

		private readonly Dictionary<int, double> floodPathRequestSearchStartTimes = new Dictionary<int, double>();

		private const int HorizontalChunkGridSize = 512;

		internal int TopologyEpoch => Volatile.Read(ref topologyEpoch);

		public int ActiveFlowFieldCount => activeFlowFields.Count;

		public bool HasAvailableFlowFieldSlot
		{
			get
			{
				if (!World.isShuttingDown)
				{
					WorldSerializer worldSerializer = World.worldSerializer;
					if ((object)worldSerializer == null || !worldSerializer.isLoadingInProgress)
					{
						if (freeFlowFieldSlots.Count <= 0)
						{
							return nextNewFlowFieldSlot < byte.MaxValue;
						}
						return true;
					}
				}
				return false;
			}
		}

		public event Action<uint> onRainRoofHeightsChanged;

		private static bool WaterNavDataEquals(WaterNavChunkData a, WaterNavChunkData b)
		{
			if (a.surfaceY == b.surfaceY && a.wetMaskLow == b.wetMaskLow)
			{
				return a.wetMaskHigh == b.wetMaskHigh;
			}
			return false;
		}

		private static bool TryGetWaterNavigation(WaterNavigationSnapshot snapshot, Vector3Int cell, out WaterNavChunkData waterChunk, out bool wet)
		{
			int chunkX = cell.x >> Cell.chunkShiftSize;
			int chunkZ = cell.z >> Cell.chunkShiftSize;
			if (!snapshot.chunks.TryGetValue(PackHorizontalChunk(chunkX, chunkZ), out waterChunk))
			{
				wet = false;
				return false;
			}
			int num = (cell.z & 7) * 8 + (cell.x & 7);
			wet = ((num < 32) ? (((waterChunk.wetMaskLow >> num) & 1) != 0) : (((waterChunk.wetMaskHigh >> num - 32) & 1) != 0));
			return true;
		}

		private static bool IsWaterNavigationCell(WaterNavigationSnapshot snapshot, Vector3Int cell)
		{
			if (!TryGetWaterNavigation(snapshot, cell, out var waterChunk, out var wet) || !wet)
			{
				return false;
			}
			int surfaceY = (int)waterChunk.surfaceY;
			if (cell.y <= surfaceY)
			{
				return cell.y >= surfaceY - snapshot.verticalTolerance;
			}
			return false;
		}

		private bool IsWaterNavigationCell(Vector3Int cell)
		{
			return IsWaterNavigationCell(waterNavigation, cell);
		}

		private bool TryGetWaterNavigationRange(Vector3Int chunkCoord, out int minY, out int maxY)
		{
			WaterNavigationSnapshot waterNavigationSnapshot = waterNavigation;
			if (waterNavigationSnapshot.chunks.TryGetValue(PackHorizontalChunk(chunkCoord.x, chunkCoord.z), out var value))
			{
				maxY = (int)value.surfaceY;
				minY = maxY - waterNavigationSnapshot.verticalTolerance;
				return true;
			}
			minY = 0;
			maxY = 0;
			return false;
		}

		public void UpdateWaterNavigation(int originChunkX, int originChunkZ, int resolution, int verticalTolerance, WaterNavChunkData[] chunkData)
		{
			if (resolution <= 0 || chunkData == null || chunkData.Length != resolution * resolution)
			{
				return;
			}
			Dictionary<uint, WaterNavChunkData> dictionary = new Dictionary<uint, WaterNavChunkData>();
			int num = Mathf.Max(0, Cell.chunkMinX - originChunkX);
			int num2 = Mathf.Min(resolution, Cell.chunkMaxX - originChunkX + 1);
			int num3 = Mathf.Max(0, Cell.chunkMinZ - originChunkZ);
			int num4 = Mathf.Min(resolution, Cell.chunkMaxZ - originChunkZ + 1);
			for (int i = num3; i < num4; i++)
			{
				for (int j = num; j < num2; j++)
				{
					WaterNavChunkData value = chunkData[i * resolution + j];
					if ((value.wetMaskLow | value.wetMaskHigh) != 0)
					{
						dictionary.Add(PackHorizontalChunk(originChunkX + j, originChunkZ + i), value);
					}
				}
			}
			WaterNavigationSnapshot waterNavigationSnapshot = waterNavigation;
			Dictionary<uint, uint> dictionary2 = new Dictionary<uint, uint>(dictionary.Count);
			bool flag = waterNavigationSnapshot.verticalTolerance != verticalTolerance;
			bool flag2 = flag;
			foreach (KeyValuePair<uint, WaterNavChunkData> item in dictionary)
			{
				if (waterNavigationSnapshot.chunks.TryGetValue(item.Key, out var value2) && WaterNavDataEquals(value2, item.Value))
				{
					dictionary2.Add(item.Key, waterNavigationSnapshot.GetRevision(item.Key));
					continue;
				}
				flag2 = true;
				dictionary2.Add(item.Key, ++nextWaterTopologyRevision);
			}
			if (!flag2)
			{
				foreach (uint key in waterNavigationSnapshot.chunks.Keys)
				{
					if (!dictionary.ContainsKey(key))
					{
						flag2 = true;
						break;
					}
				}
			}
			uint configurationRevision = (flag ? (++nextWaterTopologyRevision) : waterNavigationSnapshot.configurationRevision);
			waterNavigation = new WaterNavigationSnapshot(dictionary, dictionary2, verticalTolerance, configurationRevision);
			if (flag2)
			{
				topologyEpoch++;
			}
		}

		private void Awake()
		{
			cellInfos = new NativeHashMap<uint, byte>(512, Allocator.Persistent);
			fastCellTransitionCache = new NativeHashMap<uint, bool>(512, Allocator.Persistent);
			if (World.blockManager != null)
			{
				World.blockManager.onBlockAdded += OnBlockAdded;
			}
			if (World.heightfield != null)
			{
				World.heightfield.OnHeightfieldPointModified += OnHeightfieldPointModified;
			}
			debugBuffer = new ComputeBuffer(1, 16);
			EnsureFlowFieldCapacity(10);
		}

		private void OnDestroy()
		{
			if (World.blockManager != null)
			{
				World.blockManager.onBlockAdded -= OnBlockAdded;
			}
			if (World.heightfield != null)
			{
				World.heightfield.OnHeightfieldPointModified -= OnHeightfieldPointModified;
			}
			for (int num = floodPathRequests.Count - 1; num >= 0; num--)
			{
				BeginFloodPathRequestDisposal(floodPathRequests[num]);
			}
			floodPathRequests.Clear();
			foreach (FloodPathRequest pendingDisposal in pendingDisposals)
			{
				pendingDisposal.WaitForTaskCompletion();
				pendingDisposal.FinalizeDisposal();
				ReleaseFlowFieldStorage(pendingDisposal.flowFieldId);
			}
			pendingDisposals.Clear();
			foreach (FlowField item in new List<FlowField>(activeFlowFields.Values))
			{
				item.Dispose();
			}
			activeFlowFields.Clear();
			freeFlowFieldSlots.Clear();
			nextNewFlowFieldSlot = 0;
			floodPathRequestSearchStartTimes.Clear();
			debugBuffer?.Release();
			flowBucketCountsBuffer?.Release();
			flowKeysBuffer?.Release();
			flowValuesBuffer?.Release();
			cellInfos.Dispose();
			fastCellTransitionCache.Dispose();
			navPreventOverlapCounts.Clear();
			navPreventHeightsByChunk.Clear();
			rainRoofHeightsByChunk.Clear();
			CellsPool.DisposeAll();
			FlowsPool.DisposeAll();
		}

		private byte AllocateFlowField()
		{
			if (!World.isShuttingDown)
			{
				WorldSerializer worldSerializer = World.worldSerializer;
				if ((object)worldSerializer == null || !worldSerializer.isLoadingInProgress)
				{
					byte b;
					if (freeFlowFieldSlots.Count > 0)
					{
						b = freeFlowFieldSlots.Pop();
					}
					else
					{
						if (nextNewFlowFieldSlot >= byte.MaxValue)
						{
							return byte.MaxValue;
						}
						b = nextNewFlowFieldSlot++;
					}
					reservedFlowFieldSlots[b] = true;
					Debug.Log($"Allocated flow field slot {b}");
					EnsureFlowFieldCapacity(b + 1);
					return b;
				}
			}
			return byte.MaxValue;
		}

		public FloodPathRequest CreateFloodPathRequest(Vector3Int end, int? goalRadius, int maxEndDropDownHeight, Action<FlowField> onFlowFieldReady = null, IReadOnlyList<InstanceDataExtraction> initialTargets = null)
		{
			if (!World.isShuttingDown)
			{
				WorldSerializer worldSerializer = World.worldSerializer;
				if ((object)worldSerializer == null || !worldSerializer.isLoadingInProgress)
				{
					byte b = AllocateFlowField();
					if (b == byte.MaxValue)
					{
						return null;
					}
					int endRadius = goalRadius ?? GetMinGoalRadius(initialTargets?.Count ?? 1);
					FloodPathRequest floodPathRequest = new FloodPathRequest(this, b, endRadius, maxEndDropDownHeight, onFlowFieldReady);
					floodPathRequests.Add(floodPathRequest);
					ClearFlowFieldSlotOnGPU(b);
					MarkFloodPathRequestSearchStart(b);
					floodPathRequest.SetEnd(end);
					if (initialTargets != null && initialTargets.Count > 0)
					{
						floodPathRequest.SetTargets(initialTargets);
					}
					return floodPathRequest;
				}
			}
			return null;
		}

		internal void SetAgentsFlowFieldIndex(FloodPathRequest request, Handle[] handles, byte flowFieldIndex, Action onComplete)
		{
			if (!IsActiveRequest(request) || World.gatUtilities == null)
			{
				onComplete?.Invoke();
				return;
			}
			World.gatUtilities.SetInstancesFlowFieldIndex(handles, flowFieldIndex, () =>
			{
				if (IsActiveRequest(request))
				{
					request.RefreshTargets();
				}
				onComplete?.Invoke();
			});
		}

		internal void RefreshFlowFieldTargets(FloodPathRequest request)
		{
			if (!IsActiveRequest(request) || !request.HasAssignedAgents || World.gatUtilities == null)
			{
				return;
			}
			World.gatUtilities.GetInstancesByFlowFieldIndex(request.flowFieldId, (IReadOnlyList<InstanceDataExtraction> extraction) =>
			{
				if (IsActiveRequest(request))
				{
					if (extraction == null)
					{
						request.NotifyFlowFieldReady(null);
					}
					else if (extraction.Count == 0)
					{
						if (request.ShouldRetryEmptyTargetExtraction())
						{
							request.lastTargetRefreshTime = Time.time;
						}
						else
						{
							request.NotifyFlowFieldReady(null);
						}
					}
					else
					{
						request.SetTargets(extraction);
					}
				}
			});
		}

		private bool IsActiveRequest(FloodPathRequest request)
		{
			if (request != null && !request.isDisposed)
			{
				return floodPathRequests.Contains(request);
			}
			return false;
		}

		private void OnFlowFieldDisposed(FlowField flowField)
		{
			if (flowField != null)
			{
				byte id = flowField.id;
				if (activeFlowFields.TryGetValue(id, out var value) && value == flowField)
				{
					activeFlowFields.Remove(id);
					ReturnFlowFieldSlot(id);
				}
			}
		}

		private void ReturnFlowFieldSlot(byte flowFieldId)
		{
			if (flowFieldId < nextNewFlowFieldSlot && !freeFlowFieldSlots.Contains(flowFieldId))
			{
				reservedFlowFieldSlots[flowFieldId] = false;
				Debug.Log($"Returned flow field slot {flowFieldId}");
				freeFlowFieldSlots.Push(flowFieldId);
			}
		}

		private void EnsureFlowFieldCapacity(int requiredCapacity)
		{
			if (flowFieldCapacity >= requiredCapacity)
			{
				return;
			}
			if (requiredCapacity > 255)
			{
				requiredCapacity = 255;
			}
			int num;
			if (flowFieldCapacity == 0)
			{
				num = Math.Max(requiredCapacity, 10);
			}
			else
			{
				for (num = flowFieldCapacity; num < requiredCapacity; num *= 2)
				{
				}
			}
			if (num > 255)
			{
				num = 255;
			}
			int num2 = num * 8192;
			int count = num2 * 4;
			ComputeBuffer computeBuffer = new ComputeBuffer(num2 / 8, 4);
			ComputeBuffer computeBuffer2 = new ComputeBuffer(count, 4);
			ComputeBuffer computeBuffer3 = new ComputeBuffer(count, 4);
			if (flowFieldCapacity > 0 && activeFlowFields.Count > 0)
			{
				int num3 = flowFieldCapacity * 8192;
				int num4 = num3 * 4;
				uint[] data = new uint[num3 / 8];
				uint[] data2 = new uint[num4];
				uint[] data3 = new uint[num4];
				flowBucketCountsBuffer.GetData(data);
				flowKeysBuffer.GetData(data2);
				flowValuesBuffer.GetData(data3);
				computeBuffer.SetData(data, 0, 0, num3 / 8);
				computeBuffer2.SetData(data2, 0, 0, num4);
				computeBuffer3.SetData(data3, 0, 0, num4);
			}
			flowBucketCountsBuffer?.Release();
			flowKeysBuffer?.Release();
			flowValuesBuffer?.Release();
			flowBucketCountsBuffer = computeBuffer;
			flowKeysBuffer = computeBuffer2;
			flowValuesBuffer = computeBuffer3;
			flowFieldCapacity = num;
			Shader.SetGlobalInt(Constants.flowFieldCapacityID, flowFieldCapacity);
		}

		private uint GetChunkSideCenter(uint chunkCoordPacked, Side side)
		{
			Vector3Int vector3Int = Cell.ToCellCoord(Cell.Unpack(chunkCoordPacked));
			int num = 4;
			Vector3Int v = vector3Int + new Vector3Int(num, 0, num);
			switch (side)
			{
			case Side.FRONT:
				v.z = vector3Int.z + 8 - 1;
				break;
			case Side.BACK:
				v.z = vector3Int.z;
				break;
			case Side.RIGHT:
				v.x = vector3Int.x + 8 - 1;
				break;
			case Side.LEFT:
				v.x = vector3Int.x;
				break;
			case Side.UP:
				v.y = vector3Int.y + 8 - 1;
				break;
			case Side.DOWN:
				v.y = vector3Int.y;
				break;
			}
			return Cell.Pack(v);
		}

		private static List<MatchEntry> GetThreadMatchScratch()
		{
			return threadMatchScratch ?? (threadMatchScratch = new List<MatchEntry>(16));
		}

		private ChunkTopologyVersion GetRequiredChunkTopologyVersion(uint chunkCoordPacked)
		{
			chunkGeometryRevisions.TryGetValue(chunkCoordPacked, out var value);
			Vector3Int vector3Int = Cell.Unpack(chunkCoordPacked);
			WaterNavigationSnapshot waterNavigationSnapshot = waterNavigation;
			uint chunkKey = PackHorizontalChunk(vector3Int.x, vector3Int.z);
			return new ChunkTopologyVersion(value, waterNavigationSnapshot.GetRevision(chunkKey), waterNavigationSnapshot.configurationRevision);
		}

		private Chunk GetChunkForRead(uint chunkCoordPacked, FloodPathRequest request)
		{
			ChunkTopologyVersion requiredChunkTopologyVersion = GetRequiredChunkTopologyVersion(chunkCoordPacked);
			chunks.TryGetValue(chunkCoordPacked, out var value);
			bool flag = value?.version.Matches(requiredChunkTopologyVersion) ?? false;
			request?.RecordTopologyDependency(chunkCoordPacked, new ChunkTopologyVersion(requiredChunkTopologyVersion.geometryRevision, requiredChunkTopologyVersion.waterRevision, requiredChunkTopologyVersion.waterConfigurationRevision, flag));
			if (!flag)
			{
				RequestChunkResolution(chunkCoordPacked);
			}
			return value;
		}

		private void RequestChunkResolution(uint chunkCoordPacked)
		{
			if (requestedChunkResolutions.TryAdd(chunkCoordPacked, 0))
			{
				chunkResolutionQueue.Enqueue(chunkCoordPacked);
			}
		}

		internal bool IsTopologyDependencyCurrent(uint chunkCoordPacked, ChunkTopologyVersion dependency)
		{
			ChunkTopologyVersion requiredChunkTopologyVersion = GetRequiredChunkTopologyVersion(chunkCoordPacked);
			int num;
			if (dependency.wasCurrent && dependency.Matches(requiredChunkTopologyVersion) && chunks.TryGetValue(chunkCoordPacked, out var value))
			{
				num = (value.version.Matches(requiredChunkTopologyVersion) ? 1 : 0);
				if (num != 0)
				{
					goto IL_0043;
				}
			}
			else
			{
				num = 0;
			}
			RequestChunkResolution(chunkCoordPacked);
			goto IL_0043;
			IL_0043:
			return (byte)num != 0;
		}

		public List<FlowFieldSearchResult> _ASYNC_ONLY_GetChunkTransitions(uint chunkCoordPacked, uint allowedSrcGroup, Side side, FloodPathRequest request = null)
		{
			if (World.isShuttingDown)
			{
				return emptyTransitionList;
			}
			int4 int5 = Cell.cellNeighbors[(int)side];
			uint num = (uint)(chunkCoordPacked + int5.w);
			Vector3Int vector3Int = Cell.Unpack(num);
			if (!Cell.IsChunkCoordInBounds(vector3Int))
			{
				return emptyTransitionList;
			}
			Vector3Int chunkCorner = Cell.ToCellCoord(vector3Int);
			Chunk chunkForRead = GetChunkForRead(chunkCoordPacked, request);
			Chunk chunkForRead2 = GetChunkForRead(num, request);
			Side side2 = BuildPart.InvertSide(side);
			int num2 = (int)side2;
			ushort[] array = chunkForRead?.cellFaceSides;
			ushort[] array2 = chunkForRead2?.cellFaceSides;
			List<FlowFieldSearchResult> list = new List<FlowFieldSearchResult>();
			uint addedMask = 0u;
			int num3 = (int)side * 64;
			int num4 = num2 * 64;
			if (chunkForRead == null)
			{
				if (chunkForRead2 == null)
				{
					list.Add(new FlowFieldSearchResult(0u, GetChunkSideCenter(num, side2)));
				}
				else if (array2 != null)
				{
					for (int i = 0; i < 64; i++)
					{
						uint num5 = array2[num4 + i];
						if (num5 != 65535 && TryMarkAdded(ref addedMask, num5, list))
						{
							list.Add(new FlowFieldSearchResult(num5, ComputeFaceGroupRepresentative(array2, num4, num2, chunkCorner, num5)));
						}
					}
				}
			}
			else if (array != null && allowedSrcGroup < chunkForRead.floodGroupSideBitmasks.Length)
			{
				if (chunkForRead2 == null)
				{
					if ((chunkForRead.floodGroupSideBitmasks[allowedSrcGroup] & (1 << (int)side)) != 0)
					{
						list.Add(new FlowFieldSearchResult(0u, GetChunkSideCenter(num, side2)));
					}
				}
				else if (array2 != null)
				{
					List<MatchEntry> list2 = GetThreadMatchScratch();
					list2.Clear();
					for (int j = 0; j < 64; j++)
					{
						if (array[num3 + j] == allowedSrcGroup)
						{
							uint num6 = array2[num4 + j];
							if (num6 != 65535)
							{
								list2.Add(new MatchEntry(num6, (uint)j));
							}
						}
					}
					int count = list2.Count;
					for (int k = 0; k < count; k++)
					{
						uint num7 = list2[k].group;
						if (TryMarkAdded(ref addedMask, num7, list))
						{
							list.Add(new FlowFieldSearchResult(num7, ComputeMatchGroupRepresentative(list2, k, count, num7, num2, chunkCorner)));
						}
					}
				}
			}
			return list;
		}

		private static uint ComputeMatchGroupRepresentative(List<MatchEntry> matches, int startIdx, int matchCount, uint group, int dstSideIdx, Vector3Int chunkCorner)
		{
			int num = 0;
			int num2 = 0;
			int num3 = 0;
			for (int i = startIdx; i < matchCount; i++)
			{
				if (matches[i].group == group)
				{
					int faceIdx = (int)matches[i].faceIdx;
					num += faceIdx & 7;
					num2 += (faceIdx >> 3) & 7;
					num3++;
				}
			}
			float num4 = (float)num / (float)num3;
			float num5 = (float)num2 / (float)num3;
			int faceIdx2 = (int)matches[startIdx].faceIdx;
			float num6 = float.PositiveInfinity;
			for (int j = startIdx; j < matchCount; j++)
			{
				if (matches[j].group == group)
				{
					int faceIdx3 = (int)matches[j].faceIdx;
					int num7 = faceIdx3 & 7;
					int num8 = (faceIdx3 >> 3) & 7;
					float num9 = (float)num7 - num4;
					float num10 = (float)num8 - num5;
					float num11 = num9 * num9 + num10 * num10;
					if (num11 < num6)
					{
						num6 = num11;
						faceIdx2 = faceIdx3;
					}
				}
			}
			return FaceIndexToCellPacked(faceIdx2, dstSideIdx, chunkCorner);
		}

		private static uint ComputeFaceGroupRepresentative(ushort[] face, int baseIdx, int sideIdx, Vector3Int chunkCorner, uint group)
		{
			int num = 0;
			int num2 = 0;
			int num3 = 0;
			for (int i = 0; i < 64; i++)
			{
				if (face[baseIdx + i] == group)
				{
					num += i & 7;
					num2 += (i >> 3) & 7;
					num3++;
				}
			}
			if (num3 == 0)
			{
				return Cell.Pack(Vector3Int.zero);
			}
			float num4 = (float)num / (float)num3;
			float num5 = (float)num2 / (float)num3;
			int faceIdx = 0;
			float num6 = float.PositiveInfinity;
			for (int j = 0; j < 64; j++)
			{
				if (face[baseIdx + j] == group)
				{
					int num7 = j & 7;
					int num8 = (j >> 3) & 7;
					float num9 = (float)num7 - num4;
					float num10 = (float)num8 - num5;
					float num11 = num9 * num9 + num10 * num10;
					if (num11 < num6)
					{
						num6 = num11;
						faceIdx = j;
					}
				}
			}
			return FaceIndexToCellPacked(faceIdx, sideIdx, chunkCorner);
		}

		private static bool TryMarkAdded(ref uint addedMask, uint group, List<FlowFieldSearchResult> dstGroups)
		{
			if (group < 32)
			{
				uint num = (uint)(1 << (int)group);
				if ((addedMask & num) != 0)
				{
					return false;
				}
				addedMask |= num;
				return true;
			}
			for (int i = 0; i < dstGroups.Count; i++)
			{
				if (dstGroups[i].flowFieldIndex == group)
				{
					return false;
				}
			}
			return true;
		}

		public bool IsWalkableNavPrevent(Vector3Int cell)
		{
			if (cell.y <= 0)
			{
				return false;
			}
			uint key = Cell.Pack(new Vector3Int(cell.x, cell.y - 1, cell.z));
			if (cellInfos.TryGetValue(key, out var item))
			{
				return (item & 0x10) != 0;
			}
			return false;
		}

		public bool IsLateralSlideAllowed(Vector3Int cell, Side side)
		{
			if (side >= Side.UP)
			{
				return false;
			}
			uint key = Cell.Pack(cell);
			if (cellInfos.TryGetValue(key, out var item) && (item & (1 << (int)side)) != 0)
			{
				return false;
			}
			Vector3Int vector3Int = cell + Cell.allSides[(int)side];
			if (!Cell.IsCellCoordInBounds(vector3Int))
			{
				return false;
			}
			int num = (int)Cell.oppositeSides[(int)side];
			uint key2 = Cell.Pack(vector3Int);
			if (cellInfos.TryGetValue(key2, out var item2))
			{
				return (item2 & (1 << num)) == 0;
			}
			return true;
		}

		public bool IsWalkableSurface(Vector3Int cell)
		{
			WaterNavigationSnapshot snapshot = waterNavigation;
			if ((TryGetWaterNavigation(snapshot, cell, out var waterChunk, out var wet) & wet) && cell.y <= waterChunk.surfaceY)
			{
				return IsWaterNavigationCell(snapshot, cell);
			}
			if (!IsWalkableNavPrevent(cell))
			{
				return IsWalkableHeightfield(cell);
			}
			return true;
		}

		private bool IsWalkableSurface(Vector3Int cell, Side movementDirection)
		{
			if (movementDirection != Side.DOWN || World.heightfield == null)
			{
				return IsWalkableSurface(cell);
			}
			World.heightfield.GetCellCornerHeights(cell.x, cell.z, out var hA, out var hB, out var hC, out var hD);
			float f = Mathf.Min(Mathf.Min(hA, hB), Mathf.Min(hC, hD));
			if (cell.y < Mathf.FloorToInt(f))
			{
				return false;
			}
			WaterNavigationSnapshot snapshot = waterNavigation;
			if ((TryGetWaterNavigation(snapshot, cell, out var waterChunk, out var wet) & wet) && cell.y <= waterChunk.surfaceY)
			{
				return IsWaterNavigationCell(snapshot, cell);
			}
			if (!IsWalkableNavPrevent(cell))
			{
				return IsWalkableHeightfield(cell.y, hA, hB, hC, hD);
			}
			return true;
		}

		public Vector3Int DropDownToWalkable(Vector3Int cell, int maxFallHeight)
		{
			cell.y = Mathf.Max(cell.y, 0);
			if (World.heightfield == null || IsWalkableNavPrevent(cell) || IsWaterNavigationCell(cell))
			{
				return cell;
			}
			int num = Mathf.FloorToInt(World.heightfield.GetWorldHeightAtQuadCenter(cell.x, cell.z));
			if (cell.y <= num)
			{
				return cell;
			}
			int num2 = Mathf.Max(num, cell.y - maxFallHeight);
			for (int num3 = cell.y - 1; num3 >= num2; num3--)
			{
				Vector3Int vector3Int = new Vector3Int(cell.x, num3, cell.z);
				if (IsWalkableNavPrevent(vector3Int) || IsWaterNavigationCell(vector3Int))
				{
					return vector3Int;
				}
			}
			return new Vector3Int(cell.x, num2, cell.z);
		}

		public bool IsWalkableHeightfield(Vector3Int cell)
		{
			if (World.heightfield == null)
			{
				return cell.y == 0;
			}
			World.heightfield.GetCellCornerHeights(cell.x, cell.z, out var hA, out var hB, out var hC, out var hD);
			return IsWalkableHeightfield(cell.y, hA, hB, hC, hD);
		}

		private static bool IsWalkableHeightfield(int cellY, float hA, float hB, float hC, float hD)
		{
			if (!IsCellRestingOnTriangleABC(cellY, hA, hB, hC))
			{
				return IsCellRestingOnTriangleACD(cellY, hA, hC, hD);
			}
			return true;
		}

		private static bool IsCellRestingOnTriangleABC(int cellY, float hA, float hB, float hC)
		{
			return IsCellRestingOnTriangle(cellY, hA, hB, hC, hA - hB, hB - hC);
		}

		private static bool IsCellRestingOnTriangleACD(int cellY, float hA, float hC, float hD)
		{
			return IsCellRestingOnTriangle(cellY, hA, hC, hD, hD - hC, hA - hD);
		}

		private static bool IsCellRestingOnTriangle(int cellY, float h1, float h2, float h3, float normalX, float normalZ)
		{
			if (normalX * normalX + 1f + normalZ * normalZ > 2.0006042f)
			{
				return false;
			}
			float num = Mathf.Min(Mathf.Min(h1, h2), h3);
			float num2 = Mathf.Max(Mathf.Max(h1, h2), h3);
			if ((float)cellY >= num - 0.51f)
			{
				return (float)cellY <= num2;
			}
			return false;
		}

		private static bool IsEdgeFlushWithPlatform(float edgeHeight0, float edgeHeight1, int platformY)
		{
			if (Mathf.Abs(edgeHeight0 - (float)platformY) <= 0.01f)
			{
				return Mathf.Abs(edgeHeight1 - (float)platformY) <= 0.01f;
			}
			return false;
		}

		private static bool IsNullHeightfieldLateralTransitionWalkable(Vector3Int cell, Vector3Int dstCell, bool srcWalkableNavPrevent, bool dstWalkableNavPrevent)
		{
			if (!srcWalkableNavPrevent && cell.y != 0)
			{
				return false;
			}
			if (!dstWalkableNavPrevent && dstCell.y != 0)
			{
				return false;
			}
			if (srcWalkableNavPrevent == dstWalkableNavPrevent)
			{
				return true;
			}
			return cell.y == dstCell.y;
		}

		private bool IsLateralTransitionWalkable(Vector3Int cell, Side side, Vector3Int dstCell, bool srcWalkableNavPrevent, bool dstWalkableNavPrevent, Accomodation accomodation)
		{
			uint key = Cell.Pack(cell);
			if (cellInfos.TryGetValue(key, out var item) && (item & (1 << (int)side)) != 0)
			{
				return false;
			}
			bool num = IsWaterNavigationCell(cell);
			bool flag = IsWaterNavigationCell(dstCell);
			if (num | flag)
			{
				int num2 = (int)Cell.oppositeSides[(int)side];
				if (cellInfos.TryGetValue(Cell.Pack(dstCell), out var item2) && (item2 & (1 << num2)) != 0)
				{
					return false;
				}
				if (IsWalkableSurface(cell))
				{
					return IsWalkableSurface(dstCell);
				}
				return false;
			}
			if (srcWalkableNavPrevent & dstWalkableNavPrevent)
			{
				return true;
			}
			if (World.heightfield == null)
			{
				return IsNullHeightfieldLateralTransitionWalkable(cell, dstCell, srcWalkableNavPrevent, dstWalkableNavPrevent);
			}
			int x = cell.x;
			int z = cell.z;
			int y = cell.y;
			int y2 = dstCell.y;
			float scaledHeight2;
			float scaledHeight3;
			bool flag2;
			bool flag3;
			switch (side)
			{
			case Side.FRONT:
			{
				float scaledHeight9 = World.heightfield.GetScaledHeight(x, z);
				scaledHeight2 = World.heightfield.GetScaledHeight(x, z + 1);
				scaledHeight3 = World.heightfield.GetScaledHeight(x + 1, z + 1);
				float scaledHeight10 = World.heightfield.GetScaledHeight(x + 1, z + 2);
				flag2 = IsCellRestingOnTriangleACD(y, scaledHeight9, scaledHeight3, scaledHeight2);
				flag3 = IsCellRestingOnTriangleABC(y2, scaledHeight2, scaledHeight3, scaledHeight10);
				break;
			}
			case Side.BACK:
			{
				float scaledHeight7 = World.heightfield.GetScaledHeight(x, z - 1);
				scaledHeight2 = World.heightfield.GetScaledHeight(x, z);
				scaledHeight3 = World.heightfield.GetScaledHeight(x + 1, z);
				float scaledHeight8 = World.heightfield.GetScaledHeight(x + 1, z + 1);
				flag2 = IsCellRestingOnTriangleABC(y, scaledHeight2, scaledHeight3, scaledHeight8);
				flag3 = IsCellRestingOnTriangleACD(y2, scaledHeight7, scaledHeight3, scaledHeight2);
				break;
			}
			case Side.RIGHT:
			{
				float scaledHeight5 = World.heightfield.GetScaledHeight(x, z);
				scaledHeight2 = World.heightfield.GetScaledHeight(x + 1, z);
				scaledHeight3 = World.heightfield.GetScaledHeight(x + 1, z + 1);
				float scaledHeight6 = World.heightfield.GetScaledHeight(x + 2, z + 1);
				flag2 = IsCellRestingOnTriangleABC(y, scaledHeight5, scaledHeight2, scaledHeight3);
				flag3 = IsCellRestingOnTriangleACD(y2, scaledHeight2, scaledHeight6, scaledHeight3);
				break;
			}
			default:
			{
				float scaledHeight = World.heightfield.GetScaledHeight(x - 1, z);
				scaledHeight2 = World.heightfield.GetScaledHeight(x, z);
				scaledHeight3 = World.heightfield.GetScaledHeight(x, z + 1);
				float scaledHeight4 = World.heightfield.GetScaledHeight(x + 1, z + 1);
				flag2 = IsCellRestingOnTriangleACD(y, scaledHeight2, scaledHeight4, scaledHeight3);
				flag3 = IsCellRestingOnTriangleABC(y2, scaledHeight, scaledHeight2, scaledHeight3);
				break;
			}
			}
			int num3 = Mathf.Max(0, (int)(Mathf.CeilToInt(Mathf.Max(scaledHeight2, scaledHeight3)) - y2 + accomodation));
			int num4 = (int)Cell.oppositeSides[(int)side];
			for (int i = 0; i < num3; i++)
			{
				Vector3Int vector3Int = dstCell + Vector3Int.up * i;
				Vector3Int vector3Int2 = vector3Int + Vector3Int.up;
				if (!Cell.IsCellCoordInBounds(vector3Int2))
				{
					return false;
				}
				if (cellInfos.TryGetValue(Cell.Pack(vector3Int), out var item3) && (item3 & 0x10) != 0)
				{
					return false;
				}
				if (cellInfos.TryGetValue(Cell.Pack(vector3Int2), out var item4) && (item4 & (1 << num4)) != 0)
				{
					return false;
				}
			}
			if (!srcWalkableNavPrevent && !flag2)
			{
				return false;
			}
			if (!dstWalkableNavPrevent && !flag3)
			{
				return false;
			}
			if (srcWalkableNavPrevent && !IsEdgeFlushWithPlatform(scaledHeight2, scaledHeight3, y))
			{
				return false;
			}
			if (dstWalkableNavPrevent && !IsEdgeFlushWithPlatform(scaledHeight2, scaledHeight3, y2))
			{
				return false;
			}
			return true;
		}

		public bool IsTransitionAllowedAndBothWalkable(Vector3Int cell, Side side, Accomodation accomodation = Accomodation.ONE_UNIT_TALL)
		{
			int4 int5 = Cell.cellNeighbors[(int)side];
			Vector3Int vector3Int = cell + new Vector3Int(int5.x, int5.y, int5.z);
			if (!Cell.IsCellCoordInBounds(vector3Int))
			{
				return false;
			}
			if (side == Side.UP || side == Side.DOWN)
			{
				if (cellInfos.TryGetValue(Cell.Pack(cell), out var item) && (item & (1 << (int)side)) != 0)
				{
					return false;
				}
				return IsWalkableSurface(vector3Int, side);
			}
			bool srcWalkableNavPrevent = IsWalkableNavPrevent(cell);
			bool dstWalkableNavPrevent = IsWalkableNavPrevent(vector3Int);
			return IsLateralTransitionWalkable(cell, side, vector3Int, srcWalkableNavPrevent, dstWalkableNavPrevent, accomodation);
		}

		public void AddPrevent(BuildPart.NavEdge edge)
		{
			if (navPreventOverlapCounts.TryGetValue(edge, out var value))
			{
				navPreventOverlapCounts[edge] = (byte)(value + 1);
				return;
			}
			navPreventOverlapCounts[edge] = 1;
			ModifyPrevent(edge, prevent: true);
		}

		public void RemovePrevent(BuildPart.NavEdge edge)
		{
			if (navPreventOverlapCounts.TryGetValue(edge, out var value))
			{
				if (value == 1)
				{
					navPreventOverlapCounts.Remove(edge);
					ModifyPrevent(edge, prevent: false);
				}
				else
				{
					navPreventOverlapCounts[edge] = (byte)(value - 1);
				}
			}
		}

		private void ModifyPrevent(BuildPart.NavEdge edge, bool prevent)
		{
			Vector3Int cell = edge.cell;
			Side side = edge.side;
			int num = (int)side;
			Vector3Int cell2 = cell + Cell.allSides[num];
			Side side2 = Cell.oppositeSides[num];
			ModifySingleDirection(cell, side, prevent);
			ModifySingleDirection(cell2, side2, prevent);
		}

		private void ModifySingleDirection(Vector3Int cell, Side side, bool prevent)
		{
			byte b = (byte)(1 << (int)side);
			uint key = Cell.Pack(cell);
			bool flag = cellInfos.TryGetValue(key, out var item);
			byte b2 = (byte)(flag ? item : 0);
			if (!flag)
			{
				item = 0;
			}
			item = ((!prevent) ? ((byte)(item & (byte)(~b))) : ((byte)(item | b)));
			if (item != 0)
			{
				cellInfos[key] = item;
			}
			else if (flag)
			{
				cellInfos.Remove(key);
			}
			if (b2 == 0 && item != 0)
			{
				AddNavPreventHeight(cell);
			}
			else if (b2 != 0 && item == 0)
			{
				RemoveNavPreventHeight(cell);
			}
			if (((b2 ^ item) & 0x10) != 0)
			{
				UpdateRainRoofHeight(cell, (item & 0x10) != 0);
			}
			MarkCellInChunkForConnectionUpdate(cell);
		}

		private void AddNavPreventHeight(Vector3Int cell)
		{
			uint key = Cell.Pack(Cell.GetChunkCoord(cell));
			if (!navPreventHeightsByChunk.TryGetValue(key, out var value))
			{
				value = new NavPreventHeightTracker();
				navPreventHeightsByChunk.Add(key, value);
			}
			int num = cell.y & 7;
			value.countsByLocalY[num]++;
			if (num > value.maxLocalY)
			{
				value.maxLocalY = num;
			}
		}

		private void RemoveNavPreventHeight(Vector3Int cell)
		{
			uint key = Cell.Pack(Cell.GetChunkCoord(cell));
			if (!navPreventHeightsByChunk.TryGetValue(key, out var value))
			{
				return;
			}
			int num = cell.y & 7;
			if (value.countsByLocalY[num] <= 0)
			{
				return;
			}
			value.countsByLocalY[num]--;
			if (value.countsByLocalY[num] > 0 || value.maxLocalY != num)
			{
				return;
			}
			value.maxLocalY = -1;
			for (int num2 = num - 1; num2 >= 0; num2--)
			{
				if (value.countsByLocalY[num2] > 0)
				{
					value.maxLocalY = num2;
					break;
				}
			}
			if (value.maxLocalY < 0)
			{
				navPreventHeightsByChunk.Remove(key);
			}
		}

		private bool TryGetMaxNavPreventY(uint chunkCoordPacked, Vector3Int chunkCorner, out int maxNavPreventY)
		{
			if (navPreventHeightsByChunk.TryGetValue(chunkCoordPacked, out var value) && value.maxLocalY >= 0)
			{
				maxNavPreventY = chunkCorner.y + value.maxLocalY;
				return true;
			}
			maxNavPreventY = 0;
			return false;
		}

		private void UpdateRainRoofHeight(Vector3Int cell, bool hasRainRoof)
		{
			int chunkX = cell.x >> Cell.chunkShiftSize;
			int chunkZ = cell.z >> Cell.chunkShiftSize;
			uint num = PackHorizontalChunk(chunkX, chunkZ);
			int num2 = (cell.z & 7) * 8 + (cell.x & 7);
			if (hasRainRoof)
			{
				if (!rainRoofHeightsByChunk.TryGetValue(num, out var value))
				{
					rainRoofHeightsByChunk.Add(num, value = new RainRoofChunk());
				}
				byte b = (byte)cell.y;
				if (!HasRainRoof(value, num2) || value.maxRoofCellY[num2] < b)
				{
					value.maxRoofCellY[num2] = b;
					SetRainRoofBit(value, num2, value: true);
					NotifyRainRoofHeightsChanged(num);
				}
			}
			else
			{
				if (!rainRoofHeightsByChunk.TryGetValue(num, out var value2) || !HasRainRoof(value2, num2) || value2.maxRoofCellY[num2] != cell.y)
				{
					return;
				}
				if (TryFindLowerRainRoofCellY(cell, chunkX, chunkZ, out var replacementY))
				{
					value2.maxRoofCellY[num2] = replacementY;
				}
				else
				{
					value2.maxRoofCellY[num2] = 0;
					SetRainRoofBit(value2, num2, value: false);
					if (value2.roofMaskLow == 0 && value2.roofMaskHigh == 0)
					{
						rainRoofHeightsByChunk.Remove(num);
					}
				}
				NotifyRainRoofHeightsChanged(num);
			}
		}

		private bool TryFindLowerRainRoofCellY(Vector3Int cell, int chunkX, int chunkZ, out byte replacementY)
		{
			int num = cell.y >> Cell.chunkShiftSize;
			int num2 = cell.y & 7;
			for (int num3 = num; num3 >= Cell.chunkMinY; num3--)
			{
				uint key = Cell.Pack(new Vector3Int(chunkX, num3, chunkZ));
				if (navPreventHeightsByChunk.TryGetValue(key, out var value) && value.maxLocalY >= 0)
				{
					for (int num4 = Mathf.Min(value.maxLocalY, (num3 == num) ? (num2 - 1) : 7); num4 >= 0; num4--)
					{
						int num5 = (num3 << Cell.chunkShiftSize) + num4;
						uint key2 = Cell.Pack(new Vector3Int(cell.x, num5, cell.z));
						if (cellInfos.TryGetValue(key2, out var item) && (item & 0x10) != 0)
						{
							replacementY = (byte)num5;
							return true;
						}
					}
				}
			}
			replacementY = 0;
			return false;
		}

		private static bool HasRainRoof(RainRoofChunk roofChunk, int cellIndex)
		{
			return (((cellIndex < 32) ? roofChunk.roofMaskLow : roofChunk.roofMaskHigh) & (uint)(1 << cellIndex)) != 0;
		}

		private static void SetRainRoofBit(RainRoofChunk roofChunk, int cellIndex, bool value)
		{
			uint num = (uint)(1 << (cellIndex & 0x1F));
			if (cellIndex < 32)
			{
				roofChunk.roofMaskLow = (value ? (roofChunk.roofMaskLow | num) : (roofChunk.roofMaskLow & ~num));
			}
			else
			{
				roofChunk.roofMaskHigh = (value ? (roofChunk.roofMaskHigh | num) : (roofChunk.roofMaskHigh & ~num));
			}
		}

		private void NotifyRainRoofHeightsChanged(uint chunkKey)
		{
			onRainRoofHeightsChanged?.Invoke(chunkKey);
		}

		public bool CopyRainRoofData(uint chunkKey, byte[] destination, int destinationOffset, out uint roofMaskLow, out uint roofMaskHigh)
		{
			int num = 64;
			roofMaskLow = 0u;
			roofMaskHigh = 0u;
			if (destination == null || destinationOffset < 0 || destinationOffset + num > destination.Length)
			{
				return false;
			}
			if (!rainRoofHeightsByChunk.TryGetValue(chunkKey, out var value))
			{
				Array.Clear(destination, destinationOffset, num);
				return false;
			}
			Array.Copy(value.maxRoofCellY, 0, destination, destinationOffset, num);
			roofMaskLow = value.roofMaskLow;
			roofMaskHigh = value.roofMaskHigh;
			return true;
		}

		private void MarkCellInChunkForConnectionUpdate(Vector3Int cell)
		{
			chunkCoordsNeedingConnectionUpdate.Add(Cell.Pack(Cell.GetChunkCoord(cell)));
		}

		private void OnHeightfieldPointModified(int2 worldXZ, byte height)
		{
			int y = (int)Heightfield.RawHeightToWorldHeight(height);
			for (int i = -1; i <= 0; i++)
			{
				for (int j = -1; j <= 0; j++)
				{
					MarkCellInChunkForConnectionUpdate(new Vector3Int(worldXZ.x + j, y, worldXZ.y + i));
				}
			}
		}

		private void OnBlockAdded(Block block)
		{
			Matrix4x4 matrix4x = Matrix4x4.Rotate(block.rotation);
			Vector3 vector = matrix4x.GetColumn(0) * block.halfExtents.x;
			Vector3 vector2 = matrix4x.GetColumn(1) * block.halfExtents.y;
			Vector3 vector3 = matrix4x.GetColumn(2) * block.halfExtents.z;
			Vector3 vector4 = new Vector3(Mathf.Abs(vector.x) + Mathf.Abs(vector2.x) + Mathf.Abs(vector3.x), Mathf.Abs(vector.y) + Mathf.Abs(vector2.y) + Mathf.Abs(vector3.y), Mathf.Abs(vector.z) + Mathf.Abs(vector2.z) + Mathf.Abs(vector3.z));
			int num = 8;
			int num2 = (int)Mathf.Floor((block.center.x - vector4.x) / (float)num);
			int num3 = (int)Mathf.Floor((block.center.y - vector4.y) / (float)num);
			int num4 = (int)Mathf.Floor((block.center.z - vector4.z) / (float)num);
			int num5 = (int)Mathf.Floor((block.center.x + vector4.x) / (float)num);
			int num6 = (int)Mathf.Floor((block.center.y + vector4.y) / (float)num);
			int num7 = (int)Mathf.Floor((block.center.z + vector4.z) / (float)num);
			for (int i = num2; i <= num5; i++)
			{
				for (int j = num3; j <= num6; j++)
				{
					for (int k = num4; k <= num7; k++)
					{
						MarkCellInChunkForConnectionUpdate(new Vector3Int(i * num, j * num, k * num));
					}
				}
			}
		}

		private void Update()
		{
			PublishPendingChunkInvalidations();
			ResolveRequestedChunkFloodGroups();
			UpdateFloodPathRequests();
			DrainPendingDisposals();
		}

		public int GetNumberofFloodGroupsInChunk(uint chunkCoordPacked, FloodPathRequest request = null)
		{
			Chunk chunkForRead = GetChunkForRead(chunkCoordPacked, request);
			if (chunkForRead != null)
			{
				return chunkForRead.floodGroupSideBitmasks.Length;
			}
			return 1;
		}

		public uint? GetFloodGroup(Vector3Int startCell, FloodPathRequest request = null)
		{
			Vector3Int chunkCoord = Cell.GetChunkCoord(startCell);
			uint chunkCoordPacked = Cell.Pack(chunkCoord);
			Chunk chunkForRead = GetChunkForRead(chunkCoordPacked, request);
			if (chunkForRead == null || chunkForRead.cellFloodGroups == null)
			{
				return null;
			}
			Vector3Int vector3Int = startCell - Cell.ToCellCoord(chunkCoord);
			int num = vector3Int.x | (vector3Int.y << Cell.chunkShiftSize) | (vector3Int.z << Cell.chunkShiftSize * 2);
			ushort num2 = chunkForRead.cellFloodGroups[num];
			if (num2 != ushort.MaxValue)
			{
				return num2;
			}
			return null;
		}

		private void PublishPendingChunkInvalidations()
		{
			if (chunkCoordsNeedingConnectionUpdate.Count == 0)
			{
				return;
			}
			foreach (uint item in chunkCoordsNeedingConnectionUpdate)
			{
				chunkGeometryRevisions.AddOrUpdate(item, 1u, (uint _, uint revision) => revision + 1);
			}
			chunkCoordsNeedingConnectionUpdate.Clear();
			topologyEpoch++;
		}

		private void ResolveRequestedChunkFloodGroups()
		{
			int num = Mathf.Max(1, maxChunkFloodGroupResolvesPerFrame);
			uint result;
			while (num-- > 0 && chunkResolutionQueue.TryDequeue(out result))
			{
				requestedChunkResolutions.TryRemove(result, out var _);
				ChunkTopologyVersion requiredChunkTopologyVersion = GetRequiredChunkTopologyVersion(result);
				if (!chunks.TryGetValue(result, out var value2) || !value2.version.Matches(requiredChunkTopologyVersion))
				{
					ResolveChunkFloodGroups(result, requiredChunkTopologyVersion);
				}
			}
		}

		private void ResolveChunkFloodGroups(uint chunkCoordPacked, ChunkTopologyVersion version)
		{
			List<byte> list = new List<byte>();
			ushort[] array = null;
			ushort[] array2 = new ushort[512];
			for (int i = 0; i < array2.Length; i++)
			{
				array2[i] = ushort.MaxValue;
			}
			HashSet<uint> orphans = new HashSet<uint>();
			Vector3Int chunkCoord = Cell.Unpack(chunkCoordPacked);
			Vector3Int vector3Int = Cell.ToCellCoord(chunkCoord);
			float num = 0f;
			float num2 = 0f;
			float num3 = 0f;
			bool flag = TryGetMaxNavPreventY(chunkCoordPacked, vector3Int, out var maxNavPreventY);
			bool flag2 = TryGetWaterNavigationRange(chunkCoord, out var minY, out var maxY);
			if (World.heightfield != null)
			{
				Heightfield.ChunkHeightRange chunkHeightRange = World.heightfield.GetChunkHeightRange(vector3Int.x, vector3Int.z, vector3Int.x + 8 - 1, vector3Int.z + 8 - 1);
				num = chunkHeightRange.maxHeight;
				num2 = chunkHeightRange.minHeight;
				num3 = num;
				bool flag3 = flag2 && maxY >= vector3Int.y && minY < vector3Int.y + 8;
				if (!flag && !flag3 && (float)vector3Int.y > num + 1f)
				{
					PublishChunkTopology(chunkCoordPacked, list, array, array2, version);
					return;
				}
			}
			if (flag && (float)maxNavPreventY > num3)
			{
				num3 = maxNavPreventY;
			}
			if (flag2 && maxY >= vector3Int.y && minY < vector3Int.y + 8)
			{
				num3 = Mathf.Max(num3, maxY);
				num2 = Mathf.Min(num2, minY);
			}
			int sideYWindowMax = Mathf.FloorToInt(num3 + 1f);
			int sideYWindowMin = Mathf.CeilToInt(num2 - 0.51f);
			ClearFastTransitionCache();
			CubeFace.LoopFaces((Vector3Int cell, Side _) =>
			{
				if (cell.y > sideYWindowMax || cell.y < sideYWindowMin)
				{
					return true;
				}
				if (!IsWalkableSurface(cell))
				{
					return true;
				}
				Side[] chunkInteriorBorderSides2 = Cell.GetChunkInteriorBorderSides(chunkCoord, cell);
				for (int j = 0; j < chunkInteriorBorderSides2.Length; j++)
				{
					if (CheckFastTransitionCache(cell, chunkInteriorBorderSides2[j]))
					{
						orphans.Add(Cell.Pack(cell));
						break;
					}
				}
				return true;
			}, vector3Int, vector3Int + Vector3Int.one * 7, Mathf.CeilToInt(num3));
			ushort num4 = 0;
			while (orphans.Count > 0)
			{
				using HashSet<uint>.Enumerator enumerator = orphans.GetEnumerator();
				enumerator.MoveNext();
				uint current = enumerator.Current;
				orphans.Remove(current);
				List<uint> list2 = new List<uint>();
				HashSet<uint> hashSet = new HashSet<uint>();
				byte b = 0;
				list2.Add(current);
				while (list2.Count > 0)
				{
					uint num5 = list2[list2.Count - 1];
					list2.RemoveAt(list2.Count - 1);
					if (hashSet.Contains(num5))
					{
						continue;
					}
					hashSet.Add(num5);
					Vector3Int vector3Int2 = Cell.Unpack(num5);
					Vector3Int vector3Int3 = vector3Int2 - vector3Int;
					int num6 = vector3Int3.x | (vector3Int3.y << Cell.chunkShiftSize) | (vector3Int3.z << Cell.chunkShiftSize * 2);
					array2[num6] = num4;
					Side[] chunkInteriorBorderSides = Cell.GetChunkInteriorBorderSides(chunkCoord, vector3Int2);
					foreach (Side side in chunkInteriorBorderSides)
					{
						orphans.Remove(num5);
						if (!CheckFastTransitionCache(vector3Int2, side))
						{
							continue;
						}
						int num8 = (int)side;
						b |= Cell.NeighborSideToBitmask(side);
						if (array == null)
						{
							array = new ushort[384];
							for (int num9 = 0; num9 < array.Length; num9++)
							{
								array[num9] = ushort.MaxValue;
							}
						}
						int num10 = FaceLocalIndex(vector3Int2 - vector3Int, num8);
						array[num8 * 64 + num10] = num4;
					}
					for (int num11 = 0; num11 < 6; num11++)
					{
						Vector3Int vector3Int4 = vector3Int2 + Cell.allSides[num11];
						Side side2 = (Side)num11;
						if (chunkCoord == Cell.GetChunkCoord(vector3Int4) && CheckFastTransitionCache(vector3Int2, side2))
						{
							uint item = Cell.Pack(vector3Int4);
							if (!hashSet.Contains(item))
							{
								list2.Add(item);
							}
						}
					}
				}
				list.Add(b);
				num4++;
			}
			PublishChunkTopology(chunkCoordPacked, list, array, array2, version);
		}

		private void PublishChunkTopology(uint chunkCoordPacked, List<byte> floodGroupSideBitmasks, ushort[] cellFaceSides, ushort[] cellFloodGroups, ChunkTopologyVersion version)
		{
			chunks[chunkCoordPacked] = new Chunk(floodGroupSideBitmasks.ToArray(), cellFaceSides, cellFloodGroups, version);
			topologyEpoch++;
		}

		private void UpdateFloodPathRequests()
		{
			for (int i = 0; i < floodPathRequests.Count; i++)
			{
				FloodPathRequest floodPathRequest = floodPathRequests[i];
				bool flag = false;
				if (floodPathRequest.IsTaskRunning)
				{
					DrainIntermediateFlowFields(floodPathRequest);
					continue;
				}
				if (floodPathRequest.QueueForceRestartIfTopologyChanged())
				{
					MarkFloodPathRequestSearchStart(floodPathRequest.flowFieldId);
					floodPathRequest.ApplyPendingChanges();
					flag = true;
				}
				if (floodPathRequest.TaskHandle != null)
				{
					int length = Mathf.Min(floodPathRequest.outputCellsCount, floodPathRequest.outputFlowsCount);
					if (!flag)
					{
						UploadFlowFieldToGPU(floodPathRequest, floodPathRequest.outputCells.GetSubArray(0, length), floodPathRequest.outputFlows.GetSubArray(0, length));
					}
					if (!flag && floodPathRequest.finalState == FloodPathRequest.State.SUCCESS)
					{
						TryLogFloodPathRequestCompletionTime(floodPathRequest.flowFieldId, floodPathRequest.finalState, floodPathRequest.HasPendingChanges);
					}
					else if (!flag && floodPathRequest.finalState == FloodPathRequest.State.FAILURE)
					{
						Debug.LogWarning($"[FloodPathRequest] Failed for flowFieldId {floodPathRequest.flowFieldId}");
						TryLogFloodPathRequestCompletionTime(floodPathRequest.flowFieldId, floodPathRequest.finalState, floodPathRequest.HasPendingChanges);
					}
					floodPathRequest.ReleaseOutputs();
					floodPathRequest.ClearTask();
					floodPathRequest.DispatchAgentReachedEndEvents();
				}
				if (floodPathRequest.HasAssignedAgents)
				{
					float num = ((floodPathRequest.lowestUsedValidPathCost > -10) ? (encapsulateCheckInterval / 4f) : encapsulateCheckInterval);
					if (Time.time - floodPathRequest.lastTargetRefreshTime > num)
					{
						floodPathRequest.lastTargetRefreshTime = Time.time;
						if (floodPathRequest.HasPendingChanges)
						{
							floodPathRequest.ApplyPendingChanges();
						}
						if (floodPathRequest.state != FloodPathRequest.State.FAILURE)
						{
							floodPathRequest.RefreshTargets();
						}
					}
				}
				if (!flag && floodPathRequest.HasTargets && (floodPathRequest.state == FloodPathRequest.State.COARSE_SEARCH || floodPathRequest.state == FloodPathRequest.State.FINE_SEARCH))
				{
					floodPathRequest.StartTask(this, flowFieldRefreshInterval);
				}
				floodPathRequest.DispatchAgentReachedEndEvents();
			}
		}

		private void DrainIntermediateFlowFields(FloodPathRequest req)
		{
			(NativeArray<int3>, int, NativeArray<float3>) result;
			while (req.pendingUploads.TryDequeue(out result))
			{
				UploadFlowFieldToGPU(req, result.Item1.GetSubArray(0, result.Item2), result.Item3.GetSubArray(0, result.Item2));
				CellsPool.Return(result.Item1);
				FlowsPool.Return(result.Item3);
			}
		}

		private void UploadFlowFieldToGPU(FloodPathRequest request, NativeArray<int3> cells, NativeArray<float3> flowsWithPackedEndings)
		{
			if (cells.Length == 0)
			{
				ClearFlowFieldSlotOnGPU(request.flowFieldId);
				if (activeFlowFields.TryGetValue(request.flowFieldId, out var _))
				{
					activeFlowFields.Remove(request.flowFieldId);
				}
				FlowField flowField = AttachFlowField(request.flowFieldId, 0);
				request.NotifyFlowFieldReady(flowField);
				return;
			}
			EnsureFlowFieldCapacity(request.flowFieldId + 1);
			FlowField flowField2 = AttachFlowField(request.flowFieldId, cells.Length);
			ComputeBuffer uploadCellsBuffer = _flowUploadBufferPool.Rent(cells.Length);
			ComputeBuffer uploadFlowsBuffer = _flowUploadBufferPool.Rent(flowsWithPackedEndings.Length);
			uploadCellsBuffer.SetData(cells);
			uploadFlowsBuffer.SetData(flowsWithPackedEndings);
			int kernelIndex = flowFieldShader.FindKernel("ClearBuckets");
			int kernelIndex2 = flowFieldShader.FindKernel("InsertFlows");
			flowFieldShader.SetBuffer(kernelIndex, Constants.flowBucketCountsID, flowBucketCountsBuffer);
			flowFieldShader.SetBuffer(kernelIndex2, Constants.flowBucketCountsID, flowBucketCountsBuffer);
			flowFieldShader.SetBuffer(kernelIndex2, Constants.flowKeysID, flowKeysBuffer);
			flowFieldShader.SetBuffer(kernelIndex2, Constants.flowValuesID, flowValuesBuffer);
			flowFieldShader.SetBuffer(kernelIndex2, Constants.flowInputCellsID, uploadCellsBuffer);
			flowFieldShader.SetBuffer(kernelIndex2, Constants.flowInputFlowsWithPackedEndingsID, uploadFlowsBuffer);
			flowFieldShader.SetInt(Constants.flowEntryCountID, cells.Length);
			flowFieldShader.SetInt(Constants.flowFieldID, flowField2.id);
			int threadGroupsX = Mathf.CeilToInt(4f);
			flowFieldShader.Dispatch(kernelIndex, threadGroupsX, 1, 1);
			int threadGroupsX2 = Mathf.CeilToInt((float)cells.Length / 256f);
			flowFieldShader.Dispatch(kernelIndex2, threadGroupsX2, 1, 1);
			BufferRelayoutUtil bufferRelayoutUtil = World.bufferRelayoutUtil;
			if (bufferRelayoutUtil != null)
			{
				bufferRelayoutUtil.ScheduleAfterGpu(() =>
				{
					_flowUploadBufferPool.Return(uploadCellsBuffer);
				});
				bufferRelayoutUtil.ScheduleAfterGpu(() =>
				{
					_flowUploadBufferPool.Return(uploadFlowsBuffer);
				});
			}
			else
			{
				RetireUploadBuffer(uploadCellsBuffer);
				RetireUploadBuffer(uploadFlowsBuffer);
			}
			request.NotifyFlowFieldReady(flowField2);
		}

		private void RetireUploadBuffer(ComputeBuffer buffer)
		{
			if (buffer != null)
			{
				AsyncGPUReadback.Request(buffer, (AsyncGPUReadbackRequest _) =>
				{
					_flowUploadBufferPool.Return(buffer);
				});
			}
		}

		private void ClearFlowFieldSlotOnGPU(int flowFieldId)
		{
			if (!(flowFieldShader == null))
			{
				EnsureFlowFieldCapacity(flowFieldId + 1);
				int kernelIndex = flowFieldShader.FindKernel("ClearBuckets");
				flowFieldShader.SetBuffer(kernelIndex, Constants.flowBucketCountsID, flowBucketCountsBuffer);
				flowFieldShader.SetInt(Constants.flowFieldID, flowFieldId);
				int threadGroupsX = Mathf.CeilToInt(4f);
				flowFieldShader.Dispatch(kernelIndex, threadGroupsX, 1, 1);
			}
		}

		private FlowField AttachFlowField(byte flowFieldId, int cellCount)
		{
			FlowField flowField = new FlowField(flowFieldId, cellCount);
			flowField.OnDisposed += OnFlowFieldDisposed;
			activeFlowFields[flowFieldId] = flowField;
			return flowField;
		}

		public void InvalidateAllFlowFields()
		{
			for (int num = floodPathRequests.Count - 1; num >= 0; num--)
			{
				BeginFloodPathRequestDisposal(floodPathRequests[num]);
			}
			floodPathRequests.Clear();
			floodPathRequestSearchStartTimes.Clear();
		}

		public IEnumerator WaitForWorldLoadClear()
		{
			while (pendingDisposals.Count > 0)
			{
				DrainPendingDisposals();
				if (pendingDisposals.Count > 0)
				{
					yield return null;
				}
			}
		}

		private void DrainPendingDisposals()
		{
			for (int num = pendingDisposals.Count - 1; num >= 0; num--)
			{
				FloodPathRequest floodPathRequest = pendingDisposals[num];
				if (!floodPathRequest.IsTaskRunning)
				{
					floodPathRequest.FinalizeDisposal();
					ReleaseFlowFieldStorage(floodPathRequest.flowFieldId);
					pendingDisposals.RemoveAt(num);
				}
			}
		}

		private void MarkFloodPathRequestSearchStart(int flowFieldId)
		{
			floodPathRequestSearchStartTimes[flowFieldId] = Time.realtimeSinceStartupAsDouble;
		}

		private void TryLogFloodPathRequestCompletionTime(int flowFieldId, FloodPathRequest.State finalState, bool hasPendingChanges)
		{
			if (!hasPendingChanges && floodPathRequestSearchStartTimes.TryGetValue(flowFieldId, out var value))
			{
				floodPathRequestSearchStartTimes.Remove(flowFieldId);
				if (printSearchTime)
				{
					double num = (Time.realtimeSinceStartupAsDouble - value) * 1000.0;
					Debug.Log($"[FloodPathRequest] flowFieldId {flowFieldId} {finalState} in {num:F2} ms");
				}
			}
		}

		internal void ReleaseFlowField(FloodPathRequest request)
		{
			if (IsActiveRequest(request))
			{
				BeginFloodPathRequestDisposal(request);
			}
		}

		public ComputeBuffer GetFlowBucketCountsBuffer()
		{
			return flowBucketCountsBuffer;
		}

		public ComputeBuffer GetFlowKeysBuffer()
		{
			return flowKeysBuffer;
		}

		public ComputeBuffer GetFlowValuesBuffer()
		{
			return flowValuesBuffer;
		}

		public int GetFlowFieldCapacity()
		{
			return flowFieldCapacity;
		}

		private void ReleaseFlowFieldStorage(byte flowFieldId)
		{
			ClearFlowFieldSlotOnGPU(flowFieldId);
			if (activeFlowFields.TryGetValue(flowFieldId, out var value))
			{
				value.Dispose();
			}
			else
			{
				ReturnFlowFieldSlot(flowFieldId);
			}
		}

		private void BeginFloodPathRequestDisposal(FloodPathRequest request)
		{
			if (request == null)
			{
				return;
			}
			request.Invalidate();
			for (int num = floodPathRequests.Count - 1; num >= 0; num--)
			{
				if (floodPathRequests[num] == request)
				{
					floodPathRequests.RemoveAt(num);
					break;
				}
			}
			floodPathRequestSearchStartTimes.Remove(request.flowFieldId);
			if (request.IsTaskRunning)
			{
				if (!pendingDisposals.Contains(request))
				{
					pendingDisposals.Add(request);
				}
			}
			else
			{
				request.FinalizeDisposal();
				ReleaseFlowFieldStorage(request.flowFieldId);
			}
		}

		internal static uint PackHorizontalChunk(int chunkX, int chunkZ)
		{
			return (uint)((chunkX - Cell.chunkMinX) * 512 + (chunkZ - Cell.chunkMinZ));
		}

		internal static void UnpackHorizontalChunk(uint chunkKey, out int chunkX, out int chunkZ)
		{
			chunkX = (int)(chunkKey / 512) + Cell.chunkMinX;
			chunkZ = (int)(chunkKey % 512) + Cell.chunkMinZ;
		}

		public static int GetMinGoalRadius(int agentCount)
		{
			if (agentCount <= 1)
			{
				return 1;
			}
			int i;
			for (i = Mathf.Max(1, Mathf.FloorToInt(Mathf.Sqrt((float)agentCount / MathF.PI))); CountDiskCells(i) < agentCount; i++)
			{
			}
			return i;
		}

		private static int CountDiskCells(int r)
		{
			int num = 0;
			int num2 = r * r;
			for (int i = -r; i <= r; i++)
			{
				int num3 = Mathf.FloorToInt(Mathf.Sqrt(num2 - i * i));
				num += 2 * num3 + 1;
			}
			return num;
		}

		private static int FaceLocalIndex(Vector3Int chunkLocal, int sideIdx)
		{
			switch ((Side)sideIdx)
			{
			case Side.FRONT:
			case Side.BACK:
				return chunkLocal.x | (chunkLocal.y << 3);
			case Side.RIGHT:
			case Side.LEFT:
				return chunkLocal.z | (chunkLocal.y << 3);
			case Side.UP:
			case Side.DOWN:
				return chunkLocal.x | (chunkLocal.z << 3);
			default:
				return 0;
			}
		}

		private static uint FaceIndexToCellPacked(int faceIdx, int sideIdx, Vector3Int chunkCorner)
		{
			int num = faceIdx & 7;
			int num2 = (faceIdx >> 3) & 7;
			return (Side)sideIdx switch
			{
				Side.FRONT => Cell.Pack(new Vector3Int(chunkCorner.x + num, chunkCorner.y + num2, chunkCorner.z + 7)), 
				Side.BACK => Cell.Pack(new Vector3Int(chunkCorner.x + num, chunkCorner.y + num2, chunkCorner.z)), 
				Side.RIGHT => Cell.Pack(new Vector3Int(chunkCorner.x + 7, chunkCorner.y + num2, chunkCorner.z + num)), 
				Side.LEFT => Cell.Pack(new Vector3Int(chunkCorner.x, chunkCorner.y + num2, chunkCorner.z + num)), 
				Side.UP => Cell.Pack(new Vector3Int(chunkCorner.x + num, chunkCorner.y + 7, chunkCorner.z + num2)), 
				_ => Cell.Pack(new Vector3Int(chunkCorner.x + num, chunkCorner.y, chunkCorner.z + num2)), 
			};
		}

		private uint HashCellTransition(Vector3Int cell, Side side)
		{
			return (uint)((cell.x & 7) | ((cell.y & 7) << 3) | ((cell.z & 7) << 6) | ((int)side << 9));
		}

		public void ClearFastTransitionCache()
		{
			fastCellTransitionCache.Clear();
		}

		public bool CheckFastTransitionCache(Vector3Int cell, Side side)
		{
			uint key = HashCellTransition(cell, side);
			if (fastCellTransitionCache.TryGetValue(key, out var item))
			{
				return item;
			}
			bool flag = IsTransitionAllowedAndBothWalkable(cell, side);
			fastCellTransitionCache[key] = flag;
			return flag;
		}
	}
}
