using UnityEngine;

public struct Vector3Server
{
	public float x;

	public float y;

	public float z;

	public Vector3Server(Vector3 vec3)
	{
		x = vec3.x;
		y = vec3.y;
		z = vec3.z;
	}
}
