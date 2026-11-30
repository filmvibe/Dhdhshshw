using System;
using System.Collections.Generic;
using UnityEngine;

namespace family
{
	[Serializable]
	public class ItemManifest
	{
		[SerializeField]
		public string manifestName;

		[SerializeField]
		public List<Item> items = new List<Item>();

		[SerializeField]
		public Texture2D texture;

		[SerializeField]
		public int rows;
	}
}
