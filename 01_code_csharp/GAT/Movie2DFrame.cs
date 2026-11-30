using UnityEngine;

namespace GAT
{
	public class Movie2DFrame : MonoBehaviour
	{
		[SerializeField]
		[Min(0f)]
		private float duration = 2f;

		[SerializeField]
		private AudioClip sound;

		[SerializeField]
		[Min(0f)]
		private float volume = 1f;

		public float Duration => duration;

		public AudioClip Sound => sound;

		public float Volume => volume;
	}
}
