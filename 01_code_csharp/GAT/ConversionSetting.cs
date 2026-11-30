using System;

namespace GAT
{
	[Serializable]
	public class ConversionSetting
	{
		public Template template;

		public RigidTransform prefab;

		public float spawnYOffset;

		public AnimationEnum playWhenRestored;
	}
}
