using UnityEngine;

namespace GAT
{
	internal static class CommandGeometry
	{
		public static Matrix4x4 CreateTargetMatrix(Vector3 position)
		{
			return Matrix4x4.TRS(position, Quaternion.identity, Vector3.one);
		}
	}
}
