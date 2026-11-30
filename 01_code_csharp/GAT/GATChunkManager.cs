using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	[DefaultExecutionOrder(-9990)]
	public class GATChunkManager : MonoBehaviour
	{
		[Serializable]
		public class TemplateProbability
		{
			public Template template;

			public float weight = 1f;
		}

		[Serializable]
		public class TemplateSpawnInfo
		{
			public bool enable = true;

			[Range(0f, 1f)]
			public float spawnProbability = 0.5f;

			public TemplateProbability[] templates;

			public int minSpawnClusters = 2;

			public int maxSpawnClusters = 4;

			public int maxSpawnClusterCount = 5;

			public int spawnClusterRadius = 8;

			public int minBeforeSpawningMore = 2;
		}

		[Serializable]
		public class ChunkRuntimeInfo
		{
			public int lastDayVisited = -1;

			public int[] templateCounts;

			public ChunkRuntimeInfo()
			{
			}

			public ChunkRuntimeInfo(int templateCount)
			{
				templateCounts = new int[templateCount];
			}
		}

		[Serializable]
		public struct ChunkCacheRecord
		{
			public uint packedMetadata;

			public uint packedCellPosition;

			public float yaw;

			public ushort packedOwnership;
		}

		private struct GATChunkCullResult
		{
			public uint packedMetadata;

			public uint packedCellPosition;

			public float yaw;
		}

		private struct RestoreCommand
		{
			public uint physicalIndex;

			public uint packedMetadata;

			public uint packedCellPosition;

			public float yaw;
		}

		private struct RestoreSeed
		{
			public uint packedCellPosition;

			public float yaw;
		}

		public const int ChunkSize = 128;

		public const int ChunksPerAxis = 32;

		public const int ChunkCount = 1024;

		public const int MinChunkCoordinate = -16;

		public const int MaxChunkCoordinate = 15;

		private const int CullResultStride = 12;

		private const int RestoreCommandStride = 16;

		private const int PackedTemplateIndexShift = 16;

		private const int PackedChunkXShift = 22;

		private const int PackedChunkZShift = 27;

		private const uint PackedTemplateIndexMask = 63u;

		private const uint PackedChunkCoordinateMask = 31u;

		private const int PackedOwnershipSpawnInfoShift = 10;

		private const int MaxPackedSpawnInfoCount = 32;

		private const uint PackedOwnershipSpawnInfoMask = 31u;

		private const ushort UnmanagedOwnership = 32768;

		[Header("Chunk Streaming")]
		[SerializeField]
		private CameraChunkChangeListener chunkChangeListener;

		[SerializeField]
		private DayManager dayManager;

		[SerializeField]
		private ComputeShader chunkCullComputeShader;

		[SerializeField]
		private bool debugCullingAndRestores;

		[SerializeField]
		private List<TemplateSpawnInfo> templateSpawnInfos = new List<TemplateSpawnInfo>();

		private ChunkRuntimeInfo[] chunkRuntimeInfos = new ChunkRuntimeInfo[1024];

		private readonly HashSet<Vector2Int> visibleChunks = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> pendingRestoreChunks = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> pendingChunkVisits = new HashSet<Vector2Int>();

		private readonly Vector2Int[] pendingRestoreChunksScratch = new Vector2Int[1024];

		private readonly Vector2Int[] pendingChunkVisitsScratch = new Vector2Int[1024];

		private readonly Dictionary<Vector2Int, Dictionary<int, List<ChunkCacheRecord>>> cachedInstances = new Dictionary<Vector2Int, Dictionary<int, List<ChunkCacheRecord>>>();

		private readonly ushort[] managedOwnershipByStableIndex = CreateManagedOwnershipTable();

		private ComputeBuffer cullResultsBuffer;

		private ComputeBuffer cullCountBuffer;

		private readonly ComputeBufferPool _cullCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private int cullResultsCapacity;

		private ComputeBuffer restoreCommandsBuffer;

		private int restoreCommandsCapacity;

		private int cullKernel = -1;

		private int restoreKernel = -1;

		private uint cullGeneration;

		private uint restoreGeneration;

		private bool cullRequested;

		private bool cullReadbackInFlight;

		private bool releaseCullBuffersAfterReadback;

		private readonly List<RestoreCommand> pendingRestoreCommands = new List<RestoreCommand>();

		private int pendingRestoreCallbackCount;

		private uint pendingRestoreGeneration;

		private bool subscribed;

		private bool initialized;

		private bool destroyed;

		private bool packedTemplateIndexErrorLogged;

		public IReadOnlyList<ChunkRuntimeInfo> ChunkRuntimeInfos => chunkRuntimeInfos;

		private static ushort[] CreateManagedOwnershipTable()
		{
			ushort[] array = new ushort[65536];
			Array.Fill(array, (ushort)32768);
			return array;
		}

		private void OnValidate()
		{
			if (chunkChangeListener != null && chunkChangeListener.chunkSize != 128)
			{
				Debug.LogError($"[GATChunkManager] CameraChunkChangeListener.chunkSize must be {128}.", this);
			}
			HashSet<Template> hashSet = new HashSet<Template>();
			if (templateSpawnInfos == null)
			{
				return;
			}
			if (templateSpawnInfos.Count > 32)
			{
				Debug.LogError($"[GATChunkManager] templateSpawnInfos cannot contain more than {32} entries.", this);
			}
			for (int i = 0; i < templateSpawnInfos.Count; i++)
			{
				TemplateSpawnInfo templateSpawnInfo = templateSpawnInfos[i];
				if (templateSpawnInfo == null)
				{
					continue;
				}
				if (float.IsNaN(templateSpawnInfo.spawnProbability) || float.IsInfinity(templateSpawnInfo.spawnProbability) || templateSpawnInfo.spawnProbability < 0f || templateSpawnInfo.spawnProbability > 1f)
				{
					Debug.LogError($"[GATChunkManager] Spawn info {i} has an invalid spawn probability.", this);
				}
				if (templateSpawnInfo.templates == null || templateSpawnInfo.templates.Length == 0)
				{
					Debug.LogError($"[GATChunkManager] Spawn info {i} has no templates.", this);
				}
				else
				{
					bool flag = false;
					for (int j = 0; j < templateSpawnInfo.templates.Length; j++)
					{
						TemplateProbability templateProbability = templateSpawnInfo.templates[j];
						if (templateProbability == null)
						{
							Debug.LogError($"[GATChunkManager] Spawn info {i} probability {j} is null.", this);
							continue;
						}
						if (templateProbability.template == null)
						{
							Debug.LogError($"[GATChunkManager] Spawn info {i} probability {j} has no template.", this);
						}
						else if (!hashSet.Add(templateProbability.template))
						{
							Debug.LogError("[GATChunkManager] Template '" + templateProbability.template.name + "' appears more than once in templateSpawnInfos.", this);
						}
						if (float.IsNaN(templateProbability.weight) || float.IsInfinity(templateProbability.weight) || templateProbability.weight < 0f)
						{
							Debug.LogError($"[GATChunkManager] Spawn info {i} probability {j} has an invalid weight.", this);
						}
						else if (templateProbability.weight > 0f)
						{
							flag = true;
						}
					}
					if (!flag)
					{
						Debug.LogError($"[GATChunkManager] Spawn info {i} has no positive template weights.", this);
					}
				}
				if (templateSpawnInfo.maxSpawnClusters < 0 || templateSpawnInfo.maxSpawnClusterCount < 0 || templateSpawnInfo.spawnClusterRadius < 0 || templateSpawnInfo.minBeforeSpawningMore < 0)
				{
					Debug.LogError($"[GATChunkManager] Spawn info {i} contains a negative limit.", this);
				}
			}
		}

		private void Awake()
		{
			EnsureChunkRuntimeInfos();
			if (chunkChangeListener == null)
			{
				Debug.LogError("[GATChunkManager] A CameraChunkChangeListener is required.", this);
			}
			else if (chunkChangeListener.chunkSize != 128)
			{
				Debug.LogError($"[GATChunkManager] CameraChunkChangeListener.chunkSize must be {128}.", this);
				base.enabled = false;
			}
			else if (dayManager == null)
			{
				Debug.LogError("[GATChunkManager] A DayManager is required.", this);
				base.enabled = false;
			}
			else if (chunkCullComputeShader == null)
			{
				Debug.LogError("[GATChunkManager] A chunk cull compute shader is required.", this);
			}
			else
			{
				cullKernel = chunkCullComputeShader.FindKernel("CullOutOfView");
				restoreKernel = chunkCullComputeShader.FindKernel("RestoreInstances");
				initialized = cullKernel >= 0 && restoreKernel >= 0;
			}
		}

		private void OnEnable()
		{
			if (initialized && !subscribed)
			{
				chunkChangeListener.Subscribe(OnChunkBecameVisible, OnChunkBecameInvisible);
				if (World.gat != null)
				{
					World.gat.onHandleDeleted += OnHandleDeleted;
				}
				subscribed = true;
			}
		}

		private void OnDisable()
		{
			if (subscribed)
			{
				chunkChangeListener.Unsubscribe(OnChunkBecameVisible, OnChunkBecameInvisible);
				if (World.gat != null)
				{
					World.gat.onHandleDeleted -= OnHandleDeleted;
				}
				subscribed = false;
			}
			cullGeneration++;
			restoreGeneration++;
			pendingRestoreChunks.Clear();
			pendingChunkVisits.Clear();
			pendingRestoreCommands.Clear();
			pendingRestoreCallbackCount = 0;
			cullRequested = false;
		}

		private void OnDestroy()
		{
			destroyed = true;
			cullGeneration++;
			restoreGeneration++;
			pendingRestoreCommands.Clear();
			pendingRestoreCallbackCount = 0;
			Array.Fill(managedOwnershipByStableIndex, (ushort)32768);
			if (subscribed && chunkChangeListener != null)
			{
				chunkChangeListener.Unsubscribe(OnChunkBecameVisible, OnChunkBecameInvisible);
			}
			if (cullReadbackInFlight)
			{
				releaseCullBuffersAfterReadback = true;
			}
			else
			{
				ReleaseCullBuffers();
			}
		}

		private void LateUpdate()
		{
			if (initialized && base.isActiveAndEnabled && !World.isShuttingDown)
			{
				RestorePendingChunks();
				ProcessPendingChunkVisits();
				if (cullRequested && !cullReadbackInFlight && pendingRestoreCallbackCount == 0 && pendingRestoreCommands.Count == 0)
				{
					DispatchCull();
				}
			}
		}

		public ChunkRuntimeInfo GetChunkRuntimeInfo(Vector2Int chunkCoord)
		{
			if (!TryGetChunkIndex(chunkCoord, out var index))
			{
				return null;
			}
			return chunkRuntimeInfos[index];
		}

		public int GetCachedInstanceCount(Vector2Int chunkCoord)
		{
			if (!cachedInstances.TryGetValue(chunkCoord, out var value))
			{
				return 0;
			}
			int num = 0;
			foreach (List<ChunkCacheRecord> value2 in value.Values)
			{
				num += value2.Count;
			}
			return num;
		}

		public void GetCachedInstancePositions(int templateIndex, List<Vector3> positions)
		{
			if (positions == null)
			{
				return;
			}
			positions.Clear();
			if (templateIndex < 0)
			{
				return;
			}
			foreach (Dictionary<int, List<ChunkCacheRecord>> value2 in cachedInstances.Values)
			{
				if (value2.TryGetValue(templateIndex, out var value))
				{
					for (int i = 0; i < value.Count; i++)
					{
						positions.Add(Cell.Unpack(value[i].packedCellPosition));
					}
				}
			}
		}

		public bool TryReplaceCachedInstances(int sourceTemplateIndex, IReadOnlyList<int> replacementTemplateIndices, List<Vector3> replacedPositions)
		{
			if (replacedPositions == null)
			{
				return false;
			}
			replacedPositions.Clear();
			if (sourceTemplateIndex < 0 || replacementTemplateIndices == null)
			{
				return false;
			}
			int num = 0;
			foreach (Dictionary<int, List<ChunkCacheRecord>> value4 in cachedInstances.Values)
			{
				if (value4.TryGetValue(sourceTemplateIndex, out var value))
				{
					num += value.Count;
				}
			}
			if (num != replacementTemplateIndices.Count)
			{
				return false;
			}
			IReadOnlyList<GATTemplateEntry> readOnlyList = ((World.gat != null) ? World.gat.GetTemplateEntries() : null);
			if (readOnlyList == null)
			{
				return false;
			}
			for (int i = 0; i < replacementTemplateIndices.Count; i++)
			{
				int num2 = replacementTemplateIndices[i];
				if (num2 < 0 || num2 >= readOnlyList.Count || num2 == sourceTemplateIndex || World.gat.GetTemplate(num2) == null || !World.gat.GetTemplate(num2).chunkCullable)
				{
					return false;
				}
			}
			int num3 = 0;
			foreach (KeyValuePair<Vector2Int, Dictionary<int, List<ChunkCacheRecord>>> cachedInstance in cachedInstances)
			{
				if (!cachedInstance.Value.TryGetValue(sourceTemplateIndex, out var value2))
				{
					continue;
				}
				for (int j = 0; j < value2.Count; j++)
				{
					ChunkCacheRecord item = value2[j];
					int num4 = replacementTemplateIndices[num3++];
					item.packedMetadata = PackMetadata((ushort)(item.packedMetadata & 0xFFFF), num4, cachedInstance.Key);
					if (!cachedInstance.Value.TryGetValue(num4, out var value3))
					{
						value3 = new List<ChunkCacheRecord>();
						cachedInstance.Value.Add(num4, value3);
					}
					value3.Add(item);
					replacedPositions.Add(Cell.Unpack(item.packedCellPosition));
				}
				cachedInstance.Value.Remove(sourceTemplateIndex);
			}
			return true;
		}

		public bool TryMoveCachedInstance(int templateIndex, Vector3Int sourceCell, Vector3 targetPosition)
		{
			if (templateIndex < 0 || !Cell.IsCellCoordInBounds(sourceCell))
			{
				return false;
			}
			Vector2Int cacheChunkCoord = GetCacheChunkCoord(sourceCell);
			if (!cachedInstances.TryGetValue(cacheChunkCoord, out var value) || !value.TryGetValue(templateIndex, out var value2))
			{
				return false;
			}
			uint num = Cell.Pack(sourceCell);
			for (int i = 0; i < value2.Count; i++)
			{
				ChunkCacheRecord chunkCacheRecord = value2[i];
				if (chunkCacheRecord.packedCellPosition == num)
				{
					Vector3Int vector3Int = Vector3Int.FloorToInt(targetPosition);
					if (!Cell.IsCellCoordInBounds(vector3Int))
					{
						return false;
					}
					Vector2Int cacheChunkCoord2 = GetCacheChunkCoord(vector3Int);
					if (!TryGetChunkIndex(cacheChunkCoord2, out var _))
					{
						return false;
					}
					chunkCacheRecord.packedCellPosition = Cell.Pack(vector3Int);
					if (cacheChunkCoord == cacheChunkCoord2)
					{
						value2[i] = chunkCacheRecord;
						return true;
					}
					value2.RemoveAt(i);
					if (value2.Count == 0)
					{
						value.Remove(templateIndex);
					}
					if (value.Count == 0)
					{
						cachedInstances.Remove(cacheChunkCoord);
					}
					if (!cachedInstances.TryGetValue(cacheChunkCoord2, out var value3))
					{
						value3 = new Dictionary<int, List<ChunkCacheRecord>>();
						cachedInstances.Add(cacheChunkCoord2, value3);
					}
					if (!value3.TryGetValue(templateIndex, out var value4))
					{
						value4 = new List<ChunkCacheRecord>();
						value3.Add(templateIndex, value4);
					}
					value4.Add(chunkCacheRecord);
					if (visibleChunks.Contains(cacheChunkCoord2))
					{
						pendingRestoreChunks.Add(cacheChunkCoord2);
					}
					return true;
				}
			}
			return false;
		}

		private static Vector2Int GetCacheChunkCoord(Vector3Int cell)
		{
			return new Vector2Int(Mathf.FloorToInt((float)cell.x / 128f), Mathf.FloorToInt((float)cell.z / 128f));
		}

		public void CullOutOfView()
		{
			cullRequested = true;
		}

		public void RestoreChunk(Vector2Int chunkCoord)
		{
			if (TryGetChunkIndex(chunkCoord, out var _))
			{
				pendingRestoreChunks.Add(chunkCoord);
			}
		}

		private void OnChunkBecameVisible(Vector2Int chunkCoord)
		{
			if (TryGetChunkIndex(chunkCoord, out var _))
			{
				visibleChunks.Add(chunkCoord);
				pendingRestoreChunks.Add(chunkCoord);
				pendingChunkVisits.Add(chunkCoord);
				cullRequested = true;
			}
		}

		private void OnChunkBecameInvisible(Vector2Int chunkCoord)
		{
			if (TryGetChunkIndex(chunkCoord, out var _))
			{
				visibleChunks.Remove(chunkCoord);
				pendingRestoreChunks.Remove(chunkCoord);
				pendingChunkVisits.Remove(chunkCoord);
				cullRequested = true;
			}
		}

		private void RestorePendingChunks()
		{
			if (!(World.gat == null) && pendingRestoreChunks.Count != 0)
			{
				int count = pendingRestoreChunks.Count;
				pendingRestoreChunks.CopyTo(pendingRestoreChunksScratch);
				pendingRestoreChunks.Clear();
				for (int i = 0; i < count; i++)
				{
					Vector2Int chunkCoord = pendingRestoreChunksScratch[i];
					RestoreCachedInstances(chunkCoord);
				}
			}
		}

		private void ProcessPendingChunkVisits()
		{
			if (World.gat == null || dayManager == null || pendingChunkVisits.Count == 0)
			{
				return;
			}
			int count = pendingChunkVisits.Count;
			pendingChunkVisits.CopyTo(pendingChunkVisitsScratch);
			pendingChunkVisits.Clear();
			int day = dayManager.Day;
			for (int i = 0; i < count; i++)
			{
				Vector2Int vector2Int = pendingChunkVisitsScratch[i];
				if (visibleChunks.Contains(vector2Int) && TryGetChunkIndex(vector2Int, out var index))
				{
					ChunkRuntimeInfo chunkRuntimeInfo = chunkRuntimeInfos[index];
					if (chunkRuntimeInfo.lastDayVisited != day)
					{
						chunkRuntimeInfo.lastDayVisited = day;
						SpawnChunk(vector2Int, chunkRuntimeInfo);
					}
				}
			}
		}

		private void SpawnChunk(Vector2Int chunkCoord, ChunkRuntimeInfo runtimeInfo)
		{
			if (templateSpawnInfos == null || runtimeInfo == null || runtimeInfo.templateCounts == null)
			{
				return;
			}
			for (int i = 0; i < templateSpawnInfos.Count && i < 32; i++)
			{
				TemplateSpawnInfo templateSpawnInfo = templateSpawnInfos[i];
				if (templateSpawnInfo == null || !templateSpawnInfo.enable || templateSpawnInfo.templates == null || templateSpawnInfo.templates.Length == 0 || i >= runtimeInfo.templateCounts.Length || runtimeInfo.templateCounts[i] > templateSpawnInfo.minBeforeSpawningMore || UnityEngine.Random.value >= templateSpawnInfo.spawnProbability)
				{
					continue;
				}
				int num = UnityEngine.Random.Range(templateSpawnInfo.minSpawnClusters, templateSpawnInfo.maxSpawnClusters + 1);
				if (num <= 0 || templateSpawnInfo.maxSpawnClusterCount <= 0)
				{
					continue;
				}
				float num2 = Mathf.Min(Mathf.Max(0f, templateSpawnInfo.spawnClusterRadius), 64f);
				float num3 = chunkCoord.x * 128;
				float num4 = chunkCoord.y * 128;
				float num5 = num3 + 128f - 1f;
				float num6 = num4 + 128f - 1f;
				float num7 = num3 + num2;
				float num8 = num5 - num2;
				float num9 = num4 + num2;
				float num10 = num6 - num2;
				Dictionary<int, List<RestoreSeed>> dictionary = new Dictionary<int, List<RestoreSeed>>();
				for (int j = 0; j < num; j++)
				{
					float num11 = ((num7 <= num8) ? UnityEngine.Random.Range(num7, num8) : ((num3 + num5) * 0.5f));
					float num12 = ((num9 <= num10) ? UnityEngine.Random.Range(num9, num10) : ((num4 + num6) * 0.5f));
					for (int k = 0; k < templateSpawnInfo.maxSpawnClusterCount; k++)
					{
						if (TrySelectWeightedTemplate(templateSpawnInfo.templates, out var templateIndex))
						{
							if (!dictionary.TryGetValue(templateIndex, out var value))
							{
								value = new List<RestoreSeed>();
								dictionary.Add(templateIndex, value);
							}
							Vector2 vector = UnityEngine.Random.insideUnitCircle * num2;
							int num13 = Mathf.Clamp(Mathf.FloorToInt(num11 + vector.x), Mathf.FloorToInt(num3), Mathf.FloorToInt(num5));
							int num14 = Mathf.Clamp(Mathf.FloorToInt(num12 + vector.y), Mathf.FloorToInt(num4), Mathf.FloorToInt(num6));
							int spawnCellY = GetSpawnCellY(num13, num14);
							value.Add(new RestoreSeed
							{
								packedCellPosition = Cell.Pack(new Vector3Int(num13, spawnCellY, num14)),
								yaw = UnityEngine.Random.Range(0f, MathF.PI * 2f)
							});
						}
					}
				}
				foreach (KeyValuePair<int, List<RestoreSeed>> item in dictionary)
				{
					QueueCreatedInstances(item.Key, chunkCoord, i, item.Value);
				}
			}
		}

		private static bool TrySelectWeightedTemplate(TemplateProbability[] probabilities, out int templateIndex)
		{
			templateIndex = -1;
			if (probabilities == null || World.gat == null)
			{
				return false;
			}
			double num = 0.0;
			int num2 = -1;
			foreach (TemplateProbability templateProbability in probabilities)
			{
				if (templateProbability != null && !(templateProbability.template == null) && !float.IsNaN(templateProbability.weight) && !float.IsInfinity(templateProbability.weight) && !(templateProbability.weight <= 0f))
				{
					int templateIndex2 = World.gat.GetTemplateIndex(templateProbability.template);
					if (templateIndex2 >= 0 && templateIndex2 <= 63)
					{
						num += (double)templateProbability.weight;
						num2 = templateIndex2;
					}
				}
			}
			if (num <= 0.0 || double.IsInfinity(num))
			{
				return false;
			}
			double num3 = (double)UnityEngine.Random.value * num;
			foreach (TemplateProbability templateProbability2 in probabilities)
			{
				if (templateProbability2 == null || templateProbability2.template == null || float.IsNaN(templateProbability2.weight) || float.IsInfinity(templateProbability2.weight) || templateProbability2.weight <= 0f)
				{
					continue;
				}
				int templateIndex3 = World.gat.GetTemplateIndex(templateProbability2.template);
				if (templateIndex3 >= 0 && templateIndex3 <= 63)
				{
					num3 -= (double)templateProbability2.weight;
					if (num3 < 0.0)
					{
						templateIndex = templateIndex3;
						return true;
					}
				}
			}
			templateIndex = num2;
			return true;
		}

		private static int GetSpawnCellY(int cellX, int cellZ)
		{
			if (World.heightfield == null)
			{
				return 0;
			}
			float worldHeight = World.heightfield.GetWorldHeight(cellX, cellZ);
			if (float.IsNaN(worldHeight) || float.IsInfinity(worldHeight))
			{
				return 0;
			}
			return Mathf.Clamp(Mathf.FloorToInt(worldHeight), 0, 255);
		}

		private void QueueCreatedInstances(int templateIndex, Vector2Int spawnChunk, int spawnInfoIndex, List<RestoreSeed> seeds)
		{
			if (seeds == null || seeds.Count == 0 || World.gat == null)
			{
				return;
			}
			Matrix4x4[] array = new Matrix4x4[seeds.Count];
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = Matrix4x4.identity;
			}
			uint operationGeneration = BeginRestoreBatch();
			pendingRestoreCallbackCount++;
			World.gat.CreateInstances(array, templateIndex, (Handle[] handles) =>
			{
				if (!CanApplyRestore(operationGeneration))
				{
					if (handles != null && handles.Length != 0)
					{
						World.gat?.DeleteInstances(handles);
					}
					CompleteRestoreCallback(operationGeneration);
				}
				else
				{
					int num = Mathf.Min((handles != null) ? handles.Length : 0, seeds.Count);
					for (int j = 0; j < num; j++)
					{
						ushort num2 = World.gat.ResolveHandle(handles[j]);
						if (num2 != ushort.MaxValue)
						{
							Handle handle = handles[j];
							managedOwnershipByStableIndex[handle.stableIndex] = PackOwnership(spawnChunk, spawnInfoIndex);
							IncrementManagedCount(spawnChunk, spawnInfoIndex);
							DrawDebugInstanceLine(seeds[j].packedCellPosition, Color.green);
							pendingRestoreCommands.Add(new RestoreCommand
							{
								physicalIndex = num2,
								packedMetadata = PackMetadata(handle.stableIndex, templateIndex, spawnChunk),
								packedCellPosition = seeds[j].packedCellPosition,
								yaw = seeds[j].yaw
							});
						}
					}
					CompleteRestoreCallback(operationGeneration);
				}
			});
		}

		private uint BeginRestoreBatch()
		{
			if (pendingRestoreCallbackCount == 0)
			{
				pendingRestoreGeneration = restoreGeneration;
				pendingRestoreCommands.Clear();
			}
			return pendingRestoreGeneration;
		}

		private bool CanApplyRestore(uint operationGeneration)
		{
			if (!destroyed && operationGeneration == restoreGeneration && base.isActiveAndEnabled && !World.isShuttingDown)
			{
				return World.gat != null;
			}
			return false;
		}

		private static uint PackMetadata(ushort stableIndex, int templateIndex, Vector2Int chunkCoord)
		{
			uint num = (uint)((chunkCoord.x - -16) & 0x1F);
			uint num2 = (uint)((chunkCoord.y - -16) & 0x1F);
			return (uint)(stableIndex | ((templateIndex & 0x3F) << 16)) | (num << 22) | (num2 << 27);
		}

		private static ushort PackOwnership(Vector2Int spawnChunk, int spawnInfoIndex)
		{
			if (spawnInfoIndex < 0 || spawnInfoIndex >= 32)
			{
				return 32768;
			}
			int num = (spawnChunk.x - -16) & 0x1F;
			uint num2 = (uint)((spawnChunk.y - -16) & 0x1F);
			return (ushort)((uint)num | (num2 << 5) | (uint)((spawnInfoIndex & 0x1F) << 10));
		}

		private static Vector2Int UnpackOwnershipChunk(ushort packedOwnership)
		{
			int x = (packedOwnership & 0x1F) + -16;
			int y = (int)((long)(packedOwnership >> 5) & 0x1FL) + -16;
			return new Vector2Int(x, y);
		}

		private static int UnpackOwnershipSpawnInfoIndex(ushort packedOwnership)
		{
			return (int)((long)(packedOwnership >> 10) & 0x1FL);
		}

		private void DrawDebugInstanceLine(uint packedCellPosition, Color color)
		{
			if (debugCullingAndRestores)
			{
				Vector3 vector = Cell.Unpack(packedCellPosition);
				Debug.DrawLine(vector, vector + Vector3.up * 50f, color, 5f);
			}
		}

		private void IncrementManagedCount(Vector2Int chunkCoord, int spawnInfoIndex)
		{
			if (TryGetChunkIndex(chunkCoord, out var index))
			{
				ChunkRuntimeInfo chunkRuntimeInfo = chunkRuntimeInfos[index];
				if (chunkRuntimeInfo.templateCounts != null && spawnInfoIndex >= 0 && spawnInfoIndex < chunkRuntimeInfo.templateCounts.Length)
				{
					chunkRuntimeInfo.templateCounts[spawnInfoIndex]++;
				}
			}
		}

		private void DecrementManagedCount(ushort packedOwnership)
		{
			Vector2Int chunkCoord = UnpackOwnershipChunk(packedOwnership);
			int num = UnpackOwnershipSpawnInfoIndex(packedOwnership);
			if (TryGetChunkIndex(chunkCoord, out var index))
			{
				ChunkRuntimeInfo chunkRuntimeInfo = chunkRuntimeInfos[index];
				if (chunkRuntimeInfo.templateCounts != null && num < chunkRuntimeInfo.templateCounts.Length)
				{
					chunkRuntimeInfo.templateCounts[num] = Mathf.Max(0, chunkRuntimeInfo.templateCounts[num] - 1);
				}
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			ushort num = managedOwnershipByStableIndex[handle.stableIndex];
			if (num != 32768)
			{
				managedOwnershipByStableIndex[handle.stableIndex] = 32768;
				if (reason != DeletionReason.CHUNK_CULL)
				{
					DecrementManagedCount(num);
				}
			}
		}

		private void RestoreCachedInstances(Vector2Int chunkCoord)
		{
			if (!cachedInstances.TryGetValue(chunkCoord, out var value) || value.Count == 0)
			{
				return;
			}
			cachedInstances.Remove(chunkCoord);
			Dictionary<int, List<ChunkCacheRecord>> dictionary = new Dictionary<int, List<ChunkCacheRecord>>();
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			foreach (KeyValuePair<int, List<ChunkCacheRecord>> item in value)
			{
				int key = item.Key;
				if (key < 0 || key >= templateEntries.Count)
				{
					ReleaseManagedCachedRecords(item.Value);
					continue;
				}
				Template template = World.gat.GetTemplate(key);
				if (template == null || !template.chunkCullable)
				{
					ReleaseManagedCachedRecords(item.Value);
				}
				else
				{
					dictionary.Add(key, item.Value);
				}
			}
			if (dictionary.Count == 0)
			{
				return;
			}
			uint operationGeneration = BeginRestoreBatch();
			foreach (KeyValuePair<int, List<ChunkCacheRecord>> item2 in dictionary)
			{
				List<ChunkCacheRecord> templateRecords = item2.Value;
				Matrix4x4[] array = new Matrix4x4[templateRecords.Count];
				for (int i = 0; i < array.Length; i++)
				{
					array[i] = Matrix4x4.identity;
				}
				pendingRestoreCallbackCount++;
				int templateIndex = item2.Key;
				World.gat.CreateInstances(array, templateIndex, (Handle[] handles) =>
				{
					if (!CanApplyRestore(operationGeneration))
					{
						ReleaseManagedCachedRecords(templateRecords);
						if (handles != null && handles.Length != 0)
						{
							World.gat?.DeleteInstances(handles);
						}
						CompleteRestoreCallback(operationGeneration);
					}
					else
					{
						int num = Mathf.Min((handles != null) ? handles.Length : 0, templateRecords.Count);
						bool[] array2 = new bool[templateRecords.Count];
						for (int j = 0; j < num; j++)
						{
							ushort num2 = World.gat.ResolveHandle(handles[j]);
							if (num2 != ushort.MaxValue)
							{
								ChunkCacheRecord chunkCacheRecord = templateRecords[j];
								if (chunkCacheRecord.packedOwnership != 32768)
								{
									managedOwnershipByStableIndex[handles[j].stableIndex] = chunkCacheRecord.packedOwnership;
								}
								array2[j] = true;
								DrawDebugInstanceLine(chunkCacheRecord.packedCellPosition, Color.blue);
								pendingRestoreCommands.Add(new RestoreCommand
								{
									physicalIndex = num2,
									packedMetadata = PackMetadata(handles[j].stableIndex, templateIndex, chunkCoord),
									packedCellPosition = chunkCacheRecord.packedCellPosition,
									yaw = chunkCacheRecord.yaw
								});
							}
						}
						for (int k = 0; k < array2.Length; k++)
						{
							if (!array2[k])
							{
								ReleaseManagedCachedRecord(templateRecords[k]);
							}
						}
						CompleteRestoreCallback(operationGeneration);
					}
				});
			}
		}

		private void ReleaseManagedCachedRecords(List<ChunkCacheRecord> records)
		{
			for (int i = 0; i < records.Count; i++)
			{
				ReleaseManagedCachedRecord(records[i]);
			}
		}

		private void ReleaseManagedCachedRecord(ChunkCacheRecord record)
		{
			if (record.packedOwnership != 32768)
			{
				DecrementManagedCount(record.packedOwnership);
			}
		}

		private void CompleteRestoreCallback(uint restoreGeneration)
		{
			if (restoreGeneration == pendingRestoreGeneration && pendingRestoreCallbackCount > 0)
			{
				pendingRestoreCallbackCount--;
				if (pendingRestoreCallbackCount == 0)
				{
					DispatchRestoreCommands(restoreGeneration);
				}
			}
		}

		private void DispatchRestoreCommands(uint restoreGeneration)
		{
			if (!CanApplyRestore(restoreGeneration))
			{
				pendingRestoreCommands.Clear();
				return;
			}
			int count = pendingRestoreCommands.Count;
			if (count != 0)
			{
				EnsureRestoreCommandsBuffer(count);
				restoreCommandsBuffer.SetData(pendingRestoreCommands, 0, 0, count);
				chunkCullComputeShader.SetBuffer(restoreKernel, Constants.gatInstanceMatricesID, World.gat.GetInstanceMatricesBuffer());
				chunkCullComputeShader.SetBuffer(restoreKernel, Constants.restoreCommandsID, restoreCommandsBuffer);
				chunkCullComputeShader.SetInt(Constants.restoreCountID, count);
				chunkCullComputeShader.Dispatch(restoreKernel, (count + 63) / 64, 1, 1);
				pendingRestoreCommands.Clear();
			}
		}

		private void DispatchCull()
		{
			if (World.gat == null || World.gat.instanceCount <= 0 || !chunkChangeListener.HasCurrentCameraChunk)
			{
				return;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			int num = 0;
			for (int i = 0; i < templateEntries.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templateEntries[i];
				if (gATTemplateEntry != null && gATTemplateEntry.count > 0 && gATTemplateEntry.template != null && gATTemplateEntry.template.chunkCullable)
				{
					num++;
				}
			}
			cullRequested = false;
			if (num == 0)
			{
				return;
			}
			EnsureCullBuffers(World.gat.instanceCount);
			cullResultsBuffer.SetCounterValue(0u);
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (instanceMatricesBuffer == null)
			{
				return;
			}
			Vector2Int currentCameraChunk = chunkChangeListener.CurrentCameraChunk;
			float num2 = Mathf.Max(0f, chunkChangeListener.chunkRadius);
			chunkCullComputeShader.SetBuffer(cullKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			chunkCullComputeShader.SetBuffer(cullKernel, Constants.cullResultsID, cullResultsBuffer);
			chunkCullComputeShader.SetInt(Constants.chunkSizeID, 128);
			chunkCullComputeShader.SetInt(Constants.cameraChunkXID, currentCameraChunk.x);
			chunkCullComputeShader.SetInt(Constants.cameraChunkZID, currentCameraChunk.y);
			chunkCullComputeShader.SetFloat(Constants.chunkRadiusSqID, num2 * num2);
			chunkCullComputeShader.SetInt(Constants.minChunkCoordinateID, -16);
			chunkCullComputeShader.SetInt(Constants.maxChunkCoordinateID, 15);
			for (int j = 0; j < templateEntries.Count; j++)
			{
				GATTemplateEntry gATTemplateEntry2 = templateEntries[j];
				if (gATTemplateEntry2 == null || gATTemplateEntry2.count <= 0 || gATTemplateEntry2.template == null || !gATTemplateEntry2.template.chunkCullable)
				{
					continue;
				}
				if (j > 63)
				{
					if (!packedTemplateIndexErrorLogged)
					{
						Debug.LogError($"[GATChunkManager] Culling requires template indices <= {63u}.", this);
						packedTemplateIndexErrorLogged = true;
					}
				}
				else
				{
					chunkCullComputeShader.SetInt(Constants.templateStartID, gATTemplateEntry2.startIndex);
					chunkCullComputeShader.SetInt(Constants.templateCountID, gATTemplateEntry2.count);
					chunkCullComputeShader.SetInt(Constants.templateIndexID, j);
					chunkCullComputeShader.Dispatch(cullKernel, (gATTemplateEntry2.count + 63) / 64, 1, 1);
				}
			}
			uint generation = ++cullGeneration;
			cullReadbackInFlight = true;
			ComputeBuffer resultBuffer = cullResultsBuffer;
			ComputeBuffer computeBuffer = cullCountBuffer;
			ComputeBuffer.CopyCount(resultBuffer, computeBuffer, 0);
			AsyncGPUReadback.Request(computeBuffer, (AsyncGPUReadbackRequest request) =>
			{
				OnCullCountReadback(generation, resultBuffer, request);
			});
		}

		private void OnCullCountReadback(uint generation, ComputeBuffer resultBuffer, AsyncGPUReadbackRequest request)
		{
			if (request.hasError || World.isShuttingDown)
			{
				FinishCullReadback();
				return;
			}
			int resultCount = (int)request.GetData<uint>()[0];
			if (resultCount <= 0)
			{
				FinishCullReadback();
				return;
			}
			resultCount = Mathf.Min(resultCount, resultBuffer.count);
			AsyncGPUReadback.Request(resultBuffer, resultCount * 12, 0, (AsyncGPUReadbackRequest dataRequest) =>
			{
				OnCullDataReadback(generation, resultCount, dataRequest);
			});
		}

		private void OnCullDataReadback(uint generation, int resultCount, AsyncGPUReadbackRequest request)
		{
			if (!destroyed && generation == cullGeneration && base.isActiveAndEnabled && !World.isShuttingDown && !request.hasError)
			{
				CacheAndDeleteResults(request.GetData<GATChunkCullResult>(), resultCount);
			}
			FinishCullReadback();
		}

		private void CacheAndDeleteResults(NativeArray<GATChunkCullResult> data, int resultCount)
		{
			if (World.gat == null)
			{
				return;
			}
			List<Handle> list = new List<Handle>();
			for (int i = 0; i < resultCount; i++)
			{
				GATChunkCullResult gATChunkCullResult = data[i];
				ushort num = (ushort)(gATChunkCullResult.packedMetadata & 0xFFFF);
				int num2 = (int)((gATChunkCullResult.packedMetadata >> 16) & 0x3F);
				int x = (int)((gATChunkCullResult.packedMetadata >> 22) & 0x1F) + -16;
				int y = (int)((gATChunkCullResult.packedMetadata >> 27) & 0x1F) + -16;
				if (num == ushort.MaxValue)
				{
					continue;
				}
				Vector2Int vector2Int = new Vector2Int(x, y);
				if (!TryGetChunkIndex(vector2Int, out var _) || visibleChunks.Contains(vector2Int) || num2 < 0 || num2 >= World.gat.GetTemplateEntries().Count)
				{
					continue;
				}
				Template template = World.gat.GetTemplate(num2);
				if (template == null || !template.chunkCullable)
				{
					continue;
				}
				Handle handle = new Handle
				{
					stableIndex = num
				};
				if (World.gat.IsHandleValid(handle) && World.gat.GetTemplateIndexFromHandle(handle) == num2)
				{
					ushort packedOwnership = managedOwnershipByStableIndex[num];
					managedOwnershipByStableIndex[num] = 32768;
					DrawDebugInstanceLine(gATChunkCullResult.packedCellPosition, Color.red);
					if (!cachedInstances.TryGetValue(vector2Int, out var value))
					{
						value = new Dictionary<int, List<ChunkCacheRecord>>();
						cachedInstances.Add(vector2Int, value);
					}
					if (!value.TryGetValue(num2, out var value2))
					{
						value2 = new List<ChunkCacheRecord>();
						value.Add(num2, value2);
					}
					value2.Add(new ChunkCacheRecord
					{
						packedMetadata = gATChunkCullResult.packedMetadata,
						packedCellPosition = gATChunkCullResult.packedCellPosition,
						yaw = gATChunkCullResult.yaw,
						packedOwnership = packedOwnership
					});
					list.Add(handle);
				}
			}
			if (list.Count > 0)
			{
				World.gat.DeleteInstances(list.ToArray(), DeletionReason.CHUNK_CULL);
			}
		}

		private void FinishCullReadback()
		{
			cullReadbackInFlight = false;
			if (releaseCullBuffersAfterReadback)
			{
				releaseCullBuffersAfterReadback = false;
				ReleaseCullBuffers();
			}
		}

		private void EnsureCullBuffers(int capacity)
		{
			capacity = Mathf.Max(1, capacity);
			if (cullResultsBuffer == null || cullResultsCapacity < capacity)
			{
				cullResultsBuffer?.Release();
				cullResultsBuffer = new ComputeBuffer(capacity, 12, ComputeBufferType.Append);
				cullResultsCapacity = capacity;
			}
			if (cullCountBuffer == null)
			{
				cullCountBuffer = _cullCountPool.Rent(1);
			}
		}

		private void ReleaseCullBuffers()
		{
			cullResultsBuffer?.Release();
			_cullCountPool.Release(cullCountBuffer);
			restoreCommandsBuffer?.Release();
			cullResultsBuffer = null;
			cullCountBuffer = null;
			restoreCommandsBuffer = null;
			cullResultsCapacity = 0;
			restoreCommandsCapacity = 0;
		}

		private void EnsureRestoreCommandsBuffer(int count)
		{
			if (restoreCommandsBuffer == null || restoreCommandsCapacity < count)
			{
				restoreCommandsBuffer?.Release();
				restoreCommandsCapacity = Mathf.NextPowerOfTwo(Mathf.Max(1, count));
				restoreCommandsBuffer = new ComputeBuffer(restoreCommandsCapacity, 16, ComputeBufferType.Structured);
			}
		}

		private void EnsureChunkRuntimeInfos()
		{
			if (chunkRuntimeInfos == null || chunkRuntimeInfos.Length != 1024)
			{
				chunkRuntimeInfos = new ChunkRuntimeInfo[1024];
			}
			int num = ((templateSpawnInfos != null) ? templateSpawnInfos.Count : 0);
			for (int i = 0; i < chunkRuntimeInfos.Length; i++)
			{
				if (chunkRuntimeInfos[i] == null)
				{
					chunkRuntimeInfos[i] = new ChunkRuntimeInfo(num);
				}
				int[] templateCounts = chunkRuntimeInfos[i].templateCounts;
				if (templateCounts == null || templateCounts.Length != num)
				{
					int[] array = new int[num];
					if (templateCounts != null)
					{
						Array.Copy(templateCounts, array, Mathf.Min(templateCounts.Length, array.Length));
					}
					chunkRuntimeInfos[i].templateCounts = array;
				}
			}
		}

		private bool TryGetChunkIndex(Vector2Int chunkCoord, out int index)
		{
			if (chunkCoord.x < -16 || chunkCoord.x > 15 || chunkCoord.y < -16 || chunkCoord.y > 15)
			{
				index = -1;
				return false;
			}
			index = (chunkCoord.y - -16) * 32 + (chunkCoord.x - -16);
			return true;
		}
	}
}
