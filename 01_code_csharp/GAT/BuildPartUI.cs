using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class BuildPartUI : MonoBehaviour
	{
		[SerializeField]
		private GridLayoutGroup gridLayoutContainer;

		[SerializeField]
		private BuildPartButton buildPartButtonPrefab;

		[SerializeField]
		private ConstructionRequirementUI buildPartRequirementPrefab;

		[SerializeField]
		private AudioClip openMenuSound;

		private readonly List<BuildPartButton> _buttonInstances = new List<BuildPartButton>();

		private Action<BuildPart> _onSelected;

		public static bool IsOpen { get; private set; }

		private static bool IsBlueprintMenuTutorialActive
		{
			get
			{
				if (World.tutorialManager != null)
				{
					return World.tutorialManager.ActiveTutorial == TutorialEnum.BLUEPRINT_MENU;
				}
				return false;
			}
		}

		public event Action onBuildMenuOpened;

		public event Action<BuildPart> onBuildPartSelected;

		public void PickBuildPartFor(Action<BuildPart> onSelected)
		{
			_onSelected = onSelected;
			if (base.gameObject.activeSelf)
			{
				RebuildEntries();
			}
			else
			{
				base.gameObject.SetActive(value: true);
			}
			World.soundManager?.PlayOneShot(openMenuSound);
			onBuildMenuOpened?.Invoke();
		}

		public void Close()
		{
			_onSelected = null;
			if (base.gameObject.activeSelf)
			{
				base.gameObject.SetActive(value: false);
			}
		}

		private void OnEnable()
		{
			PlayerController.showCursor.Add(PlayerController.ReasonToShowCursor.BUILD_PART_UI);
			IsOpen = true;
			RebuildEntries();
		}

		private void OnDisable()
		{
			IsOpen = false;
			_onSelected = null;
			ClearEntries();
			PlayerController.showCursor.Remove(PlayerController.ReasonToShowCursor.BUILD_PART_UI);
		}

		private void RebuildEntries()
		{
			ClearEntries();
			if (gridLayoutContainer == null || buildPartButtonPrefab == null)
			{
				return;
			}
			IReadOnlyList<BuildPart> readOnlyList = ((World.buildPartManager != null) ? World.buildPartManager.BuildPartTemplates : null);
			if (readOnlyList == null)
			{
				return;
			}
			for (int i = 0; i < readOnlyList.Count; i++)
			{
				BuildPart buildPart = readOnlyList[i];
				if (!(buildPart == null) && !buildPart.hideFromBlueprintTool)
				{
					BuildPartButton buildPartButton = UnityEngine.Object.Instantiate(buildPartButtonPrefab, gridLayoutContainer.transform);
					buildPartButton.Initialize(buildPart, buildPartRequirementPrefab, HandleSelection);
					buildPartButton.SetInteractable(!IsBlueprintMenuTutorialActive || HasPlankRequirement(buildPart));
					buildPartButton.gameObject.SetActive(value: true);
					_buttonInstances.Add(buildPartButton);
				}
			}
		}

		private static bool HasPlankRequirement(BuildPart buildPart)
		{
			if (buildPart == null || buildPart.constructionRequirements == null)
			{
				return false;
			}
			for (int i = 0; i < buildPart.constructionRequirements.Length; i++)
			{
				ConstructionRequirement constructionRequirement = buildPart.constructionRequirements[i];
				if (constructionRequirement != null && constructionRequirement.req == ConstructionMaterial.PLANK)
				{
					return true;
				}
			}
			return false;
		}

		private void HandleSelection(BuildPart buildPart)
		{
			Action<BuildPart> onSelected = _onSelected;
			_onSelected = null;
			onBuildPartSelected?.Invoke(buildPart);
			onSelected?.Invoke(buildPart);
			Close();
		}

		private void ClearEntries()
		{
			for (int i = 0; i < _buttonInstances.Count; i++)
			{
				if (_buttonInstances[i] != null)
				{
					UnityEngine.Object.Destroy(_buttonInstances[i].gameObject);
				}
			}
			_buttonInstances.Clear();
		}
	}
}
