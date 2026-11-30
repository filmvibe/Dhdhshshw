using UnityEngine;

namespace GAT
{
	public struct WaterSplashInstanceData
	{
		public Vector3 position;

		public float startTime;

		public WaterSplashInstanceData(Vector3 position, float startTime)
		{
			this.position = position;
			this.startTime = startTime;
		}
	}
}
