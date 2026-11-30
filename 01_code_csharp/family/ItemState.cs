using System.Collections.Generic;

namespace family
{
	public class ItemState
	{
		public string itemName;

		public Dictionary<string, string> states = new Dictionary<string, string>();

		public override string ToString()
		{
			if (states.Count == 0)
			{
				return itemName;
			}
			string text = itemName + "(";
			foreach (KeyValuePair<string, string> state in states)
			{
				text = text + state.Key + "=" + state.Value + ",";
			}
			string text2 = text;
			return text2.Substring(0, text2.Length - 1) + ")";
		}
	}
}
