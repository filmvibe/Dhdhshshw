using System;
using UnityEngine;

namespace GAT
{
	public static class OvernightRunner
	{
		public static void Run()
		{
			MonoBehaviour[] array = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
			foreach (MonoBehaviour monoBehaviour in array)
			{
				if (!(monoBehaviour == null) && monoBehaviour.isActiveAndEnabled && monoBehaviour is IRunOvernight runOvernight)
				{
					try
					{
						runOvernight.RunOvernight();
					}
					catch (Exception exception)
					{
						Debug.LogException(exception, monoBehaviour);
					}
				}
			}
		}
	}
}
