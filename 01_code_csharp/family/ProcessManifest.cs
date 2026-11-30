using System;
using System.Collections.Generic;
using UnityEngine;

namespace family
{
	[Serializable]
	public class ProcessManifest
	{
		[SerializeField]
		public string manifestName;

		[SerializeField]
		public List<Process> processes = new List<Process>();

		[SerializeField]
		public Texture2D texture;

		[SerializeField]
		public int rows;
	}
}
