using System;
using UnityEngine;

namespace GAT
{
	[Serializable]
	public class AnimationTriggerSound
	{
		[SerializeField]
		public string name;

		[SerializeField]
		public AudioClip audioClip;

		[Range(0f, 1f)]
		[SerializeField]
		public float volume = 1f;

		[SerializeField]
		public Transform transform;
	}
}
