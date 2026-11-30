using System;
using System.Collections;
using System.IO;
using System.Text;
using GAT;
using UnityEngine;

[DisallowMultipleComponent]
public class DayManager : MonoBehaviour, IWorldSerializationParticipant
{
	private const string WorldSerializationSectionId = "day.state";

	[SerializeField]
	private SkyManager skyManager;

	[SerializeField]
	private float targetLength = 600f;

	[SerializeField]
	private AnimationCurve smoothCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

	[SerializeField]
	private float timer;

	private int day = 1;

	private float startTimeOfDay = 6f;

	private float endTimeOfDay = 18f;

	private bool isMoving = true;

	private float currentTimeOfDay = 6f;

	public float CurrentTimeOfDay => currentTimeOfDay;

	public int Day => day;

	public void RegisterWorldSerialization(WorldSerializer serializer)
	{
		if (!(serializer == null))
		{
			serializer.Register("day.state", this, 60, SaveWorldSerialization, LoadWorldSerialization);
		}
	}

	private void Update()
	{
		if (isMoving)
		{
			float num = currentTimeOfDay;
			timer += Time.deltaTime;
			if (timer >= targetLength)
			{
				timer = targetLength;
				isMoving = false;
			}
			ApplyCurrentTimeOfDay();
			if (startTimeOfDay > endTimeOfDay && num > currentTimeOfDay)
			{
				BeginNewDay();
			}
		}
	}

	private IEnumerator SaveWorldSerialization(MemoryStream stream)
	{
		if (stream == null || !stream.CanWrite)
		{
			throw new ArgumentException("A writable stream is required.", "stream");
		}
		using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
		{
			Tools.WriteSerializationMagic(binaryWriter, 68, 65, 89);
			binaryWriter.Write(targetLength);
			binaryWriter.Write(timer);
			binaryWriter.Write(startTimeOfDay);
			binaryWriter.Write(endTimeOfDay);
			binaryWriter.Write(isMoving);
			binaryWriter.Write(day);
		}
		yield break;
	}

	private IEnumerator LoadWorldSerialization(MemoryStream stream)
	{
		if (stream == null || !stream.CanRead)
		{
			throw new ArgumentException("A readable stream is required.", "stream");
		}
		using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
		{
			Tools.ReadSerializationMagic(binaryReader, stream, 68, 65, 89, "day section");
			float num = binaryReader.ReadSingle();
			float num2 = binaryReader.ReadSingle();
			float value = binaryReader.ReadSingle();
			float value2 = binaryReader.ReadSingle();
			bool flag = binaryReader.ReadBoolean();
			int num3 = binaryReader.ReadInt32();
			if (!Tools.IsFinite(num) || num <= 0f || !Mathf.Approximately(num, targetLength) || !Tools.IsFinite(num2) || num2 < 0f || num2 > num || !IsValidTimeOfDay(value) || !IsValidTimeOfDay(value2) || num3 < 0)
			{
				throw new InvalidDataException("Day configuration or transition state is invalid.");
			}
			if (stream.Position != stream.Length)
			{
				throw new InvalidDataException("Day section contains trailing data.");
			}
			timer = num2;
			startTimeOfDay = value;
			endTimeOfDay = value2;
			isMoving = flag;
			day = num3;
			ApplyCurrentTimeOfDay();
		}
		yield break;
	}

	private void ApplyCurrentTimeOfDay()
	{
		float num = Mathf.Clamp01(timer / targetLength);
		currentTimeOfDay = EvaluateCyclicTime(startTimeOfDay, endTimeOfDay, num);
		float timeOfDay = (isMoving ? EvaluateCyclicTime(startTimeOfDay, endTimeOfDay, smoothCurve.Evaluate(num)) : endTimeOfDay);
		skyManager?.SetTimeOfDay(timeOfDay);
	}

	private static bool IsValidTimeOfDay(float value)
	{
		if (Tools.IsFinite(value) && value >= 0f)
		{
			return value < 24f;
		}
		return false;
	}

	public void SetDaytimeTarget(bool day, bool instant = false)
	{
		if (skyManager == null)
		{
			Debug.LogWarning("DayManager: No SkyManager assigned.", this);
			return;
		}
		if (day)
		{
			startTimeOfDay = 6f;
			endTimeOfDay = 18f;
		}
		else
		{
			startTimeOfDay = 18f;
			endTimeOfDay = 6f;
		}
		timer = 0f;
		isMoving = true;
		currentTimeOfDay = startTimeOfDay;
		if (instant)
		{
			timer = targetLength;
			isMoving = false;
			if (!day)
			{
				BeginNewDay();
			}
		}
		ApplyCurrentTimeOfDay();
	}

	public void PassTime(float hours)
	{
		if (!Tools.IsFinite(hours) || hours <= 0f)
		{
			return;
		}
		float num = Mathf.Repeat(endTimeOfDay - startTimeOfDay, 24f);
		if (!(num <= 0f))
		{
			float num2 = num * Mathf.Clamp01(timer / targetLength);
			float num3 = Mathf.Min(num, num2 + hours);
			bool num4 = startTimeOfDay > endTimeOfDay && num2 < num && num3 >= num;
			timer = num3 / num * targetLength;
			isMoving = num3 < num;
			ApplyCurrentTimeOfDay();
			if (num4)
			{
				BeginNewDay();
			}
		}
	}

	public void BeginNewDay()
	{
		day++;
		SetDaytimeTarget(day: true);
		OvernightRunner.Run();
	}

	private static float EvaluateCyclicTime(float start, float end, float t)
	{
		float num = end - start;
		if (num < 0f)
		{
			num += 24f;
		}
		return Mathf.Repeat(start + num * t, 24f);
	}
}
