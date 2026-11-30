using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class BuildPartButton : MonoBehaviour
	{
		[SerializeField]
		private Button button;

		[SerializeField]
		private RawImage thumbnail;

		[SerializeField]
		private TMP_Text title;

		[SerializeField]
		private HorizontalLayoutGroup requirementsContainer;

		private readonly List<ConstructionRequirementUI> _requirementInstances = new List<ConstructionRequirementUI>();

		private BuildPart _buildPart;

		private Action<BuildPart> _onSelected;

		public void Initialize(BuildPart buildPart, ConstructionRequirementUI requirementPrefab, Action<BuildPart> onSelected)
		{
			_buildPart = buildPart;
			_onSelected = onSelected;
			SetInteractable(interactable: true);
			if (title != null)
			{
				title.text = ((buildPart != null) ? buildPart.displayName : string.Empty);
			}
			SetThumbnail((buildPart != null) ? buildPart.thumbnailAsset : null);
			ClearRequirements();
			if (buildPart != null && requirementPrefab != null && requirementsContainer != null && buildPart.constructionRequirements != null)
			{
				for (int i = 0; i < buildPart.constructionRequirements.Length; i++)
				{
					ConstructionRequirement constructionRequirement = buildPart.constructionRequirements[i];
					if (constructionRequirement != null)
					{
						ConstructionRequirementUI constructionRequirementUI = UnityEngine.Object.Instantiate(requirementPrefab, requirementsContainer.transform);
						Sprite icon = ((World.buildPartIcons != null) ? World.buildPartIcons.GetMaterialSprite(constructionRequirement.req) : null);
						constructionRequirementUI.Initialize(icon, constructionRequirement.amount);
						constructionRequirementUI.gameObject.SetActive(value: true);
						_requirementInstances.Add(constructionRequirementUI);
					}
				}
			}
			if (button != null)
			{
				button.onClick.RemoveListener(HandleClicked);
				button.onClick.AddListener(HandleClicked);
			}
		}

		public void SetInteractable(bool interactable)
		{
			if (button != null)
			{
				button.interactable = interactable;
			}
		}

		private void SetThumbnail(Texture2D texture)
		{
			if (!(thumbnail == null))
			{
				thumbnail.texture = ((texture != null && texture.width > 0 && texture.height > 0) ? texture : null);
			}
		}

		private void HandleClicked()
		{
			_onSelected?.Invoke(_buildPart);
		}

		private void ClearRequirements()
		{
			for (int i = 0; i < _requirementInstances.Count; i++)
			{
				if (_requirementInstances[i] != null)
				{
					UnityEngine.Object.Destroy(_requirementInstances[i].gameObject);
				}
			}
			_requirementInstances.Clear();
		}

		private void OnDestroy()
		{
			ClearRequirements();
		}
	}
}
