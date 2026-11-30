using System;
using Newtonsoft.Json;
using UnityEngine;

[Serializable]
public class SerializableVector3
{
	public float[] vec = new float[3] { 1f, 1f, 1f };

	[JsonIgnore]
	public Vector3 vector3
	{
		get
		{
			return new Vector3(vec[0], vec[1], vec[2]);
		}
		set
		{
			vec = new float[3] { value.x, value.y, value.z };
		}
	}

	public static implicit operator Vector3(SerializableVector3 instance)
	{
		return instance.vector3;
	}

	public static implicit operator SerializableVector3(Vector3 _vector3)
	{
		return new SerializableVector3
		{
			vector3 = _vector3
		};
	}
}
