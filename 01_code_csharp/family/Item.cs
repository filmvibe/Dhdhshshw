using System;
using System.Collections.Generic;

namespace family
{
	[Serializable]
	public class Item
	{
		public string name;

		public int manifestIndex;

		public int iconIndex;

		public List<Recipe> recipeInputs = new List<Recipe>();

		public List<Recipe> recipeOutputs = new List<Recipe>();
	}
}
