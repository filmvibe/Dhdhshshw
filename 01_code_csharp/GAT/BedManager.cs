using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class BedManager : LogicManagerBase
	{
		[SerializeField]
		private float sleepTime = 14f;

		[SerializeField]
		private GameObject missingChildPrefab;

		[SerializeField]
		private GameObject hungryChildPrefab;

		[SerializeField]
		private GameObject angryPrefab;

		[SerializeField]
		private GameObject happyChildPrefab;

		private bool waitingForSleepConfirmation;

		private bool sleepTransitionPending;

		private void OnEnable()
		{
			if (World.stateDisplayUI != null)
			{
				World.stateDisplayUI.onAgentsNotSleepingCountChanged += OnAgentsNotSleepingCountChanged;
			}
		}

		private void OnDisable()
		{
			if (World.stateDisplayUI != null)
			{
				World.stateDisplayUI.onAgentsNotSleepingCountChanged -= OnAgentsNotSleepingCountChanged;
			}
			waitingForSleepConfirmation = false;
		}

		public override void OnPrimary(LogicData data)
		{
			DayManager dayManager = World.dayManager;
			if (!(dayManager == null) && !(World.promptUI == null) && !sleepTransitionPending)
			{
				bool flag = dayManager.CurrentTimeOfDay > sleepTime;
				World.promptUI.Prompt(!flag, flag ? "Sleep?" : "Still early in the day, sleep?", OnSleepPromptConsent);
			}
		}

		private void OnAgentsNotSleepingCountChanged(int agentsNotSleeping)
		{
			if (waitingForSleepConfirmation && !(World.promptUI == null) && World.promptUI.IsShowing)
			{
				if (agentsNotSleeping <= 0)
				{
					waitingForSleepConfirmation = false;
					World.promptUI.Consent(consent: true);
				}
				else
				{
					World.promptUI.SetCurrentMessage($"{agentsNotSleeping} are not sleeping yet, continue?");
				}
			}
		}

		private void OnSleepPromptConsent(bool consent)
		{
			if (consent)
			{
				int agentsNotSleepingCount = GetAgentsNotSleepingCount();
				if (agentsNotSleepingCount <= 0)
				{
					BeginSleep();
					return;
				}
				waitingForSleepConfirmation = true;
				World.promptUI.Prompt(alert: true, $"{agentsNotSleepingCount} are not sleeping yet, continue?", OnSleepConfirmationConsent);
			}
		}

		private void OnSleepConfirmationConsent(bool consent)
		{
			waitingForSleepConfirmation = false;
			if (consent)
			{
				BeginSleep();
			}
		}

		private int GetAgentsNotSleepingCount()
		{
			if (!(World.stateDisplayUI == null))
			{
				return World.stateDisplayUI.GetAgentsNotSleepingCount();
			}
			return 0;
		}

		private void BeginSleep()
		{
			if (!sleepTransitionPending)
			{
				sleepTransitionPending = true;
				if (World.fadeUI == null)
				{
					OnSleepFadeToBlackComplete();
				}
				else
				{
					World.fadeUI.FadeToBlack(OnSleepFadeToBlackComplete);
				}
			}
		}

		private void OnSleepFadeToBlackComplete()
		{
			World.dayManager?.SetDaytimeTarget(day: true, instant: true);
			World.dayManager?.SetDaytimeTarget(day: false);
			if (World.fadeUI == null)
			{
				PlaySleepMovies(CompleteSleepFadeToBlack);
				return;
			}
			World.fadeUI.Wait(() =>
			{
				PlaySleepMovies(CompleteSleepFadeToBlack);
			});
		}

		private void PlaySleepMovies(Action onComplete)
		{
			bool flag = GetAgentsNotSleepingCount() > 0;
			bool num = World.stateDisplayUI != null && World.stateDisplayUI.GetHungryCount() > 0;
			List<GameObject> list = new List<GameObject>();
			if (flag)
			{
				list.Add(missingChildPrefab);
			}
			if (num)
			{
				list.Add(hungryChildPrefab);
			}
			if (list.Count == 0)
			{
				list.Add(happyChildPrefab);
			}
			else
			{
				list.Add(angryPrefab);
			}
			PlayMovies(list, onComplete);
		}

		private void PlayMovies(IReadOnlyList<GameObject> moviePrefabs, Action onComplete)
		{
			Movie2DManager movie2DManager = World.movie2DManager;
			if (movie2DManager == null)
			{
				onComplete?.Invoke();
			}
			else
			{
				movie2DManager.PlayMovies(moviePrefabs, onComplete);
			}
		}

		private void CompleteSleepFadeToBlack()
		{
			bool flag = GetAgentsNotSleepingCount() > 0;
			bool flag2 = World.stateDisplayUI != null && World.stateDisplayUI.GetHungryCount() > 0;
			if (World.singleplayer != null && !flag && !flag2)
			{
				World.singleplayer.GrowChildren(WaitBeforeFadeFromBlack);
			}
			else
			{
				WaitBeforeFadeFromBlack();
			}
		}

		private void WaitBeforeFadeFromBlack()
		{
			if (World.fadeUI == null)
			{
				BeginSleepFadeFromBlack();
			}
			else
			{
				World.fadeUI.WaitBeforeFadeFromBlack(BeginSleepFadeFromBlack);
			}
		}

		private void BeginSleepFadeFromBlack()
		{
			World.dayManager?.SetDaytimeTarget(day: false, instant: true);
			if (World.fadeUI == null)
			{
				CompleteSleepFadeFromBlack();
			}
			else
			{
				World.fadeUI.FadeFromBlack(CompleteSleepFadeFromBlack);
			}
		}

		private void CompleteSleepFadeFromBlack()
		{
			World.commandService?.StopAllGATStations();
			sleepTransitionPending = false;
			if (World.singleplayer.GetCurrentChildCount() <= 600)
			{
				return;
			}
			World.promptUI.Prompt(alert: true, "You've reached the end of the Episode! Continue?", (bool consent) =>
			{
				if (!consent)
				{
					Application.Quit();
				}
			});
		}
	}
}
