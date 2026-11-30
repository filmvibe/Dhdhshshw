using UnityEngine;

public class ShapeKey
{
	public Vector3[] deltaVertices;

	public Vector3[] deltaNormals;

	public Vector3[] deltaTangents;

	public ShapeKey(int size)
	{
		deltaVertices = new Vector3[size];
		deltaNormals = new Vector3[size];
		deltaTangents = new Vector3[size];
	}
}
