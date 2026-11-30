using UnityEngine;

public abstract class PoolInstance : MonoBehaviour
{
	private PrefabPool.PoolEventHandler returnToPoolHandler;

	public void InitializePrefabPool(PrefabPool.PoolEventHandler _returnToPoolHandler)
	{
		returnToPoolHandler = _returnToPoolHandler;
	}

	protected virtual void OnDisable()
	{
		if (returnToPoolHandler != null)
		{
			returnToPoolHandler(this);
		}
	}
}
