using UnityEngine;

namespace GAT
{
	public abstract class LogicManagerBase : MonoBehaviour
	{
		public virtual bool ShowInteractCrosshair => false;

		public abstract void OnPrimary(LogicData data);
	}
}
