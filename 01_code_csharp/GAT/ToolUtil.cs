using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public static class ToolUtil
	{
		public static float GetFrameLerp(float lerp)
		{
			return 1f - Mathf.Pow(1f - Mathf.Clamp01(lerp), Time.deltaTime * 60f);
		}

		public static float GetFrameDamping(float damping)
		{
			return Mathf.Pow(Mathf.Clamp01(damping), Time.deltaTime * 60f);
		}

		public static Matrix4x4 GetGPUViewProjection(Camera camera, bool renderTargetProjectionFlipped, float frustumOffset = 0f)
		{
			if (frustumOffset == 0f)
			{
				return GL.GetGPUProjectionMatrix(camera.projectionMatrix, renderTargetProjectionFlipped) * camera.worldToCameraMatrix;
			}
			float nearClipPlane = camera.nearClipPlane;
			Vector3 position = camera.transform.position;
			camera.transform.position -= camera.transform.forward * frustumOffset;
			camera.nearClipPlane += frustumOffset;
			Matrix4x4 result = GL.GetGPUProjectionMatrix(camera.projectionMatrix, renderTargetProjectionFlipped) * camera.worldToCameraMatrix;
			camera.nearClipPlane = nearClipPlane;
			camera.transform.position = position;
			return result;
		}

		public static Matrix4x4 ExpandGPUViewProjection(Matrix4x4 viewProjection, Vector3 halfExtents)
		{
			Vector4 row = viewProjection.GetRow(0);
			Vector4 row2 = viewProjection.GetRow(1);
			Vector4 row3 = viewProjection.GetRow(2);
			Vector4 row4 = viewProjection.GetRow(3);
			float a = Mathf.Max(Mathf.Max(GetClipSupport(row4 + row, halfExtents), GetClipSupport(row4 - row, halfExtents)), Mathf.Max(GetClipSupport(row4 + row2, halfExtents), GetClipSupport(row4 - row2, halfExtents)));
			float clipSupport = GetClipSupport(row3, halfExtents);
			float clipSupport2 = GetClipSupport(row4 - row3, halfExtents);
			row3.w += clipSupport;
			row4.w += Mathf.Max(a, clipSupport + clipSupport2);
			viewProjection.SetRow(2, row3);
			viewProjection.SetRow(3, row4);
			return viewProjection;
		}

		private static float GetClipSupport(Vector4 plane, Vector3 halfExtents)
		{
			return Mathf.Abs(plane.x) * halfExtents.x + Mathf.Abs(plane.y) * halfExtents.y + Mathf.Abs(plane.z) * halfExtents.z;
		}

		public static void BuildRayCells(Vector3 cameraPos, Vector3 cameraForward, float maxDistance, List<uint> outputCells, HashSet<uint> outputCellSet)
		{
			outputCells.Clear();
			outputCellSet.Clear();
			Vector3 vector = cameraPos + cameraForward * maxDistance;
			Vector3 start = new Vector3(cameraPos.x, 0f, cameraPos.z);
			Vector3 end = new Vector3(vector.x, 0f, vector.z);
			AddRayCells(start, end, outputCells, outputCellSet);
			int count = outputCells.Count;
			for (int i = 0; i < count; i++)
			{
				Vector3Int vector3Int = Cell.Unpack(outputCells[i]);
				AddUniqueCell(vector3Int.x - 1, 0, vector3Int.z, outputCells, outputCellSet);
				AddUniqueCell(vector3Int.x + 1, 0, vector3Int.z, outputCells, outputCellSet);
				AddUniqueCell(vector3Int.x, 0, vector3Int.z - 1, outputCells, outputCellSet);
				AddUniqueCell(vector3Int.x, 0, vector3Int.z + 1, outputCells, outputCellSet);
			}
		}

		public static void DrawPackedCellsGizmo(IEnumerable<uint> packedCells, Color color)
		{
			Gizmos.color = color;
			Vector3 size = new Vector3(1f, 256f, 1f);
			foreach (uint packedCell in packedCells)
			{
				Vector3Int vector3Int = Cell.Unpack(packedCell);
				Gizmos.DrawCube(new Vector3((float)vector3Int.x + 0.5f, 0f + size.y * 0.5f, (float)vector3Int.z + 0.5f), size);
			}
		}

		public static float DistanceSqPointToSegment(Vector3 p, Vector3 a, Vector3 b, out float t)
		{
			Vector3 vector = b - a;
			float num = Vector3.Dot(vector, vector);
			if (num < 1E-08f)
			{
				t = 0f;
				return (p - a).sqrMagnitude;
			}
			t = Mathf.Clamp01(Vector3.Dot(p - a, vector) / num);
			Vector3 vector2 = a + vector * t;
			return (p - vector2).sqrMagnitude;
		}

		private static void AddRayCells(Vector3 start, Vector3 end, List<uint> outputCells, HashSet<uint> outputCellSet)
		{
			Vector3 vector = end - start;
			float magnitude = vector.magnitude;
			if (magnitude < 1E-06f)
			{
				Vector3Int vector3Int = Vector3Int.FloorToInt(start);
				AddUniqueCell(vector3Int.x, vector3Int.y, vector3Int.z, outputCells, outputCellSet);
				return;
			}
			Vector3 vector2 = vector / magnitude;
			int num = Mathf.FloorToInt(start.x);
			int num2 = Mathf.FloorToInt(start.y);
			int num3 = Mathf.FloorToInt(start.z);
			int num4 = Mathf.FloorToInt(end.x);
			int num5 = Mathf.FloorToInt(end.y);
			int num6 = Mathf.FloorToInt(end.z);
			int num7 = Sign(vector2.x);
			int num8 = Sign(vector2.y);
			int num9 = Sign(vector2.z);
			float num10 = ((num7 != 0) ? IntBound(start.x, vector2.x) : float.PositiveInfinity);
			float num11 = ((num8 != 0) ? IntBound(start.y, vector2.y) : float.PositiveInfinity);
			float num12 = ((num9 != 0) ? IntBound(start.z, vector2.z) : float.PositiveInfinity);
			float num13 = ((num7 != 0) ? Mathf.Abs(1f / vector2.x) : float.PositiveInfinity);
			float num14 = ((num8 != 0) ? Mathf.Abs(1f / vector2.y) : float.PositiveInfinity);
			float num15 = ((num9 != 0) ? Mathf.Abs(1f / vector2.z) : float.PositiveInfinity);
			AddUniqueCell(num, num2, num3, outputCells, outputCellSet);
			int num16 = Mathf.Abs(num4 - num) + Mathf.Abs(num5 - num2) + Mathf.Abs(num6 - num3) + 4;
			int num17 = 0;
			while (num != num4 || num2 != num5 || num3 != num6)
			{
				if (++num17 > num16)
				{
					AddUniqueCell(num4, num5, num6, outputCells, outputCellSet);
					break;
				}
				float num18 = Mathf.Min(num10, Mathf.Min(num11, num12));
				if (num10 - num18 <= 1E-06f)
				{
					num += num7;
					num10 += num13;
				}
				if (num11 - num18 <= 1E-06f)
				{
					num2 += num8;
					num11 += num14;
				}
				if (num12 - num18 <= 1E-06f)
				{
					num3 += num9;
					num12 += num15;
				}
				AddUniqueCell(num, num2, num3, outputCells, outputCellSet);
			}
		}

		private static int Sign(float value)
		{
			if (value > 0f)
			{
				return 1;
			}
			if (value < 0f)
			{
				return -1;
			}
			return 0;
		}

		private static float IntBound(float s, float ds)
		{
			if (ds > 0f)
			{
				return (Mathf.Ceil(s) - s) / ds;
			}
			if (ds < 0f)
			{
				return (s - Mathf.Floor(s)) / (0f - ds);
			}
			return float.PositiveInfinity;
		}

		private static void AddUniqueCell(int x, int y, int z, List<uint> outputCells, HashSet<uint> outputCellSet)
		{
			uint item = Cell.Pack(new Vector3Int(x, y, z));
			if (outputCellSet.Add(item))
			{
				outputCells.Add(item);
			}
		}
	}
}
