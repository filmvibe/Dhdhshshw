using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	[DefaultExecutionOrder(-10001)]
	public class BlockManager : MonoBehaviour
	{
		public delegate void BlockVisitor(int blockId, Block block);

		private struct BoxEncapsulationQuery
		{
			private readonly Vector3 testCenter;

			private readonly Quaternion inverseTestRotation;

			private readonly Vector3 testHalfExtents;

			private readonly bool doVolumeCheck;

			private readonly Vector3 testAabbMin;

			private readonly Vector3 testAabbMax;

			private readonly float volumeThreshold;

			private float accumulatedOverlap;

			public BoxEncapsulationQuery(Block testBlock, Vector3 size, float maxVolumeOverlapPercent)
			{
				testCenter = testBlock.center;
				inverseTestRotation = Quaternion.Inverse(testBlock.rotation);
				testHalfExtents = testBlock.halfExtents;
				doVolumeCheck = IsAxisAligned(testBlock.rotation) && maxVolumeOverlapPercent > 0f && maxVolumeOverlapPercent <= 1f;
				testAabbMin = default;
				testAabbMax = default;
				volumeThreshold = 0f;
				accumulatedOverlap = 0f;
				if (doVolumeCheck)
				{
					Vector3 vector = ComputeAabbHalfExtents(size * 0.5f, Matrix4x4.Rotate(testBlock.rotation));
					testAabbMin = testBlock.center - vector;
					testAabbMax = testBlock.center + vector;
					float num = vector.x * 2f * (vector.y * 2f) * (vector.z * 2f);
					volumeThreshold = num * maxVolumeOverlapPercent;
				}
			}

			public bool Add(Block existingBlock)
			{
				if (IsBlockEncapsulatedBy(existingBlock, testCenter, inverseTestRotation, testHalfExtents))
				{
					return true;
				}
				if (!doVolumeCheck || !IsAxisAligned(existingBlock.rotation))
				{
					return false;
				}
				Vector3 vector = ComputeAabbHalfExtents(existingBlock.halfExtents, Matrix4x4.Rotate(existingBlock.rotation));
				Vector3 rhs = existingBlock.center - vector;
				Vector3 rhs2 = existingBlock.center + vector;
				Vector3 vector2 = Vector3.Min(testAabbMax, rhs2) - Vector3.Max(testAabbMin, rhs);
				if (vector2.x <= 0f || vector2.y <= 0f || vector2.z <= 0f)
				{
					return false;
				}
				accumulatedOverlap += vector2.x * vector2.y * vector2.z;
				return accumulatedOverlap >= volumeThreshold;
			}
		}

		[SerializeField]
		private ComputeShader collisionComputeShader;

		[SerializeField]
		private float capsuleRadius = 0.5f;

		[SerializeField]
		private float capsuleHeight = 1f;

		[SerializeField]
		private float collisionMargin = 0.01f;

		[SerializeField]
		private float maxStepHeight = 0.2f;

		[SerializeField]
		private float steepFriction = 0.996f;

		[SerializeField]
		private float groundFriction = 0.9f;

		[Header("Box Colliders")]
		[SerializeField]
		private bool generateBoxColliders;

		[SerializeField]
		private int blockLayer;

		[Header("Heightfield")]
		[Header("Debug")]
		[SerializeField]
		private bool showCubes;

		[SerializeField]
		private bool showCells;

		[SerializeField]
		private bool debugPlayerCollisions;

		private Dictionary<int, Block> m_blocks = new Dictionary<int, Block>();

		private Dictionary<int, BoxCollider> m_colliders = new Dictionary<int, BoxCollider>();

		private List<GridPair> occupiedCells = new List<GridPair>();

		private HashSet<int3> occupiedCellsChanged = new HashSet<int3>();

		private Dictionary<int3, List<int>> m_chunkBlocks = new Dictionary<int3, List<int>>();

		private int m_nextId;

		private bool dirtyMapData = true;

		private bool lastGenerateBoxColliders;

		private Transform aabbBlocksParent;

		private Transform nonAabbBlocksParent;

		private ComputeBuffer allBlocksBuffer;

		private ComputeBuffer gridCellCounts;

		private ComputeBuffer gridBlockIndices;

		private ComputeBuffer pairsBuffer;

		private const int COLLISIONS_CELL_SIZE = 3;

		private const int COLLISIONS_GRID_SIZE = 8192;

		private const int COLLISIONS_MAX_PER_CELL = 32;

		private const float COLLISIONS_CELL_EPSILON = 0.0001f;

		private const float ENCAPSULATE_EPSILON = 0.01f;

		private const int DEBUG_PLAYER_COLLISION_CANDIDATE_CAPACITY = 256;

		private int clearKernel;

		private int insertKernel;

		private int applyKernel;

		private int berserkApplyKernel;

		private readonly HashSet<int> queryVisited = new HashSet<int>();

		public float GpuCellSize => 3f;

		public float GpuCapsuleRadius => capsuleRadius;

		public float GpuCapsuleHeight => capsuleHeight;

		public float GpuCollisionMargin => collisionMargin;

		public int GpuBlockCount => m_blocks.Count;

		public int GpuGridSize => 8192;

		public int GpuMaxPerCell => 32;

		public ComputeBuffer GpuAllBlocksBuffer => allBlocksBuffer;

		public ComputeBuffer GpuGridCellCounts => gridCellCounts;

		public ComputeBuffer GpuGridBlockIndices => gridBlockIndices;

		public long NonDebugBufferMemoryBytes => GetComputeBufferMemoryBytes(allBlocksBuffer) + GetComputeBufferMemoryBytes(gridCellCounts) + GetComputeBufferMemoryBytes(gridBlockIndices) + GetComputeBufferMemoryBytes(pairsBuffer);

		public event Action onOccupiedCellsChanged;

		public event Action<Block> onBlockAdded;

		public bool TryGetBlock(int id, out Block block)
		{
			return m_blocks.TryGetValue(id, out block);
		}

		private static long GetComputeBufferMemoryBytes(ComputeBuffer buffer)
		{
			if (buffer != null)
			{
				return (long)buffer.count * (long)buffer.stride;
			}
			return 0L;
		}

		public void QueryBlocksInAabb(Vector3 worldMin, Vector3 worldMax, BlockVisitor visit)
		{
			if (visit == null || m_chunkBlocks.Count == 0)
			{
				return;
			}
			float num = 24f;
			int num2 = Mathf.FloorToInt(worldMin.x / num);
			int num3 = Mathf.FloorToInt(worldMin.y / num);
			int num4 = Mathf.FloorToInt(worldMin.z / num);
			int num5 = Mathf.FloorToInt(worldMax.x / num);
			int num6 = Mathf.FloorToInt(worldMax.y / num);
			int num7 = Mathf.FloorToInt(worldMax.z / num);
			queryVisited.Clear();
			for (int i = num2; i <= num5; i++)
			{
				for (int j = num3; j <= num6; j++)
				{
					for (int k = num4; k <= num7; k++)
					{
						if (!m_chunkBlocks.TryGetValue(new int3(i, j, k), out var value))
						{
							continue;
						}
						for (int l = 0; l < value.Count; l++)
						{
							int num8 = value[l];
							if (queryVisited.Add(num8))
							{
								visit(num8, m_blocks[num8]);
							}
						}
					}
				}
			}
		}

		private void Start()
		{
			GameObject gameObject = new GameObject("AABB_Blocks");
			gameObject.transform.SetParent(base.transform, worldPositionStays: false);
			gameObject.isStatic = true;
			gameObject.layer = blockLayer;
			aabbBlocksParent = gameObject.transform;
			GameObject gameObject2 = new GameObject("non-AABB_Blocks");
			gameObject2.transform.SetParent(base.transform, worldPositionStays: false);
			gameObject2.isStatic = true;
			gameObject2.layer = blockLayer;
			nonAabbBlocksParent = gameObject2.transform;
			clearKernel = collisionComputeShader.FindKernel("ClearGrid");
			insertKernel = collisionComputeShader.FindKernel("InsertGrid");
			applyKernel = collisionComputeShader.FindKernel("ApplyBlockCollisions");
			berserkApplyKernel = collisionComputeShader.FindKernel("ApplyBerserkBlockCollisions");
			gridCellCounts = new ComputeBuffer(8192, 4);
			gridBlockIndices = new ComputeBuffer(262144, 4);
			collisionComputeShader.SetBuffer(clearKernel, Constants.gridCellCountsID, gridCellCounts);
			collisionComputeShader.SetBuffer(insertKernel, Constants.gridCellCountsID, gridCellCounts);
			collisionComputeShader.SetBuffer(insertKernel, Constants.gridBlockIndicesID, gridBlockIndices);
			collisionComputeShader.SetBuffer(applyKernel, Constants.gridCellCountsID, gridCellCounts);
			collisionComputeShader.SetBuffer(applyKernel, Constants.gridBlockIndicesID, gridBlockIndices);
			collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.gridCellCountsID, gridCellCounts);
			collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.gridBlockIndicesID, gridBlockIndices);
			collisionComputeShader.SetFloat(Constants.cellSizeID, 3f);
			collisionComputeShader.SetFloat(Constants.capsuleRadiusID, capsuleRadius);
			collisionComputeShader.SetFloat(Constants.capsuleHeightID, capsuleHeight);
			collisionComputeShader.SetFloat(Constants.collisionMarginID, collisionMargin);
			collisionComputeShader.SetFloat(Constants.maxStepHeightID, maxStepHeight);
		}

		private void UpdateInstanceCountChanges(GAT gat)
		{
			collisionComputeShader.SetInt(Constants.instanceCountID, gat.instanceCount);
			collisionComputeShader.SetBuffer(applyKernel, Constants.gatInstanceMatricesID, gat.GetInstanceMatricesBuffer());
			collisionComputeShader.SetBuffer(applyKernel, Constants.gatInstanceVelocitiesID, gat.GetInstanceVelocityBuffer());
			collisionComputeShader.SetBuffer(applyKernel, Constants.gatLastTimeOnGroundID, gat.GetLastTimeOnGroundBuffer());
			collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.gatInstanceMatricesID, gat.GetInstanceMatricesBuffer());
			collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.gatInstanceVelocitiesID, gat.GetInstanceVelocityBuffer());
			collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.gatLastTimeOnGroundID, gat.GetLastTimeOnGroundBuffer());
		}

		public int AddBlock(Vector3 position, Quaternion rotation, Vector3 size)
		{
			Block block = new Block
			{
				center = position,
				rotation = rotation,
				halfExtents = size * 0.5f,
				stepInfo = ComputeStepInfo(rotation)
			};
			int id = m_nextId++;
			m_blocks[id] = block;
			dirtyMapData = true;
			if (generateBoxColliders)
			{
				CreateCollider(id, block);
			}
			GetAllOverlappingCells(block, (int3 cellCoord) =>
			{
				occupiedCellsChanged.Add(cellCoord);
				Vector3Int chunkCoord = Cell.GetChunkCoord(new Vector3Int(cellCoord.x, cellCoord.y, cellCoord.z));
				int3 key = new int3(chunkCoord.x, chunkCoord.y, chunkCoord.z);
				if (!m_chunkBlocks.TryGetValue(key, out var value))
				{
					value = new List<int>();
					m_chunkBlocks[key] = value;
				}
				value.Add(id);
				return true;
			});
			onBlockAdded?.Invoke(block);
			return id;
		}

		private static uint ComputeStepInfo(Quaternion rotation)
		{
			Vector3 vector = rotation * Vector3.right;
			Vector3 vector2 = rotation * Vector3.up;
			Vector3 vector3 = rotation * Vector3.forward;
			float num = Mathf.Abs(vector.y);
			int axisNumber = 0;
			int num2 = ((vector.y >= 0f) ? 1 : (-1));
			Vector3 worldNormal = ((num2 > 0) ? vector : (-vector));
			float num3 = Mathf.Abs(vector2.y);
			if (num3 > num)
			{
				num = num3;
				axisNumber = 1;
				num2 = ((vector2.y >= 0f) ? 1 : (-1));
				worldNormal = ((num2 > 0) ? vector2 : (-vector2));
			}
			num3 = Mathf.Abs(vector3.y);
			if (num3 > num)
			{
				axisNumber = 2;
				num2 = ((vector3.y >= 0f) ? 1 : (-1));
				worldNormal = ((num2 > 0) ? vector3 : (-vector3));
			}
			return PackStepInfo(worldNormal, axisNumber, num2);
		}

		private static uint PackStepInfo(Vector3 worldNormal, int axisNumber, int axisSign)
		{
			uint num = (uint)axisNumber;
			if (axisSign < 0)
			{
				num |= 4;
			}
			return PackStepNormalCoord(worldNormal.x) | (PackStepNormalCoord(worldNormal.y) << 8) | (PackStepNormalCoord(worldNormal.z) << 16) | (num << 24);
		}

		private static uint PackStepNormalCoord(float coord)
		{
			return (uint)Mathf.Clamp(Mathf.RoundToInt((coord * 0.5f + 0.5f) * 127f), 0, 127);
		}

		public void RemoveBlock(int id)
		{
			dirtyMapData = true;
			if (generateBoxColliders)
			{
				DestroyCollider(id);
			}
			GetAllOverlappingCells(m_blocks[id], (int3 cellCoord) =>
			{
				occupiedCellsChanged.Add(cellCoord);
				Vector3Int chunkCoord = Cell.GetChunkCoord(new Vector3Int(cellCoord.x, cellCoord.y, cellCoord.z));
				int3 key = new int3(chunkCoord.x, chunkCoord.y, chunkCoord.z);
				if (m_chunkBlocks.TryGetValue(key, out var value))
				{
					value.Remove(id);
					if (value.Count == 0)
					{
						m_chunkBlocks.Remove(key);
					}
				}
				return true;
			});
			m_blocks.Remove(id);
		}

		private void Update()
		{
			if (generateBoxColliders != lastGenerateBoxColliders)
			{
				lastGenerateBoxColliders = generateBoxColliders;
				if (generateBoxColliders)
				{
					CreateAllColliders();
				}
				else
				{
					DestroyAllColliders();
				}
			}
			if (dirtyMapData)
			{
				RebuildGPUBlocks();
				dirtyMapData = false;
			}
		}

		public void ApplyBlockCollisions(GAT gat)
		{
			if (gat == null || !base.isActiveAndEnabled)
			{
				return;
			}
			UpdateInstanceCountChanges(gat);
			if (gat.instanceCount != 0)
			{
				if (World.heightfield != null)
				{
					World.heightfield.ApplyBlockCollisions(gat.GetInstanceMatricesBuffer(), gat.GetInstanceVelocityBuffer(), gat.GetLastTimeOnGroundBuffer(), gat.instanceCount, collisionMargin);
				}
				collisionComputeShader.SetFloat(Constants.deltaTimeID, Time.deltaTime);
				collisionComputeShader.SetFloat(Constants.currentTimeID, Time.time);
				collisionComputeShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
				collisionComputeShader.SetFloat(Constants.steepFrictionID, ToolUtil.GetFrameDamping(steepFriction));
				collisionComputeShader.SetFloat(Constants.groundFrictionID, ToolUtil.GetFrameDamping(groundFriction));
				GATSharedCollisionsBerserkBehavior gatSharedCollisionsBerserkBehavior = World.gatSharedCollisionsBerserkBehavior;
				bool num = gatSharedCollisionsBerserkBehavior != null && gatSharedCollisionsBerserkBehavior.HasActiveCollisionPass && berserkApplyKernel >= 0;
				int num2 = Mathf.Clamp(gat.largeObjectPhysIndex, 0, gat.instanceCount);
				int instanceCount = (num ? num2 : gat.instanceCount);
				collisionComputeShader.SetFloat(Constants.collisionInflateRadiusID, (gatSharedCollisionsBerserkBehavior != null) ? gatSharedCollisionsBerserkBehavior.CollisionInflateRadius : 0f);
				collisionComputeShader.SetFloat(Constants.collisionAlignDotMinID, (gatSharedCollisionsBerserkBehavior != null) ? gatSharedCollisionsBerserkBehavior.CollisionAlignDotMin : 1f);
				collisionComputeShader.SetFloat(Constants.minHitVelocityID, (gatSharedCollisionsBerserkBehavior != null) ? gatSharedCollisionsBerserkBehavior.MinHitVelocity : float.MaxValue);
				if (num)
				{
					collisionComputeShader.SetBuffer(applyKernel, Constants.berserkerHitResultsAppendID, gatSharedCollisionsBerserkBehavior.ActiveResultBuffer);
				}
				DispatchCollisionRange(applyKernel, 0, instanceCount);
				if (num)
				{
					collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.berserkerHitResultsAppendID, gatSharedCollisionsBerserkBehavior.ActiveResultBuffer);
					DispatchCollisionRange(berserkApplyKernel, num2, gat.instanceCount - num2);
				}
			}
		}

		private void DispatchCollisionRange(int kernel, int startIndex, int instanceCount)
		{
			if (kernel >= 0 && instanceCount > 0)
			{
				collisionComputeShader.SetInt(Constants.collisionStartIndexID, startIndex);
				collisionComputeShader.SetInt(Constants.collisionInstanceCountID, instanceCount);
				collisionComputeShader.Dispatch(kernel, (instanceCount + 255) / 256, 1, 1);
			}
		}

		private void RebuildGPUBlocks()
		{
			collisionComputeShader.Dispatch(clearKernel, 32, 1, 1);
			List<Block> list = new List<Block>(m_blocks.Count);
			foreach (KeyValuePair<int, Block> block2 in m_blocks)
			{
				list.Add(block2.Value);
			}
			int count = list.Count;
			if (allBlocksBuffer == null || allBlocksBuffer.count != count)
			{
				allBlocksBuffer?.Release();
				allBlocksBuffer = new ComputeBuffer(Mathf.Max(count, 1), Marshal.SizeOf<Block>());
			}
			if (count > 0)
			{
				allBlocksBuffer.SetData(list);
			}
			collisionComputeShader.SetBuffer(insertKernel, Constants.allBlocksID, allBlocksBuffer);
			collisionComputeShader.SetBuffer(applyKernel, Constants.allBlocksID, allBlocksBuffer);
			collisionComputeShader.SetBuffer(berserkApplyKernel, Constants.allBlocksID, allBlocksBuffer);
			occupiedCells.Clear();
			int blockIndex;
			for (blockIndex = 0; blockIndex < count; blockIndex++)
			{
				Block block = list[blockIndex];
				GetAllOverlappingCells(block, (int3 cellCoord) =>
				{
					occupiedCells.Add(new GridPair
					{
						cellCoord = cellCoord,
						blockIndex = blockIndex
					});
					return true;
				});
			}
			int count2 = occupiedCells.Count;
			if (pairsBuffer == null || pairsBuffer.count < count2)
			{
				pairsBuffer?.Release();
				pairsBuffer = new ComputeBuffer(Mathf.Max(count2, 1), Marshal.SizeOf<GridPair>());
				collisionComputeShader.SetBuffer(insertKernel, Constants.gridPairsID, pairsBuffer);
			}
			if (count2 > 0)
			{
				pairsBuffer.SetData(occupiedCells);
				collisionComputeShader.SetInt(Constants.pairsCountID, count2);
				int threadGroupsX = (count2 + 255) / 256;
				collisionComputeShader.Dispatch(insertKernel, threadGroupsX, 1, 1);
				onOccupiedCellsChanged?.Invoke();
				occupiedCellsChanged.Clear();
			}
			if (showCells)
			{
				Debug.Log($"[InstanceCollisionManager] RebuildGrid: {count} blocks, {count2} occupied cells");
			}
		}

		private void GetAllOverlappingCells(Block block, Int3Callback onCellCoordFound)
		{
			Matrix4x4 rot = Matrix4x4.Rotate(block.rotation);
			bool flag = IsAxisAligned(block.rotation);
			Vector3 vector = ComputeAabbHalfExtents(block.halfExtents, rot);
			Vector3 vector2 = block.center - vector - Vector3.one * 0.0001f;
			Vector3 vector3 = block.center + vector + Vector3.one * 0.0001f;
			Vector3 vector4 = vector2 / 3f;
			Vector3 vector5 = vector3 / 3f;
			int num = Mathf.FloorToInt(vector4.x);
			int num2 = Mathf.FloorToInt(vector4.y);
			int num3 = Mathf.FloorToInt(vector4.z);
			int num4 = Mathf.FloorToInt(vector5.x);
			int num5 = Mathf.FloorToInt(vector5.y);
			int num6 = Mathf.FloorToInt(vector5.z);
			for (int i = num; i <= num4; i++)
			{
				for (int j = num2; j <= num5; j++)
				{
					for (int k = num3; k <= num6; k++)
					{
						Vector3 vector6 = new Vector3(i * 3, j * 3, k * 3);
						Vector3 cellMax = vector6 + Vector3.one * 3f;
						if (flag || CellIntersectsOBB(block, vector6, cellMax, rot))
						{
							int3 callback = new int3(i, j, k);
							if (!onCellCoordFound(callback))
							{
								return;
							}
						}
					}
				}
			}
		}

		private static bool IsAxisAligned(Quaternion rotation)
		{
			Vector3[] array = new Vector3[3]
			{
				Vector3.right,
				Vector3.up,
				Vector3.forward
			};
			foreach (Vector3 vector in array)
			{
				Vector3 vector2 = rotation * vector;
				int num = 0;
				float num2 = 0f;
				for (int j = 0; j < 3; j++)
				{
					float num3 = Mathf.Abs(vector2[j]);
					if (num3 > 0.0001f)
					{
						num++;
						if (num3 > num2)
						{
							num2 = num3;
						}
					}
				}
				if (num != 1 || num2 < 0.9999f)
				{
					return false;
				}
			}
			return true;
		}

		private static bool CellIntersectsOBB(Block b, Vector3 cellMin, Vector3 cellMax, Matrix4x4 rot)
		{
			Vector3 vector = (cellMin + cellMax) * 0.5f;
			Vector3 vector2 = (cellMax - cellMin) * 0.5f;
			Vector3 lhs = vector - b.center;
			Vector3 rhs = rot.GetColumn(0);
			Vector3 rhs2 = rot.GetColumn(1);
			Vector3 rhs3 = rot.GetColumn(2);
			float num = Mathf.Abs(lhs.x);
			float num2 = Mathf.Abs(rhs.x) * b.halfExtents.x + Mathf.Abs(rhs2.x) * b.halfExtents.y + Mathf.Abs(rhs3.x) * b.halfExtents.z;
			if (num > num2 + vector2.x)
			{
				return false;
			}
			float num3 = Mathf.Abs(lhs.y);
			num2 = Mathf.Abs(rhs.y) * b.halfExtents.x + Mathf.Abs(rhs2.y) * b.halfExtents.y + Mathf.Abs(rhs3.y) * b.halfExtents.z;
			if (num3 > num2 + vector2.y)
			{
				return false;
			}
			float num4 = Mathf.Abs(lhs.z);
			num2 = Mathf.Abs(rhs.z) * b.halfExtents.x + Mathf.Abs(rhs2.z) * b.halfExtents.y + Mathf.Abs(rhs3.z) * b.halfExtents.z;
			if (num4 > num2 + vector2.z)
			{
				return false;
			}
			float num5 = Mathf.Abs(Vector3.Dot(lhs, rhs));
			float num6 = Mathf.Abs(rhs.x) * vector2.x + Mathf.Abs(rhs.y) * vector2.y + Mathf.Abs(rhs.z) * vector2.z;
			if (num5 > b.halfExtents.x + num6)
			{
				return false;
			}
			float num7 = Mathf.Abs(Vector3.Dot(lhs, rhs2));
			num6 = Mathf.Abs(rhs2.x) * vector2.x + Mathf.Abs(rhs2.y) * vector2.y + Mathf.Abs(rhs2.z) * vector2.z;
			if (num7 > b.halfExtents.y + num6)
			{
				return false;
			}
			float num8 = Mathf.Abs(Vector3.Dot(lhs, rhs3));
			num6 = Mathf.Abs(rhs3.x) * vector2.x + Mathf.Abs(rhs3.y) * vector2.y + Mathf.Abs(rhs3.z) * vector2.z;
			if (num8 > b.halfExtents.z + num6)
			{
				return false;
			}
			return true;
		}

		private static Vector3 ComputeAabbHalfExtents(Vector3 halfExtents, Matrix4x4 rot)
		{
			Vector3 vector = rot.MultiplyVector(Vector3.right * halfExtents.x);
			Vector3 vector2 = rot.MultiplyVector(Vector3.up * halfExtents.y);
			Vector3 vector3 = rot.MultiplyVector(Vector3.forward * halfExtents.z);
			Vector3 vector4 = new Vector3(Mathf.Abs(vector.x), Mathf.Abs(vector.y), Mathf.Abs(vector.z));
			Vector3 vector5 = new Vector3(Mathf.Abs(vector2.x), Mathf.Abs(vector2.y), Mathf.Abs(vector2.z));
			Vector3 vector6 = new Vector3(Mathf.Abs(vector3.x), Mathf.Abs(vector3.y), Mathf.Abs(vector3.z));
			return vector4 + vector5 + vector6;
		}

		private void CreateCollider(int id, Block block)
		{
			BoxCollider boxCollider;
			if (IsAxisAligned(block.rotation))
			{
				boxCollider = aabbBlocksParent.gameObject.AddComponent<BoxCollider>();
				boxCollider.center = aabbBlocksParent.InverseTransformPoint(block.center);
				Vector3 vector = ComputeAabbHalfExtents(block.halfExtents, Matrix4x4.Rotate(block.rotation));
				boxCollider.size = vector * 2f;
			}
			else
			{
				GameObject obj = new GameObject($"Block_{id}");
				obj.transform.SetParent(nonAabbBlocksParent, worldPositionStays: false);
				obj.transform.position = block.center;
				obj.transform.rotation = block.rotation;
				obj.isStatic = true;
				obj.layer = blockLayer;
				boxCollider = obj.AddComponent<BoxCollider>();
				boxCollider.center = Vector3.zero;
				boxCollider.size = block.halfExtents * 2f;
			}
			m_colliders[id] = boxCollider;
		}

		private void DestroyCollider(int id)
		{
			if (!m_colliders.TryGetValue(id, out var value))
			{
				return;
			}
			if (value != null)
			{
				if (value.gameObject == aabbBlocksParent.gameObject)
				{
					UnityEngine.Object.Destroy(value);
				}
				else
				{
					UnityEngine.Object.Destroy(value.gameObject);
				}
			}
			m_colliders.Remove(id);
		}

		private void CreateAllColliders()
		{
			foreach (KeyValuePair<int, Block> block in m_blocks)
			{
				CreateCollider(block.Key, block.Value);
			}
		}

		private void DestroyAllColliders()
		{
			foreach (KeyValuePair<int, BoxCollider> collider in m_colliders)
			{
				if (collider.Value != null)
				{
					if (collider.Value.gameObject == aabbBlocksParent.gameObject)
					{
						UnityEngine.Object.Destroy(collider.Value);
					}
					else
					{
						UnityEngine.Object.Destroy(collider.Value.gameObject);
					}
				}
			}
			m_colliders.Clear();
		}

		private void OnDrawGizmos()
		{
			if (showCubes && m_blocks.Count > 0)
			{
				Gizmos.color = new Color(0f, 0f, 1f, 0.35f);
				foreach (Block value in m_blocks.Values)
				{
					Matrix4x4 matrix = Gizmos.matrix;
					Gizmos.matrix = Matrix4x4.TRS(value.center, value.rotation, value.halfExtents * 2f);
					Gizmos.DrawCube(Vector3.zero, Vector3.one);
					Gizmos.matrix = matrix;
				}
			}
			if (!showCells || occupiedCells.Count <= 0)
			{
				return;
			}
			Gizmos.color = Color.grey;
			foreach (GridPair occupiedCell in occupiedCells)
			{
				Vector3 center = (new Vector3(occupiedCell.cellCoord.x, occupiedCell.cellCoord.y, occupiedCell.cellCoord.z) + Vector3.one * 0.5f) * 3f;
				Vector3 size = Vector3.one * 3f;
				Gizmos.DrawWireCube(center, size);
			}
		}

		private void OnDestroy()
		{
			allBlocksBuffer?.Release();
			gridCellCounts?.Release();
			gridBlockIndices?.Release();
			pairsBuffer?.Release();
		}

		public bool BoxEncapsulates(Vector3 position, Quaternion rotation, Vector3 size, float maxVolumeOverlapPercent = 1f)
		{
			Block block = CreateEncapsulationTestBlock(position, rotation, size);
			BoxEncapsulationQuery query = new BoxEncapsulationQuery(block, size, maxVolumeOverlapPercent);
			HashSet<int> candidates = new HashSet<int>();
			bool overlapped = false;
			GetAllOverlappingCells(block, (int3 cellCoord) =>
			{
				Vector3Int chunkCoord = Cell.GetChunkCoord(new Vector3Int(cellCoord.x, cellCoord.y, cellCoord.z));
				int3 key = new int3(chunkCoord.x, chunkCoord.y, chunkCoord.z);
				if (m_chunkBlocks.TryGetValue(key, out var value))
				{
					foreach (int item in value)
					{
						if (candidates.Add(item) && query.Add(m_blocks[item]))
						{
							overlapped = true;
							return false;
						}
					}
				}
				return true;
			});
			return overlapped;
		}

		public bool Raycast(Vector3 origin, Vector3 dir, float maxDistance, out int blockId, out float tHit, out Vector3 normal)
		{
			blockId = -1;
			tHit = 0f;
			normal = Vector3.up;
			if (maxDistance <= 0f || m_chunkBlocks.Count == 0)
			{
				return false;
			}
			float num = 24f;
			float num2 = 1f / num;
			Vector3 vector = origin * num2;
			int num3 = Mathf.FloorToInt(vector.x);
			int num4 = Mathf.FloorToInt(vector.y);
			int num5 = Mathf.FloorToInt(vector.z);
			int num6 = ((dir.x > 0f) ? 1 : ((dir.x < 0f) ? (-1) : 0));
			int num7 = ((dir.y > 0f) ? 1 : ((dir.y < 0f) ? (-1) : 0));
			int num8 = ((dir.z > 0f) ? 1 : ((dir.z < 0f) ? (-1) : 0));
			float num9 = ((num6 != 0) ? (num / Mathf.Abs(dir.x)) : float.PositiveInfinity);
			float num10 = ((num7 != 0) ? (num / Mathf.Abs(dir.y)) : float.PositiveInfinity);
			float num11 = ((num8 != 0) ? (num / Mathf.Abs(dir.z)) : float.PositiveInfinity);
			float num12 = ((num6 != 0) ? (((float)((num6 > 0) ? (num3 + 1) : num3) - vector.x) * num / dir.x) : float.PositiveInfinity);
			float num13 = ((num7 != 0) ? (((float)((num7 > 0) ? (num4 + 1) : num4) - vector.y) * num / dir.y) : float.PositiveInfinity);
			float num14 = ((num8 != 0) ? (((float)((num8 > 0) ? (num5 + 1) : num5) - vector.z) * num / dir.z) : float.PositiveInfinity);
			float num15 = maxDistance;
			int num16 = -1;
			Vector3 vector2 = Vector3.up;
			bool flag = false;
			float num17 = 0f;
			while (num17 <= maxDistance && num17 < num15)
			{
				int3 key = new int3(num3, num4, num5);
				if (m_chunkBlocks.TryGetValue(key, out var value))
				{
					for (int i = 0; i < value.Count; i++)
					{
						int num18 = value[i];
						if (RayOBB(origin, dir, m_blocks[num18], out var tHit2, out var normal2) && tHit2 >= 0f && tHit2 < num15)
						{
							num15 = tHit2;
							vector2 = normal2;
							num16 = num18;
							flag = true;
						}
					}
				}
				float num19;
				if (num12 < num13)
				{
					if (num12 < num14)
					{
						num19 = num12;
						num3 += num6;
						num12 += num9;
					}
					else
					{
						num19 = num14;
						num5 += num8;
						num14 += num11;
					}
				}
				else if (num13 < num14)
				{
					num19 = num13;
					num4 += num7;
					num13 += num10;
				}
				else
				{
					num19 = num14;
					num5 += num8;
					num14 += num11;
				}
				if (num15 <= num19 || float.IsInfinity(num19))
				{
					break;
				}
				num17 = num19;
			}
			if (flag)
			{
				blockId = num16;
				tHit = num15;
				normal = vector2;
				return true;
			}
			return false;
		}

		private static bool RayOBB(Vector3 origin, Vector3 dir, Block b, out float tHit, out Vector3 normal)
		{
			tHit = 0f;
			normal = Vector3.up;
			Quaternion obj = Quaternion.Inverse(b.rotation);
			Vector3 vector = obj * (origin - b.center);
			Vector3 vector2 = obj * dir;
			float num = float.NegativeInfinity;
			float num2 = float.PositiveInfinity;
			int index = 0;
			float value = 1f;
			for (int i = 0; i < 3; i++)
			{
				float num3 = vector[i];
				float num4 = vector2[i];
				float num5 = b.halfExtents[i];
				if (Mathf.Abs(num4) < 1E-07f)
				{
					if (num3 < 0f - num5 || num3 > num5)
					{
						return false;
					}
					continue;
				}
				float num6 = 1f / num4;
				float num7 = (0f - num5 - num3) * num6;
				float num8 = (num5 - num3) * num6;
				float num9 = -1f;
				if (num7 > num8)
				{
					float num10 = num8;
					float num11 = num7;
					num7 = num10;
					num8 = num11;
					num9 = 1f;
				}
				if (num7 > num)
				{
					num = num7;
					index = i;
					value = num9;
				}
				if (num8 < num2)
				{
					num2 = num8;
				}
				if (num > num2)
				{
					return false;
				}
			}
			if (num < 0f)
			{
				return false;
			}
			tHit = num;
			Vector3 zero = Vector3.zero;
			zero[index] = value;
			normal = b.rotation * zero;
			return true;
		}

		internal static bool BoxEncapsulatesAny(Vector3 position, Quaternion rotation, Vector3 size, float maxVolumeOverlapPercent, IReadOnlyList<Block> existingBlocks)
		{
			if (existingBlocks == null || existingBlocks.Count == 0)
			{
				return false;
			}
			Block testBlock = CreateEncapsulationTestBlock(position, rotation, size);
			BoxEncapsulationQuery boxEncapsulationQuery = new BoxEncapsulationQuery(testBlock, size, maxVolumeOverlapPercent);
			for (int i = 0; i < existingBlocks.Count; i++)
			{
				if (boxEncapsulationQuery.Add(existingBlocks[i]))
				{
					return true;
				}
			}
			return false;
		}

		private static Block CreateEncapsulationTestBlock(Vector3 position, Quaternion rotation, Vector3 size)
		{
			return new Block
			{
				center = position,
				rotation = rotation,
				halfExtents = size * 0.5f + Vector3.one * 0.01f,
				stepInfo = ComputeStepInfo(rotation)
			};
		}

		private static bool IsBlockEncapsulatedBy(Block b, Vector3 testCenter, Quaternion invTestRot, Vector3 testHalfExtents)
		{
			Vector3 vector = b.rotation * new Vector3(b.halfExtents.x, 0f, 0f);
			Vector3 vector2 = b.rotation * new Vector3(0f, b.halfExtents.y, 0f);
			Vector3 vector3 = b.rotation * new Vector3(0f, 0f, b.halfExtents.z);
			for (int i = -1; i <= 1; i += 2)
			{
				for (int j = -1; j <= 1; j += 2)
				{
					for (int k = -1; k <= 1; k += 2)
					{
						Vector3 vector4 = b.center + i * vector + j * vector2 + k * vector3;
						Vector3 vector5 = invTestRot * (vector4 - testCenter);
						if (Mathf.Abs(vector5.x) > testHalfExtents.x || Mathf.Abs(vector5.y) > testHalfExtents.y || Mathf.Abs(vector5.z) > testHalfExtents.z)
						{
							return false;
						}
					}
				}
			}
			return true;
		}
	}
}
