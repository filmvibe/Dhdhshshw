using UnityEngine;

[CreateAssetMenu(fileName = "SkyFrameOverride", menuName = "Sky/Sky Frame Override")]
public sealed class SkyFrameOverride : ScriptableObject
{
	[Range(0f, 1f)]
	public float sunIntensity = 1f;

	[Range(0f, 1f)]
	public float ambientIntensity = 1f;

	[Range(0f, 1f)]
	public float fogIntensity = 1f;

	public float fogStart;

	[Min(0f)]
	public float fogEnd = 1000f;

	[Range(0f, 1000f)]
	public float fogHeight = 255f;

	[Range(0f, 5f)]
	public float skyFog;

	[Range(0f, 1f)]
	public float cloudDensity = 0.27f;

	[Range(0f, 200f)]
	public float cloudVolumetric = 96f;

	[ColorUsage(true, true)]
	public Color cloudColor1 = new Color(1f, 1f, 1f, 0f);

	[ColorUsage(true, true)]
	public Color cloudColor2 = new Color(2.9960785f, 2.9960785f, 2.9960785f, 64f / 255f);
}
