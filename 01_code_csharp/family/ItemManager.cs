using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace family
{
	public class ItemManager : MonoBehaviour
	{
		[SerializeField]
		private List<ItemManifest> itemManifests = new List<ItemManifest>();

		private List<RecipeManifest> recipeManifests = new List<RecipeManifest>();

		private List<ProcessManifest> processManifests = new List<ProcessManifest>();

		private Dictionary<string, Process> processes = new Dictionary<string, Process>();

		public static string itemsFolder => Path.Combine(GameFolder(), "Items");

		public event Action onProcessesChange;

		public event Action onItemsChanged;

		public void LoadItems(string manifestName)
		{
			string text = Path.Combine(itemsFolder, manifestName + "_items.txt");
			string text2 = Path.Combine(itemsFolder, manifestName + "_items.png");
			if (!File.Exists(text))
			{
				Debug.LogError("[ItemManager] Missing manifest file " + text);
				return;
			}
			if (!File.Exists(text2))
			{
				Debug.LogError("[ItemManager] Missing image file " + text2);
				return;
			}
			byte[] data = File.ReadAllBytes(text2);
			Texture2D texture2D = new Texture2D(2, 2);
			if (!texture2D.LoadImage(data))
			{
				Debug.LogError("[ItemManager] Failed to load image " + text2);
				return;
			}
			texture2D.name = manifestName;
			texture2D.filterMode = FilterMode.Point;
			string[] array = File.ReadAllLines(text);
			if (array.Length < 1)
			{
				Debug.LogError("[ItemManager] Manifest file " + text + " is empty");
				return;
			}
			if (!int.TryParse(array[0].Trim().TrimStart('#'), out var result))
			{
				Debug.LogError("[ItemManager] First line of manifest must be an integer (icon row count)");
				return;
			}
			if ((result & (result - 1)) != 0 || result <= 0)
			{
				Debug.LogError($"[ItemManager] Icon row count must be a power of 2, got {result}");
				return;
			}
			ItemManifest itemManifest = itemManifests.FirstOrDefault((ItemManifest m) => m.manifestName == manifestName);
			int num = -1;
			if (itemManifest != null)
			{
				num = itemManifests.IndexOf(itemManifest);
				itemManifest.texture = texture2D;
				itemManifest.items.Clear();
			}
			else
			{
				num = itemManifests.Count;
				itemManifest = new ItemManifest
				{
					manifestName = manifestName,
					texture = texture2D,
					rows = result
				};
				itemManifests.Add(itemManifest);
			}
			for (int num2 = 1; num2 < array.Length; num2++)
			{
				string text3 = array[num2].Trim();
				if (string.IsNullOrEmpty(text3) || text3.StartsWith("#"))
				{
					continue;
				}
				string[] array2 = text3.Split('=');
				if (array2.Length != 2)
				{
					Debug.LogWarning($"[ItemManager] Invalid line format at line {num2 + 1}: {text3}");
					continue;
				}
				if (!int.TryParse(array2[0].Trim(), out var result2))
				{
					Debug.LogWarning($"[ItemManager] Invalid icon index at line {num2 + 1}: {array2[0]}");
					continue;
				}
				string itemName = array2[1].Trim();
				if (itemManifest.items.Any((Item item2) => item2.name == itemName))
				{
					Debug.LogWarning($"[ItemManager] Duplicate item name '{itemName}' in manifest '{manifestName}' at line {num2 + 1}");
					continue;
				}
				Item item = new Item
				{
					name = itemName,
					manifestIndex = num,
					iconIndex = result2
				};
				itemManifest.items.Add(item);
			}
			Debug.Log($"[ItemManager] Successfully loaded manifest '{manifestName}' with {itemManifest.items.Count} items");
			onItemsChanged?.Invoke();
		}

		public static string GameFolder()
		{
			return Application.dataPath;
		}

		public List<ItemManifest> GetManifests()
		{
			return itemManifests;
		}

		public ItemManifest GetManifest(string manifestName)
		{
			return itemManifests.FirstOrDefault((ItemManifest m) => m.manifestName == manifestName);
		}

		public ItemManifest GetManifestByIndex(int index)
		{
			if (index < 0 || index >= itemManifests.Count)
			{
				return null;
			}
			return itemManifests[index];
		}

		public Item GetItemByName(string itemName)
		{
			foreach (ItemManifest itemManifest in itemManifests)
			{
				foreach (Item item in itemManifest.items)
				{
					if (item.name == itemName)
					{
						return item;
					}
				}
			}
			return null;
		}

		public List<Item> GetAllItemIslandRoots()
		{
			HashSet<Item> hashSet = new HashSet<Item>();
			List<Item> list = new List<Item>();
			foreach (ItemManifest itemManifest in itemManifests)
			{
				foreach (Item item2 in itemManifest.items)
				{
					if (hashSet.Contains(item2))
					{
						continue;
					}
					list.Add(item2);
					Stack<Item> stack = new Stack<Item>();
					stack.Push(item2);
					while (stack.Count > 0)
					{
						Item item = stack.Pop();
						if (hashSet.Contains(item))
						{
							continue;
						}
						hashSet.Add(item);
						foreach (Recipe recipeInput in item.recipeInputs)
						{
							foreach (ItemState output in recipeInput.outputs)
							{
								Item itemByName = GetItemByName(output.itemName);
								if (itemByName != null && !hashSet.Contains(itemByName))
								{
									stack.Push(itemByName);
								}
							}
						}
						foreach (Recipe recipeOutput in item.recipeOutputs)
						{
							foreach (ItemState input in recipeOutput.inputs)
							{
								Item itemByName2 = GetItemByName(input.itemName);
								if (itemByName2 != null && !hashSet.Contains(itemByName2))
								{
									stack.Push(itemByName2);
								}
							}
						}
					}
				}
			}
			return list;
		}

		public void LoadRecipes(string recipesName)
		{
			Debug.Log("[ItemManager] Loading recipes manifest '" + recipesName + "'");
			string text = Path.Combine(itemsFolder, recipesName + "_recipes.txt");
			if (!File.Exists(text))
			{
				Debug.LogError("[ItemManager] Missing recipes file " + text);
				return;
			}
			RecipeManifest recipeManifest = recipeManifests.FirstOrDefault((RecipeManifest m) => m.manifestName == recipesName);
			if (recipeManifest != null)
			{
				recipeManifests.IndexOf(recipeManifest);
				ClearRecipeManifest(recipeManifest);
			}
			else
			{
				_ = recipeManifests.Count;
				recipeManifest = new RecipeManifest
				{
					manifestName = recipesName
				};
				recipeManifests.Add(recipeManifest);
			}
			string[] array = File.ReadAllLines(text);
			int num = 0;
			string[] array2 = array;
			foreach (string obj in array2)
			{
				num++;
				string text2 = obj.Trim();
				if (string.IsNullOrEmpty(text2) || text2.StartsWith("#"))
				{
					continue;
				}
				try
				{
					Recipe recipe = ParseRecipeLine(text2);
					if (recipe == null)
					{
						Debug.LogWarning($"[ItemManager] Failed to parse recipe at line {num}: {text2}");
						continue;
					}
					List<Item> list = new List<Item>();
					bool flag = true;
					foreach (ItemState input in recipe.inputs)
					{
						Item itemByName = GetItemByName(input.itemName);
						if (itemByName == null)
						{
							Debug.LogError($"[ItemManager] Recipe input item '{input.itemName}' does not exist (line {num})");
							flag = false;
						}
						else
						{
							list.Add(itemByName);
						}
					}
					List<Item> list2 = new List<Item>();
					foreach (ItemState output in recipe.outputs)
					{
						Item itemByName2 = GetItemByName(output.itemName);
						if (itemByName2 == null)
						{
							Debug.LogError($"[ItemManager] Recipe output item '{output.itemName}' does not exist (line {num})");
							flag = false;
						}
						else
						{
							list2.Add(itemByName2);
						}
					}
					if (!flag)
					{
						Debug.LogError($"[ItemManager] Skipping invalid recipe at line {num}");
						continue;
					}
					recipeManifest.recipes.Add(recipe);
					foreach (Item item in list)
					{
						item.recipeInputs.Add(recipe);
					}
					foreach (Item item2 in list2)
					{
						item2.recipeOutputs.Add(recipe);
					}
				}
				catch (Exception arg)
				{
					Debug.LogError($"[ItemManager] Exception parsing recipe at line {num}: {text2}\n{arg}");
				}
			}
			Debug.Log($"[ItemManager] Successfully loaded recipe manifest '{recipesName}' with {recipeManifest.recipes.Count} recipes");
			onItemsChanged?.Invoke();
		}

		private Recipe ParseRecipeLine(string line)
		{
			string[] array = line.Split('=');
			if (array.Length != 3)
			{
				return null;
			}
			string text = array[0].Trim();
			if (string.IsNullOrEmpty(text))
			{
				return null;
			}
			string text2 = array[1].Trim();
			string text3 = array[2].Trim();
			Recipe recipe = new Recipe
			{
				process = text
			};
			string[] array2 = text2.Split('+');
			foreach (string text4 in array2)
			{
				ItemState itemState = ParseItemState(text4);
				if (itemState == null || string.IsNullOrEmpty(itemState.itemName))
				{
					return null;
				}
				recipe.inputs.Add(itemState);
			}
			array2 = text3.Split('+');
			foreach (string text5 in array2)
			{
				ItemState itemState2 = ParseItemState(text5);
				if (itemState2 == null || string.IsNullOrEmpty(itemState2.itemName))
				{
					return null;
				}
				recipe.outputs.Add(itemState2);
			}
			if (recipe.inputs.Count == 0 || recipe.outputs.Count == 0)
			{
				return null;
			}
			return recipe;
		}

		private ItemState ParseItemState(string text)
		{
			text = text.Trim();
			if (string.IsNullOrEmpty(text))
			{
				return null;
			}
			ItemState itemState = new ItemState();
			int num = text.IndexOf('(');
			if (num == -1)
			{
				itemState.itemName = text;
				return itemState;
			}
			string text2 = text.Substring(0, num).Trim();
			if (string.IsNullOrEmpty(text2))
			{
				return null;
			}
			int num2 = text.LastIndexOf(')');
			if (num2 == -1 || num2 <= num + 1)
			{
				return null;
			}
			string text3 = text.Substring(num + 1, num2 - num - 1);
			itemState.itemName = text2;
			if (!string.IsNullOrEmpty(text3))
			{
				string[] array = text3.Split(',');
				for (int i = 0; i < array.Length; i++)
				{
					string[] array2 = array[i].Split('=');
					if (array2.Length == 2)
					{
						string text4 = array2[0].Trim();
						string value = array2[1].Trim();
						if (!string.IsNullOrEmpty(text4))
						{
							itemState.states[text4] = value;
						}
					}
				}
			}
			return itemState;
		}

		private void ClearRecipeManifest(RecipeManifest manifestToRemove)
		{
			if (manifestToRemove == null || manifestToRemove.recipes == null)
			{
				return;
			}
			foreach (Recipe recipe in manifestToRemove.recipes)
			{
				if (recipe?.outputs == null)
				{
					continue;
				}
				foreach (ItemState input in recipe.inputs)
				{
					Item itemByName = GetItemByName(input.itemName);
					if (itemByName != null && itemByName.recipeInputs != null)
					{
						itemByName.recipeInputs.RemoveAll((Recipe r) => r == recipe);
					}
				}
				foreach (ItemState output in recipe.outputs)
				{
					Item itemByName2 = GetItemByName(output.itemName);
					if (itemByName2 != null && itemByName2.recipeOutputs != null)
					{
						itemByName2.recipeOutputs.RemoveAll((Recipe r) => r == recipe);
					}
				}
			}
			manifestToRemove.recipes.Clear();
		}

		public void LoadProcesses(string manifestName)
		{
			Debug.Log("[ItemManager] Loading processes manifest '" + manifestName + "'");
			string text = Path.Combine(itemsFolder, manifestName + "_processes.txt");
			string text2 = Path.Combine(itemsFolder, manifestName + "_processes.png");
			if (!File.Exists(text))
			{
				Debug.LogError("[ItemManager] Missing processes file " + text);
				return;
			}
			if (File.Exists(text2))
			{
				Debug.LogWarning("[ItemManager] Processes manifest image file " + text2 + " is not used and will be ignored.");
				return;
			}
			string[] array = File.ReadAllLines(text);
			if (array.Length < 1)
			{
				Debug.LogError("[ItemManager] Manifest file " + text + " is empty");
				return;
			}
			if (!int.TryParse(array[0].Trim().TrimStart('#'), out var result))
			{
				Debug.LogError("[ItemManager] First line of manifest must be an integer (icon row count)");
				return;
			}
			byte[] data = File.ReadAllBytes(text2);
			Texture2D texture2D = new Texture2D(2, 2);
			if (!texture2D.LoadImage(data))
			{
				Debug.LogError("[ItemManager] Failed to load image " + text2);
				return;
			}
			texture2D.name = manifestName;
			texture2D.filterMode = FilterMode.Point;
			ProcessManifest processManifest = new ProcessManifest
			{
				manifestName = manifestName,
				texture = texture2D,
				rows = result
			};
			int num = 0;
			string[] array2 = array;
			foreach (string text3 in array2)
			{
				num++;
				string text4 = text3.Trim();
				if (string.IsNullOrEmpty(text4) || text4.StartsWith("#") || text4.StartsWith("//"))
				{
					continue;
				}
				int num2 = text4.IndexOf(',');
				if (num2 <= 0 || num2 >= text4.Length - 1)
				{
					Debug.LogError($"[ItemManager] Invalid process format in {text} at line {num}: '{text3}'. Expected: icon_index,line_index=process_name");
					continue;
				}
				string text5 = text4.Substring(0, num2).Trim();
				if (!int.TryParse(text5, out var result2))
				{
					Debug.LogError($"[ItemManager] Cannot parse line index in {text} at line {num}: '{text5}'");
					continue;
				}
				int num3 = text4.IndexOf('=');
				if (num3 <= 0 || num3 >= text4.Length - 1)
				{
					Debug.LogError($"[ItemManager] Invalid process format in {text} at line {num}: '{text3}'. Expected: icon_index,line_index=process_name");
					continue;
				}
				string text6 = text4.Substring(0, num3).Trim();
				string text7 = text4.Substring(num3 + 1).Trim();
				if (!int.TryParse(text6, out var result3))
				{
					Debug.LogError($"[ItemManager] Cannot parse line icon index in {text} at line {num}: '{text6}' for process '{text7}'");
				}
				else if (string.IsNullOrEmpty(text7))
				{
					Debug.LogError($"[ItemManager] Empty process name in {text} at line {num}");
				}
				else if (processes.ContainsKey(text7))
				{
					Debug.LogError("[ItemManager] Duplicate process '" + text7 + "' in " + manifestName + ".processes. Skipping duplicate.");
				}
				else
				{
					processManifest.processes.Add(new Process
					{
						name = text7,
						manifestIndex = processManifests.Count,
						iconIndex = result3,
						lineIndex = result2
					});
				}
			}
			processManifests.Add(processManifest);
			Debug.Log($"[ItemManager] Successfully loaded {processes.Count} process(es) from '{manifestName}.processes'");
			onProcessesChange?.Invoke();
		}

		public Process GetProcess(string processName)
		{
			if (string.IsNullOrEmpty(processName))
			{
				return null;
			}
			processes.TryGetValue(processName, out var value);
			return value;
		}
	}
}
