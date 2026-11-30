using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

namespace family
{
	public class RecipeViewer : MonoBehaviour
	{
		[SerializeField]
		private ItemManager m_itemManager;

		[SerializeField]
		private RectTransform recipeNodeEntriesContainer;

		[SerializeField]
		private PrefabPool recipeNodeEntryPool;

		[SerializeField]
		private UILineRenderer recipeConnectionLineRenderer;

		[SerializeField]
		private RectTransform recipeViewport;

		[SerializeField]
		private EventTrigger recipeDragArea;

		[SerializeField]
		private float cameraViewportLerpSpeed = 10f;

		[Header("Organization Settings")]
		[SerializeField]
		private float radius = 150f;

		[Range(0f, MathF.PI)]
		[SerializeField]
		private float angleBreathe = MathF.PI * 3f / 4f;

		[Range(1f, 4f)]
		[SerializeField]
		private int branchDepthFadeStart = 2;

		[Range(1f, 4f)]
		[SerializeField]
		private int branchDepthFadeLength = 2;

		[SerializeField]
		private int constraintIterations = 10;

		private Item currentViewTarget;

		private Vector2 recipeViewportTargetCameraPos;

		private Dictionary<Item, RecipeNodeEntry> activeRecipeNodes = new Dictionary<Item, RecipeNodeEntry>();

		private Queue<RecipeNodeEntry> traversalQueue = new Queue<RecipeNodeEntry>();

		private Dictionary<Item, Vector2> nodePositions = new Dictionary<Item, Vector2>();

		public ItemManager itemManager => m_itemManager;

		private RectTransform recipeDragAreaRectTransform => recipeDragArea.transform as RectTransform;

		private void Start()
		{
			if (recipeViewport.anchorMin == Vector2.zero && recipeViewport.anchorMax == Vector2.one)
			{
				Debug.LogError("[RecipeViewer] recipeViewport RectTransform is set to stretch with parent. This may cause issues with viewport dragging.");
			}
			if ((bool)recipeDragArea)
			{
				Tools.CreateHitzoneListener(recipeDragArea, EventTriggerType.Drag, DragRecipeViewport);
				Tools.CreateHitzoneListener(recipeDragArea, EventTriggerType.Scroll, ZoomRecipeViewport);
			}
			else
			{
				Debug.LogError("[RecipeViewer] recipeDragArea is not assigned.");
			}
		}

		private void OnValidate()
		{
			if (Application.isPlaying)
			{
				RefreshCurrentView();
			}
		}

		private void RefreshCurrentView()
		{
			RecalculateItemPositions();
			ClearRecipeNodeEntries();
			ViewItemRecipes(currentViewTarget);
		}

		private void OnEnable()
		{
			itemManager.onItemsChanged += RecalculateItemPositions;
			RecalculateItemPositions();
		}

		private void OnDisable()
		{
			itemManager.onItemsChanged -= RecalculateItemPositions;
		}

		private void Update()
		{
			Vector2 anchoredPosition = Vector2.Lerp(recipeViewport.anchoredPosition, recipeViewportTargetCameraPos, Time.deltaTime * cameraViewportLerpSpeed);
			recipeViewport.anchoredPosition = anchoredPosition;
		}

		public void DragRecipeViewport(BaseEventData data)
		{
			if (data is PointerEventData pointerEventData)
			{
				recipeViewportTargetCameraPos += pointerEventData.delta;
			}
		}

		private void ZoomRecipeViewport(BaseEventData data)
		{
			if (data is PointerEventData pointerEventData && RectTransformUtility.RectangleContainsScreenPoint(recipeDragAreaRectTransform, pointerEventData.position, pointerEventData.pressEventCamera))
			{
				float num = ((pointerEventData.scrollDelta.y > 0f) ? 1.1f : 0.9f);
				if (RectTransformUtility.ScreenPointToLocalPointInRectangle(recipeDragAreaRectTransform, pointerEventData.position, pointerEventData.pressEventCamera, out var localPoint))
				{
					float x = recipeViewport.localScale.x;
					float num2 = Mathf.Clamp(x * num, 0.2f, 5f);
					Vector2 vector = localPoint - recipeViewport.anchoredPosition;
					recipeViewport.localScale = Vector3.one * num2;
					Vector2 vector2 = vector * (num2 / x) - vector;
					recipeViewportTargetCameraPos -= vector2;
					recipeViewport.anchoredPosition -= vector2;
				}
			}
		}

		public void ViewItemRecipes(Item item)
		{
			Debug.Log("[RecipeViewer] Viewing recipes for item: " + item?.name);
			if (item == null)
			{
				return;
			}
			currentViewTarget = item;
			if (!activeRecipeNodes.TryGetValue(item, out var value))
			{
				ClearRecipeNodeEntries();
				value = CreateRecipeNodeEntry(item);
				recipeViewportTargetCameraPos = -value.transform.localPosition;
			}
			foreach (RecipeNodeEntry value2 in activeRecipeNodes.Values)
			{
				value2.ResetTraversalState();
			}
			traversalQueue.Clear();
			traversalQueue.Enqueue(value);
			value.SetTraversalState(this, 0);
			while (traversalQueue.Count > 0)
			{
				RecipeNodeEntry recipeNodeEntry = traversalQueue.Dequeue();
				recipeNodeEntry.MarkAsTraversed();
				TraverseNodeEntry(recipeNodeEntry);
			}
			foreach (KeyValuePair<Item, RecipeNodeEntry> item2 in activeRecipeNodes.Where((KeyValuePair<Item, RecipeNodeEntry> pair) => pair.Value.outOfRange || !pair.Value.traversed).ToList())
			{
				DestroyRecipeNodeEntry(item2.Value);
				activeRecipeNodes.Remove(item2.Key);
			}
			RefreshAllConnectionColors();
		}

		public void ClearRecipeNodeEntries()
		{
			foreach (Transform item in recipeNodeEntriesContainer.transform)
			{
				item.gameObject.SetActive(value: false);
			}
			recipeConnectionLineRenderer.Clear();
			activeRecipeNodes.Clear();
		}

		private void TraverseNodeEntry(RecipeNodeEntry node)
		{
			List<Item> list = new List<Item>();
			int num = 0;
			foreach (Recipe recipeInput in node.item.recipeInputs)
			{
				foreach (ItemState output in recipeInput.outputs)
				{
					Item itemByName = itemManager.GetItemByName(output.itemName);
					if (itemByName != null && !list.Contains(itemByName))
					{
						list.Add(itemByName);
					}
				}
			}
			num = list.Count;
			foreach (Recipe recipeOutput in node.item.recipeOutputs)
			{
				foreach (ItemState input in recipeOutput.inputs)
				{
					Item itemByName2 = itemManager.GetItemByName(input.itemName);
					if (itemByName2 != null && !list.Contains(itemByName2))
					{
						list.Add(itemByName2);
					}
				}
			}
			foreach (Item item in list)
			{
				if (!activeRecipeNodes.ContainsKey(item))
				{
					CreateRecipeNodeEntry(item);
				}
			}
			if (node.outOfRange)
			{
				return;
			}
			for (int i = 0; i < list.Count; i++)
			{
				Item key = list[i];
				RecipeNodeEntry recipeNodeEntry = activeRecipeNodes[key];
				bool isInput = i < num;
				AddNodeConnection(node, recipeNodeEntry, isInput);
				if (!recipeNodeEntry.traversed)
				{
					traversalQueue.Enqueue(recipeNodeEntry);
					recipeNodeEntry.SetTraversalState(this, node.branchDepth + 1);
				}
			}
		}

		private void DestroyRecipeNodeEntry(RecipeNodeEntry node)
		{
			foreach (RecipeNodeEntry.Connection connection in node.connections)
			{
				recipeConnectionLineRenderer.RemoveLine(connection.line);
				connection.neighbor.connections.RemoveAll((RecipeNodeEntry.Connection c) => c.neighbor == node);
			}
			node.connections.Clear();
			node.gameObject.SetActive(value: false);
		}

		private void AddNodeConnection(RecipeNodeEntry node, RecipeNodeEntry neighborNode, bool isInput)
		{
			RecipeNodeEntry fromNode = (isInput ? neighborNode : node);
			RecipeNodeEntry toNode = (isInput ? node : neighborNode);
			AddConnectionLine(fromNode, toNode);
		}

		private void AddConnectionLine(RecipeNodeEntry fromNode, RecipeNodeEntry toNode)
		{
			if (!fromNode.connections.Exists((RecipeNodeEntry.Connection c) => c.neighbor == toNode) && !toNode.connections.Exists((RecipeNodeEntry.Connection c) => c.neighbor == fromNode))
			{
				int num = UnityEngine.Random.Range(0, 4);
				float vMin = (float)num / 4f;
				float vMax = (float)(num + 1) / 4f;
				UILine line = recipeConnectionLineRenderer.AddLine(fromNode.transform.localPosition, toNode.transform.localPosition, Color.white, Color.white, 8f, vMin, vMax);
				fromNode.connections.Add(new RecipeNodeEntry.Connection
				{
					neighbor = toNode,
					isInput = false,
					line = line
				});
				toNode.connections.Add(new RecipeNodeEntry.Connection
				{
					neighbor = fromNode,
					isInput = true,
					line = line
				});
			}
		}

		private void RefreshAllConnectionColors()
		{
			HashSet<UILine> hashSet = new HashSet<UILine>();
			foreach (RecipeNodeEntry value in activeRecipeNodes.Values)
			{
				foreach (RecipeNodeEntry.Connection connection in value.connections)
				{
					if (connection.line != null && !hashSet.Contains(connection.line))
					{
						if (!connection.isInput)
						{
							connection.line.aColor = Color.white * value.alpha;
							connection.line.bColor = Color.white * connection.neighbor.alpha;
						}
						else
						{
							connection.line.aColor = Color.white * connection.neighbor.alpha;
							connection.line.bColor = Color.white * value.alpha;
						}
						hashSet.Add(connection.line);
					}
				}
			}
			recipeConnectionLineRenderer.SetLinesDirty();
		}

		private RecipeNodeEntry CreateRecipeNodeEntry(Item item)
		{
			RecipeNodeEntry component = recipeNodeEntryPool.GetNext().GetComponent<RecipeNodeEntry>();
			if (activeRecipeNodes.TryAdd(item, component))
			{
				component.Initialize(itemManager, item, ViewItemRecipes, DragRecipeViewport, ZoomRecipeViewport);
				component.transform.SetParent(recipeNodeEntriesContainer, worldPositionStays: false);
				component.transform.SetAsFirstSibling();
				if (nodePositions.TryGetValue(item, out var value))
				{
					component.transform.localPosition = value;
				}
				else
				{
					component.transform.localPosition = Vector2.zero;
					Debug.LogWarning("[RecipeViewer] No pre-calculated position for item " + item.name);
				}
			}
			else
			{
				Debug.LogError("[RecipeViewer] Attempted to create duplicate RecipeNodeEntry for item: " + item.name);
			}
			return component;
		}

		public float CalculateDepthAlpha(int branchDepth)
		{
			int num = Mathf.Max(0, branchDepth - branchDepthFadeStart);
			return 1f - (float)num / (float)branchDepthFadeLength;
		}

		private void RecalculateItemPositions()
		{
			nodePositions.Clear();
			List<Item> allItemIslandRoots = itemManager.GetAllItemIslandRoots();
			if (allItemIslandRoots == null || allItemIslandRoots.Count == 0)
			{
				return;
			}
			float x = 0f;
			float num = 1000f;
			foreach (Item item in allItemIslandRoots)
			{
				List<Vector2> list = LayoutRadialIsland(item, new Vector2(x, 0f));
				if (list.Count > 0)
				{
					x = list.Max((Vector2 p) => p.x) + num;
				}
			}
			foreach (Item item2 in allItemIslandRoots)
			{
				List<Item> list2 = CollectIslandItems(item2);
				if (list2.Count < 2)
				{
					continue;
				}
				for (int num2 = 0; num2 < constraintIterations; num2++)
				{
					List<Item> list3 = list2.OrderBy((Item _) => UnityEngine.Random.value).ToList();
					for (int num3 = 0; num3 < list3.Count; num3++)
					{
						for (int num4 = num3 + 1; num4 < list3.Count; num4++)
						{
							Item key = list3[num3];
							Item key2 = list3[num4];
							Vector2 vector = nodePositions[key];
							Vector2 vector2 = nodePositions[key2];
							Vector2 vector3 = vector2 - vector;
							float magnitude = vector3.magnitude;
							if (magnitude >= radius)
							{
								continue;
							}
							Vector2 vector4;
							if (magnitude < 0.001f)
							{
								vector4 = UnityEngine.Random.insideUnitCircle.normalized;
								if (vector4.sqrMagnitude < 0.001f)
								{
									vector4 = Vector2.right;
								}
							}
							else
							{
								vector4 = vector3 / magnitude;
							}
							Vector2 vector5 = (vector + vector2) / 2f;
							float num5 = radius / 2f;
							nodePositions[key] = vector5 - vector4 * num5;
							nodePositions[key2] = vector5 + vector4 * num5;
						}
					}
				}
			}
		}

		private List<Item> CollectIslandItems(Item root)
		{
			List<Item> list = new List<Item>();
			HashSet<Item> hashSet = new HashSet<Item>();
			Queue<Item> queue = new Queue<Item>();
			queue.Enqueue(root);
			hashSet.Add(root);
			list.Add(root);
			while (queue.Count > 0)
			{
				Item item = queue.Dequeue();
				foreach (Item connectedItem in GetConnectedItems(item))
				{
					if (!hashSet.Contains(connectedItem))
					{
						hashSet.Add(connectedItem);
						queue.Enqueue(connectedItem);
						list.Add(connectedItem);
					}
				}
			}
			return list;
		}

		private List<Vector2> LayoutRadialIsland(Item root, Vector2 rootPosition)
		{
			List<Vector2> list = new List<Vector2>();
			nodePositions[root] = rootPosition;
			list.Add(rootPosition);
			HashSet<Item> hashSet = new HashSet<Item> { root };
			Queue<Item> queue = new Queue<Item>();
			queue.Enqueue(root);
			Dictionary<Item, Item> dictionary = new Dictionary<Item, Item> { { root, null } };
			Dictionary<Item, float> dictionary2 = new Dictionary<Item, float> { { root, 0f } };
			while (queue.Count > 0)
			{
				Item item = queue.Dequeue();
				List<Item> connectedItems = GetConnectedItems(item);
				List<Item> list2 = new List<Item>();
				foreach (Item item2 in connectedItems)
				{
					if (!hashSet.Contains(item2))
					{
						hashSet.Add(item2);
						list2.Add(item2);
						queue.Enqueue(item2);
						dictionary[item2] = item;
					}
				}
				if (list2.Count <= 0)
				{
					continue;
				}
				bool flag = dictionary[item] == null;
				float num = (flag ? (MathF.PI * 2f) : angleBreathe);
				float num2 = ((list2.Count == 1) ? 0f : (flag ? (num / (float)list2.Count) : (num / ((float)list2.Count - 1f))));
				float num3 = ((list2.Count == 1) ? dictionary2[item] : (dictionary2[item] - num / 2f));
				foreach (Item item3 in list2)
				{
					Vector2 vector = new Vector2(Mathf.Cos(num3) * radius, Mathf.Sin(num3) * radius);
					Vector2 vector2 = nodePositions[item] + vector;
					nodePositions[item3] = vector2;
					dictionary2[item3] = num3;
					list.Add(vector2);
					num3 += num2;
				}
			}
			return list;
		}

		private List<Item> GetConnectedItems(Item item)
		{
			List<Item> list = new List<Item>();
			HashSet<Item> hashSet = new HashSet<Item>();
			foreach (Recipe recipeInput in item.recipeInputs)
			{
				foreach (ItemState output in recipeInput.outputs)
				{
					Item itemByName = itemManager.GetItemByName(output.itemName);
					if (itemByName != null && itemByName != item && hashSet.Add(itemByName))
					{
						list.Add(itemByName);
					}
				}
			}
			foreach (Recipe recipeOutput in item.recipeOutputs)
			{
				foreach (ItemState input in recipeOutput.inputs)
				{
					Item itemByName2 = itemManager.GetItemByName(input.itemName);
					if (itemByName2 != null && itemByName2 != item && hashSet.Add(itemByName2))
					{
						list.Add(itemByName2);
					}
				}
			}
			return list;
		}
	}
}
