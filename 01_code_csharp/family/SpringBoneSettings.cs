using System;
using UnityEngine;

namespace family
{
	[Serializable]
	public sealed class SpringBoneSettings
	{
		[SerializeField]
		[Range(0f, 1f)]
		public float decay = 0.8f;

		[SerializeField]
		public float strength = 0.5f;

		[SerializeField]
		[Range(0f, 1f)]
		public float springiness = 1f;

		[SerializeField]
		public float maxRoll = 80f;

		[SerializeField]
		public float activeHeadpatPitchForward = 20f;
	}
}
