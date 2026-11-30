using UnityEngine;

namespace GAT
{
	public sealed class PauseMenuBookAnimationEvents : MonoBehaviour
	{
		[SerializeField]
		private AudioClip openBookSound;

		[SerializeField]
		private AudioClip closeBookSound;

		public void book_open()
		{
			if (openBookSound != null)
			{
				World.soundManager.PlayOneShot(openBookSound, 0.5f);
			}
		}

		public void book_close()
		{
			if (closeBookSound != null)
			{
				World.soundManager.PlayOneShot(closeBookSound, 0.5f);
			}
		}

		public void book_destroy()
		{
			PauseMenuBook componentInParent = GetComponentInParent<PauseMenuBook>(includeInactive: true);
			if (componentInParent != null)
			{
				componentInParent.HandleClosedAnimationEvent();
			}
		}
	}
}
