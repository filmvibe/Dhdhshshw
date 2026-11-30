using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "New BuildPart", menuName = "Building/BuildPart", order = 0)]
	public class BuildPart : ScriptableObject
	{
		public enum Rotation
		{
			R_0 = 0,
			R_90 = 1,
			R_180 = 2,
			R_270 = 3
		}

		[Serializable]
		public struct NavEdge
		{
			public Vector3Int cell;

			public Side side;

			public NavEdge(Vector3Int cell, Side side)
			{
				this.cell = cell;
				this.side = side;
			}

			public void Absolute()
			{
				switch (side)
				{
				case Side.LEFT:
					cell += Vector3Int.left;
					side = Side.RIGHT;
					break;
				case Side.BACK:
					cell += Vector3Int.back;
					side = Side.FRONT;
					break;
				case Side.DOWN:
					cell += Vector3Int.down;
					side = Side.UP;
					break;
				case Side.UP:
					break;
				}
			}

			public bool Equals(NavEdge other)
			{
				if (cell.Equals(other.cell))
				{
					return side == other.side;
				}
				return false;
			}

			public override bool Equals(object obj)
			{
				if (obj is NavEdge other)
				{
					return Equals(other);
				}
				return false;
			}

			public override int GetHashCode()
			{
				return (int)((((17 * 31 + cell.x) * 31 + cell.y) * 31 + cell.z) * 31 + side);
			}

			public static bool operator ==(NavEdge left, NavEdge right)
			{
				return left.Equals(right);
			}

			public static bool operator !=(NavEdge left, NavEdge right)
			{
				return !left.Equals(right);
			}
		}

		public static readonly Vector3Int[] neighborDirections = new Vector3Int[6]
		{
			new Vector3Int(0, 0, 1),
			new Vector3Int(1, 0, 0),
			new Vector3Int(0, 0, -1),
			new Vector3Int(-1, 0, 0),
			new Vector3Int(0, 1, 0),
			new Vector3Int(0, -1, 0)
		};

		public string displayName;

		public List<MeshMaterialPair> meshMaterials = new List<MeshMaterialPair>();

		public List<Matrix4x4> collisionShapes = new List<Matrix4x4>();

		public List<NavEdge> navPrevents = new List<NavEdge>();

		[SerializeField]
		public CPUCollisionType mask;

		[SerializeField]
		public PlatformAttributes platformAttributes;

		public LogicManagerEnum logicManager;

		public bool hideFromBlueprintTool;

		[SerializeField]
		public GATStationTemplate stationTemplate;

		public int2[] clearTerrainCells = new int2[0];

		public PlacementStyle placementStyle = PlacementStyle.EVEN;

		public bool allowYOffsetPlacement;

		public bool allowXZOffsetPlacement;

		[SerializeField]
		public RigidTransform rigidTransformPrefab;

		public ConstructionRequirement[] constructionRequirements;

		public Texture2D thumbnailAsset;

		public int MeshMaterialCount
		{
			get
			{
				if (meshMaterials == null)
				{
					return 0;
				}
				return meshMaterials.Count;
			}
		}

		public bool HasMesh
		{
			get
			{
				for (int i = 0; i < MeshMaterialCount; i++)
				{
					if (GetMesh(i) != null)
					{
						return true;
					}
				}
				return false;
			}
		}

		public static byte NeighborSideToBit(Side side)
		{
			return (byte)(1 << (int)side);
		}

		public static Side InvertSide(Side side)
		{
			if (side < Side.UP)
			{
				return (Side)((int)(side + 2) % 4);
			}
			if (side == Side.UP)
			{
				return Side.DOWN;
			}
			return Side.UP;
		}

		public static Vector3Int GetNeighborDir(Side side)
		{
			return neighborDirections[(int)side];
		}

		public static Side RotateNeighborSide(Side side, Rotation rotation)
		{
			if (side < Side.UP)
			{
				return (Side)(((int)side + (int)rotation) % 4);
			}
			return side;
		}

		public Mesh GetMesh(int index)
		{
			if (meshMaterials == null || index < 0 || index >= meshMaterials.Count || meshMaterials[index] == null)
			{
				return null;
			}
			return meshMaterials[index].mesh;
		}

		public Material GetMaterial(int index)
		{
			if (meshMaterials == null || index < 0 || index >= meshMaterials.Count || meshMaterials[index] == null)
			{
				return null;
			}
			return meshMaterials[index].material;
		}

		public Vector3 GetPlacementPivot()
		{
			if (placementStyle != PlacementStyle.ODD)
			{
				return Vector3.zero;
			}
			return GetCombinedMeshBounds().center;
		}

		public Vector3Int GetPlacementCell(Vector3 point, Rotation rotation)
		{
			if (placementStyle == PlacementStyle.EDGE)
			{
				switch (rotation)
				{
				case Rotation.R_0:
					return new Vector3Int(Mathf.FloorToInt(point.x), Mathf.RoundToInt(point.y), Mathf.RoundToInt(point.z));
				case Rotation.R_90:
					return new Vector3Int(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), Mathf.CeilToInt(point.z));
				case Rotation.R_180:
					return new Vector3Int(Mathf.CeilToInt(point.x), Mathf.RoundToInt(point.y), Mathf.RoundToInt(point.z));
				case Rotation.R_270:
					return new Vector3Int(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), Mathf.FloorToInt(point.z));
				}
			}
			Vector3 placementPivot = GetPlacementPivot();
			return new Vector3Int(Mathf.RoundToInt(point.x - placementPivot.x), Mathf.RoundToInt(point.y), Mathf.RoundToInt(point.z - placementPivot.z));
		}

		public Matrix4x4 GetPlacementMatrix(Vector3Int gridPosition, Rotation rotation)
		{
			return GetPlacementMatrix(gridPosition, Quaternion.Euler(0f, 90f * (float)rotation, 0f));
		}

		public Matrix4x4 GetPlacementMatrix(Vector3Int gridPosition, Quaternion rotation)
		{
			Vector3 placementPivot = GetPlacementPivot();
			return Matrix4x4.TRS(gridPosition + placementPivot - rotation * placementPivot, rotation, Vector3.one);
		}

		public Bounds GetCombinedMeshBounds()
		{
			Bounds result = default;
			bool flag = false;
			for (int i = 0; i < MeshMaterialCount; i++)
			{
				Mesh mesh = GetMesh(i);
				if (!(mesh == null))
				{
					if (!flag)
					{
						result = mesh.bounds;
						flag = true;
					}
					else
					{
						result.Encapsulate(mesh.bounds);
					}
				}
			}
			return result;
		}
	}
}
