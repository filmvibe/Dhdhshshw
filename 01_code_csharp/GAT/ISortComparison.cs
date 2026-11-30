using System.Collections.Generic;

namespace GAT
{
	public interface ISortComparison
	{
		int sortValue { get; }

		static int GetBinaryInsertionIndex<T>(List<T> list, int key) where T : ISortComparison
		{
			int num = 0;
			int num2 = list.Count;
			while (num < num2)
			{
				int num3 = (num + num2) / 2;
				if (list[num3].sortValue < key)
				{
					num = num3 + 1;
				}
				else
				{
					num2 = num3;
				}
			}
			return num;
		}
	}
}
