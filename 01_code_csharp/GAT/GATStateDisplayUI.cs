using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace GAT
{
	public class GATStateDisplayUI : MonoBehaviour, IRunOvernight
	{
		[SerializeField]
		private Transform entriesContainer;

		[SerializeField]
		private GATStateDisplayEntry entryPrefab;

		[SerializeField]
		private Sprite sleepingThumbnail;

		[SerializeField]
		private AudioGroup hungerVictoryAudioGroup;

		[SerializeField]
		private AudioGroup sleepingVictorAudioGroup;

		[SerializeField]
		private GATHungerBehavior hungerBehavior;

		[SerializeField]
		private TMP_Text totalCountText;

		private readonly HashSet<Handle> _sleepingPlayerHandles = new HashSet<Handle>();

		private GATStateDisplayEntry _hungerEntry;

		private GATStateDisplayEntry _sleepingEntry;

		private int _hungryTotal;

		private bool _hungryCountRequestPending;

		private bool _hungryCountRefreshQueued;

		private int _hungryCountRequestVersion;

		private int _totalPlayerCount;

		private int _agentsNotSleepingCount;

		private bool _hungerCompletionShown;

		private bool _sleepingCompletionShown;

		public event Action<int> onAgentsNotSleepingCountChanged;

		public int GetAgentsNotSleepingCount()
		{
			return _agentsNotSleepingCount;
		}

		public int GetHungryCount()
		{
			return _hungryTotal;
		}

		private void OnEnable()
		{
			if (hungerBehavior != null)
			{
				hungerBehavior.onHungerIncreased += RequestHungryCount;
				hungerBehavior.onDrinkSucceeded += RequestHungryCount;
				hungerBehavior.onHungerTypeChanged += RefreshDisplay;
			}
			if (World.gatUtilities != null)
			{
				World.gatUtilities.onHungerChanged += OnHungerChanged;
			}
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onGATInstanceCountChanged += RefreshTotalPlayerCount;
			}
			GATStation.onStationAssignmentChange += OnStationAssignmentChange;
			RefreshTotalPlayerCount();
			RequestHungryCount();
		}

		private void OnDisable()
		{
			if (hungerBehavior != null)
			{
				hungerBehavior.onHungerIncreased -= RequestHungryCount;
				hungerBehavior.onDrinkSucceeded -= RequestHungryCount;
				hungerBehavior.onHungerTypeChanged -= RefreshDisplay;
				_hungryCountRequestVersion++;
			}
			if (World.gatUtilities != null)
			{
				World.gatUtilities.onHungerChanged -= OnHungerChanged;
			}
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onGATInstanceCountChanged -= RefreshTotalPlayerCount;
			}
			GATStation.onStationAssignmentChange -= OnStationAssignmentChange;
			_hungryTotal = 0;
			_hungryCountRequestPending = false;
			_hungryCountRefreshQueued = false;
			_sleepingPlayerHandles.Clear();
			_totalPlayerCount = 0;
			_agentsNotSleepingCount = 0;
			_hungerCompletionShown = false;
			_sleepingCompletionShown = false;
			ClearEntries();
		}

		public void RunOvernight()
		{
			_hungerCompletionShown = false;
			_sleepingCompletionShown = false;
			ClearEntries();
			RequestHungryCount();
		}

		private void RequestHungryCount()
		{
			if (hungerBehavior == null)
			{
				return;
			}
			if (_hungryCountRequestPending)
			{
				_hungryCountRefreshQueued = true;
				return;
			}
			GATHungerBehavior behavior = hungerBehavior;
			int requestVersion = _hungryCountRequestVersion;
			_hungryCountRequestPending = true;
			behavior.GetHungryInstanceCount(Faction.PLAYER, (uint count) =>
			{
				if (!(hungerBehavior != behavior) && requestVersion == _hungryCountRequestVersion)
				{
					_hungryCountRequestPending = false;
					_hungryTotal = (int)((count > int.MaxValue) ? int.MaxValue : count);
					RefreshDisplay();
					if (_hungryCountRefreshQueued)
					{
						_hungryCountRefreshQueued = false;
						RequestHungryCount();
					}
				}
			});
		}

		private void OnHungerChanged(GATUtilities.InfoDeltaResult result)
		{
			if (result.requestSucceeded && result.faction == Faction.PLAYER)
			{
				RequestHungryCount();
			}
		}

		private void OnStationAssignmentChange(Handle handle, Template template)
		{
			if (template == null || template.faction != Faction.PLAYER)
			{
				RemoveSleepingHandle(handle);
				RefreshDisplay();
			}
			else if (!(World.gatStationManager != null) || !World.gatStationManager.IsHandleAssignedToSleepingStation(handle))
			{
				RemoveSleepingHandle(handle);
				RefreshDisplay();
			}
			else
			{
				_sleepingPlayerHandles.Add(handle);
				RefreshDisplay();
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			RemoveSleepingHandle(handle);
			RequestHungryCount();
			RefreshDisplay();
		}

		private void RemoveSleepingHandle(Handle handle)
		{
			_sleepingPlayerHandles.Remove(handle);
		}

		private void RefreshTotalPlayerCount()
		{
			_totalPlayerCount = 0;
			Template template = World.commandService?.CommandTemplate;
			if (World.gat != null && template != null)
			{
				int templateIndex = World.gat.GetTemplateIndex(template);
				IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
				if (templateIndex >= 0 && templateIndex < templateEntries.Count)
				{
					_totalPlayerCount = Mathf.Max(0, templateEntries[templateIndex].count);
				}
			}
			RequestHungryCount();
		}

		private void RefreshDisplay()
		{
			if (totalCountText != null)
			{
				totalCountText.text = $"{_totalPlayerCount} Children";
			}
			int num = ((World.gatStationManager != null) ? World.gatStationManager.GetSleepingInstanceCount(Faction.PLAYER) : _sleepingPlayerHandles.Count);
			int num2 = Mathf.Max(0, _totalPlayerCount - num);
			if (num2 != _agentsNotSleepingCount)
			{
				_agentsNotSleepingCount = num2;
				onAgentsNotSleepingCountChanged?.Invoke(_agentsNotSleepingCount);
			}
			Sprite thumbnail = ((!(hungerBehavior != null)) ? null : hungerBehavior.CurrentHungerTypeInfo?.icon);
			UpdateEntry(ref _hungerEntry, thumbnail, _hungryTotal, hungerVictoryAudioGroup, ref _hungerCompletionShown);
			if (num > 0)
			{
				UpdateEntry(ref _sleepingEntry, sleepingThumbnail, _agentsNotSleepingCount, sleepingVictorAudioGroup, ref _sleepingCompletionShown, createEntryWhenComplete: true);
			}
			else
			{
				HideEntry(_sleepingEntry);
			}
		}

		private void UpdateEntry(ref GATStateDisplayEntry entry, Sprite thumbnail, int current, AudioGroup victoryAudioGroup, ref bool completionShown, bool createEntryWhenComplete = false)
		{
			if (current <= 0)
			{
				if (entry == null)
				{
					if (!createEntryWhenComplete || entryPrefab == null)
					{
						return;
					}
					Transform parent = ((entriesContainer != null) ? entriesContainer : base.transform);
					entry = UnityEngine.Object.Instantiate(entryPrefab, parent);
				}
				entry.SetDisplay(thumbnail, 0);
				entry.gameObject.SetActive(value: true);
				if (!completionShown)
				{
					completionShown = true;
					if (victoryAudioGroup != null)
					{
						World.soundManager?.PlayAudioGroup(victoryAudioGroup);
					}
				}
				return;
			}
			completionShown = false;
			if (entry == null)
			{
				if (entryPrefab == null)
				{
					return;
				}
				Transform parent2 = ((entriesContainer != null) ? entriesContainer : base.transform);
				entry = UnityEngine.Object.Instantiate(entryPrefab, parent2);
			}
			entry.SetDisplay(thumbnail, current);
			entry.gameObject.SetActive(value: true);
		}

		private void HideEntry(GATStateDisplayEntry entry)
		{
			if (entry != null)
			{
				entry.gameObject.SetActive(value: false);
			}
		}

		private void ClearEntries()
		{
			if (_hungerEntry != null)
			{
				UnityEngine.Object.Destroy(_hungerEntry.gameObject);
			}
			if (_sleepingEntry != null)
			{
				UnityEngine.Object.Destroy(_sleepingEntry.gameObject);
			}
			_hungerEntry = null;
			_sleepingEntry = null;
		}
	}
}
