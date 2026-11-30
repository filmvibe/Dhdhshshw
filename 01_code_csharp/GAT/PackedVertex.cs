using UnityEngine;

namespace GAT
{
	public struct PackedVertex
	{
		public Vector3 position;

		public Vector3 normal;

		public Vector2 uv;

		public PackedVertex(Vector3 pos, Vector3 norm, Vector2 uvCoord)
		{
			position = pos;
			normal = norm;
			uv = uvCoord;
		}
	}
}
