using UnityEngine;

namespace GAT
{
	internal static class CommandAudio
	{
		public static void Play(AudioGroup audioGroup)
		{
			if (!(World.soundManager == null) && !(audioGroup == null) && Camera.main != null)
			{
				World.soundManager.PlayAudioGroup(audioGroup);
			}
		}
	}
}
