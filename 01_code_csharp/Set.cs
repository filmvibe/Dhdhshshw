using System.Collections.Generic;
using UnityEngine;

public class Set<T>
{
	public readonly List<T> objects = new List<T>();

	public int Count => objects.Count;

	public void Add(T obj)
	{
		if (!objects.Contains(obj))
		{
			objects.Add(obj);
		}
	}

	public void Add(T[] array, float length)
	{
		length = Mathf.Min(array.Length, length);
		for (int i = 0; (float)i < length; i++)
		{
			Add(array[i]);
		}
	}

	public bool Contains(T obj)
	{
		return objects.Contains(obj);
	}

	public void Remove(T obj)
	{
		objects.Remove(obj);
	}
}
