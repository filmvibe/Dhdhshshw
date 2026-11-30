using System;
using UnityEngine;

namespace GAT
{
	public static class CubeFace
	{
		public delegate bool CubeFaceCell(Vector3Int cell);

		public delegate bool CubeFaceCellSided(Vector3Int cell, Side side);

		public static void LoopFaces(CubeFaceCellSided onCell, Vector3Int minBounds, Vector3Int maxBounds, int? clipY)
		{
			if (onCell == null)
			{
				return;
			}
			int num = Mathf.Max(minBounds.x, -2048);
			int num2 = Mathf.Min(maxBounds.x, 2047);
			int zFullMin = Mathf.Max(minBounds.z, -2048);
			int zFullMax = Mathf.Min(maxBounds.z, 2047);
			bool flag = !clipY.HasValue || maxBounds.y < clipY.Value;
			bool flag2 = false;
			if (flag)
			{
				int y = maxBounds.y;
				for (int i = num; i <= num2; i++)
				{
					for (int j = zFullMin; j <= zFullMax; j++)
					{
						if (!onCell(new Vector3Int(i, y, j), Side.UP))
						{
							return;
						}
					}
				}
			}
			if (flag2)
			{
				int y2 = minBounds.y;
				for (int k = num; k <= num2; k++)
				{
					for (int l = zFullMin; l <= zFullMax; l++)
					{
						if (!onCell(new Vector3Int(k, y2, l), Side.DOWN))
						{
							return;
						}
					}
				}
			}
			int sideYMin = (flag2 ? (minBounds.y + 1) : minBounds.y);
			int sideYMax = (flag ? (maxBounds.y - 1) : maxBounds.y);
			sideYMin = Mathf.Max(sideYMin, 0);
			sideYMax = Mathf.Min(sideYMax, 255);
			Action<int> action = (int fixedX) =>
			{
				if (fixedX >= -2048 && fixedX <= 2047 && sideYMin <= sideYMax && zFullMin <= zFullMax)
				{
					for (int m = sideYMin; m <= sideYMax; m++)
					{
						for (int n = zFullMin; n <= zFullMax; n++)
						{
							if (!onCell(new Vector3Int(fixedX, m, n), (fixedX > 0) ? Side.RIGHT : Side.LEFT))
							{
								return;
							}
						}
					}
				}
			};
			action(maxBounds.x);
			action(minBounds.x);
			Action<int> action2 = (int fixedZ) =>
			{
				if (fixedZ >= -2048 && fixedZ <= 2047)
				{
					int num3 = Mathf.Max(minBounds.x + 1, -2048);
					int num4 = Mathf.Min(maxBounds.x - 1, 2047);
					if (sideYMin <= sideYMax && num3 <= num4)
					{
						for (int m = sideYMin; m <= sideYMax; m++)
						{
							for (int n = num3; n <= num4; n++)
							{
								if (!onCell(new Vector3Int(n, m, fixedZ), (fixedZ <= 0) ? Side.BACK : Side.FRONT))
								{
									return;
								}
							}
						}
					}
				}
			};
			action2(maxBounds.z);
			action2(minBounds.z);
		}

		public static void LoopChunkFace(Vector3Int chunkCoordPacked, Side side, CubeFaceCell onCell)
		{
			if (onCell == null)
			{
				return;
			}
			int num = chunkCoordPacked.x * 8;
			int num2 = chunkCoordPacked.y * 8;
			int num3 = chunkCoordPacked.z * 8;
			int num4 = num + 8 - 1;
			int num5 = num2 + 8 - 1;
			int num6 = num3 + 8 - 1;
			switch (side)
			{
			case Side.UP:
			{
				int num29 = num5;
				if (num29 < 0 || num29 > 255)
				{
					break;
				}
				int num30 = Mathf.Max(num, -2048);
				int num31 = Mathf.Min(num4, 2047);
				int num32 = Mathf.Max(num3, -2048);
				int num33 = Mathf.Min(num6, 2047);
				if (num30 > num31 || num32 > num33)
				{
					break;
				}
				for (int num34 = num30; num34 <= num31; num34++)
				{
					for (int num35 = num32; num35 <= num33; num35++)
					{
						if (!onCell(new Vector3Int(num34, num29, num35)))
						{
							return;
						}
					}
				}
				break;
			}
			case Side.DOWN:
			{
				int num36 = num2;
				if (num36 < 0 || num36 > 255)
				{
					break;
				}
				int num37 = Mathf.Max(num, -2048);
				int num38 = Mathf.Min(num4, 2047);
				int num39 = Mathf.Max(num3, -2048);
				int num40 = Mathf.Min(num6, 2047);
				if (num37 > num38 || num39 > num40)
				{
					break;
				}
				for (int num41 = num37; num41 <= num38; num41++)
				{
					for (int num42 = num39; num42 <= num40; num42++)
					{
						if (!onCell(new Vector3Int(num41, num36, num42)))
						{
							return;
						}
					}
				}
				break;
			}
			case Side.FRONT:
			{
				int num17 = num6;
				if (num17 < -2048 || num17 > 2047)
				{
					break;
				}
				int num18 = Mathf.Max(num, -2048);
				int num19 = Mathf.Min(num4, 2047);
				int num20 = Mathf.Max(num2, 0);
				int num21 = Mathf.Min(num5, 255);
				if (num18 > num19 || num20 > num21)
				{
					break;
				}
				for (int m = num20; m <= num21; m++)
				{
					for (int n = num18; n <= num19; n++)
					{
						if (!onCell(new Vector3Int(n, m, num17)))
						{
							return;
						}
					}
				}
				break;
			}
			case Side.BACK:
			{
				int num22 = num3;
				if (num22 < -2048 || num22 > 2047)
				{
					break;
				}
				int num23 = Mathf.Max(num, -2048);
				int num24 = Mathf.Min(num4, 2047);
				int num25 = Mathf.Max(num2, 0);
				int num26 = Mathf.Min(num5, 255);
				if (num23 > num24 || num25 > num26)
				{
					break;
				}
				for (int num27 = num25; num27 <= num26; num27++)
				{
					for (int num28 = num23; num28 <= num24; num28++)
					{
						if (!onCell(new Vector3Int(num28, num27, num22)))
						{
							return;
						}
					}
				}
				break;
			}
			case Side.RIGHT:
			{
				int num12 = num4;
				if (num12 < -2048 || num12 > 2047)
				{
					break;
				}
				int num13 = Mathf.Max(num3, -2048);
				int num14 = Mathf.Min(num6, 2047);
				int num15 = Mathf.Max(num2, 0);
				int num16 = Mathf.Min(num5, 255);
				if (num13 > num14 || num15 > num16)
				{
					break;
				}
				for (int k = num15; k <= num16; k++)
				{
					for (int l = num13; l <= num14; l++)
					{
						if (!onCell(new Vector3Int(num12, k, l)))
						{
							return;
						}
					}
				}
				break;
			}
			case Side.LEFT:
			{
				int num7 = num;
				if (num7 < -2048 || num7 > 2047)
				{
					break;
				}
				int num8 = Mathf.Max(num3, -2048);
				int num9 = Mathf.Min(num6, 2047);
				int num10 = Mathf.Max(num2, 0);
				int num11 = Mathf.Min(num5, 255);
				if (num8 > num9 || num10 > num11)
				{
					break;
				}
				for (int i = num10; i <= num11; i++)
				{
					for (int j = num8; j <= num9; j++)
					{
						if (!onCell(new Vector3Int(num7, i, j)))
						{
							return;
						}
					}
				}
				break;
			}
			}
		}
	}
}
