using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class LimitGroup<T> where T : struct, IComparable, IConvertible, IFormattable
{
	public enum LimitType
	{
		MIN = 0,
		MAX = 1
	}

	public struct LimitEntry
	{
		public T tag;

		public float limit;

		public LimitEntry(T _tag, float _limit)
		{
			tag = _tag;
			limit = _limit;
		}
	}

	private readonly List<LimitEntry> limits = new List<LimitEntry>();

	private float defaultVal;

	private LimitType limitType;

	public bool empty => limits.Count == 0;

	public float value { get; private set; } = 1f;

	public event Action onUpdate;

	public LimitGroup(float _defaultVal, LimitType _limitType)
	{
		defaultVal = _defaultVal;
		limitType = _limitType;
		value = defaultVal;
	}

	public void Add(T tag, float value)
	{
		for (int i = 0; i < limits.Count; i++)
		{
			LimitEntry limitEntry = limits[i];
			if (limitEntry.tag.Equals(tag))
			{
				limitEntry.limit = value;
				limits[i] = limitEntry;
				Update();
				return;
			}
		}
		limits.Add(new LimitEntry(tag, value));
		Update();
	}

	public void Set(T tag, float value)
	{
		for (int i = 0; i < limits.Count; i++)
		{
			LimitEntry limitEntry = limits[i];
			if (limitEntry.tag.Equals(tag))
			{
				limitEntry.limit = value;
				limits[i] = limitEntry;
				Update();
				break;
			}
		}
	}

	public bool Has(T tag)
	{
		for (int i = 0; i < limits.Count; i++)
		{
			_ = limits[i];
			if (limits[i].tag.Equals(tag))
			{
				return true;
			}
		}
		return false;
	}

	public void Remove(T tag)
	{
		for (int i = 0; i < limits.Count; i++)
		{
			_ = limits[i];
			if (limits[i].tag.Equals(tag))
			{
				limits.RemoveAt(i);
				Update();
				break;
			}
		}
	}

	public float? Get(T tag)
	{
		for (int i = 0; i < limits.Count; i++)
		{
			_ = limits[i];
			if (limits[i].tag.Equals(tag))
			{
				return limits[i].limit;
			}
		}
		return null;
	}

	public override string ToString()
	{
		string text = value + " = ";
		foreach (LimitEntry limit in limits)
		{
			string[] obj = new string[5] { text, null, null, null, null };
			T tag = limit.tag;
			obj[1] = tag.ToString();
			obj[2] = ":";
			obj[3] = limit.limit.ToString();
			obj[4] = " + ";
			text = string.Concat(obj);
		}
		return text;
	}

	public void Reset(bool invokeUpdate = true)
	{
		limits.Clear();
		if (invokeUpdate)
		{
			Update();
		}
	}

	public void CopyFrom(LimitGroup<T> other)
	{
		limits.Clear();
		foreach (LimitEntry limit in other.limits)
		{
			limits.Add(limit);
		}
		Update();
	}

	public void Update()
	{
		value = defaultVal;
		foreach (LimitEntry limit in limits)
		{
			switch (limitType)
			{
			case LimitType.MIN:
				value = Mathf.Min(limit.limit, value);
				break;
			case LimitType.MAX:
				value = Mathf.Max(limit.limit, value);
				break;
			}
		}
		onUpdate?.Invoke();
	}
}
