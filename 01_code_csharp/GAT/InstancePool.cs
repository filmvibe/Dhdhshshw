using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class InstancePool : MonoBehaviour
	{
		[SerializeField]
		private GameObject prefab;

		[SerializeField]
		public int startCount = 1;

		private readonly Stack<GameObject> _pool = new Stack<GameObject>();

		private void Awake()
		{
			if (prefab == null)
			{
				Debug.LogError("[InstancePool] '" + base.name + "' has no prefab assigned.");
				return;
			}
			for (int i = 0; i < startCount; i++)
			{
				_pool.Push(CreateInstance());
			}
		}

		private GameObject CreateInstance()
		{
			GameObject go = Object.Instantiate(prefab, base.transform);
			go.SetActive(value: false);
			IPoolable[] components = go.GetComponents<IPoolable>();
			for (int i = 0; i < components.Length; i++)
			{
				components[i].OnPoolInit(() =>
				{
					Return(go);
				});
			}
			return go;
		}

		public GameObject Get(Vector3 position, Quaternion rotation)
		{
			GameObject obj = ((_pool.Count > 0) ? _pool.Pop() : CreateInstance());
			obj.transform.SetPositionAndRotation(position, rotation);
			obj.SetActive(value: true);
			return obj;
		}

		public void Return(GameObject go)
		{
			go.SetActive(value: false);
			_pool.Push(go);
		}
	}
}
