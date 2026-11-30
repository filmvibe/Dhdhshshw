using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAT
{
	public class HeightfieldMeshes : MonoBehaviour
	{
		private struct ChunkInfo
		{
			public int chunkX;

			public int chunkZ;

			public int rangeStart;

			public int rangeEnd;
		}

		private class MeshInstance
		{
			public EnvironmentMesh def;

			public Material[] runtimeMaterials;

			public int[] forwardPassIndices;

			public MaterialPropertyBlock renderProperties = new MaterialPropertyBlock();

			public int maxSlots;

			public int tile;

			public ComputeBuffer matricesTable;

			public ComputeBuffer chunkMatrixInfo;

			public ComputeBuffer perChunkCounters;

			public ComputeBuffer[] finalMatricesPair = new ComputeBuffer[2];

			public int stableFinalIndex;

			public ComputeBuffer finalCountBuffer;

			public ComputeBuffer[] instanceIndicesPair = new ComputeBuffer[2];

			public ComputeBuffer[] lodCountBufferPair = new ComputeBuffer[2];

			public int stableIndicesIndex;

			public int[] cachedLodCountsStable;

			public ComputeBuffer newChunksBuffer;

			public ComputeBuffer removedSlotsBuffer;

			public int newChunksCapacity;

			public int removedSlotsCapacity;

			public Dictionary<Vector2Int, int> chunkToSlot = new Dictionary<Vector2Int, int>();

			public Stack<int> freeSlots = new Stack<int>();

			public List<Vector3Int> pendingAdds = new List<Vector3Int>();

			public List<int> pendingRemoves = new List<int>();

			public int[] shadowPassIndices;

			public int cachedFinalCount;

			public bool lodPrepassInProgress;

			public bool compactInProgress;

			public bool lodNeedsRefresh;

			public int compactGeneration;

			public int lodGeneration;

			public ComputeBuffer[] shadowIndicesPair = new ComputeBuffer[2];

			public ComputeBuffer[] shadowLodCountPair = new ComputeBuffer[2];

			public int stableShadowIndex;

			public ComputeBuffer shadowMatricesStable;

			public int[] cachedShadowLodCounts;

			public bool? shadowPrepassInProgress;

			public int shadowGeneration;

			public ComputeBuffer FinalStable => finalMatricesPair[stableFinalIndex];

			public ComputeBuffer FinalBack => finalMatricesPair[1 - stableFinalIndex];

			public ComputeBuffer IndicesStable => instanceIndicesPair[stableIndicesIndex];

			public ComputeBuffer IndicesBack => instanceIndicesPair[1 - stableIndicesIndex];

			public ComputeBuffer LodCountStable => lodCountBufferPair[stableIndicesIndex];

			public ComputeBuffer LodCountBack => lodCountBufferPair[1 - stableIndicesIndex];

			public ComputeBuffer ShadowIndicesStable => shadowIndicesPair[stableShadowIndex];

			public ComputeBuffer ShadowIndicesBack => shadowIndicesPair[1 - stableShadowIndex];

			public ComputeBuffer ShadowLodCountBack => shadowLodCountPair[1 - stableShadowIndex];
		}

		private static readonly ComputeBufferPool FinalCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		[SerializeField]
		private List<EnvironmentMesh> meshes = new List<EnvironmentMesh>();

		[Header("Compute shaders")]
		[SerializeField]
		private ComputeShader generateComputeShader;

		[SerializeField]
		private ComputeShader compactComputeShader;

		[SerializeField]
		private ComputeShader lodPrepassComputeShader;

		[Header("Chunks")]
		[SerializeField]
		private CameraChunkChangeListener smallChunkListener;

		[SerializeField]
		private CameraChunkChangeListener largeChunkListener;

		[Header("Shadows")]
		[SerializeField]
		private Transform mainLight;

		[SerializeField]
		private float maxShadowCasterDistance = 200f;

		[SerializeField]
		private float shadowOBBDilate = 10f;

		private float viewDistanceMultiplier = 1f;

		private int kReset = -1;

		private int kGenerate = -1;

		private int kWriteInfo = -1;

		private int kMarkDead = -1;

		private int kCompact = -1;

		private int kAppendLOD = -1;

		private int kAppendShadowLOD = -1;

		private Matrix4x4 shadowOBBWorldToLocal;

		private Vector3 shadowOBBHalfExtents;

		private bool shadowOBBValid;

		private const int MAX_BATCH = 500;

		private readonly List<MeshInstance> instances = new List<MeshInstance>();

		private readonly HashSet<Vector2Int> queuedAdd = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> queuedRemove = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> queuedEffectsRefresh = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> queuedLargeAdd = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> queuedLargeRemove = new HashSet<Vector2Int>();

		private readonly HashSet<Vector2Int> queuedLargeEffectsRefresh = new HashSet<Vector2Int>();

		private static readonly Bounds s_shadowBounds = new Bounds(Vector3.zero, Vector3.one * 10000f);

		public bool UsesDepthOcclusion
		{
			get
			{
				for (int i = 0; i < instances.Count; i++)
				{
					MeshInstance meshInstance = instances[i];
					if (meshInstance.cachedFinalCount <= 0 || !(meshInstance.def != null) || meshInstance.def.lods == null)
					{
						continue;
					}
					InstanceLOD[] lods = meshInstance.def.lods;
					foreach (InstanceLOD instanceLOD in lods)
					{
						if (instanceLOD != null && instanceLOD.enableDepthOcclusion)
						{
							return true;
						}
					}
				}
				return false;
			}
		}

		private void Awake()
		{
			if (generateComputeShader != null)
			{
				kReset = generateComputeShader.FindKernel("ResetCounters");
				kGenerate = generateComputeShader.FindKernel("GeneratePoints");
				kWriteInfo = generateComputeShader.FindKernel("WriteChunkInfo");
				kMarkDead = generateComputeShader.FindKernel("MarkDead");
			}
			if (compactComputeShader != null)
			{
				kCompact = compactComputeShader.FindKernel("Compact");
			}
			if (lodPrepassComputeShader != null)
			{
				kAppendLOD = lodPrepassComputeShader.FindKernel("AppendLOD");
				kAppendShadowLOD = lodPrepassComputeShader.FindKernel("AppendShadowLOD");
			}
			if (smallChunkListener != null)
			{
				smallChunkListener.Subscribe(OnChunkAdd, OnChunkRemove);
			}
			if (largeChunkListener != null)
			{
				largeChunkListener.Subscribe(OnLargeChunkAdd, OnLargeChunkRemove);
			}
			if (World.heightfield != null)
			{
				World.heightfield.OnAllTilesUploaded += RegenerateAllMeshes;
				World.heightfield.OnEffectsTexturePixelChange += OnEffectsPixelChanged;
				World.heightfield.OnHeightfieldPointModified += OnHeightfieldPointModified;
			}
			foreach (EnvironmentMesh mesh in meshes)
			{
				AddHeightfieldMesh(mesh);
			}
		}

		private void OnDestroy()
		{
			if (World.heightfield != null)
			{
				World.heightfield.OnAllTilesUploaded -= RegenerateAllMeshes;
				World.heightfield.OnEffectsTexturePixelChange -= OnEffectsPixelChanged;
			}
			if (smallChunkListener != null)
			{
				smallChunkListener.Unsubscribe(OnChunkAdd, OnChunkRemove);
			}
			if (largeChunkListener != null)
			{
				largeChunkListener.Unsubscribe(OnLargeChunkAdd, OnLargeChunkRemove);
			}
			foreach (MeshInstance instance in instances)
			{
				ReleaseInstance(instance);
			}
			instances.Clear();
		}

		private void OnDrawGizmosSelected()
		{
			if (TryComputeShadowOBB(out var _, out var halfExtents, out var worldCenter))
			{
				Quaternion rotation = mainLight.rotation;
				Vector3 size = halfExtents * 2f;
				Gizmos.color = new Color(0.4f, 0.4f, 0f, 0.35f);
				Matrix4x4 matrix = Gizmos.matrix;
				Gizmos.matrix = Matrix4x4.TRS(worldCenter, rotation, Vector3.one);
				size.x = 0f - size.x;
				Gizmos.DrawWireCube(Vector3.zero, size);
				Gizmos.matrix = matrix;
			}
		}

		private bool TryComputeShadowOBB(out Matrix4x4 worldToLocal, out Vector3 halfExtents, out Vector3 worldCenter)
		{
			worldToLocal = Matrix4x4.identity;
			halfExtents = Vector3.zero;
			worldCenter = Vector3.zero;
			Camera main = Camera.main;
			if (main == null || mainLight == null)
			{
				return false;
			}
			float nearClipPlane = main.nearClipPlane;
			float z = Mathf.Min(main.farClipPlane, maxShadowCasterDistance);
			Vector3[] array = new Vector3[4];
			Vector3[] array2 = new Vector3[4];
			main.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), nearClipPlane, Camera.MonoOrStereoscopicEye.Mono, array);
			main.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), z, Camera.MonoOrStereoscopicEye.Mono, array2);
			Vector3[] array3 = new Vector3[8];
			for (int i = 0; i < 4; i++)
			{
				array3[i] = main.transform.TransformPoint(array[i]);
				array3[i + 4] = main.transform.TransformPoint(array2[i]);
			}
			Quaternion rotation = mainLight.rotation;
			Quaternion quaternion2 = Quaternion.Inverse(rotation);
			Vector3 vector = quaternion2 * array3[0];
			Vector3 vector2 = vector;
			for (int j = 1; j < 8; j++)
			{
				Vector3 rhs = quaternion2 * array3[j];
				vector = Vector3.Min(vector, rhs);
				vector2 = Vector3.Max(vector2, rhs);
			}
			Vector3 vector3 = (vector + vector2) * 0.5f;
			halfExtents = (vector2 - vector) * 0.5f;
			halfExtents.z = maxShadowCasterDistance;
			halfExtents.x += shadowOBBDilate;
			halfExtents.y += shadowOBBDilate;
			worldCenter = rotation * vector3;
			worldToLocal = Matrix4x4.Translate(-vector3) * Matrix4x4.Rotate(quaternion2);
			return true;
		}

		public void AddHeightfieldMesh(EnvironmentMesh def)
		{
			if (def == null)
			{
				return;
			}
			for (int i = 0; i < instances.Count; i++)
			{
				if (instances[i].def == def)
				{
					return;
				}
			}
			MeshInstance meshInstance = CreateInstance(def);
			instances.Add(meshInstance);
			CameraChunkChangeListener cameraChunkChangeListener = ListenerForDef(def);
			if (!(cameraChunkChangeListener != null))
			{
				return;
			}
			foreach (Vector2Int item in cameraChunkChangeListener.CurrentlyVisible)
			{
				AssignSlotForAdd(meshInstance, item);
			}
		}

		public void SetViewDistanceMultiplier(float multiplier)
		{
			viewDistanceMultiplier = Mathf.Max(0f, multiplier);
		}

		public void RemoveHeightfieldMesh(EnvironmentMesh def)
		{
			for (int i = 0; i < instances.Count; i++)
			{
				if (instances[i].def == def)
				{
					ReleaseInstance(instances[i]);
					instances.RemoveAt(i);
					break;
				}
			}
		}

		public void RegenerateAllMeshes()
		{
			for (int i = 0; i < instances.Count; i++)
			{
				RegenerateInstance(instances[i]);
			}
		}

		public void RegenerateForDef(EnvironmentMesh def)
		{
			for (int i = 0; i < instances.Count; i++)
			{
				if (instances[i].def == def)
				{
					RegenerateInstance(instances[i]);
					break;
				}
			}
		}

		private void RegenerateInstance(MeshInstance mi)
		{
			mi.compactInProgress = false;
			mi.lodPrepassInProgress = false;
			mi.shadowPrepassInProgress = false;
			mi.lodNeedsRefresh = false;
			mi.lodGeneration++;
			mi.compactGeneration++;
			mi.shadowGeneration++;
			int num = EffectiveGridSize(mi.def);
			int num2 = num * num;
			if (num2 != mi.tile)
			{
				int count = mi.maxSlots * num2;
				mi.tile = num2;
				mi.matricesTable?.Release();
				mi.matricesTable = new ComputeBuffer(count, 16);
				for (int i = 0; i < 2; i++)
				{
					mi.finalMatricesPair[i]?.Release();
					mi.finalMatricesPair[i] = new ComputeBuffer(count, 16, ComputeBufferType.Append);
				}
				mi.stableFinalIndex = 0;
				for (int j = 0; j < 2; j++)
				{
					mi.instanceIndicesPair[j]?.Release();
					mi.instanceIndicesPair[j] = new ComputeBuffer(count, 4, ComputeBufferType.Append);
				}
				mi.stableIndicesIndex = 0;
				if (mi.cachedLodCountsStable != null)
				{
					for (int k = 0; k < mi.cachedLodCountsStable.Length; k++)
					{
						mi.cachedLodCountsStable[k] = 0;
					}
				}
				for (int l = 0; l < 2; l++)
				{
					mi.shadowIndicesPair[l]?.Release();
					mi.shadowIndicesPair[l] = new ComputeBuffer(count, 4, ComputeBufferType.Append);
				}
				mi.stableShadowIndex = 0;
				mi.shadowMatricesStable = mi.FinalStable;
				if (mi.runtimeMaterials != null)
				{
					Material[] runtimeMaterials = mi.runtimeMaterials;
					foreach (Material material in runtimeMaterials)
					{
						if (material != null)
						{
							material.SetBuffer(Constants.hfmInstanceMatricesID, mi.FinalStable);
							material.SetBuffer(Constants.hfmInstanceIndicesID, mi.IndicesStable);
						}
					}
				}
			}
			InstanceLOD[] lods = mi.def.lods;
			int num3 = ((lods != null) ? lods.Length : 0);
			Material[] runtimeMaterials2 = mi.runtimeMaterials;
			if (num3 != ((runtimeMaterials2 != null) ? runtimeMaterials2.Length : 0))
			{
				if (mi.runtimeMaterials != null)
				{
					Material[] runtimeMaterials = mi.runtimeMaterials;
					foreach (Material material2 in runtimeMaterials)
					{
						if (material2 != null)
						{
							UnityEngine.Object.Destroy(material2);
						}
					}
				}
				mi.runtimeMaterials = new Material[num3];
				mi.forwardPassIndices = new int[num3];
				mi.shadowPassIndices = new int[num3];
				mi.cachedLodCountsStable = new int[num3];
				mi.cachedShadowLodCounts = new int[num3];
				for (int n = 0; n < 2; n++)
				{
					mi.shadowLodCountPair[n]?.Release();
					mi.shadowLodCountPair[n] = new ComputeBuffer(Mathf.Max(1, num3), 4, ComputeBufferType.DrawIndirect);
				}
				for (int num4 = 0; num4 < 2; num4++)
				{
					mi.lodCountBufferPair[num4]?.Release();
					mi.lodCountBufferPair[num4] = new ComputeBuffer(Mathf.Max(1, num3), 4, ComputeBufferType.DrawIndirect);
				}
				for (int num5 = 0; num5 < num3; num5++)
				{
					if (mi.def.lods[num5]?.material != null)
					{
						Material material3 = new Material(mi.def.lods[num5].material);
						material3.enableInstancing = true;
						int num6 = material3.FindPass("UniversalForward");
						if (num6 < 0)
						{
							num6 = 0;
						}
						material3.SetBuffer(Constants.hfmInstanceMatricesID, mi.FinalStable);
						material3.SetBuffer(Constants.hfmInstanceIndicesID, mi.IndicesStable);
						material3.EnableKeyword("HFM_INSTANCING_ENABLED");
						mi.runtimeMaterials[num5] = material3;
						mi.forwardPassIndices[num5] = num6;
						mi.shadowPassIndices[num5] = material3.FindPass("ShadowCaster");
					}
					else
					{
						mi.shadowPassIndices[num5] = -1;
					}
				}
			}
			mi.chunkToSlot.Clear();
			mi.freeSlots.Clear();
			for (int num7 = mi.maxSlots - 1; num7 >= 0; num7--)
			{
				mi.freeSlots.Push(num7);
			}
			ChunkInfo[] data = new ChunkInfo[mi.maxSlots];
			mi.chunkMatrixInfo.SetData(data);
			mi.cachedFinalCount = 0;
			if (mi.cachedLodCountsStable != null)
			{
				for (int num8 = 0; num8 < mi.cachedLodCountsStable.Length; num8++)
				{
					mi.cachedLodCountsStable[num8] = 0;
				}
			}
			if (mi.cachedShadowLodCounts != null)
			{
				for (int num9 = 0; num9 < mi.cachedShadowLodCounts.Length; num9++)
				{
					mi.cachedShadowLodCounts[num9] = 0;
				}
			}
			mi.pendingAdds.Clear();
			mi.pendingRemoves.Clear();
			CameraChunkChangeListener cameraChunkChangeListener = ListenerForDef(mi.def);
			if (!(cameraChunkChangeListener != null))
			{
				return;
			}
			foreach (Vector2Int item in cameraChunkChangeListener.CurrentlyVisible)
			{
				AssignSlotForAdd(mi, item);
			}
		}

		private void OnChunkAdd(Vector2Int c)
		{
			queuedRemove.Remove(c);
			queuedAdd.Add(c);
		}

		private void OnChunkRemove(Vector2Int c)
		{
			if (!queuedAdd.Remove(c))
			{
				queuedRemove.Add(c);
			}
		}

		private void OnLargeChunkAdd(Vector2Int c)
		{
			queuedLargeRemove.Remove(c);
			queuedLargeAdd.Add(c);
		}

		private void OnLargeChunkRemove(Vector2Int c)
		{
			if (!queuedLargeAdd.Remove(c))
			{
				queuedLargeRemove.Add(c);
			}
		}

		private CameraChunkChangeListener ListenerForDef(EnvironmentMesh def)
		{
			if (!(def != null) || !def.useDistantChunks)
			{
				return smallChunkListener;
			}
			return largeChunkListener;
		}

		public int GetListenerDivisor(EnvironmentMesh def)
		{
			CameraChunkChangeListener cameraChunkChangeListener = ListenerForDef(def);
			if (!(cameraChunkChangeListener != null))
			{
				return 1;
			}
			return Mathf.Max(1, cameraChunkChangeListener.threadPerformanceDivisor);
		}

		private int EffectiveGridSize(EnvironmentMesh def)
		{
			return def?.gridSize ?? 1;
		}

		private MeshInstance CreateInstance(EnvironmentMesh def)
		{
			CameraChunkChangeListener cameraChunkChangeListener = ListenerForDef(def);
			int num = ((cameraChunkChangeListener != null) ? cameraChunkChangeListener.MaxChunkCount : 49);
			int num2 = EffectiveGridSize(def);
			int num3 = num2 * num2;
			int count = num * num3;
			InstanceLOD[] lods = def.lods;
			int num4 = ((lods != null) ? lods.Length : 0);
			MeshInstance meshInstance = new MeshInstance
			{
				def = def,
				maxSlots = num,
				tile = num3,
				runtimeMaterials = new Material[num4],
				forwardPassIndices = new int[num4],
				shadowPassIndices = new int[num4],
				cachedLodCountsStable = new int[num4],
				cachedShadowLodCounts = new int[num4],
				matricesTable = new ComputeBuffer(count, 16),
				chunkMatrixInfo = new ComputeBuffer(num, 16),
				perChunkCounters = new ComputeBuffer(num, 4),
				finalCountBuffer = FinalCountPool.Rent(1)
			};
			meshInstance.finalMatricesPair[0] = new ComputeBuffer(count, 16, ComputeBufferType.Append);
			meshInstance.finalMatricesPair[1] = new ComputeBuffer(count, 16, ComputeBufferType.Append);
			meshInstance.instanceIndicesPair[0] = new ComputeBuffer(count, 4, ComputeBufferType.Append);
			meshInstance.instanceIndicesPair[1] = new ComputeBuffer(count, 4, ComputeBufferType.Append);
			meshInstance.lodCountBufferPair[0] = new ComputeBuffer(Mathf.Max(1, num4), 4, ComputeBufferType.DrawIndirect);
			meshInstance.lodCountBufferPair[1] = new ComputeBuffer(Mathf.Max(1, num4), 4, ComputeBufferType.DrawIndirect);
			meshInstance.shadowIndicesPair[0] = new ComputeBuffer(count, 4, ComputeBufferType.Append);
			meshInstance.shadowIndicesPair[1] = new ComputeBuffer(count, 4, ComputeBufferType.Append);
			meshInstance.shadowLodCountPair[0] = new ComputeBuffer(Mathf.Max(1, num4), 4, ComputeBufferType.DrawIndirect);
			meshInstance.shadowLodCountPair[1] = new ComputeBuffer(Mathf.Max(1, num4), 4, ComputeBufferType.DrawIndirect);
			meshInstance.shadowMatricesStable = meshInstance.FinalStable;
			ChunkInfo[] data = new ChunkInfo[num];
			meshInstance.chunkMatrixInfo.SetData(data);
			for (int num5 = num - 1; num5 >= 0; num5--)
			{
				meshInstance.freeSlots.Push(num5);
			}
			for (int i = 0; i < num4; i++)
			{
				if (def.lods[i]?.material != null)
				{
					Material material = new Material(def.lods[i].material);
					material.enableInstancing = true;
					int num6 = material.FindPass("UniversalForward");
					if (num6 < 0)
					{
						num6 = 0;
					}
					material.SetBuffer(Constants.hfmInstanceMatricesID, meshInstance.FinalStable);
					material.SetBuffer(Constants.hfmInstanceIndicesID, meshInstance.IndicesStable);
					material.EnableKeyword("HFM_INSTANCING_ENABLED");
					meshInstance.runtimeMaterials[i] = material;
					meshInstance.forwardPassIndices[i] = num6;
					meshInstance.shadowPassIndices[i] = material.FindPass("ShadowCaster");
				}
				else
				{
					meshInstance.shadowPassIndices[i] = -1;
				}
			}
			return meshInstance;
		}

		private void ReleaseInstance(MeshInstance mi)
		{
			mi.matricesTable?.Release();
			mi.chunkMatrixInfo?.Release();
			mi.perChunkCounters?.Release();
			for (int i = 0; i < 2; i++)
			{
				mi.finalMatricesPair[i]?.Release();
			}
			for (int j = 0; j < 2; j++)
			{
				mi.instanceIndicesPair[j]?.Release();
			}
			for (int k = 0; k < 2; k++)
			{
				mi.lodCountBufferPair[k]?.Release();
			}
			FinalCountPool.Release(mi.finalCountBuffer);
			mi.newChunksBuffer?.Release();
			mi.removedSlotsBuffer?.Release();
			for (int l = 0; l < 2; l++)
			{
				mi.shadowIndicesPair[l]?.Release();
			}
			for (int m = 0; m < 2; m++)
			{
				mi.shadowLodCountPair[m]?.Release();
			}
			if (mi.runtimeMaterials == null)
			{
				return;
			}
			Material[] runtimeMaterials = mi.runtimeMaterials;
			foreach (Material material in runtimeMaterials)
			{
				if (material != null)
				{
					UnityEngine.Object.Destroy(material);
				}
			}
		}

		private void AssignSlotForAdd(MeshInstance mi, Vector2Int chunk)
		{
			if (!mi.chunkToSlot.ContainsKey(chunk) && mi.freeSlots.Count != 0)
			{
				int num = mi.freeSlots.Pop();
				mi.chunkToSlot[chunk] = num;
				mi.pendingAdds.Add(new Vector3Int(chunk.x, chunk.y, num));
			}
		}

		private void HandleRemoveForInstance(MeshInstance mi, Vector2Int chunk)
		{
			if (mi.chunkToSlot.TryGetValue(chunk, out var value))
			{
				mi.chunkToSlot.Remove(chunk);
				mi.freeSlots.Push(value);
				mi.pendingRemoves.Add(value);
			}
		}

		private void ForceRegenerateChunkForInstance(MeshInstance mi, Vector2Int chunk)
		{
			if (mi.chunkToSlot.ContainsKey(chunk))
			{
				HandleRemoveForInstance(mi, chunk);
				AssignSlotForAdd(mi, chunk);
			}
		}

		private void OnEffectsPixelChanged(int2 worldXZ)
		{
			if (smallChunkListener != null)
			{
				int x = Mathf.FloorToInt((float)worldXZ.x / (float)smallChunkListener.chunkSize);
				int y = Mathf.FloorToInt((float)worldXZ.y / (float)smallChunkListener.chunkSize);
				queuedEffectsRefresh.Add(new Vector2Int(x, y));
			}
			if (largeChunkListener != null)
			{
				int x2 = Mathf.FloorToInt((float)worldXZ.x / (float)largeChunkListener.chunkSize);
				int y2 = Mathf.FloorToInt((float)worldXZ.y / (float)largeChunkListener.chunkSize);
				queuedLargeEffectsRefresh.Add(new Vector2Int(x2, y2));
			}
		}

		private void OnHeightfieldPointModified(int2 worldXZ, byte newHeight)
		{
			if (smallChunkListener != null)
			{
				int x = Mathf.FloorToInt((float)worldXZ.x / (float)smallChunkListener.chunkSize);
				int y = Mathf.FloorToInt((float)worldXZ.y / (float)smallChunkListener.chunkSize);
				queuedEffectsRefresh.Add(new Vector2Int(x, y));
			}
			if (largeChunkListener != null)
			{
				int x2 = Mathf.FloorToInt((float)worldXZ.x / (float)largeChunkListener.chunkSize);
				int y2 = Mathf.FloorToInt((float)worldXZ.y / (float)largeChunkListener.chunkSize);
				queuedLargeEffectsRefresh.Add(new Vector2Int(x2, y2));
			}
		}

		private void Update()
		{
			if (queuedAdd.Count > 0 || queuedRemove.Count > 0)
			{
				for (int i = 0; i < instances.Count; i++)
				{
					MeshInstance meshInstance = instances[i];
					if (meshInstance.def.useDistantChunks)
					{
						continue;
					}
					foreach (Vector2Int item in queuedRemove)
					{
						HandleRemoveForInstance(meshInstance, item);
					}
					foreach (Vector2Int item2 in queuedAdd)
					{
						AssignSlotForAdd(meshInstance, item2);
					}
				}
				queuedAdd.Clear();
				queuedRemove.Clear();
			}
			if (queuedLargeAdd.Count > 0 || queuedLargeRemove.Count > 0)
			{
				for (int j = 0; j < instances.Count; j++)
				{
					MeshInstance meshInstance2 = instances[j];
					if (!meshInstance2.def.useDistantChunks)
					{
						continue;
					}
					foreach (Vector2Int item3 in queuedLargeRemove)
					{
						HandleRemoveForInstance(meshInstance2, item3);
					}
					foreach (Vector2Int item4 in queuedLargeAdd)
					{
						AssignSlotForAdd(meshInstance2, item4);
					}
				}
				queuedLargeAdd.Clear();
				queuedLargeRemove.Clear();
			}
			if (queuedEffectsRefresh.Count > 0)
			{
				for (int k = 0; k < instances.Count; k++)
				{
					MeshInstance meshInstance3 = instances[k];
					if (meshInstance3.def.useDistantChunks)
					{
						continue;
					}
					foreach (Vector2Int item5 in queuedEffectsRefresh)
					{
						ForceRegenerateChunkForInstance(meshInstance3, item5);
					}
				}
				queuedEffectsRefresh.Clear();
			}
			if (queuedLargeEffectsRefresh.Count > 0)
			{
				for (int l = 0; l < instances.Count; l++)
				{
					MeshInstance meshInstance4 = instances[l];
					if (!meshInstance4.def.useDistantChunks)
					{
						continue;
					}
					foreach (Vector2Int item6 in queuedLargeEffectsRefresh)
					{
						ForceRegenerateChunkForInstance(meshInstance4, item6);
					}
				}
				queuedLargeEffectsRefresh.Clear();
			}
			for (int m = 0; m < instances.Count; m++)
			{
				MeshInstance meshInstance5 = instances[m];
				bool num = meshInstance5.pendingAdds.Count > 0 || meshInstance5.pendingRemoves.Count > 0;
				bool flag = meshInstance5.shadowMatricesStable == meshInstance5.FinalStable;
				if ((num & flag) && meshInstance5.shadowPrepassInProgress != true && !meshInstance5.compactInProgress && !meshInstance5.lodNeedsRefresh)
				{
					ProcessChunkChanges(meshInstance5);
				}
			}
			UpdateShadowOBB();
			if (shadowOBBValid && lodPrepassComputeShader != null && kAppendShadowLOD >= 0)
			{
				for (int n = 0; n < instances.Count; n++)
				{
					MeshInstance meshInstance6 = instances[n];
					bool flag2 = meshInstance6.compactInProgress || meshInstance6.lodNeedsRefresh;
					if (meshInstance6.cachedFinalCount > 0 && !meshInstance6.shadowPrepassInProgress.HasValue && !flag2 && !meshInstance6.lodPrepassInProgress)
					{
						DispatchShadowPrepassAsync(meshInstance6);
					}
					if (meshInstance6.shadowPrepassInProgress == false)
					{
						meshInstance6.shadowPrepassInProgress = null;
					}
				}
			}
			SubmitShadowCasters();
		}

		private void SubmitShadowCasters()
		{
			for (int i = 0; i < instances.Count; i++)
			{
				MeshInstance meshInstance = instances[i];
				if (meshInstance.cachedFinalCount > 0 && meshInstance.cachedShadowLodCounts != null && meshInstance.ShadowIndicesStable != null && meshInstance.shadowMatricesStable != null)
				{
					SubmitInstanceShadows(meshInstance);
				}
			}
		}

		private void SubmitInstanceShadows(MeshInstance mi)
		{
			if (mi.def.lods == null || mi.cachedShadowLodCounts == null || mi.ShadowIndicesStable == null || mi.shadowMatricesStable == null || mi.runtimeMaterials == null)
			{
				return;
			}
			int num = 0;
			for (int i = 0; i < mi.def.lods.Length && i < mi.cachedShadowLodCounts.Length; i++)
			{
				int num2 = mi.cachedShadowLodCounts[i];
				InstanceLOD instanceLOD = mi.def.lods[i];
				if (instanceLOD != null && instanceLOD.renderShadows && instanceLOD.mesh != null && num2 > 0 && mi.runtimeMaterials[i] != null && mi.shadowPassIndices != null && mi.shadowPassIndices[i] >= 0)
				{
					Material material = mi.runtimeMaterials[i];
					for (int j = 0; j < num2; j += 500)
					{
						int count = Mathf.Min(500, num2 - j);
						mi.renderProperties.Clear();
						mi.renderProperties.SetBuffer(Constants.hfmInstanceMatricesID, mi.shadowMatricesStable);
						mi.renderProperties.SetBuffer(Constants.hfmInstanceIndicesID, mi.ShadowIndicesStable);
						mi.renderProperties.SetInt(Constants.instanceOffsetID, num + j);
						Graphics.DrawMeshInstancedProcedural(instanceLOD.mesh, 0, material, s_shadowBounds, count, mi.renderProperties, ShadowCastingMode.ShadowsOnly);
					}
				}
				num += num2;
			}
		}

		private void UpdateShadowOBB()
		{
			shadowOBBValid = TryComputeShadowOBB(out shadowOBBWorldToLocal, out shadowOBBHalfExtents, out var _);
		}

		private void DispatchShadowPrepassAsync(MeshInstance mi)
		{
			if (mi.def.lods == null || mi.def.lods.Length == 0)
			{
				return;
			}
			Camera main = Camera.main;
			if (main == null)
			{
				return;
			}
			int cachedFinalCount = mi.cachedFinalCount;
			ComputeBuffer sourceMatrices = mi.FinalStable;
			ComputeBuffer shadowIndicesBack = mi.ShadowIndicesBack;
			ComputeBuffer countBack = mi.ShadowLodCountBack;
			shadowIndicesBack.SetCounterValue(0u);
			lodPrepassComputeShader.SetBuffer(kAppendShadowLOD, Constants.matricesID, sourceMatrices);
			lodPrepassComputeShader.SetBuffer(kAppendShadowLOD, Constants.shadowInstanceIndicesID, shadowIndicesBack);
			lodPrepassComputeShader.SetInt(Constants.instanceCountID, cachedFinalCount);
			lodPrepassComputeShader.SetMatrix(Constants.shadowOBBWorldToLocalID, shadowOBBWorldToLocal);
			lodPrepassComputeShader.SetVector(Constants.shadowOBBHalfExtentsID, new Vector4(shadowOBBHalfExtents.x, shadowOBBHalfExtents.y, shadowOBBHalfExtents.z, 0f));
			lodPrepassComputeShader.SetVector(Constants.cameraPositionID, main.transform.position);
			int threadGroupsX = (cachedFinalCount + 127) / 128;
			float num = 0f;
			for (int i = 0; i < mi.def.lods.Length; i++)
			{
				float scaledLodMaxDistance = GetScaledLodMaxDistance(num, mi.def.lods[i]);
				float val = scaledLodMaxDistance * scaledLodMaxDistance;
				lodPrepassComputeShader.SetFloat(Constants.lodMinID, num * num);
				lodPrepassComputeShader.SetFloat(Constants.lodMaxID, val);
				lodPrepassComputeShader.Dispatch(kAppendShadowLOD, threadGroupsX, 1, 1);
				ComputeBuffer.CopyCount(shadowIndicesBack, countBack, i * 4);
				num = scaledLodMaxDistance;
			}
			int shadowGen = ++mi.shadowGeneration;
			mi.shadowPrepassInProgress = true;
			AsyncGPUReadback.Request(countBack, (AsyncGPUReadbackRequest req) =>
			{
				if (shadowGen == mi.shadowGeneration)
				{
					if (World.isShuttingDown || req.hasError || countBack == null || !countBack.IsValid())
					{
						mi.shadowPrepassInProgress = false;
					}
					else
					{
						NativeArray<uint> data = req.GetData<uint>();
						int num2 = 0;
						for (int j = 0; j < mi.cachedShadowLodCounts.Length && j < data.Length; j++)
						{
							int num3 = (int)data[j];
							mi.cachedShadowLodCounts[j] = num3 - num2;
							num2 = num3;
						}
						mi.stableShadowIndex = 1 - mi.stableShadowIndex;
						mi.shadowMatricesStable = sourceMatrices;
						mi.shadowPrepassInProgress = false;
					}
				}
			});
		}

		public void RenderForCamera(UnsafeCommandBuffer cmd, Camera camera, TextureHandle depthTarget, int pixelWidth, int pixelHeight, bool renderTargetProjectionFlipped = false)
		{
			if (cmd == null || camera == null || lodPrepassComputeShader == null)
			{
				return;
			}
			for (int i = 0; i < instances.Count; i++)
			{
				MeshInstance meshInstance = instances[i];
				if (meshInstance.cachedFinalCount > 0)
				{
					RunLODAndRender(meshInstance, cmd, camera, depthTarget, pixelWidth, pixelHeight, renderTargetProjectionFlipped);
				}
			}
		}

		private void EnsureNewChunkBuffer(MeshInstance mi, int needed)
		{
			if (mi.newChunksCapacity < needed)
			{
				mi.newChunksBuffer?.Release();
				int num = Mathf.NextPowerOfTwo(Mathf.Max(8, needed));
				mi.newChunksBuffer = new ComputeBuffer(num, 12);
				mi.newChunksCapacity = num;
			}
		}

		private void EnsureRemoveBuffer(MeshInstance mi, int needed)
		{
			if (mi.removedSlotsCapacity < needed)
			{
				mi.removedSlotsBuffer?.Release();
				int num = Mathf.NextPowerOfTwo(Mathf.Max(8, needed));
				mi.removedSlotsBuffer = new ComputeBuffer(num, 4);
				mi.removedSlotsCapacity = num;
			}
		}

		private void ProcessChunkChanges(MeshInstance mi)
		{
			if (mi.pendingRemoves.Count > 0 && generateComputeShader != null)
			{
				int count = mi.pendingRemoves.Count;
				EnsureRemoveBuffer(mi, count);
				mi.removedSlotsBuffer.SetData(mi.pendingRemoves);
				generateComputeShader.SetBuffer(kMarkDead, Constants.chunkMatrixInfoID, mi.chunkMatrixInfo);
				generateComputeShader.SetBuffer(kMarkDead, Constants.removedSlotsID, mi.removedSlotsBuffer);
				generateComputeShader.SetInt(Constants.removedChunkCountID, count);
				int threadGroupsX = (count + 63) / 64;
				generateComputeShader.Dispatch(kMarkDead, threadGroupsX, 1, 1);
			}
			if (mi.pendingAdds.Count > 0 && generateComputeShader != null)
			{
				int count2 = mi.pendingAdds.Count;
				EnsureNewChunkBuffer(mi, count2);
				mi.newChunksBuffer.SetData(mi.pendingAdds);
				SetupGenerateUniforms(mi, count2);
				int threadGroupsX2 = (count2 + 63) / 64;
				generateComputeShader.Dispatch(kReset, threadGroupsX2, 1, 1);
				int listenerDivisor = GetListenerDivisor(mi.def);
				int num = Mathf.Max(1, Mathf.CeilToInt((float)EffectiveGridSize(mi.def) / 16f / (float)listenerDivisor));
				generateComputeShader.Dispatch(kGenerate, num, num, count2);
				generateComputeShader.Dispatch(kWriteInfo, threadGroupsX2, 1, 1);
			}
			mi.pendingAdds.Clear();
			mi.pendingRemoves.Clear();
			if (compactComputeShader != null)
			{
				CompactInstance(mi);
			}
		}

		private void SetupGenerateUniforms(MeshInstance mi, int newChunkCount)
		{
			EnvironmentMesh def = mi.def;
			int[] array = new int[3] { kReset, kGenerate, kWriteInfo };
			foreach (int kernelIndex in array)
			{
				generateComputeShader.SetBuffer(kernelIndex, Constants.newChunksID, mi.newChunksBuffer);
				generateComputeShader.SetBuffer(kernelIndex, Constants.perChunkCountersID, mi.perChunkCounters);
				generateComputeShader.SetBuffer(kernelIndex, Constants.chunkMatrixInfoID, mi.chunkMatrixInfo);
				generateComputeShader.SetBuffer(kernelIndex, Constants.matricesTableID, mi.matricesTable);
			}
			RenderTexture texture = World.heightfield?.EffectsTexture ?? null;
			generateComputeShader.SetTexture(kGenerate, Constants.meshVisibilityTexID, texture);
			generateComputeShader.SetInt(Constants.newChunkCountID, newChunkCount);
			generateComputeShader.SetInt(Constants.gridSizeID, EffectiveGridSize(def) / GetListenerDivisor(def));
			generateComputeShader.SetInt(Constants.tileID, mi.tile);
			generateComputeShader.SetFloat(Constants.chunkSizeID, ListenerForDef(def)?.chunkSize ?? 1);
			generateComputeShader.SetVector(Constants.scaleMinID, def.scaleMin);
			generateComputeShader.SetVector(Constants.scaleMaxID, def.scaleMax);
			generateComputeShader.SetFloat(Constants.densityID, def.density);
			generateComputeShader.SetFloat(Constants.randomnessID, def.randomness);
			generateComputeShader.SetFloat(Constants.orientToGroundID, def.orientToGround);
		}

		private void CompactInstance(MeshInstance mi)
		{
			ComputeBuffer finalBack = mi.FinalBack;
			finalBack.SetCounterValue(0u);
			compactComputeShader.SetBuffer(kCompact, Constants.matricesTableID, mi.matricesTable);
			compactComputeShader.SetBuffer(kCompact, Constants.chunkMatrixInfoID, mi.chunkMatrixInfo);
			compactComputeShader.SetBuffer(kCompact, Constants.finalMatricesOutputID, finalBack);
			compactComputeShader.SetInt(Constants.maxSlotsID, mi.maxSlots);
			compactComputeShader.SetInt(Constants.tileID, mi.tile);
			int threadGroupsX = (mi.maxSlots * mi.tile + 63) / 64;
			compactComputeShader.Dispatch(kCompact, threadGroupsX, 1, 1);
			ComputeBuffer.CopyCount(finalBack, mi.finalCountBuffer, 0);
			int compactGen = mi.compactGeneration;
			mi.compactInProgress = true;
			AsyncGPUReadback.Request(mi.finalCountBuffer, (AsyncGPUReadbackRequest req) =>
			{
				if (World.isShuttingDown)
				{
					mi.compactInProgress = false;
				}
				else if (req.hasError || mi.finalCountBuffer == null || !mi.finalCountBuffer.IsValid())
				{
					mi.compactInProgress = false;
				}
				else if (compactGen != mi.compactGeneration)
				{
					mi.compactInProgress = false;
				}
				else
				{
					mi.cachedFinalCount = (int)req.GetData<uint>()[0];
					mi.lodNeedsRefresh = true;
					mi.lodGeneration++;
					mi.compactInProgress = false;
				}
			});
		}

		private void RunLODAndRender(MeshInstance mi, UnsafeCommandBuffer cmd, Camera camera, TextureHandle depthTarget, int pixelWidth, int pixelHeight, bool renderTargetProjectionFlipped)
		{
			if (mi.def.lods == null || mi.def.lods.Length == 0 || mi.def.lods[0]?.mesh == null || mi.runtimeMaterials == null || mi.runtimeMaterials.Length == 0)
			{
				return;
			}
			int cachedFinalCount = mi.cachedFinalCount;
			if (cachedFinalCount <= 0)
			{
				return;
			}
			if (lodPrepassComputeShader != null)
			{
				if (mi.lodNeedsRefresh)
				{
					if (!mi.lodPrepassInProgress)
					{
						PerformLODPrepassAsync(mi, cachedFinalCount, cmd, camera, depthTarget, pixelWidth, pixelHeight, renderTargetProjectionFlipped, refreshCompactedMatrices: true);
					}
				}
				else if (!mi.lodPrepassInProgress)
				{
					PerformLODPrepassAsync(mi, cachedFinalCount, cmd, camera, depthTarget, pixelWidth, pixelHeight, renderTargetProjectionFlipped, refreshCompactedMatrices: false);
				}
			}
			RenderLODs(mi, cmd);
		}

		private bool BeginLODPrepass(MeshInstance mi, ComputeBuffer sourceMatrices, int count, UnsafeCommandBuffer cmd, Camera camera, TextureHandle depthTarget, int pixelWidth, int pixelHeight, bool renderTargetProjectionFlipped, out int tg)
		{
			tg = 0;
			if (camera == null)
			{
				return false;
			}
			EnvironmentMesh def = mi.def;
			bool num = depthTarget.IsValid() && def.lods != null && Array.Exists(def.lods, (InstanceLOD l) => l?.enableDepthOcclusion ?? false);
			cmd.SetBufferCounterValue(mi.IndicesBack, 0u);
			cmd.SetComputeBufferParam(lodPrepassComputeShader, kAppendLOD, Constants.matricesID, sourceMatrices);
			cmd.SetComputeBufferParam(lodPrepassComputeShader, kAppendLOD, Constants.instanceIndicesID, mi.IndicesBack);
			cmd.SetComputeMatrixParam(lodPrepassComputeShader, Constants.viewProjectionMatrixID, ToolUtil.GetGPUViewProjection(camera, renderTargetProjectionFlipped, def.frustumCullOffset));
			cmd.SetComputeMatrixParam(lodPrepassComputeShader, Constants.cameraViewMatrixID, camera.worldToCameraMatrix);
			cmd.SetComputeMatrixParam(lodPrepassComputeShader, Constants.depthViewProjectionMatrixID, ToolUtil.GetGPUViewProjection(camera, renderTargetProjectionFlipped));
			cmd.SetComputeVectorParam(lodPrepassComputeShader, Constants.cameraPositionID, camera.transform.position);
			cmd.SetComputeVectorParam(lodPrepassComputeShader, Constants.depthTextureSizeID, new Vector4(pixelWidth, pixelHeight, (pixelWidth > 0) ? (1f / (float)pixelWidth) : 0f, (pixelHeight > 0) ? (1f / (float)pixelHeight) : 0f));
			cmd.SetComputeIntParam(lodPrepassComputeShader, Constants.instanceCountID, count);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.minDistanceToOccludeSqID, def.minOcclusionDistance * def.minOcclusionDistance);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.minFrustumCullDistSqID, def.minFrustumCullDistance * def.minFrustumCullDistance);
			if (num)
			{
				cmd.SetComputeTextureParam(lodPrepassComputeShader, kAppendLOD, Constants.hfmOcclusionDepthTextureID, depthTarget);
			}
			tg = (count + 127) / 128;
			return true;
		}

		private void DispatchLODBand(MeshInstance mi, UnsafeCommandBuffer cmd, float lodMin, float lodMax, int tg, int countOffsetUints, bool enableDepthOcclusion, float occlusionHeightOffset)
		{
			cmd.SetComputeIntParam(lodPrepassComputeShader, Constants.enableDepthOcclusionID, enableDepthOcclusion ? 1 : 0);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.occlusionHeightOffsetID, occlusionHeightOffset);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.lodMinID, lodMin);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.lodMaxID, lodMax);
			cmd.DispatchCompute(lodPrepassComputeShader, kAppendLOD, tg, 1, 1);
			cmd.CopyCounterValue(mi.IndicesBack, mi.LodCountBack, (uint)(countOffsetUints * 4));
		}

		private void DispatchAllLODBands(MeshInstance mi, UnsafeCommandBuffer cmd, int tg)
		{
			InstanceLOD[] lods = mi.def.lods;
			if (lods != null && lods.Length != 0)
			{
				float num = 0f;
				for (int i = 0; i < lods.Length; i++)
				{
					float scaledLodMaxDistance = GetScaledLodMaxDistance(num, lods[i]);
					float lodMax = scaledLodMaxDistance * scaledLodMaxDistance;
					bool enableDepthOcclusion = lods[i] != null && lods[i].enableDepthOcclusion;
					DispatchLODBand(mi, cmd, num * num, lodMax, tg, i, enableDepthOcclusion, mi.def.occlusionHeightOffset);
					num = scaledLodMaxDistance;
				}
			}
		}

		private float GetScaledLodMaxDistance(float previousMaxDistance, InstanceLOD lod)
		{
			if (lod == null)
			{
				return previousMaxDistance;
			}
			return Mathf.Max(previousMaxDistance, lod.maxDistance * viewDistanceMultiplier);
		}

		private void PromoteBackToStable(MeshInstance mi, NativeArray<uint> countData)
		{
			mi.stableIndicesIndex = 1 - mi.stableIndicesIndex;
			int num = 0;
			for (int i = 0; i < mi.cachedLodCountsStable.Length && i < countData.Length; i++)
			{
				int num2 = (int)countData[i];
				mi.cachedLodCountsStable[i] = num2 - num;
				num = num2;
			}
			if (mi.runtimeMaterials == null)
			{
				return;
			}
			Material[] runtimeMaterials = mi.runtimeMaterials;
			foreach (Material material in runtimeMaterials)
			{
				if (material != null)
				{
					material.SetBuffer(Constants.hfmInstanceMatricesID, mi.FinalStable);
					material.SetBuffer(Constants.hfmInstanceIndicesID, mi.IndicesStable);
				}
			}
		}

		private void PerformLODPrepassAsync(MeshInstance mi, int count, UnsafeCommandBuffer cmd, Camera camera, TextureHandle depthTarget, int pixelWidth, int pixelHeight, bool renderTargetProjectionFlipped, bool refreshCompactedMatrices)
		{
			ComputeBuffer sourceMatrices = (refreshCompactedMatrices ? mi.FinalBack : mi.FinalStable);
			if (!BeginLODPrepass(mi, sourceMatrices, count, cmd, camera, depthTarget, pixelWidth, pixelHeight, renderTargetProjectionFlipped, out var tg))
			{
				return;
			}
			int gen = mi.lodGeneration;
			DispatchAllLODBands(mi, cmd, tg);
			ComputeBuffer countBuf = mi.LodCountBack;
			InstanceLOD[] lods = mi.def.lods;
			int b = ((lods != null) ? lods.Length : 0);
			NativeArray<uint> countData = new NativeArray<uint>(Mathf.Max(1, b), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			mi.lodPrepassInProgress = true;
			cmd.RequestAsyncReadbackIntoNativeArray(ref countData, countBuf, (AsyncGPUReadbackRequest r) =>
			{
				try
				{
					if (!World.isShuttingDown && !r.hasError && countBuf != null && countBuf.IsValid() && gen == mi.lodGeneration)
					{
						if (refreshCompactedMatrices)
						{
							mi.stableFinalIndex = 1 - mi.stableFinalIndex;
							mi.lodNeedsRefresh = false;
						}
						PromoteBackToStable(mi, countData);
					}
				}
				finally
				{
					if (countData.IsCreated)
					{
						countData.Dispose();
					}
					mi.lodPrepassInProgress = false;
				}
			});
		}

		private void RenderLODs(MeshInstance mi, UnsafeCommandBuffer cmd)
		{
			if (mi.def.lods == null || mi.cachedLodCountsStable == null)
			{
				return;
			}
			int num = 0;
			for (int i = 0; i < mi.def.lods.Length && i < mi.cachedLodCountsStable.Length; i++)
			{
				int num2 = mi.cachedLodCountsStable[i];
				Mesh mesh = mi.def.lods[i]?.mesh;
				for (int j = 0; j < num2; j += 500)
				{
					int batch = Mathf.Min(500, num2 - j);
					DrawLOD(cmd, mi, mesh, num + j, batch, i);
				}
				num += num2;
			}
		}

		private void DrawLOD(UnsafeCommandBuffer cmd, MeshInstance mi, Mesh mesh, int instanceOffset, int batch, int lodIndex)
		{
			if (!(mesh == null) && batch > 0)
			{
				Material material = ((mi.runtimeMaterials != null && lodIndex < mi.runtimeMaterials.Length) ? mi.runtimeMaterials[lodIndex] : null);
				if (!(material == null))
				{
					mi.renderProperties.Clear();
					mi.renderProperties.SetInt(Constants.instanceOffsetID, instanceOffset);
					cmd.DrawMeshInstancedProcedural(mesh, 0, material, mi.forwardPassIndices[lodIndex], batch, mi.renderProperties);
				}
			}
		}
	}
}
