using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class AnimationSound : MonoBehaviour
	{
		[SerializeField]
		private List<AnimationTriggerSound> animationTriggerSounds = new List<AnimationTriggerSound>();

		public void playSound(string soundName)
		{
			if (string.IsNullOrEmpty(soundName) || World.soundManager == null)
			{
				return;
			}
			for (int i = 0; i < animationTriggerSounds.Count; i++)
			{
				AnimationTriggerSound animationTriggerSound = animationTriggerSounds[i];
				if (animationTriggerSound != null && !(animationTriggerSound.name != soundName) && !(animationTriggerSound.audioClip == null))
				{
					if (animationTriggerSound.transform != null)
					{
						World.soundManager.PlayOneShot(animationTriggerSound.transform.position, animationTriggerSound.audioClip, animationTriggerSound.volume);
					}
					else
					{
						World.soundManager.PlayOneShot(animationTriggerSound.audioClip, animationTriggerSound.volume);
					}
					break;
				}
			}
		}
	}
}
