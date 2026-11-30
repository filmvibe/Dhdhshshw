using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	[DisallowMultipleComponent]
	public sealed class AnimalHusbandry : MonoBehaviour, IRunOvernight
	{
		private readonly struct AnimalInstance
		{
			public readonly Vector3 position;

			public readonly Vector3 babySpawnPosition;

			public readonly Handle handle;

			public bool HasHandle => !handle.isNull;

			public AnimalInstance(Vector3 position, Vector3 babySpawnPosition, Handle handle)
			{
				this.position = position;
				this.babySpawnPosition = babySpawnPosition;
				this.handle = handle;
			}
		}

		[SerializeField]
		private Template femaleTemplate;

		[SerializeField]
		private Template maleTemplate;

		[SerializeField]
		private Template babyTemplate;

		[SerializeField]
		private bool preferMud;

		[SerializeField]
		private bool moveMaleToFemale;

		[SerializeField]
		private RigidTransform intermediaryPrefab;

		[SerializeField]
		private AudioClip breedingAudio;

		[SerializeField]
		[Min(0f)]
		private float raycastStartHeight = 2f;

		[SerializeField]
		[Min(0f)]
		private float raycastDistance = 4f;

		private const int maxMaleSearchDistance = 8;

		private static readonly Side[] maleSearchSides = new Side[5]
		{
			Side.FRONT,
			Side.RIGHT,
			Side.BACK,
			Side.LEFT,
			Side.DOWN
		};

		private readonly List<AnimalInstance> females = new List<AnimalInstance>();

		private readonly List<AnimalInstance> males = new List<AnimalInstance>();

		private readonly List<Matrix4x4> maturedAnimalMatrices = new List<Matrix4x4>();

		private readonly List<int> maturedAnimalTemplateIndices = new List<int>();

		private readonly List<Vector3> cachedBabyPositions = new List<Vector3>();

		private readonly List<int> cachedBabyTemplateIndices = new List<int>();

		private readonly List<Vector3> replacedCachedBabyPositions = new List<Vector3>();

		private readonly List<Matrix4x4> intermediaryMatrices = new List<Matrix4x4>();

		private readonly List<Matrix4x4> offspringMatrices = new List<Matrix4x4>();

		private readonly List<Vector3> cachedAnimalPositions = new List<Vector3>();

		private readonly Dictionary<uint, int> animalCountsByCell = new Dictionary<uint, int>();

		private readonly Dictionary<uint, int> maleDistancesByCell = new Dictionary<uint, int>();

		private readonly Dictionary<uint, int> maleSourcesByCell = new Dictionary<uint, int>();

		private readonly Queue<uint> maleSearchQueue = new Queue<uint>();

		private Vector2[] effectsSnapshot;

		private int effectsSnapshotWidth;

		private int effectsSnapshotHeight;

		public void RunOvernight()
		{
			if (!base.isActiveAndEnabled || femaleTemplate == null || maleTemplate == null || babyTemplate == null || World.gat == null || World.navManager == null || World.box3DManager == null || (intermediaryPrefab != null && World.rigidTransformManager == null))
			{
				return;
			}
			int templateIndex = World.gat.GetTemplateIndex(femaleTemplate);
			int templateIndex2 = World.gat.GetTemplateIndex(maleTemplate);
			int templateIndex3 = World.gat.GetTemplateIndex(babyTemplate);
			if (templateIndex < 0 || templateIndex2 < 0 || templateIndex3 < 0 || (preferMud && !TryReadEffectsSnapshot()))
			{
				return;
			}
			females.Clear();
			males.Clear();
			animalCountsByCell.Clear();
			GATChunkManager gatChunkManager = World.gatChunkManager;
			CollectActiveAnimalInstances(templateIndex, females);
			CollectActiveAnimalInstances(templateIndex2, males);
			CollectCachedAnimalInstances(gatChunkManager, templateIndex, females);
			CollectCachedAnimalInstances(gatChunkManager, templateIndex2, males);
			MatureBabies(templateIndex3, templateIndex, templateIndex2, gatChunkManager);
			ProcessIntermediaries(templateIndex3);
			if (females.Count != 0 && males.Count != 0)
			{
				BuildMaleReachability();
				if (SpawnOffspringForFemales(gatChunkManager, templateIndex2, templateIndex3) && breedingAudio != null)
				{
					World.soundManager?.PlayOneShot(breedingAudio);
				}
			}
		}

		private void MatureBabies(int babyTemplateIndex, int femaleTemplateIndex, int maleTemplateIndex, GATChunkManager chunkManager)
		{
			maturedAnimalMatrices.Clear();
			maturedAnimalTemplateIndices.Clear();
			CollectActiveBabies(babyTemplateIndex, femaleTemplateIndex, maleTemplateIndex);
			if (maturedAnimalMatrices.Count > 0)
			{
				Handle[] array = new Handle[maturedAnimalMatrices.Count];
				for (int i = 0; i < maturedAnimalMatrices.Count; i++)
				{
					Matrix4x4 value = maturedAnimalMatrices[i];
					array[i] = new Handle
					{
						stableIndex = (ushort)Mathf.RoundToInt(value.m33)
					};
					value.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
					maturedAnimalMatrices[i] = value;
				}
				World.gat.DeleteInstances(array);
				World.gat.CreateInstances(maturedAnimalMatrices.ToArray(), maturedAnimalTemplateIndices.ToArray(), null);
				for (int j = 0; j < maturedAnimalMatrices.Count; j++)
				{
					CountAnimalPosition(maturedAnimalMatrices[j].GetPosition());
				}
			}
			if (chunkManager == null)
			{
				return;
			}
			cachedBabyPositions.Clear();
			chunkManager.GetCachedInstancePositions(babyTemplateIndex, cachedBabyPositions);
			if (cachedBabyPositions.Count == 0)
			{
				return;
			}
			cachedBabyTemplateIndices.Clear();
			for (int k = 0; k < cachedBabyPositions.Count; k++)
			{
				cachedBabyTemplateIndices.Add(ChooseAdultTemplate(femaleTemplateIndex, maleTemplateIndex));
			}
			if (chunkManager.TryReplaceCachedInstances(babyTemplateIndex, cachedBabyTemplateIndices, replacedCachedBabyPositions))
			{
				for (int l = 0; l < replacedCachedBabyPositions.Count; l++)
				{
					CountAnimalPosition(replacedCachedBabyPositions[l]);
				}
			}
		}

		private void CollectActiveBabies(int templateIndex, int femaleTemplateIndex, int maleTemplateIndex)
		{
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null || templateIndex < 0 || templateIndex >= templateEntries.Count)
			{
				return;
			}
			GATTemplateEntry gATTemplateEntry = templateEntries[templateIndex];
			if (gATTemplateEntry != null && gATTemplateEntry.count > 0)
			{
				int num = Mathf.Max(0, gATTemplateEntry.startIndex);
				int num2 = Mathf.Min(World.gat.instanceCount, gATTemplateEntry.startIndex + gATTemplateEntry.count);
				Matrix4x4[] instanceMatricesImmediate = World.gat.GetInstanceMatricesImmediate(num, num2 - num, clearBottomRow: false);
				for (int i = 0; i < instanceMatricesImmediate.Length; i++)
				{
					maturedAnimalMatrices.Add(instanceMatricesImmediate[i]);
					maturedAnimalTemplateIndices.Add(ChooseAdultTemplate(femaleTemplateIndex, maleTemplateIndex));
				}
			}
		}

		private static int ChooseAdultTemplate(int femaleTemplateIndex, int maleTemplateIndex)
		{
			if (Random.Range(0, 4) != 0)
			{
				return femaleTemplateIndex;
			}
			return maleTemplateIndex;
		}

		private void ProcessIntermediaries(int babyTemplateIndex)
		{
			if (intermediaryPrefab == null || World.rigidTransformManager == null || !World.rigidTransformManager.TryGetPrefabIndex(intermediaryPrefab.gameObject, out var index))
			{
				return;
			}
			intermediaryMatrices.Clear();
			for (int num = World.rigidTransformManager.Count - 1; num >= 0; num--)
			{
				if (World.rigidTransformManager.TryGetManagedRigid(num, out var rigid, out var prefabIndex) && prefabIndex == index)
				{
					intermediaryMatrices.Add(Matrix4x4.TRS(rigid.position, rigid.rotation, Vector3.one));
					World.rigidTransformManager.Delete(rigid);
				}
			}
			if (intermediaryMatrices.Count > 0)
			{
				World.gat.CreateInstances(intermediaryMatrices.ToArray(), babyTemplateIndex);
			}
		}

		private void CollectActiveAnimalInstances(int templateIndex, List<AnimalInstance> animals)
		{
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null || templateIndex >= templateEntries.Count)
			{
				return;
			}
			GATTemplateEntry gATTemplateEntry = templateEntries[templateIndex];
			if (gATTemplateEntry == null || gATTemplateEntry.count <= 0)
			{
				return;
			}
			int num = Mathf.Max(0, gATTemplateEntry.startIndex);
			int num2 = Mathf.Min(World.gat.instanceCount, gATTemplateEntry.startIndex + gATTemplateEntry.count);
			Matrix4x4[] instanceMatricesImmediate = World.gat.GetInstanceMatricesImmediate(num, num2 - num);
			Handle[] allHandlesByTemplate = World.gat.GetAllHandlesByTemplate(templateIndex);
			int num3 = Mathf.Min(instanceMatricesImmediate.Length, allHandlesByTemplate.Length);
			for (int i = 0; i < num3; i++)
			{
				Vector3 position = instanceMatricesImmediate[i].GetPosition();
				CountAnimalPosition(position);
				if (TryGetBabySpawnPosition(position, out var floorPosition))
				{
					animals.Add(new AnimalInstance(position, floorPosition, allHandlesByTemplate[i]));
				}
			}
		}

		private void CollectCachedAnimalInstances(GATChunkManager chunkManager, int templateIndex, List<AnimalInstance> animals)
		{
			if (chunkManager == null)
			{
				return;
			}
			chunkManager.GetCachedInstancePositions(templateIndex, cachedAnimalPositions);
			for (int i = 0; i < cachedAnimalPositions.Count; i++)
			{
				Vector3 vector = cachedAnimalPositions[i];
				CountAnimalPosition(vector);
				if (TryGetBabySpawnPosition(vector, out var floorPosition))
				{
					animals.Add(new AnimalInstance(vector, floorPosition, Handle.Null));
				}
			}
		}

		private void CountAnimalPosition(Vector3 position)
		{
			uint key = Cell.Pack(Vector3Int.FloorToInt(position));
			animalCountsByCell.TryGetValue(key, out var value);
			animalCountsByCell[key] = value + 1;
		}

		private void BuildMaleReachability()
		{
			maleDistancesByCell.Clear();
			maleSourcesByCell.Clear();
			maleSearchQueue.Clear();
			for (int i = 0; i < males.Count; i++)
			{
				Vector3Int vector3Int = Vector3Int.FloorToInt(males[i].position);
				if (Cell.IsCellCoordInBounds(vector3Int) && World.navManager.IsWalkableSurface(vector3Int))
				{
					uint num = Cell.Pack(vector3Int);
					if (!maleDistancesByCell.ContainsKey(num))
					{
						maleDistancesByCell.Add(num, 0);
						maleSourcesByCell.Add(num, i);
						maleSearchQueue.Enqueue(num);
					}
				}
			}
			while (maleSearchQueue.Count > 0)
			{
				uint num2 = maleSearchQueue.Dequeue();
				int num3 = maleDistancesByCell[num2];
				if (num3 >= 8)
				{
					continue;
				}
				Vector3Int vector3Int2 = Cell.Unpack(num2);
				for (int j = 0; j < maleSearchSides.Length; j++)
				{
					Side side = maleSearchSides[j];
					if (!World.navManager.IsTransitionAllowedAndBothWalkable(vector3Int2, side))
					{
						continue;
					}
					Vector3Int vector3Int3 = vector3Int2 + Cell.allSides[(int)side];
					if (Cell.IsCellCoordInBounds(vector3Int3))
					{
						uint num4 = Cell.Pack(vector3Int3);
						if (!maleDistancesByCell.ContainsKey(num4))
						{
							maleDistancesByCell.Add(num4, num3 + 1);
							maleSourcesByCell.Add(num4, maleSourcesByCell[num2]);
							maleSearchQueue.Enqueue(num4);
						}
					}
				}
			}
		}

		private bool SpawnOffspringForFemales(GATChunkManager chunkManager, int maleTemplateIndex, int babyTemplateIndex)
		{
			bool result = false;
			int num = -1;
			Vector3 femalePosition = default;
			offspringMatrices.Clear();
			for (int i = 0; i < females.Count; i++)
			{
				AnimalInstance animalInstance = females[i];
				uint key = Cell.Pack(Vector3Int.FloorToInt(animalInstance.position));
				if (!maleSourcesByCell.TryGetValue(key, out var value) || !animalCountsByCell.TryGetValue(key, out var value2) || value2 > 2)
				{
					continue;
				}
				int num2 = Random.Range(1, 4);
				for (int j = 0; j < num2; j++)
				{
					if (!TryGetUnoccupiedSpawnPosition(value, out var spawnPosition))
					{
						break;
					}
					if (intermediaryPrefab != null)
					{
						if (World.rigidTransformManager.Spawn(intermediaryPrefab.gameObject, spawnPosition + Vector3.up * 0.05f, Quaternion.Euler(Random.Range(0f, 360f), Random.Range(0f, 360f), 0f)) != null)
						{
							CountAnimalPosition(spawnPosition);
							result = true;
						}
					}
					else
					{
						offspringMatrices.Add(Matrix4x4.TRS(spawnPosition, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), Vector3.one));
						CountAnimalPosition(spawnPosition);
					}
				}
				num = value;
				femalePosition = animalInstance.position;
			}
			if (offspringMatrices.Count > 0)
			{
				World.gat.CreateInstances(offspringMatrices.ToArray(), babyTemplateIndex);
				result = true;
			}
			if (moveMaleToFemale && num >= 0)
			{
				MoveMaleToFemale(males[num], femalePosition, chunkManager, maleTemplateIndex);
			}
			return result;
		}

		private bool TryGetUnoccupiedSpawnPosition(int maleIndex, out Vector3 spawnPosition)
		{
			uint packed = 0u;
			int num = 0;
			foreach (uint key in maleDistancesByCell.Keys)
			{
				if (!animalCountsByCell.ContainsKey(key) && maleSourcesByCell[key] == maleIndex)
				{
					num++;
					if (Random.Range(0, num) == 0)
					{
						packed = key;
					}
				}
			}
			if (num == 0)
			{
				spawnPosition = default;
				return false;
			}
			Vector3Int vector3Int = Cell.Unpack(packed);
			spawnPosition = new Vector3((float)vector3Int.x + 0.5f, vector3Int.y, (float)vector3Int.z + 0.5f);
			return true;
		}

		private static void MoveMaleToFemale(AnimalInstance male, Vector3 femalePosition, GATChunkManager chunkManager, int maleTemplateIndex)
		{
			Vector3 targetPosition = femalePosition + Vector3.right * 0.01f;
			if (!male.HasHandle)
			{
				chunkManager?.TryMoveCachedInstance(maleTemplateIndex, Vector3Int.FloorToInt(male.position), targetPosition);
			}
			else
			{
				if (World.gat == null)
				{
					return;
				}
				Matrix4x4? instanceMatrixImmediate = World.gat.GetInstanceMatrixImmediate(male.handle);
				if (instanceMatrixImmediate.HasValue)
				{
					Matrix4x4 value = instanceMatrixImmediate.Value;
					value.SetColumn(3, new Vector4(targetPosition.x, targetPosition.y, targetPosition.z, 1f));
					if (World.gat.SetInstanceMatrix(male.handle, value))
					{
						World.gat.SetInstanceVelocity(male.handle, Vector3.zero);
					}
				}
			}
		}

		private bool TryReadEffectsSnapshot()
		{
			RenderTexture renderTexture = ((World.heightfield != null) ? World.heightfield.EffectsTexture : null);
			if (renderTexture == null || !renderTexture.IsCreated())
			{
				return false;
			}
			AsyncGPUReadbackRequest asyncGPUReadbackRequest = AsyncGPUReadback.Request(renderTexture, 0, TextureFormat.RGFloat);
			asyncGPUReadbackRequest.WaitForCompletion();
			if (asyncGPUReadbackRequest.hasError)
			{
				return false;
			}
			NativeArray<Vector2> data = asyncGPUReadbackRequest.GetData<Vector2>();
			int num = renderTexture.width * renderTexture.height;
			if (data.Length != num)
			{
				return false;
			}
			if (effectsSnapshot == null || effectsSnapshot.Length != num)
			{
				effectsSnapshot = new Vector2[num];
			}
			data.CopyTo(effectsSnapshot);
			effectsSnapshotWidth = renderTexture.width;
			effectsSnapshotHeight = renderTexture.height;
			return true;
		}

		private bool TryGetBabySpawnPosition(Vector3 animalPosition, out Vector3 floorPosition)
		{
			floorPosition = default;
			if (raycastDistance <= 0f)
			{
				return false;
			}
			Vector3 origin = animalPosition + Vector3.up * raycastStartHeight;
			bool flag = World.box3DManager.TryRaycast(origin, Vector3.down * raycastDistance, CPUCollisionMask.DEFAULT | CPUCollisionMask.GAT_STATION, out var hit);
			if (!preferMud)
			{
				if (!flag || !World.box3DManager.TryGetPlatformAttributes(hit.shapeId, out var platformAttributes) || platformAttributes != PlatformAttributes.SPAWN_BABIES)
				{
					return false;
				}
				floorPosition = hit.point;
				return true;
			}
			if (flag)
			{
				return false;
			}
			int num = Mathf.FloorToInt(animalPosition.x) - -2048;
			int num2 = Mathf.FloorToInt(animalPosition.z) - -2048;
			if ((uint)num >= (uint)effectsSnapshotWidth || (uint)num2 >= (uint)effectsSnapshotHeight)
			{
				return false;
			}
			Vector2 vector = effectsSnapshot[num2 * effectsSnapshotWidth + num];
			if (Mathf.Abs(vector.x - 1f) >= 0.001f || Mathf.Abs(vector.y) >= 0.001f)
			{
				return false;
			}
			float worldHeight = World.heightfield.GetWorldHeight(animalPosition.x, animalPosition.z);
			floorPosition = new Vector3(animalPosition.x, worldHeight, animalPosition.z);
			return true;
		}
	}
}
