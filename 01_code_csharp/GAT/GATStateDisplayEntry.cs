using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class GATStateDisplayEntry : MonoBehaviour
	{
		[SerializeField]
		private Image thumbnail;

		[SerializeField]
		private TMP_Text progressText;

		[SerializeField]
		private GameObject checkmark;

		public void SetDisplay(Sprite sprite, int current)
		{
			if (thumbnail != null)
			{
				thumbnail.sprite = sprite;
			}
			if (progressText != null)
			{
				progressText.text = $"{current}";
			}
			if (checkmark != null)
			{
				progressText.gameObject.SetActive(current != 0);
				checkmark.SetActive(current == 0);
			}
		}
	}
}
