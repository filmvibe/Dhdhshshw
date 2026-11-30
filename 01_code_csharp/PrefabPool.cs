using System.Collections.Generic;
using UnityEngine;

public class PrefabPool : MonoBehaviour
{
	public delegate void PoolEventHandler(PoolInstance obj);

	[SerializeField]
	private PoolInstance prefab;

	private readonly Stack<PoolInstance> pool = new Stack<PoolInstance>();

	public PoolInstance GetNext()
	{
		if (pool.Count > 0)
		{
			PoolInstance poolInstance = pool.Pop();
			poolInstance.gameObject.SetActive(value: true);
			return poolInstance;
		}
		PoolInstance poolInstance2 = Object.Instantiate(prefab);
		if (poolInstance2.gameObject.activeSelf)
		{
			Debug.LogError("[PrefabPool] Instantiated prefab '" + prefab.name + "' is active on creation. It should be inactive.");
		}
		poolInstance2.InitializePrefabPool(ReturnToPool);
		poolInstance2.gameObject.SetActive(value: true);
		return poolInstance2;
	}

	private void ReturnToPool(PoolInstance obj)
	{
		obj.gameObject.SetActive(value: false);
		pool.Push(obj);
	}
}
