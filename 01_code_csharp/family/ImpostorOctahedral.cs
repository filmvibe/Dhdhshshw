using System;
using UnityEngine;

namespace family
{
	[Serializable]
	public class ImpostorOctahedral : ScriptableObject
	{
		[SerializeField]
		public Texture2D albedoAtlas;

		[SerializeField]
		public Mesh cardMesh;

		[SerializeField]
		public Material material;

		[SerializeField]
		public int framesPerAxis = 16;

		[SerializeField]
		public int resolution = 2048;

		[SerializeField]
		public int cardPoints = 8;

		[SerializeField]
		public Vector3 center;

		[SerializeField]
		public float boundsRadius = 1f;
	}
}
