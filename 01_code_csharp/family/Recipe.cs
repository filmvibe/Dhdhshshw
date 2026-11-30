using System.Collections.Generic;

namespace family
{
	public class Recipe
	{
		public string process;

		public List<ItemState> inputs = new List<ItemState>();

		public List<ItemState> outputs = new List<ItemState>();

		public override string ToString()
		{
			string text = string.Join("+", inputs);
			string text2 = string.Join("+", outputs);
			return process + " = " + text + " = " + text2;
		}
	}
}
