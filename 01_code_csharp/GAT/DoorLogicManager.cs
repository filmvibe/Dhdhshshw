using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class DoorLogicManager : LogicManagerBase
	{
		private readonly struct DoorTransition
		{
			public readonly BuildPart replacement;

			public readonly BuildPart noDoorState;

			public readonly DoorAnimation animationPrefab;

			public readonly AudioGroup audioGroup;

			public readonly bool opening;

			public DoorTransition(BuildPart replacement, BuildPart noDoorState, DoorAnimation animationPrefab, AudioGroup audioGroup, bool opening)
			{
				this.replacement = replacement;
				this.noDoorState = noDoorState;
				this.animationPrefab = animationPrefab;
				this.audioGroup = audioGroup;
				this.opening = opening;
			}
		}

		[SerializeField]
		private DoorBuildPartPair[] pairs;

		private readonly Dictionary<BuildPart, DoorTransition> transitionByState = new Dictionary<BuildPart, DoorTransition>();

		private readonly Dictionary<BuildPartManager.BuildPartTransitionToken, DoorAnimation> activeAnimations = new Dictionary<BuildPartManager.BuildPartTransitionToken, DoorAnimation>();

		private BuildPartManager subscribedBuildPartManager;

		public override bool ShowInteractCrosshair => true;

		private void Awake()
		{
			RebuildCounterpartLookup();
		}

		private void OnEnable()
		{
			RebuildCounterpartLookup();
			SubscribeToBuildPartManager();
		}

		private void Start()
		{
			SubscribeToBuildPartManager();
		}

		private void OnDisable()
		{
			UnsubscribeFromBuildPartManager();
		}

		private void OnDestroy()
		{
			UnsubscribeFromBuildPartManager();
			ClearActiveAnimations();
		}

		public override void OnPrimary(LogicData data)
		{
			if (World.buildPartManager == null || data == null)
			{
				return;
			}
			BuildPartManager buildPartManager = World.buildPartManager;
			if (!buildPartManager.TryGetBuildPart(data, out var buildPart, out var gridPos, out var rotation) || !transitionByState.TryGetValue(buildPart, out var value))
			{
				return;
			}
			if (value.noDoorState == null || value.animationPrefab == null)
			{
				if (buildPartManager.TryReplaceBuildPart(data, value.replacement))
				{
					World.soundManager?.PlayAudioGroup(gridPos, value.audioGroup);
				}
				return;
			}
			Quaternion rotation2 = Quaternion.Euler(0f, 90f * (float)rotation, 0f);
			DoorAnimation doorAnimation = Object.Instantiate(value.animationPrefab, gridPos, rotation2, base.transform);
			doorAnimation.gameObject.SetActive(value: false);
			if (!buildPartManager.TryBeginBuildPartTransition(data, value.noDoorState, value.replacement, out var token))
			{
				Object.Destroy(doorAnimation.gameObject);
				return;
			}
			activeAnimations.Add(token, doorAnimation);
			World.soundManager?.PlayAudioGroup(gridPos, value.audioGroup);
			doorAnimation.gameObject.SetActive(value: true);
			doorAnimation.Play(value.opening, () =>
			{
				CompleteTransition(token);
			});
		}

		private void CompleteTransition(BuildPartManager.BuildPartTransitionToken token)
		{
			if (activeAnimations.TryGetValue(token, out var value))
			{
				activeAnimations.Remove(token);
				World.buildPartManager?.TryCompleteBuildPartTransition(token);
				if (value != null)
				{
					Object.Destroy(value.gameObject);
				}
			}
		}

		private void SubscribeToBuildPartManager()
		{
			BuildPartManager buildPartManager = World.buildPartManager;
			if (!(subscribedBuildPartManager == buildPartManager))
			{
				UnsubscribeFromBuildPartManager();
				subscribedBuildPartManager = buildPartManager;
				if (subscribedBuildPartManager != null)
				{
					subscribedBuildPartManager.onTransientBuildPartTransitionsCleared += ClearActiveAnimations;
				}
			}
		}

		private void UnsubscribeFromBuildPartManager()
		{
			if (subscribedBuildPartManager != null)
			{
				subscribedBuildPartManager.onTransientBuildPartTransitionsCleared -= ClearActiveAnimations;
			}
			subscribedBuildPartManager = null;
		}

		private void ClearActiveAnimations()
		{
			foreach (DoorAnimation value in activeAnimations.Values)
			{
				if (value != null)
				{
					Object.Destroy(value.gameObject);
				}
			}
			activeAnimations.Clear();
		}

		private void RebuildCounterpartLookup()
		{
			transitionByState.Clear();
			if (pairs == null)
			{
				return;
			}
			for (int i = 0; i < pairs.Length; i++)
			{
				DoorBuildPartPair doorBuildPartPair = pairs[i];
				if (doorBuildPartPair != null && !(doorBuildPartPair.closedState == null) && !(doorBuildPartPair.openState == null) && !(doorBuildPartPair.closedState == doorBuildPartPair.openState) && !transitionByState.ContainsKey(doorBuildPartPair.closedState) && !transitionByState.ContainsKey(doorBuildPartPair.openState))
				{
					transitionByState.Add(doorBuildPartPair.closedState, new DoorTransition(doorBuildPartPair.openState, doorBuildPartPair.noDoorState, doorBuildPartPair.animationPrefab, doorBuildPartPair.openAudioGroup, opening: true));
					transitionByState.Add(doorBuildPartPair.openState, new DoorTransition(doorBuildPartPair.closedState, doorBuildPartPair.noDoorState, doorBuildPartPair.animationPrefab, doorBuildPartPair.closeAudioGroup, opening: false));
				}
			}
		}
	}
}
