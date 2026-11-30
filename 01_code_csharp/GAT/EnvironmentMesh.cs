using System;
using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "EnvironmentMesh", menuName = "GAT/Environment Mesh")]
	public class EnvironmentMesh : ScriptableObject
	{
		[Header("Shared Rendering")]
		public InstanceLOD[] lods = new InstanceLOD[2]
		{
			new InstanceLOD
			{
				maxDistance = 30f
			},
			new InstanceLOD
			{
				maxDistance = 80f
			}
		};

		[Header("Shared Culling")]
		[Tooltip("Minimum camera distance before frustum culling is allowed. Uses XZ squared distance only.")]
		public float minFrustumCullDistance = 1f;

		[Tooltip("Camera frustum offset used by the near-cull expansion. Applied per mesh.")]
		public float frustumCullOffset;

		[Tooltip("Minimum camera distance before depth occlusion is allowed. Uses XZ squared distance only.")]
		public float minOcclusionDistance = 5f;

		public float occlusionHeightOffset = 0.25f;

		[Header("Shared Placement")]
		[Range(0f, 1f)]
		public float randomness = 1f;

		[Header("HeightfieldMeshes Only")]
		[Range(0f, 1f)]
		public float density = 0.5f;

		[Range(1f, 64f)]
		public int gridSize = 16;

		[Tooltip("These orientation and scale settings are used only by HeightfieldMeshes. PropChunkManager props remain upright and unit-scaled.")]
		[Range(0f, 1f)]
		public float orientToGround;

		[Tooltip("Per-axis scale minimum used only by HeightfieldMeshes.")]
		public Vector3 scaleMin = Vector3.one;

		[Tooltip("Per-axis scale maximum used only by HeightfieldMeshes.")]
		public Vector3 scaleMax = Vector3.one;

		[Tooltip("When true, HeightfieldMeshes drives this mesh from the large chunk listener instead of the small one.")]
		public bool useDistantChunks;

		[Header("PropChunkManager Only")]
		[Tooltip("Explicit prop collision profile. Zero disables explicit collision.")]
		[Range(0f, 3f)]
		public int collisionType;

		[Tooltip("Items spawned when an explicit prop is chopped.")]
		public RigidItemSpawn[] onChopped = Array.Empty<RigidItemSpawn>();

		[Tooltip("Rigid prefab spawned when workers pick up this explicit prop.")]
		public RigidTransform pickupRigidPrefab;

		private void OnValidate()
		{
			if (lods == null || lods.Length != 2)
			{
				InstanceLOD[] array = new InstanceLOD[2];
				if (lods != null)
				{
					Array.Copy(lods, array, Mathf.Min(lods.Length, array.Length));
				}
				lods = array;
			}
			collisionType = Mathf.Clamp(collisionType, 0, 3);
			HeightfieldMeshes[] array2 = UnityEngine.Object.FindObjectsByType<HeightfieldMeshes>(FindObjectsInactive.Include, FindObjectsSortMode.None);
			for (int i = 0; i < array2.Length; i++)
			{
				array2[i].RegenerateForDef(this);
			}
		}
	}
}
