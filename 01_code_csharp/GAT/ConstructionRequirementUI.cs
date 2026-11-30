using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class ConstructionRequirementUI : MonoBehaviour
	{
		[SerializeField]
		private Image requirementIcon;

		[SerializeField]
		private float preferredSizeScale = 1f;

		[SerializeField]
		private TMP_Text amount;

		public void Initialize(Sprite icon, int requiredAmount)
		{
			if ((bool)requirementIcon && (bool)icon)
			{
				requirementIcon.sprite = icon;
				LayoutElement component = requirementIcon.GetComponent<LayoutElement>();
				if (component != null)
				{
					component.preferredWidth = icon.rect.size.x * preferredSizeScale;
					component.preferredHeight = icon.rect.size.y * preferredSizeScale;
				}
			}
			if (amount != null)
			{
				amount.text = requiredAmount.ToString();
			}
		}
	}
}
