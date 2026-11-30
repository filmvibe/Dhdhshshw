using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace family
{
	public class RecipeNodeEntry : PoolInstance
	{
		public class Connection
		{
			public RecipeNodeEntry neighbor;

			public bool isInput;

			public UILine line;
		}

		[SerializeField]
		private RawImage iconImage;

		[SerializeField]
		private TMP_Text labelText;

		[SerializeField]
		private Item m_item;

		[SerializeField]
		private EventTrigger m_eventTrigger;

		private Action<Item> onClick;

		private Action<BaseEventData> onDrag;

		private Action<BaseEventData> onScroll;

		public readonly List<Connection> connections = new List<Connection>();

		private float m_alpha = 1f;

		private bool m_traversed;

		private int m_branchDepth = int.MaxValue;

		public Item item => m_item;

		public EventTrigger eventTrigger => m_eventTrigger;

		public float alpha => m_alpha;

		public bool outOfRange { get; private set; }

		public bool traversed => m_traversed;

		public int branchDepth => m_branchDepth;

		protected override void OnDisable()
		{
			onClick = null;
			m_item = null;
			connections.Clear();
			ResetTraversalState();
			base.OnDisable();
		}

		public void Initialize(ItemManager itemManager, Item _item, Action<Item> _onClick, Action<BaseEventData> _onDrag, Action<BaseEventData> _onScroll)
		{
			if (_item == null || itemManager == null)
			{
				Debug.LogError("[ItemEntry] Cannot initialize with null item or itemManager");
				return;
			}
			ItemManifest manifestByIndex = itemManager.GetManifestByIndex(_item.manifestIndex);
			if (manifestByIndex == null)
			{
				Debug.LogError("[ItemEntry] Manifest not found for item " + _item.name);
				return;
			}
			Texture2D texture = manifestByIndex.texture;
			if (texture == null)
			{
				Debug.LogError("[ItemEntry] Texture not found in manifest for item " + _item.name);
				return;
			}
			m_item = _item;
			int rows = manifestByIndex.rows;
			iconImage.uvRect = new Rect((float)(_item.iconIndex % rows) / (float)rows, 1f - (float)(_item.iconIndex / rows + 1) / (float)rows, 1f / (float)rows, 1f / (float)rows);
			iconImage.texture = texture;
			labelText.text = _item.name;
			onClick = _onClick;
			onDrag = _onDrag;
			onScroll = _onScroll;
		}

		public void ResetTraversalState()
		{
			m_branchDepth = int.MaxValue;
			outOfRange = false;
			m_alpha = 1f;
			labelText.color = Color.white;
			iconImage.color = Color.white;
			m_traversed = false;
		}

		public void MarkAsTraversed()
		{
			m_traversed = true;
		}

		public void SetTraversalState(RecipeViewer recipeViewer, int depth)
		{
			if (depth <= m_branchDepth)
			{
				m_branchDepth = depth;
				m_alpha = recipeViewer.CalculateDepthAlpha(depth);
				outOfRange = m_alpha < 0f;
				m_alpha = Mathf.Clamp01(m_alpha);
				m_alpha *= m_alpha;
				labelText.color = new Color(1f, 1f, 1f, alpha);
				iconImage.color = new Color(1f, 1f, 1f, alpha);
			}
		}

		public void Click()
		{
			onClick?.Invoke(m_item);
		}

		public void Drag(BaseEventData eventData)
		{
			onDrag?.Invoke(eventData);
		}

		public void Scroll(BaseEventData eventData)
		{
			onScroll?.Invoke(eventData);
		}
	}
}
