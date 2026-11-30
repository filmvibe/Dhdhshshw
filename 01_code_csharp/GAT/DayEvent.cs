using System;

namespace GAT
{
	public class DayEvent
	{
		public float triggerTimeOfDay;

		public int day = -1;

		public event Action onTriggered;

		public DayEvent(float triggerTimeOfDay)
		{
			this.triggerTimeOfDay = triggerTimeOfDay;
		}

		public bool CheckHasPassed(float currentTimeOfDay, int currentDay)
		{
			if (currentDay <= day || currentTimeOfDay < triggerTimeOfDay)
			{
				return false;
			}
			day = currentDay;
			onTriggered?.Invoke();
			return true;
		}
	}
}
