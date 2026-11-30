using System;
using UnityEngine;

namespace GAT
{
	[Serializable]
	public class InstanceLOD
	{
		public Mesh mesh;

		public Material material;

		public float maxDistance = 30f;

		public bool enableDepthOcclusion;

		public bool renderShadows;
	}
}
