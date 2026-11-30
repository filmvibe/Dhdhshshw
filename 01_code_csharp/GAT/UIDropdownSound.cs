using TMPro;
using UnityEngine;

namespace GAT
{
	[RequireComponent(typeof(TMP_Dropdown))]
	public sealed class UIDropdownSound : MonoBehaviour
	{
		[SerializeField]
		private AudioClip clickSound;

		private TMP_Dropdown dropdown;

		private void Awake()
		{
			dropdown = GetComponent<TMP_Dropdown>();
			dropdown.onValueChanged.AddListener(PlayClickSound);
		}

		private void PlayClickSound(int value)
		{
			if (clickSound != null)
			{
				World.soundManager?.PlayOneShot(clickSound);
			}
		}
	}
}
