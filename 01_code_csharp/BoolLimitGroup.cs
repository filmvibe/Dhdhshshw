using System;
using System.Collections.Generic;

public class BoolLimitGroup<T> where T : struct, IComparable, IConvertible, IFormattable
{
	private readonly List<T> limits = new List<T>();

	public Action onUpdate;

	public Action onLimitsChanged;

	private bool defaultValue;

	public bool value { get; private set; }

	public BoolLimitGroup(bool _defaultValue, Action defaultOnUpdate = null)
	{
		if (defaultOnUpdate != null)
		{
			onUpdate = (Action)Delegate.Combine(onUpdate, defaultOnUpdate);
		}
		defaultValue = _defaultValue;
		value = defaultValue;
	}

	public void Add(T tag)
	{
		if (!limits.Contains(tag))
		{
			limits.Add(tag);
			Update();
		}
	}

	public void Remove(T tag)
	{
		limits.Remove(tag);
		Update();
	}

	public bool Has(T tag)
	{
		return limits.Contains(tag);
	}

	public void Reset(bool invokeUpdate = true)
	{
		bool num = value;
		value = defaultValue;
		limits.Clear();
		if ((num != value) & invokeUpdate)
		{
			onUpdate?.Invoke();
		}
	}

	public T? GetHighestEntry()
	{
		if (limits.Count == 0)
		{
			return null;
		}
		T val = default;
		for (int i = 0; i < limits.Count; i++)
		{
			if (limits[i].CompareTo(val) > 0)
			{
				val = limits[i];
			}
		}
		return val;
	}

	public void Update()
	{
		bool num = value;
		value = ((limits.Count > 0) ? (!defaultValue) : defaultValue);
		onLimitsChanged?.Invoke();
		if (num != value)
		{
			onUpdate?.Invoke();
		}
	}

	public override string ToString()
	{
		string text = value + " = ";
		foreach (T limit in limits)
		{
			text = text + limit.ToString() + ",";
		}
		return text;
	}
}
