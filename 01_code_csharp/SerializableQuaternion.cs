using System;
using Newtonsoft.Json;
using UnityEngine;

[Serializable]
public class SerializableQuaternion
{
	public float[] quat = new float[4] { 1f, 1f, 1f, 1f };

	[JsonIgnore]
	public Quaternion quaternion
	{
		get
		{
			return new Quaternion(quat[0], quat[1], quat[2], quat[3]);
		}
		set
		{
			quat = new float[4] { value.x, value.y, value.z, value.w };
		}
	}

	public static implicit operator Quaternion(SerializableQuaternion instance)
	{
		return instance.quaternion;
	}

	public static implicit operator SerializableQuaternion(Quaternion _quaternion)
	{
		return new SerializableQuaternion
		{
			quaternion = _quaternion
		};
	}
}
