using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	public struct Cell
	{
		public static readonly Side[][] chunkInteriorFaceLookup;

		public static readonly int4[] cellXZNeighbors;

		public static readonly int4[] cellNeighbors;

		public static readonly Quaternion[] dirRotations;

		public static readonly Vector3Int[] allSides;

		public static readonly Color[] allSidesColors;

		public static readonly Side[] oppositeSides;

		public uint Value;

		private const int XOffset = 2048;

		private const int ZOffset = 2048;

		private const uint XMask = 4095u;

		private const uint YMask = 255u;

		private const uint ZMask = 4095u;

		private const int YShift = 12;

		private const int ZShift = 20;

		public const int xRowOffset = 1;

		public const int yRowOffset = 4096;

		public const int zRowOffset = 1048576;

		public const int maxX = 2047;

		public const int minX = -2048;

		public const int minY = 0;

		public const int maxY = 255;

		public const int maxZ = 2047;

		public const int minZ = -2048;

		public const int chunkSize = 8;

		public static readonly int chunkShiftSize;

		public static readonly int chunkMinX;

		public static readonly int chunkMaxX;

		public static readonly int chunkMinZ;

		public static readonly int chunkMaxZ;

		public static readonly int chunkMinY;

		public static readonly int chunkMaxY;

		public static Vector3Int GetChunkCoord(Vector3Int cell)
		{
			return new Vector3Int(cell.x >> chunkShiftSize, cell.y >> chunkShiftSize, cell.z >> chunkShiftSize);
		}

		public static Vector3Int ToCellCoord(Vector3Int chunk)
		{
			return new Vector3Int(chunk.x << chunkShiftSize, chunk.y << chunkShiftSize, chunk.z << chunkShiftSize);
		}

		public static Side[] GetChunkInteriorBorderSides(Vector3Int chunkCoord, Vector3Int cell)
		{
			Vector3Int vector3Int = cell - ToCellCoord(chunkCoord);
			int num = 0;
			if (vector3Int.x == 0)
			{
				num |= 8;
			}
			if (vector3Int.x == 7)
			{
				num |= 2;
			}
			if (vector3Int.z == 0)
			{
				num |= 4;
			}
			if (vector3Int.z == 7)
			{
				num |= 1;
			}
			if (vector3Int.y == 0 && chunkCoord.y != chunkMinY)
			{
				num |= 0x20;
			}
			if (vector3Int.y == 7 && chunkCoord.y != chunkMaxY)
			{
				num |= 0x10;
			}
			return chunkInteriorFaceLookup[num];
		}

		public static Side? GetSideDirection(Vector3Int chunkFrom, Vector3Int chunkTo)
		{
			Vector3Int vector3Int = chunkTo - chunkFrom;
			for (int i = 0; i < allSides.Length; i++)
			{
				if (allSides[i] == vector3Int)
				{
					return (Side)i;
				}
			}
			return null;
		}

		public static byte NeighborSideToBitmask(Side side)
		{
			return (byte)(1 << (int)side);
		}

		static Cell()
		{
			cellXZNeighbors = new int4[4]
			{
				new int4(0, 0, 1, 1048576),
				new int4(1, 0, 0, 1),
				new int4(0, 0, -1, -1048576),
				new int4(-1, 0, 0, -1)
			};
			cellNeighbors = new int4[6]
			{
				new int4(0, 0, 1, 1048576),
				new int4(1, 0, 0, 1),
				new int4(0, 0, -1, -1048576),
				new int4(-1, 0, 0, -1),
				new int4(0, 1, 0, 4096),
				new int4(0, -1, 0, -4096)
			};
			dirRotations = new Quaternion[6]
			{
				Quaternion.identity,
				Quaternion.Euler(0f, 90f, 0f),
				Quaternion.Euler(0f, 180f, 0f),
				Quaternion.Euler(0f, -90f, 0f),
				Quaternion.Euler(-90f, 0f, 0f),
				Quaternion.Euler(90f, 0f, 0f)
			};
			allSides = new Vector3Int[6]
			{
				new Vector3Int(0, 0, 1),
				new Vector3Int(1, 0, 0),
				new Vector3Int(0, 0, -1),
				new Vector3Int(-1, 0, 0),
				new Vector3Int(0, 1, 0),
				new Vector3Int(0, -1, 0)
			};
			allSidesColors = new Color[6]
			{
				new Color(0f, 0f, 1f),
				new Color(1f, 0f, 0f),
				new Color(0f, 1f, 1f),
				new Color(1f, 1f, 0f),
				new Color(0f, 1f, 0f),
				new Color(1f, 0f, 1f)
			};
			oppositeSides = new Side[6]
			{
				Side.BACK,
				Side.LEFT,
				Side.FRONT,
				Side.RIGHT,
				Side.DOWN,
				Side.UP
			};
			chunkShiftSize = (int)math.log2(8f);
			chunkMinX = -2048 >> chunkShiftSize;
			chunkMaxX = 2047 >> chunkShiftSize;
			chunkMinZ = -2048 >> chunkShiftSize;
			chunkMaxZ = 2047 >> chunkShiftSize;
			chunkMinY = 0 >> chunkShiftSize;
			chunkMaxY = 255 >> chunkShiftSize;
			chunkInteriorFaceLookup = new Side[64][];
			for (int i = 0; i < 64; i++)
			{
				int num = 0;
				for (int j = 0; j < 6; j++)
				{
					if ((i & (1 << j)) != 0)
					{
						num++;
					}
				}
				Side[] array = new Side[num];
				int num2 = 0;
				for (int k = 0; k < 6; k++)
				{
					if ((i & (1 << k)) != 0)
					{
						array[num2++] = (Side)k;
					}
				}
				chunkInteriorFaceLookup[i] = array;
			}
		}

		public Cell(uint value)
		{
			Value = value;
		}

		public Cell(Vector3Int pos)
		{
			Value = Pack(pos);
		}

		public static bool IsChunkCoordInBounds(Vector3Int chunkCoord)
		{
			if (chunkCoord.x >= chunkMinX && chunkCoord.x <= chunkMaxX && chunkCoord.y >= chunkMinY && chunkCoord.y <= chunkMaxY && chunkCoord.z >= chunkMinZ)
			{
				return chunkCoord.z <= chunkMaxZ;
			}
			return false;
		}

		public static bool IsCellCoordInBounds(Vector3Int cellCoord)
		{
			if (cellCoord.x >= -2048 && cellCoord.x <= 2047 && cellCoord.y >= 0 && cellCoord.y <= 255 && cellCoord.z >= -2048)
			{
				return cellCoord.z <= 2047;
			}
			return false;
		}

		public static uint Pack(Vector3Int v)
		{
			int num = v.x + 2048;
			uint y = (uint)v.y;
			uint num2 = (uint)(v.z + 2048);
			return (uint)num | (y << 12) | (num2 << 20);
		}

		public static Vector3Int Unpack(uint packed)
		{
			uint x = (packed & 0xFFF) - 2048;
			int y = (int)((packed >> 12) & 0xFF);
			int z = (int)(((packed >> 20) & 0xFFF) - 2048);
			return new Vector3Int((int)x, y, z);
		}

		public Vector3Int ToVector3Int()
		{
			return Unpack(Value);
		}

		public override int GetHashCode()
		{
			return Value.GetHashCode();
		}

		public override bool Equals(object obj)
		{
			if (obj is Cell cell)
			{
				return Value == cell.Value;
			}
			return false;
		}

		public static bool operator ==(Cell a, Cell b)
		{
			return a.Value == b.Value;
		}

		public static bool operator !=(Cell a, Cell b)
		{
			return a.Value != b.Value;
		}
	}
}
