using UnityEngine;

namespace GAT
{
	[CreateAssetMenu(menuName = "GAT/Carry Info", fileName = "CarryInfo")]
	public class CarryInfo : ScriptableObject
	{
		public Vector3 localPosition = Vector3.zero;

		public Vector3 localEulerAngles = Vector3.zero;

		public bool scaleLocalXByAspectRatio;
	}
}
