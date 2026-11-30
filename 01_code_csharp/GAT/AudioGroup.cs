using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "AudioGroup", menuName = "GAT/AudioGroup")]
	public class AudioGroup : ScriptableObject
	{
		public AudioClip[] clips;

		public string phonemes = "";

		public int phonemeFramerate = 5;

		public float pitchRandom = 0.1f;

		[Range(0f, 1f)]
		public float volume = 1f;
	}
}
