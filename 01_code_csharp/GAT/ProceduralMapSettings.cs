using System;
using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "ProceduralMapSettings", menuName = "GAT/Procedural Map Settings")]
	public class ProceduralMapSettings : ScriptableObject
	{
		[Serializable]
		public class HeightfieldSettings
		{
			[Header("Base Terrain")]
			[Range(0f, 1f)]
			public float baseHeight = 0.35f;

			[Range(0f, 1f)]
			public float baseAmplitude = 0.35f;

			[Min(0.001f)]
			public float frequency = 3f;

			[Range(1f, 8f)]
			public int octaves = 4;

			[Range(0f, 1f)]
			public float gain = 0.5f;

			[Min(1f)]
			public float lacunarity = 2f;

			[Header("Fast Erosion Filter")]
			[Min(0.001f)]
			public float scale = 0.15f;

			[Range(0f, 1f)]
			public float strength = 0.22f;

			[Range(0f, 1f)]
			public float gullyWeight = 0.5f;

			[Range(0f, 1f)]
			public float gullyDirtCarveout = 0.5f;

			[Min(0f)]
			public float detail = 1.5f;

			public Vector4 rounding = new Vector4(0.1f, 0f, 0.1f, 2f);

			public Vector4 onset = new Vector4(1.25f, 1.25f, 2.8f, 1.5f);

			public Vector2 assumedSlope = new Vector2(0.7f, 1f);

			[Min(0.001f)]
			public float cellScale = 0.7f;

			[Range(0f, 1f)]
			public float normalization = 0.5f;

			[Range(1f, 8f)]
			public int erosionOctaves = 5;

			[Range(0f, 1f)]
			public float erosionGain = 0.5f;

			[Min(1f)]
			public float erosionLacunarity = 2f;

			public Vector2 terrainHeightOffset = new Vector2(-0.65f, 0f);
		}

		[Serializable]
		public class FoliageSetting
		{
			[SerializeField]
			public EnvironmentMesh tree;

			[Range(1f, 256f)]
			public int perlinSize = 40;

			[Range(0f, 1f)]
			public float density = 0.35f;

			[Range(1f, 16f)]
			public int sparsity = 4;

			[Range(0f, 1f)]
			public float maxSlope = 1f;
		}

		[Header("Heightfield")]
		public HeightfieldSettings heightfield = new HeightfieldSettings();

		[Header("Foliage")]
		public FoliageSetting[] foliage = Array.Empty<FoliageSetting>();

		[Header("Generation")]
		public int seed = 12345;

		public bool randomizeSeedOnGenerate;

		private void OnValidate()
		{
			if (heightfield == null)
			{
				heightfield = new HeightfieldSettings();
			}
			if (foliage == null)
			{
				foliage = Array.Empty<FoliageSetting>();
			}
		}
	}
}
