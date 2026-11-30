using System;
using System.Collections.Generic;
using UnityEngine;

namespace family
{
	[Serializable]
	public class RecipeManifest
	{
		[SerializeField]
		public string manifestName;

		[SerializeField]
		public List<Recipe> recipes = new List<Recipe>();

		[SerializeField]
		public Texture2D texture;

		[SerializeField]
		public int rows;
	}
}
