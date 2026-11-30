using System;
using UnityEngine;

[CreateAssetMenu(fileName = "SkySettings", menuName = "Sky/Sky Settings")]
public class SkySettings : ScriptableObject
{
	[Serializable]
	public class SkyFrame
	{
		[Range(0f, 24f)]
		public int timeOfDay = 12;

		[ColorUsage(false, true)]
		public Color skyTint = new Color(0.45f, 0.65f, 1f, 1f);

		[ColorUsage(false, true)]
		public Color sunTint = Color.white;

		[ColorUsage(false, true)]
		public Color lightColor = Color.white;

		[ColorUsage(false, true)]
		public Color cloudTint = Color.white;

		public float atmosphereThickness = 1f;

		[ColorUsage(false, false)]
		public Color ambience;

		[ColorUsage(true, true)]
		public Color fogColor = Color.white;

		public float fogStart;

		[Min(0f)]
		public float fogEnd = 1000f;

		[Range(0f, 1000f)]
		public float fogHeight = 255f;

		[Range(0f, 5f)]
		public float skyFog;
	}

	public SkyFrame[] frames = new SkyFrame[0];
}
