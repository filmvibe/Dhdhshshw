using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(fileName = "AudioVoiceLine", menuName = "Audio/Audio Voice Line")]
	public sealed class AudioVoiceLine : ScriptableObject
	{
		public const int PhonemeFramesPerSecond = 8;

		public AudioClip line;

		[Range(0f, 1f)]
		public float volume = 1f;

		public float pitchRandom;

		public string phonemes = "";

		public string GetPhonemeAtTime(float elapsedTime)
		{
			if (elapsedTime < 0f)
			{
				return string.Empty;
			}
			int num = Mathf.FloorToInt(elapsedTime * 8f);
			if (num < 0 || num >= phonemes.Length)
			{
				return string.Empty;
			}
			return phonemes[num].ToString();
		}
	}
}
