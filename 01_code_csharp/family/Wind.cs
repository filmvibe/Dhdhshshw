using UnityEngine;

namespace family
{
	public class Wind : MonoBehaviour
	{
		[Header("Global Wind")]
		[SerializeField]
		private float globalWindPeriod1 = 1f;

		[SerializeField]
		private float globalWindPeriod2 = 0.01f;

		[SerializeField]
		private float globalWindSpeed1 = 1f;

		[SerializeField]
		private float globalWindSpeed2 = 0.5f;

		[SerializeField]
		private float globalWindStrength1 = 0.1f;

		[SerializeField]
		private float globalWindStrength2 = 0.1f;

		private void Update()
		{
			Shader.SetGlobalFloat(Constants.globalWindPeriod1ID, globalWindPeriod1);
			Shader.SetGlobalFloat(Constants.globalWindPeriod2ID, globalWindPeriod2);
			Shader.SetGlobalFloat(Constants.globalWindSpeed2ID, globalWindSpeed2);
			Shader.SetGlobalFloat(Constants.globalWindSpeed1ID, globalWindSpeed1);
			Shader.SetGlobalFloat(Constants.globalWindStrength1ID, globalWindStrength1);
			Shader.SetGlobalFloat(Constants.globalWindStrength2ID, globalWindStrength2);
		}
	}
}
