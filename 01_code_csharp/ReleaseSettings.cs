using UnityEngine;

[CreateAssetMenu(fileName = "ReleaseSettings", menuName = "Build/Release Settings", order = 1)]
public class ReleaseSettings : ScriptableObject
{
	public enum ReleaseType
	{
		Patreon = 0,
		Steam = 1,
		Demo = 2
	}

	public enum AppId
	{
		BETA = 0,
		RELEASE = 1
	}

	public ReleaseType releaseType;

	public int build;

	public AppId appId;
}
