using System;
using UnityEngine;
using UnityEngine.UI;

namespace family
{
	public class ItemEntry : PoolInstance
	{
		[SerializeField]
		private RawImage iconImage;

		[SerializeField]
		private Item m_item;

		public Action<Item> onClick;

		public void Initialize(ItemManager itemManager, Item item, Action<Item> _onClick)
		{
			if (item == null || itemManager == null)
			{
				Debug.LogError("[ItemEntry] Cannot initialize with null item or itemManager");
				return;
			}
			ItemManifest manifestByIndex = itemManager.GetManifestByIndex(item.manifestIndex);
			if (manifestByIndex == null)
			{
				Debug.LogError("[ItemEntry] Manifest not found for item " + item.name);
				return;
			}
			Texture2D texture = manifestByIndex.texture;
			if (texture == null)
			{
				Debug.LogError("[ItemEntry] Texture not found in manifest for item " + item.name);
				return;
			}
			m_item = item;
			int rows = manifestByIndex.rows;
			iconImage.uvRect = new Rect((float)(item.iconIndex % rows) / (float)rows, 1f - (float)(item.iconIndex / rows + 1) / (float)rows, 1f / (float)rows, 1f / (float)rows);
			iconImage.texture = texture;
			onClick = _onClick;
		}

		public void Click()
		{
			onClick?.Invoke(m_item);
		}
	}
}
