using UnityEngine;

namespace GAT
{
	public abstract class Tool : MonoBehaviour
	{
		public enum ToolEnum
		{
			NONE = 0,
			MALLET = 1,
			AXE = 2,
			SHOVEL = 3,
			BLUEPRINT = 4
		}

		public virtual ToolEnum toolEnum => ToolEnum.NONE;

		public virtual void Stop()
		{
		}

		public virtual void UseToolPrimary(bool started)
		{
		}

		public virtual void UseToolSecondary(bool started)
		{
		}

		public virtual void OnAltToolKey()
		{
		}

		public virtual void OnScrollTool(float scroll)
		{
		}
	}
}
