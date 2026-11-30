using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class BuildPartIcons : MonoBehaviour
	{
		[SerializeField]
		private RectTransform requirementPrefab;

		[SerializeField]
		private List<Sprite> materialSprites = new List<Sprite>();

		[SerializeField]
		private float spriteSizeMultiplier = 0.5f;

		private readonly List<RectTransform> _requirementInstances = new List<RectTransform>();

		private BuildPart _displayedBuildPart;

		public void DisplayConstructionRequirements(BuildPart buildPart)
		{
			if (_displayedBuildPart == buildPart)
			{
				return;
			}
			_displayedBuildPart = buildPart;
			ClearDisplay();
			if (buildPart == null || requirementPrefab == null || buildPart.constructionRequirements == null)
			{
				return;
			}
			for (int i = 0; i < buildPart.constructionRequirements.Length; i++)
			{
				ConstructionRequirement constructionRequirement = buildPart.constructionRequirements[i];
				if (constructionRequirement == null)
				{
					continue;
				}
				RectTransform rectTransform = Object.Instantiate(requirementPrefab, base.transform);
				TMP_Text componentInChildren = rectTransform.GetComponentInChildren<TMP_Text>();
				Image componentInChildren2 = rectTransform.GetComponentInChildren<Image>();
				if (componentInChildren != null)
				{
					componentInChildren.text = constructionRequirement.amount.ToString();
				}
				if (componentInChildren2 != null)
				{
					componentInChildren2.sprite = GetMaterialSprite(constructionRequirement.req);
					LayoutElement component = componentInChildren2.GetComponent<LayoutElement>();
					if (componentInChildren2.sprite != null && component != null)
					{
						Vector2 vector = componentInChildren2.sprite.rect.size * spriteSizeMultiplier;
						component.preferredWidth = vector.x;
						component.preferredHeight = vector.y;
					}
				}
				_requirementInstances.Add(rectTransform);
				rectTransform.gameObject.SetActive(value: true);
			}
		}

		private void OnDisable()
		{
			DisplayConstructionRequirements(null);
		}

		private void ClearDisplay()
		{
			for (int i = 0; i < _requirementInstances.Count; i++)
			{
				if (_requirementInstances[i] != null)
				{
					Object.Destroy(_requirementInstances[i].gameObject);
				}
			}
			_requirementInstances.Clear();
		}

		public Sprite GetMaterialSprite(ConstructionMaterial material)
		{
			if (materialSprites == null || material < ConstructionMaterial.LOG || (int)material >= materialSprites.Count)
			{
				return null;
			}
			return materialSprites[(int)material];
		}
	}
}
