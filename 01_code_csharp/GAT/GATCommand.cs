namespace GAT
{
	public abstract class GATCommand
	{
		public virtual void OnEnable()
		{
		}

		public virtual void OnDisable()
		{
		}

		public virtual void Tick()
		{
		}

		public virtual void OnDestroy()
		{
		}
	}
}
