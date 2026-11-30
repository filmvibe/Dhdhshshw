using System;
using UnityEngine;

namespace GAT
{
	[Serializable]
	public struct PropCollisionDefinition
	{
		[Min(0f)]
		public float radius;

		[Min(0f)]
		public float height;

		public float baseOffset;
	}
}
