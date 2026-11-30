using System;
using System.Collections.Generic;
using System.Linq;
using GAT;
using UnityEngine;

namespace family
{
	public class ItemSearch : MonoBehaviour
	{
		[SerializeField]
		private ItemManager m_itemManager;

		[SerializeField]
		private RecipeViewer m_recipeViewer;

		[SerializeField]
		private string defaultLoadManifest = "base";

		[SerializeField]
		private RectTransform entryContainer;

		[SerializeField]
		private PrefabPool entryPool;

		[SerializeField]
		private string defaultViewItemRecipes = "water";

		private List<Item> foundEntries = new List<Item>();

		public ItemManager itemManager => m_itemManager;

		public RecipeViewer recipeViewer => m_recipeViewer;

		private void Start()
		{
			if (itemManager == null)
			{
				Debug.LogError("[ItemSearch] ItemManager component not found on this GameObject");
				return;
			}
			itemManager.LoadItems(defaultLoadManifest);
			itemManager.LoadRecipes(defaultLoadManifest);
			itemManager.LoadProcesses(defaultLoadManifest);
			itemManager.onItemsChanged += OnManifestChanged;
			OnManifestChanged();
		}

		private void OnDestroy()
		{
			if (itemManager != null)
			{
				itemManager.onItemsChanged -= OnManifestChanged;
			}
		}

		private void OnManifestChanged()
		{
			OnInputFieldChanged("");
		}

		public void ClearSearchEntries()
		{
			foreach (Transform item in entryContainer.transform)
			{
				item.gameObject.SetActive(value: false);
			}
		}

		public void OnInputFieldChanged(string searchText)
		{
			if (itemManager == null)
			{
				Debug.LogError("[ItemSearch] ItemManager is null");
				return;
			}
			foundEntries.Clear();
			List<ItemManifest> manifests = itemManager.GetManifests();
			if (string.IsNullOrEmpty(searchText))
			{
				foreach (ItemManifest item in manifests)
				{
					foundEntries.AddRange(item.items);
				}
			}
			else
			{
				foreach (ItemManifest item2 in manifests)
				{
					foundEntries.AddRange(item2.items.Where((Item item) => item.name.Contains(searchText, StringComparison.OrdinalIgnoreCase)));
				}
			}
			ClearSearchEntries();
			Debug.Log($"[ItemSearch] Found {foundEntries.Count} entries matching '{searchText}'");
			foreach (Item foundEntry in foundEntries)
			{
				ItemEntry component = entryPool.GetNext().GetComponent<ItemEntry>();
				component.transform.SetParent(entryContainer, worldPositionStays: false);
				component.Initialize(itemManager, foundEntry, recipeViewer.ViewItemRecipes);
			}
			ViewDefaultItem();
		}

		private void OnValidate()
		{
			if (!World.isShuttingDown && itemManager != null && recipeViewer != null)
			{
				recipeViewer?.ViewItemRecipes(itemManager.GetItemByName(defaultViewItemRecipes));
			}
		}

		private void ViewDefaultItem()
		{
			Item itemByName = itemManager.GetItemByName(defaultViewItemRecipes);
			if (itemByName != null)
			{
				recipeViewer?.ViewItemRecipes(itemByName);
			}
			else
			{
				Debug.LogError("[ItemSearch] Default view item '" + defaultViewItemRecipes + "' not found in ItemManager");
			}
		}
	}
}
