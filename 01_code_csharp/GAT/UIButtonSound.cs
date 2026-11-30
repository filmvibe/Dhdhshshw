using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	[RequireComponent(typeof(Button))]
	public sealed class UIButtonSound : MonoBehaviour
	{
		[SerializeField]
		private AudioClip clickSound;

		private Button button;

		private void Awake()
		{
			button = GetComponent<Button>();
			button.onClick.AddListener(PlayClickSound);
		}

		private void PlayClickSound()
		{
			if (clickSound != null)
			{
				World.soundManager?.PlayOneShot(clickSound);
			}
		}
	}
}
