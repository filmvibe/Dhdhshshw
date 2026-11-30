using UnityEngine;

namespace GAT
{
	public class PatreonServices : MonoBehaviour
	{
		private const string PatreonUrl = "https://patreon.com/sgthale";

		public void OpenPatreon()
		{
			Application.OpenURL("https://patreon.com/sgthale");
		}
	}
}
