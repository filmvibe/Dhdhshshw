using System;

namespace GAT
{
	public interface IPoolable
	{
		void OnPoolInit(Action returnToPool);
	}
}
