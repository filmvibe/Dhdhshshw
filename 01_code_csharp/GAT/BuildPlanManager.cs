using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	public class BuildPlanManager : MonoBehaviour
	{
		[Serializable]
		public class BuildPlan
		{
			public int templateIndex;

			public Vector3Int gridPosition;

			public BuildPart.Rotation rotation;

			internal List<int> renderIds = new List<int>();

			internal List<Block> collisionBlocks = new List<Block>();

			internal int boxId = -1;
		}

		[SerializeField]
		private StaticRenderer staticRenderer;

		[SerializeField]
		private AudioGroup constructionAudioGroup;

		private readonly List<BuildPlan> activeBuildPlans = new List<BuildPlan>();

		private readonly List<Block> activeCollisionBlocks = new List<Block>();

		public int ActiveBuildPlanVersion { get; private set; }

		public event Action<BuildPlan> onBuildPlanCreated;

		public event Action<BuildPlan> onBuildPlanRemoved;

		public event Action<BuildPlan> onBuildPlanConstructed;

		private void Awake()
		{
			if (staticRenderer == null)
			{
				Debug.LogError("[BuildPlanManager] StaticRenderer reference is missing.");
			}
		}

		public bool CreateBuildPlan(int templateIndex, Vector3Int gridPosition, BuildPart.Rotation rotation, float overlapVolumePercent)
		{
			BuildPlan buildPlan;
			return CreateBuildPlanInternal(templateIndex, gridPosition, rotation, overlapVolumePercent, out buildPlan);
		}

		private bool CreateBuildPlanInternal(int templateIndex, Vector3Int gridPosition, BuildPart.Rotation rotation, float overlapVolumePercent, out BuildPlan buildPlan)
		{
			buildPlan = null;
			if (World.buildPartManager == null)
			{
				return false;
			}
			IReadOnlyList<BuildPart> buildPartTemplates = World.buildPartManager.BuildPartTemplates;
			if (buildPartTemplates == null || templateIndex < 0 || templateIndex >= buildPartTemplates.Count || buildPartTemplates[templateIndex] == null)
			{
				return false;
			}
			BuildPart buildPart = buildPartTemplates[templateIndex];
			bool flag = buildPart.rigidTransformPrefab != null;
			if ((!flag && !buildPart.HasMesh) || (buildPart.HasMesh && staticRenderer == null))
			{
				return false;
			}
			Matrix4x4 placementMatrix = buildPart.GetPlacementMatrix(gridPosition, rotation);
			if (OverlapsActiveBuildPlans(buildPart, placementMatrix, overlapVolumePercent))
			{
				return false;
			}
			Quaternion rotation2 = placementMatrix.rotation;
			List<int> list = new List<int>();
			bool flag2 = buildPart.HasMesh && staticRenderer != null && (!flag || staticRenderer.SupportsRigidTransformPreviews);
			int num = 0;
			while (flag2 && num < buildPart.MeshMaterialCount)
			{
				if (!(buildPart.GetMesh(num) == null))
				{
					int num2 = staticRenderer.AddMesh(templateIndex, num, placementMatrix);
					if (num2 < 0)
					{
						for (int i = 0; i < list.Count; i++)
						{
							staticRenderer.RemoveMesh(list[i]);
						}
						return false;
					}
					list.Add(num2);
				}
				num++;
			}
			if (!flag && list.Count == 0)
			{
				return false;
			}
			BuildPlan buildPlan2 = new BuildPlan
			{
				templateIndex = templateIndex,
				gridPosition = gridPosition,
				rotation = rotation,
				renderIds = list
			};
			if (buildPart.collisionShapes != null)
			{
				for (int j = 0; j < buildPart.collisionShapes.Count; j++)
				{
					Matrix4x4 collision = placementMatrix * buildPart.collisionShapes[j];
					buildPlan2.collisionBlocks.Add(CreateCollisionBlock(collision));
				}
			}
			Bounds combinedMeshBounds = buildPart.GetCombinedMeshBounds();
			Vector3 position = placementMatrix.MultiplyPoint3x4(combinedMeshBounds.center);
			buildPlan2.boxId = ((World.box3DManager != null) ? World.box3DManager.CreateKinematicBox(position, rotation2, combinedMeshBounds.size, CPUCollisionType.BUILD_PLAN, buildPlan2) : (-1));
			if (buildPlan2.boxId < 0)
			{
				for (int k = 0; k < buildPlan2.renderIds.Count; k++)
				{
					staticRenderer.RemoveMesh(buildPlan2.renderIds[k]);
				}
				return false;
			}
			buildPlan = buildPlan2;
			activeBuildPlans.Add(buildPlan2);
			activeCollisionBlocks.AddRange(buildPlan2.collisionBlocks);
			ActiveBuildPlanVersion++;
			onBuildPlanCreated?.Invoke(buildPlan2);
			return true;
		}

		private static Block CreateCollisionBlock(Matrix4x4 collision)
		{
			return new Block
			{
				center = collision.GetPosition(),
				rotation = collision.rotation,
				halfExtents = collision.lossyScale * 0.5f
			};
		}

		public bool OverlapsActiveBuildPlans(BuildPart candidate, Matrix4x4 candidateMatrix, float overlapVolumePercent)
		{
			if (candidate == null || candidate.collisionShapes == null || candidate.collisionShapes.Count == 0)
			{
				return false;
			}
			if (activeCollisionBlocks.Count == 0)
			{
				return false;
			}
			for (int i = 0; i < candidate.collisionShapes.Count; i++)
			{
				Matrix4x4 matrix4x = candidateMatrix * candidate.collisionShapes[i];
				if (BlockManager.BoxEncapsulatesAny(matrix4x.GetPosition(), matrix4x.rotation, matrix4x.lossyScale, overlapVolumePercent, activeCollisionBlocks))
				{
					return true;
				}
			}
			return false;
		}

		public bool GetBuildPlan(Vector3 origin, Vector3 direction, float maxDistance, out BuildPlan buildPlan)
		{
			buildPlan = null;
			if (direction.sqrMagnitude < 1E-06f || maxDistance <= 0f || World.box3DManager == null)
			{
				return false;
			}
			Vector3 normalized = direction.normalized;
			if (!World.box3DManager.TryRaycastEntity<BuildPlan>(origin, normalized * maxDistance, CPUCollisionMask.BUILD_PLAN, out buildPlan, out var hit))
			{
				return false;
			}
			float num = hit.fraction * maxDistance;
			if (World.Raycast(origin, normalized, num, out var hitInfo, CPUCollisionMask.DEFAULT | CPUCollisionMask.GAT_STATION) && hitInfo.distance < num - 0.0001f)
			{
				buildPlan = null;
				return false;
			}
			return true;
		}

		public void GetBuildPlansInSphere(Vector3 center, float radius, List<BuildPlan> results)
		{
			results.Clear();
			if (!(radius <= 0f) && !(World.box3DManager == null))
			{
				World.box3DManager.SphereOverlapEntities(center, radius, CPUCollisionMask.BUILD_PLAN, results);
			}
		}

		public bool IsBuildPlanActive(BuildPlan buildPlan)
		{
			if (buildPlan != null && buildPlan.boxId >= 0 && World.box3DManager != null)
			{
				return World.box3DManager.HasShape(buildPlan.boxId);
			}
			return false;
		}

		public bool TryGetConstructionMaterials(BuildPlan buildPlan, IReadOnlyList<RigidTransform> candidates, List<RigidTransform> materials)
		{
			materials.Clear();
			if (!IsBuildPlanActive(buildPlan) || candidates == null || World.buildPartManager == null)
			{
				return false;
			}
			IReadOnlyList<BuildPart> buildPartTemplates = World.buildPartManager.BuildPartTemplates;
			if (buildPlan.templateIndex < 0 || buildPlan.templateIndex >= buildPartTemplates.Count || buildPartTemplates[buildPlan.templateIndex] == null)
			{
				return false;
			}
			ConstructionRequirement[] constructionRequirements = buildPartTemplates[buildPlan.templateIndex].constructionRequirements;
			if (constructionRequirements == null)
			{
				return true;
			}
			foreach (ConstructionRequirement constructionRequirement in constructionRequirements)
			{
				if (constructionRequirement == null)
				{
					continue;
				}
				for (int j = 0; j < Mathf.Max(0, constructionRequirement.amount); j++)
				{
					RigidTransform rigidTransform = FindMaterial(candidates, materials, constructionRequirement.req);
					if (rigidTransform == null)
					{
						materials.Clear();
						return false;
					}
					materials.Add(rigidTransform);
				}
			}
			return true;
		}

		public bool TryConstructBuildPlan(BuildPlan buildPlan, IReadOnlyList<RigidTransform> materials, Vector3 soundPosition)
		{
			List<RigidTransform> list = new List<RigidTransform>();
			if (!TryGetConstructionMaterials(buildPlan, materials, list) || !CompleteBuildPlan(buildPlan))
			{
				return false;
			}
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i] != null)
				{
					UnityEngine.Object.Destroy(list[i].gameObject);
				}
			}
			PlayConstructionSound(soundPosition);
			return true;
		}

		public void PlayConstructionSound(Vector3 soundPosition)
		{
			World.soundManager?.PlayAudioGroup(soundPosition, constructionAudioGroup);
		}

		private static RigidTransform FindMaterial(IReadOnlyList<RigidTransform> candidates, List<RigidTransform> selected, ConstructionMaterial material)
		{
			for (int i = 0; i < candidates.Count; i++)
			{
				RigidTransform rigidTransform = candidates[i];
				if (rigidTransform != null && rigidTransform.SelfMaterial == material && !selected.Contains(rigidTransform))
				{
					return rigidTransform;
				}
			}
			return null;
		}

		public bool CompleteBuildPlan(BuildPlan buildPlan)
		{
			if (!IsBuildPlanActive(buildPlan) || World.buildPartManager == null)
			{
				return false;
			}
			IReadOnlyList<BuildPart> buildPartTemplates = World.buildPartManager.BuildPartTemplates;
			if (buildPlan.templateIndex < 0 || buildPlan.templateIndex >= buildPartTemplates.Count || buildPartTemplates[buildPlan.templateIndex] == null)
			{
				return false;
			}
			BuildPart buildPart = buildPartTemplates[buildPlan.templateIndex];
			if (buildPart.rigidTransformPrefab != null)
			{
				if (World.rigidTransformManager == null)
				{
					return false;
				}
				Matrix4x4 placementMatrix = buildPart.GetPlacementMatrix(buildPlan.gridPosition, buildPlan.rotation);
				if (World.rigidTransformManager.Spawn(buildPart.rigidTransformPrefab.gameObject, placementMatrix.GetPosition(), placementMatrix.rotation) == null)
				{
					return false;
				}
			}
			else
			{
				World.buildPartManager.CreateBuildPart(buildPlan.templateIndex, buildPlan.gridPosition, buildPlan.rotation);
			}
			ApplyTerrainEffects(buildPlan);
			RemoveBuildPlan(buildPlan);
			onBuildPlanConstructed?.Invoke(buildPlan);
			return true;
		}

		private static void ApplyTerrainEffects(BuildPlan buildPlan)
		{
			if (World.heightfield == null || World.buildPartManager == null)
			{
				return;
			}
			IReadOnlyList<BuildPart> buildPartTemplates = World.buildPartManager.BuildPartTemplates;
			if (buildPlan.templateIndex < 0 || buildPlan.templateIndex >= buildPartTemplates.Count || buildPartTemplates[buildPlan.templateIndex] == null)
			{
				return;
			}
			BuildPart buildPart = buildPartTemplates[buildPlan.templateIndex];
			if (buildPart.clearTerrainCells == null || buildPart.clearTerrainCells.Length == 0)
			{
				return;
			}
			Matrix4x4 placementMatrix = buildPart.GetPlacementMatrix(buildPlan.gridPosition, buildPlan.rotation);
			byte b = Heightfield.WorldHeightToRawHeight(placementMatrix.GetPosition().y);
			for (int i = 0; i < buildPart.clearTerrainCells.Length; i++)
			{
				int2 int5 = buildPart.clearTerrainCells[i];
				Vector3 vector = placementMatrix.MultiplyPoint3x4(new Vector3(int5.x, 0f, int5.y));
				Vector3 vector2 = placementMatrix.MultiplyPoint3x4(new Vector3(int5.x + 1, 0f, int5.y));
				Vector3 vector3 = placementMatrix.MultiplyPoint3x4(new Vector3(int5.x, 0f, int5.y + 1));
				Vector3 vector4 = placementMatrix.MultiplyPoint3x4(new Vector3(int5.x + 1, 0f, int5.y + 1));
				int num = Mathf.RoundToInt(Mathf.Min(Mathf.Min(vector.x, vector2.x), Mathf.Min(vector3.x, vector4.x)));
				int num2 = Mathf.RoundToInt(Mathf.Min(Mathf.Min(vector.z, vector3.z), Mathf.Min(vector2.z, vector4.z)));
				for (int j = 0; j <= 1; j++)
				{
					for (int k = 0; k <= 1; k++)
					{
						int worldX = num + j;
						int worldZ = num2 + k;
						byte rawHeight = World.heightfield.GetRawHeight(worldX, worldZ);
						if (rawHeight <= b + 1 && rawHeight >= b - 1 && rawHeight != b)
						{
							World.heightfield.SetRawHeight(worldX, worldZ, b);
						}
					}
				}
				World.heightfield.SetEffectsTexturePixel(num, num2, 1f, 1f);
			}
		}

		public void RemoveBuildPlan(BuildPlan buildPlan)
		{
			if (activeBuildPlans.Remove(buildPlan))
			{
				RebuildActiveCollisionBlocks();
				ActiveBuildPlanVersion++;
			}
			if (!IsBuildPlanActive(buildPlan))
			{
				return;
			}
			if (staticRenderer != null)
			{
				for (int i = 0; i < buildPlan.renderIds.Count; i++)
				{
					staticRenderer.RemoveMesh(buildPlan.renderIds[i]);
				}
			}
			World.box3DManager.RemoveBox(buildPlan.boxId);
			buildPlan.boxId = -1;
			onBuildPlanRemoved?.Invoke(buildPlan);
		}

		private void OnDestroy()
		{
			activeBuildPlans.Clear();
			activeCollisionBlocks.Clear();
		}

		private void RebuildActiveCollisionBlocks()
		{
			activeCollisionBlocks.Clear();
			for (int i = 0; i < activeBuildPlans.Count; i++)
			{
				BuildPlan buildPlan = activeBuildPlans[i];
				if (IsBuildPlanActive(buildPlan))
				{
					activeCollisionBlocks.AddRange(buildPlan.collisionBlocks);
				}
			}
		}
	}
}
