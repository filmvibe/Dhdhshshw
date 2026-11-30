using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "SightCone", menuName = "GAT/SightCone")]
	public class SightCone : ScriptableObject
	{
		[SerializeField]
		[Range(0f, 360f)]
		private float fov = 80f;

		[SerializeField]
		[Range(0f, 24f)]
		private float radius = 10f;

		[SerializeField]
		[Range(0f, 24f)]
		private float sourceRadius = 2f;

		[SerializeField]
		[Range(0f, 1f)]
		private float nearPercent = 0.5f;

		[SerializeField]
		public Vector3[] nearSamplePoints = Array.Empty<Vector3>();

		[SerializeField]
		public Vector3[] farSamplePoints = Array.Empty<Vector3>();

		private const float POINT_DENSITY = 8f;

		public float Radius => radius;

		public float SourceRadius => sourceRadius;

		public float CosHalfFov => Mathf.Cos(MathF.PI / 180f * fov * 0.5f);

		public void RebuildSamplePoints()
		{
			if (Application.isPlaying)
			{
				Debug.LogError("RebuildSamplePoints should only be called in the editor, not at runtime.");
				return;
			}
			float num = fov / 360f * MathF.PI * radius * radius;
			int num2 = Mathf.Max(1, Mathf.RoundToInt(8f * num));
			HashSet<Vector3> hashSet = new HashSet<Vector3>();
			int num3 = Mathf.CeilToInt(sourceRadius);
			float num4 = sourceRadius * sourceRadius;
			for (int i = -num3; i <= num3; i++)
			{
				for (int j = -num3; j <= num3; j++)
				{
					if ((float)(i * i + j * j) <= num4)
					{
						hashSet.Add(new Vector3(i, 0f, j));
					}
				}
			}
			System.Random random = new System.Random(DateTime.Now.GetHashCode());
			for (int k = 0; k < num2; k++)
			{
				float f = (float)(random.NextDouble() * (double)fov - (double)(fov * 0.5f)) * (MathF.PI / 180f);
				float num5 = (float)Math.Sqrt(random.NextDouble()) * radius;
				float f2 = Mathf.Sin(f) * num5;
				float f3 = Mathf.Cos(f) * num5;
				f2 = Mathf.Round(f2);
				f3 = Mathf.Round(f3);
				hashSet.Add(new Vector3(f2, 0f, f3));
			}
			Vector3[] array = hashSet.ToArray();
			Array.Sort(array, (Vector3 a, Vector3 b) =>
			{
				float sqrMagnitude = a.sqrMagnitude;
				float sqrMagnitude2 = b.sqrMagnitude;
				return sqrMagnitude.CompareTo(sqrMagnitude2);
			});
			int num6 = Mathf.RoundToInt((float)array.Length * Mathf.Clamp01(nearPercent));
			nearSamplePoints = new Vector3[num6];
			farSamplePoints = new Vector3[array.Length - num6];
			Array.Copy(array, 0, nearSamplePoints, 0, nearSamplePoints.Length);
			Array.Copy(array, nearSamplePoints.Length, farSamplePoints, 0, farSamplePoints.Length);
		}

		public void DrawGizmos(Vector3 center)
		{
			Gizmos.color = Color.cyan;
			DrawPointGizmos(center, nearSamplePoints);
			Gizmos.color = Color.yellow;
			DrawPointGizmos(center, farSamplePoints);
		}

		private static void DrawPointGizmos(Vector3 center, Vector3[] points)
		{
			if (points != null)
			{
				foreach (Vector3 vector in points)
				{
					Gizmos.DrawCube(center + vector, Vector3.one * 0.25f);
				}
			}
		}
	}
}
