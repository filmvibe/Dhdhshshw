using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

public static class Tools
{
	public delegate void PointEventDataCallback(PointerEventData eventData);

	public class EaseBlend
	{
		private float old;

		private float target;

		private float curr;

		private float timer;

		private float duration = 1f;

		public bool finished => curr == target;

		public float value => curr;

		public void Update(float timeDelta)
		{
			timer = Mathf.Min(timer + timeDelta, duration);
			curr = old + (target - old) * EaseInOutQuad(timer / duration);
		}

		public float getDuration()
		{
			return duration;
		}

		public void reset(float _target)
		{
			curr = _target;
			target = _target;
			old = target;
		}

		public void StartBlend(float _target, float _duration)
		{
			old = curr;
			target = _target;
			timer = 0f;
			duration = Mathf.Max(0.0001f, _duration);
		}

		public float getTarget()
		{
			return target;
		}
	}

	public delegate bool Vector2Callback(Vector2 value);

	public static int GetLevenshteinDistance(string a, string b)
	{
		if (string.IsNullOrEmpty(a))
		{
			if (!string.IsNullOrEmpty(b))
			{
				return b.Length;
			}
			return 0;
		}
		if (string.IsNullOrEmpty(b))
		{
			if (!string.IsNullOrEmpty(a))
			{
				return a.Length;
			}
			return 0;
		}
		int length = a.Length;
		int length2 = b.Length;
		int[,] array = new int[length + 1, length2 + 1];
		int num = 0;
		while (num <= length)
		{
			array[num, 0] = num++;
		}
		int num2 = 0;
		while (num2 <= length2)
		{
			array[0, num2] = num2++;
		}
		for (int i = 1; i <= length; i++)
		{
			for (int j = 1; j <= length2; j++)
			{
				int num3 = ((b[j - 1] != a[i - 1]) ? 1 : 0);
				array[i, j] = Mathf.Min(Mathf.Min(array[i - 1, j] + 1, array[i, j - 1] + 1), array[i - 1, j - 1] + num3);
			}
		}
		return array[length, length2];
	}

	public static int GetClosestStringIndex(string a, string[] array)
	{
		int result = -1;
		int num = int.MaxValue;
		for (int i = 0; i < array.Length; i++)
		{
			try
			{
				int levenshteinDistance = GetLevenshteinDistance(a, array[i]);
				if (levenshteinDistance < num)
				{
					num = levenshteinDistance;
					result = i;
				}
			}
			catch (Exception)
			{
				UnityEngine.Debug.LogError("Could not get hamming distance!");
				return -1;
			}
		}
		return result;
	}

	public static void SerializeText(BinaryWriter binaryWriter, string target)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(target) ? "" : target);
		binaryWriter.Write(bytes.Length);
		binaryWriter.Write(bytes);
	}

	public static string DeserializeText(BinaryReader binaryReader)
	{
		int count = binaryReader.ReadInt32();
		byte[] bytes = binaryReader.ReadBytes(count);
		return Encoding.UTF8.GetString(bytes);
	}

	public static void WriteSerializationMagic(BinaryWriter writer, byte first, byte second, byte third)
	{
		writer.Write(first);
		writer.Write(second);
		writer.Write(third);
	}

	public static void ReadSerializationMagic(BinaryReader reader, Stream stream, byte first, byte second, byte third, string label)
	{
		if (stream.Length - stream.Position < 3 || reader.ReadByte() != first || reader.ReadByte() != second || reader.ReadByte() != third)
		{
			throw new InvalidDataException("Invalid " + label + ".");
		}
	}

	public static void WriteMatrix4x4(BinaryWriter writer, Matrix4x4 value)
	{
		for (int i = 0; i < 4; i++)
		{
			for (int j = 0; j < 4; j++)
			{
				writer.Write(value[i, j]);
			}
		}
	}

	public static Matrix4x4 ReadMatrix4x4(BinaryReader reader)
	{
		Matrix4x4 result = default;
		for (int i = 0; i < 4; i++)
		{
			for (int j = 0; j < 4; j++)
			{
				result[i, j] = reader.ReadSingle();
			}
		}
		return result;
	}

	public static void WriteVector3(BinaryWriter writer, Vector3 value)
	{
		writer.Write(value.x);
		writer.Write(value.y);
		writer.Write(value.z);
	}

	public static Vector3 ReadVector3(BinaryReader reader)
	{
		return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
	}

	public static void WriteVector2(BinaryWriter writer, Vector2 value)
	{
		writer.Write(value.x);
		writer.Write(value.y);
	}

	public static Vector2 ReadVector2(BinaryReader reader)
	{
		return new Vector2(reader.ReadSingle(), reader.ReadSingle());
	}

	public static void WriteQuaternion(BinaryWriter writer, Quaternion value)
	{
		writer.Write(value.x);
		writer.Write(value.y);
		writer.Write(value.z);
		writer.Write(value.w);
	}

	public static Quaternion ReadQuaternion(BinaryReader reader)
	{
		return new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
	}

	public static void RequestBufferReadback<T>(ComputeBuffer buffer, int byteSize, Action<T[]> onData, Action onComplete, Action<Exception> onError, string errorMessage) where T : struct
	{
		AsyncGPUReadback.Request(buffer, byteSize, 0, (AsyncGPUReadbackRequest request) =>
		{
			try
			{
				if (request.hasError)
				{
					throw new InvalidOperationException(errorMessage);
				}
				onData(request.GetData<T>().ToArray());
			}
			catch (Exception obj)
			{
				onError(obj);
			}
			finally
			{
				onComplete();
			}
		});
	}

	public static bool IsFinite(float value)
	{
		if (!float.IsNaN(value))
		{
			return !float.IsInfinity(value);
		}
		return false;
	}

	public static string GetRelativePath(string fullPath, string folderPath)
	{
		if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(folderPath))
		{
			return fullPath;
		}
		if (!folderPath.EndsWith(Path.DirectorySeparatorChar.ToString()))
		{
			folderPath += Path.DirectorySeparatorChar;
		}
		try
		{
			Uri uri = new Uri(fullPath);
			Uri uri2 = new Uri(folderPath);
			if (uri.Scheme != uri2.Scheme)
			{
				return fullPath;
			}
			string text = Uri.UnescapeDataString(uri2.MakeRelativeUri(uri).ToString());
			if (text.StartsWith("../") || text.StartsWith("./"))
			{
				text = text.TrimStart('.', '/').TrimStart('\\');
			}
			return text.Replace('/', Path.DirectorySeparatorChar);
		}
		catch (UriFormatException)
		{
			return fullPath;
		}
	}

	public static T LoadJson<T>(string filepath, object overwriteTarget = null) where T : class
	{
		if (File.Exists(filepath))
		{
			try
			{
				if (overwriteTarget == null)
				{
					return JsonUtility.FromJson(File.ReadAllText(filepath), typeof(T)) as T;
				}
				JsonUtility.FromJsonOverwrite(File.ReadAllText(filepath), overwriteTarget);
				return overwriteTarget as T;
			}
			catch (Exception)
			{
				UnityEngine.Debug.LogError("Could not read " + filepath);
				return null;
			}
		}
		return null;
	}

	public static Matrix4x4 FrustumMatrix(Camera camera, float offsetRadius)
	{
		if (camera == null)
		{
			return Matrix4x4.identity;
		}
		float nearClipPlane = camera.nearClipPlane;
		Vector3 position = camera.transform.position;
		camera.transform.position -= camera.transform.forward * offsetRadius;
		camera.nearClipPlane += offsetRadius;
		Matrix4x4 gPUProjectionMatrix = GL.GetGPUProjectionMatrix(Camera.main.projectionMatrix, renderIntoTexture: false);
		Matrix4x4 worldToCameraMatrix = Camera.main.worldToCameraMatrix;
		Matrix4x4 result = gPUProjectionMatrix * worldToCameraMatrix;
		camera.nearClipPlane = nearClipPlane;
		camera.transform.position = position;
		return result;
	}

	public static EventTrigger.Entry CreateHitzoneListener(EventTrigger hitzone, EventTriggerType eventID, PointEventDataCallback callback)
	{
		EventTrigger.Entry entry = new EventTrigger.Entry
		{
			eventID = eventID
		};
		entry.callback.AddListener((BaseEventData data) =>
		{
			callback(data as PointerEventData);
		});
		hitzone.triggers.Add(entry);
		return entry;
	}

	public static bool SaveJson(object obj, bool prettyPrint, string path)
	{
		try
		{
			string input = JsonUtility.ToJson(obj, prettyPrint);
			using (FileStream fileStream = new FileStream(path, FileMode.Create))
			{
				byte[] array = UTF8ToByteArray(input);
				fileStream.Write(array, 0, array.Length);
				fileStream.Close();
			}
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	public static NativeArray<byte> StringToUTF8NativeArray(string text)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(text);
		NativeArray<byte> result = new NativeArray<byte>(bytes.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		result.CopyFrom(bytes);
		return result;
	}

	public static List<T> GetComponentsInHierarchy<T>(Transform root) where T : MonoBehaviour
	{
		List<T> list = new List<T>();
		T component = root.GetComponent<T>();
		if ((bool)component)
		{
			list.Add(component);
		}
		GetComponentsInChildrenRecursive(root, list);
		return list;
	}

	private static void GetComponentsInChildrenRecursive<T>(Transform parent, List<T> componentsList) where T : MonoBehaviour
	{
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform child = parent.GetChild(i);
			T component = child.GetComponent<T>();
			if ((bool)component)
			{
				componentsList.Add(component);
			}
			GetComponentsInChildrenRecursive(child, componentsList);
		}
	}

	public static List<Rigidbody> GetRigidBodiesInHierarchy(Transform root)
	{
		List<Rigidbody> list = new List<Rigidbody>();
		Rigidbody component = root.GetComponent<Rigidbody>();
		if ((bool)component)
		{
			list.Add(component);
		}
		GetRigidBodiesInChildrenRecursive(root, list);
		return list;
	}

	private static void GetRigidBodiesInChildrenRecursive(Transform parent, List<Rigidbody> componentsList)
	{
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform child = parent.GetChild(i);
			Rigidbody component = child.GetComponent<Rigidbody>();
			if ((bool)component)
			{
				componentsList.Add(component);
			}
			GetRigidBodiesInChildrenRecursive(child, componentsList);
		}
	}

	public static List<Transform> GetActiveTransformsInHierarchy(Transform root)
	{
		List<Transform> list = new List<Transform>();
		list.Add(root);
		GetActiveTransformsInChildrenRecursive(root, list);
		return list;
	}

	private static void GetActiveTransformsInChildrenRecursive(Transform parent, List<Transform> componentsList)
	{
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform child = parent.GetChild(i);
			if (child.gameObject.activeSelf)
			{
				componentsList.Add(child);
				GetActiveTransformsInChildrenRecursive(child, componentsList);
			}
		}
	}

	public static List<Rigidbody> GetComponentsInHierarchyFull(Transform root, out List<Transform> hierarchy)
	{
		List<Rigidbody> list = new List<Rigidbody>();
		hierarchy = new List<Transform>();
		Rigidbody component = root.GetComponent<Rigidbody>();
		if ((bool)component)
		{
			list.Add(component);
		}
		hierarchy.Add(root);
		GetComponentsInChildrenRecursiveFull(root, list, hierarchy);
		return list;
	}

	private static void GetComponentsInChildrenRecursiveFull(Transform parent, List<Rigidbody> rigidBodies, List<Transform> hierarchy)
	{
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform child = parent.GetChild(i);
			Rigidbody component = child.GetComponent<Rigidbody>();
			if ((bool)component)
			{
				rigidBodies.Add(component);
			}
			hierarchy.Add(child);
			GetComponentsInChildrenRecursiveFull(child, rigidBodies, hierarchy);
		}
	}

	public static float GetSide(Vector3 p, Transform reference)
	{
		return (reference.InverseTransformPoint(p).z > 0f) ? 1 : (-1);
	}

	public static bool EnsureFolder(string directory)
	{
		if (!Directory.Exists(directory))
		{
			try
			{
				Directory.CreateDirectory(directory);
			}
			catch (Exception)
			{
				return false;
			}
		}
		return true;
	}

	public static void CleanDictionaryNullReferences<D, T>(Dictionary<D, T> dictionary) where D : MonoBehaviour
	{
		foreach (D item in (from pair in dictionary
			where !pair.Key || pair.Key == null
			select pair.Key).ToList())
		{
			dictionary.Remove(item);
		}
	}

	public static bool RayIntersectsRectTransform(RectTransform transform, Ray ray, out Vector3 worldPosition, out float distance)
	{
		Vector3[] array = new Vector3[4];
		transform.GetWorldCorners(array);
		if (new Plane(array[0], array[1], array[2]).Raycast(ray, out var enter))
		{
			Vector3 point = ray.GetPoint(enter);
			Vector3 rhs = array[3] - array[0];
			Vector3 rhs2 = array[1] - array[0];
			float num = Vector3.Dot(point - array[0], rhs);
			if (Vector3.Dot(point - array[0], rhs2) >= 0f && num >= 0f)
			{
				Vector3 rhs3 = array[1] - array[2];
				Vector3 rhs4 = array[3] - array[2];
				float num2 = Vector3.Dot(point - array[2], rhs3);
				float num3 = Vector3.Dot(point - array[2], rhs4);
				if (num2 >= 0f && num3 >= 0f)
				{
					worldPosition = point;
					distance = enter;
					return true;
				}
			}
		}
		worldPosition = Vector3.zero;
		distance = 0f;
		return false;
	}

	public static T EnsureComponent<T>(GameObject parent) where T : Component
	{
		T component = parent.GetComponent<T>();
		if (component == null)
		{
			return parent.AddComponent<T>();
		}
		return component;
	}

	public static T DuplicateComponent<T>(T original, GameObject destination) where T : Component
	{
		Type type = original.GetType();
		Component component = destination.AddComponent(type);
		FieldInfo[] fields = type.GetFields();
		foreach (FieldInfo fieldInfo in fields)
		{
			fieldInfo.SetValue(component, fieldInfo.GetValue(original));
		}
		return component as T;
	}

	public static float FlatXZVectorToDegrees(Vector3 vec)
	{
		if (vec.x == 0f && vec.z == 0f)
		{
			return 0f;
		}
		return Mathf.Atan2(vec.x, vec.z) * 57.29578f;
	}

	public static bool ArchiveFile(string filepath, string destFilepath)
	{
		filepath = Path.GetFullPath(filepath);
		destFilepath = Path.GetFullPath(destFilepath);
		if (destFilepath != filepath)
		{
			File.Copy(filepath, destFilepath, overwrite: true);
			UnityEngine.Debug.Log("Archived file " + destFilepath);
			return true;
		}
		return false;
	}

	public static byte[] UTF8ToByteArray(string input)
	{
		return Encoding.UTF8.GetBytes(input);
	}

	public static string ByteArrayToUTF8(byte[] input, int index, int count)
	{
		return Encoding.UTF8.GetString(input, index, count);
	}

	public static byte[] StringToBase64ByteArray(string input)
	{
		return Convert.FromBase64String(input);
	}

	public static string Base64ByteArrayToString(byte[] input, int index, int count)
	{
		return Convert.ToBase64String(input, index, count);
	}

	public static string UTF8ByteArrayToString(byte[] input)
	{
		return Encoding.UTF8.GetString(input);
	}

	public static NativeArray<byte> ConvertToNativeArray(byte[] byteArray, Allocator allocator = Allocator.Persistent)
	{
		NativeArray<byte> result = new NativeArray<byte>(byteArray.Length, allocator, NativeArrayOptions.UninitializedMemory);
		result.CopyFrom(byteArray);
		return result;
	}

	public static int FakeCRC32(byte[] bytes)
	{
		int num = 1;
		foreach (byte b in bytes)
		{
			num ^= b;
		}
		return num;
	}

	public static byte[] Decompress(byte[] compressedBytes)
	{
		using MemoryStream stream = new MemoryStream(compressedBytes);
		using GZipStream gZipStream = new GZipStream(stream, CompressionMode.Decompress);
		using MemoryStream memoryStream = new MemoryStream();
		gZipStream.CopyTo(memoryStream);
		return memoryStream.ToArray();
	}

	public static byte[] Compress(byte[] inputBytes)
	{
		using MemoryStream memoryStream = new MemoryStream();
		using (GZipStream gZipStream = new GZipStream(memoryStream, System.IO.Compression.CompressionLevel.Optimal))
		{
			gZipStream.Write(inputBytes, 0, inputBytes.Length);
		}
		return memoryStream.ToArray();
	}

	public static float Bearing(Transform source, Vector3 point)
	{
		Vector3 vector = source.transform.position - point;
		float target = Mathf.Atan2(0f - vector.x, 0f - vector.z) * 57.29578f;
		return Mathf.DeltaAngle(source.eulerAngles.y, target);
	}

	public static float Pitch(Vector3 sourcePos, Vector3 point)
	{
		Vector3 vector = point - sourcePos;
		float magnitude = vector.magnitude;
		if (magnitude < Mathf.Epsilon)
		{
			return 0f;
		}
		return Mathf.Asin(vector.y / magnitude) * 57.29578f;
	}

	public static float RemapClamped(float low, float high, float lowOut, float highOut, float val)
	{
		return lowOut + (highOut - lowOut) * Mathf.Clamp01((val - low) / (high - low));
	}

	public static float ColorDistance(Color32 c1, Color32 c2)
	{
		long num = ((long)c1.r + (long)c2.r) / 2;
		long num2 = (long)c1.r - (long)c2.r;
		long num3 = (long)c1.g - (long)c2.g;
		long num4 = (long)c1.b - (long)c2.b;
		return Mathf.Sqrt(((512 + num) * num2 * num2 >> 8) + 4 * num3 * num3 + ((767 - num) * num4 * num4 >> 8));
	}

	public static float Pitch(Transform source, Transform toSource)
	{
		Vector3 vector = source.InverseTransformPoint(toSource.position);
		float num = vector.x * vector.x + vector.z * vector.z;
		if (num == 0f)
		{
			return 0f;
		}
		num = Mathf.Sqrt(num);
		return Mathf.Atan2(vector.y, num) * 57.29578f;
	}

	public static float EaseInOutCubic(float t)
	{
		if (!((double)t < 0.5))
		{
			return (t - 1f) * (2f * t - 2f) * (2f * t - 2f) + 1f;
		}
		return 4f * t * t * t;
	}

	public static float EaseInOutQuad(float t)
	{
		if (!(t < 0.5f))
		{
			return -1f + (4f - 2f * t) * t;
		}
		return 2f * t * t;
	}

	public static float EaseInQuad(float t)
	{
		return t * t;
	}

	public static float EaseOutQuad(float t)
	{
		return t * (2f - t);
	}

	public static Vector3 ClampWithinSphere(Vector3 point, Vector3 center, float radius)
	{
		Vector3 vector = point - center;
		float magnitude = vector.magnitude;
		float num = Mathf.Min(radius, magnitude);
		return center + vector / magnitude * num;
	}

	public static Vector3 ClosestPointToCapsule(Vector3 lineA, Vector3 lineB, float radius, Vector3 point)
	{
		Vector3 vector = ClosestPointToSegment(lineA, lineB, point);
		return vector + (point - vector).normalized * radius;
	}

	public static float GetSqDistanceToCapsuleLine(Vector3 worldPoint, CapsuleCollider cc)
	{
		Vector3 lineA = cc.transform.TransformPoint(cc.center + Vector3.up * (cc.height / 2f - cc.radius));
		Vector3 lineB = cc.transform.TransformPoint(cc.center - Vector3.up * (cc.height / 2f - cc.radius));
		return Vector3.SqrMagnitude(ClosestPointToSegment(lineA, lineB, worldPoint) - worldPoint);
	}

	public static Vector3 CapsuleDirectionToVector3(int dir)
	{
		return dir switch
		{
			0 => Vector3.right, 
			1 => Vector3.up, 
			_ => Vector3.forward, 
		};
	}

	public static Vector3 ClosestPointToCylinder(Vector3 lineA, Vector3 lineB, float radius, Vector3 point)
	{
		Vector3 vector = lineB - lineA;
		float magnitude = vector.magnitude;
		if (magnitude == 0f)
		{
			return lineA;
		}
		vector /= magnitude;
		float value = Vector3.Dot(point - lineA, vector);
		Vector3 vector2 = lineA + vector * Mathf.Clamp(value, 0f, magnitude);
		return vector2 + Vector3.ProjectOnPlane(point - vector2, vector).normalized * radius;
	}

	public static float PointToCapsuleSqDistance(Vector3 lineA, Vector3 lineB, float radius, Vector3 point)
	{
		return Vector3.SqrMagnitude(ClosestPointToCapsule(lineA, lineB, radius, point) - point);
	}

	public static float PointToSegmentSqDistance(Vector3 lineA, Vector3 lineB, Vector3 point)
	{
		return Vector3.SqrMagnitude(ClosestPointToSegment(lineA, lineB, point) - point);
	}

	public static float DistanceSqSegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out float t)
	{
		Vector3 vector = q1 - p1;
		Vector3 vector2 = q2 - p2;
		Vector3 rhs = p1 - p2;
		float num = Vector3.Dot(vector, vector);
		float num2 = Vector3.Dot(vector2, vector2);
		float num3 = Vector3.Dot(vector2, rhs);
		if (num <= 1E-08f && num2 <= 1E-08f)
		{
			s = 0f;
			t = 0f;
			return Vector3.Dot(p1 - p2, p1 - p2);
		}
		if (num <= 1E-08f)
		{
			s = 0f;
			t = Mathf.Clamp01(num3 / num2);
		}
		else
		{
			float num4 = Vector3.Dot(vector, rhs);
			if (num2 <= 1E-08f)
			{
				t = 0f;
				s = Mathf.Clamp01((0f - num4) / num);
			}
			else
			{
				float num5 = Vector3.Dot(vector, vector2);
				float num6 = num * num2 - num5 * num5;
				s = ((Mathf.Abs(num6) > 1E-08f) ? Mathf.Clamp01((num5 * num3 - num4 * num2) / num6) : 0f);
				t = (num5 * s + num3) / num2;
				if (t < 0f)
				{
					t = 0f;
					s = Mathf.Clamp01((0f - num4) / num);
				}
				else if (t > 1f)
				{
					t = 1f;
					s = Mathf.Clamp01((num5 - num4) / num);
				}
			}
		}
		Vector3 vector3 = p1 + vector * s;
		Vector3 vector4 = p2 + vector2 * t;
		return Vector3.Dot(vector3 - vector4, vector3 - vector4);
	}

	public static float PointToSegmentDistance(Vector3 lineA, Vector3 lineB, Vector3 point)
	{
		Vector3 rhs = lineB - lineA;
		float magnitude = rhs.magnitude;
		if (magnitude == 0f)
		{
			return 0f;
		}
		rhs /= magnitude;
		return Mathf.Clamp(Vector3.Dot(point - lineA, rhs), 0f, magnitude);
	}

	public static Vector3 ClosestPointToSegment(Vector3 lineA, Vector3 lineB, Vector3 point)
	{
		Vector3 vector = lineB - lineA;
		float magnitude = vector.magnitude;
		if (magnitude == 0f)
		{
			return lineA;
		}
		vector /= magnitude;
		float value = Vector3.Dot(point - lineA, vector);
		return lineA + vector * Mathf.Clamp(value, 0f, magnitude);
	}

	public static float ClampDegrees(float degree, float min, float max)
	{
		degree = (degree % 360f + 360f) % 360f;
		min = (min % 360f + 360f) % 360f;
		max = (max % 360f + 360f) % 360f;
		if (min > max)
		{
			if (degree >= min || degree <= max)
			{
				return degree;
			}
			if (Math.Abs(degree - min) < Math.Abs(degree - max))
			{
				return min;
			}
			return max;
		}
		return Math.Max(min, Math.Min(max, degree));
	}

	public static Vector3 RoundToNearestAxis(Vector3 unitVec)
	{
		Vector3 vector = unitVec;
		vector.x = Mathf.Abs(vector.x);
		vector.y = Mathf.Abs(vector.y);
		vector.z = Mathf.Abs(vector.z);
		float num = Mathf.Max(vector.x, Mathf.Max(vector.y, vector.z));
		int index = 0;
		if (num == vector.y)
		{
			index = 1;
		}
		else if (num == vector.z)
		{
			index = 2;
		}
		vector = Vector3.zero;
		vector[index] = Mathf.Sign(unitVec[index]);
		return vector;
	}

	public static float SqDistanceToLine(Vector3 a, Vector3 b, Vector3 point)
	{
		Vector3 vector = b - a;
		Vector3 lhs = point - a;
		float num = Vector3.Dot(vector, vector);
		if (num <= Mathf.Epsilon)
		{
			return 0f;
		}
		float value = Vector3.Dot(lhs, vector) / num;
		Vector3 vector2 = a + Mathf.Clamp01(value) * vector;
		return Vector3.SqrMagnitude(point - vector2);
	}

	public static float DistanceToLine(Vector3 a, Vector3 b, Vector3 point)
	{
		Vector3 vector = b - a;
		Vector3 lhs = point - a;
		float num = Vector3.Dot(vector, vector);
		if (num <= Mathf.Epsilon)
		{
			return 0f;
		}
		float value = Vector3.Dot(lhs, vector) / num;
		Vector3 b2 = a + Mathf.Clamp01(value) * vector;
		return Vector3.Distance(point, b2);
	}

	public static Vector2 ClosestPointOnRay2D(Vector2 a, Vector2 dir, Vector2 point)
	{
		float magnitude = dir.magnitude;
		if (magnitude == 0f)
		{
			return a;
		}
		Vector2 vector = dir / magnitude;
		float num = Vector2.Dot(vector, point - a);
		return a + vector * num;
	}

	public static float PointOnRayRatio(Vector3 lineA, Vector3 lineB, Vector3 point)
	{
		Vector3 vector = lineB - lineA;
		float magnitude = vector.magnitude;
		if (magnitude == 0f)
		{
			return 0f;
		}
		return Vector3.Dot(vector / magnitude, point - lineA) / magnitude;
	}

	public static T[] CombineArrays<T>(T[] a, T[] b)
	{
		T[] array = new T[a.Length + b.Length];
		Buffer.BlockCopy(a, 0, array, 0, a.Length);
		Buffer.BlockCopy(b, 0, array, a.Length, b.Length);
		return array;
	}

	public static Bounds CalculateCenterAndBoundingHeight(GameObject obj, float padding)
	{
		List<Component> list = new List<Component>();
		obj.transform.GetComponents(typeof(Collider), list);
		Bounds bounds = (list[0] as Collider).bounds;
		Bounds result = new Bounds(bounds.center, bounds.size);
		for (int i = 1; i < list.Count; i++)
		{
			Collider collider = list[i] as Collider;
			result.Encapsulate(collider.bounds);
		}
		result.min -= Vector3.one * padding;
		result.max += Vector3.one * padding;
		return result;
	}

	public static float GetClampedRatio(float lo, float hi, float test)
	{
		if (lo > hi)
		{
			return 1f - Mathf.Min(1f, Mathf.Max(0f, (test - lo) / (hi - lo)));
		}
		if (hi > lo)
		{
			return Mathf.Min(1f, Mathf.Max(0f, (test - lo) / (hi - lo)));
		}
		return 0f;
	}

	public static Vector3 CalculateBezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
	{
		float num = 1f - t;
		float num2 = t * t;
		float num3 = num * num;
		return -3f * num3 * p0 + 3f * num3 * p1 + -6f * num * t * p1 + -3f * num2 * p2 + 3f * num2 * p3 + 6f * num * t * p2;
	}

	public static Vector3 CalculateBezierPoint(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
	{
		float num = 1f - t;
		float num2 = t * t;
		float num3 = num * num;
		float num4 = num3 * num;
		float num5 = num2 * t;
		return num4 * p0 + 3f * num3 * t * p1 + 3f * num * num2 * p2 + num5 * p3;
	}

	public static string CombineURL(string baseUrl, string subURL)
	{
		if (baseUrl.EndsWith("/"))
		{
			baseUrl = baseUrl.Substring(0, baseUrl.Length - 1);
		}
		if (subURL.StartsWith("/"))
		{
			subURL = subURL.Substring(1, subURL.Length - 1);
		}
		return baseUrl + "/" + subURL;
	}

	public static double GetClampedRatioDouble(double lo, double hi, double test)
	{
		if (lo > hi)
		{
			return 1.0 - Math.Min(1.0, Math.Max(0.0, (test - lo) / (hi - lo)));
		}
		if (hi > lo)
		{
			return Math.Min(1.0, Math.Max(0.0, (test - lo) / (hi - lo)));
		}
		return 0.0;
	}

	public static void DrawCross(Vector3 pos, Color color, float radius = 0.4f, float duration = 4f)
	{
		UnityEngine.Debug.DrawLine(pos + new Vector3(radius, 0f, 0f), pos - new Vector3(radius, 0f, 0f), color, duration);
		UnityEngine.Debug.DrawLine(pos + new Vector3(0f, radius, 0f), pos - new Vector3(0f, radius, 0f), color, duration);
		UnityEngine.Debug.DrawLine(pos + new Vector3(0f, 0f, radius), pos - new Vector3(0f, 0f, radius), color, duration);
	}

	public static void DrawDiagCross(Vector3 pos, Color color, float radius = 0.4f, float duration = 4f)
	{
		UnityEngine.Debug.DrawLine(pos + new Vector3(radius, radius, 0f - radius), pos + new Vector3(0f - radius, 0f - radius, radius), color, duration);
		UnityEngine.Debug.DrawLine(pos + new Vector3(0f - radius, radius, radius), pos + new Vector3(radius, 0f - radius, 0f - radius), color, duration);
		UnityEngine.Debug.DrawLine(pos + new Vector3(0f - radius, radius, 0f - radius), pos + new Vector3(radius, 0f - radius, radius), color, duration);
		UnityEngine.Debug.DrawLine(pos + new Vector3(0f - radius, 0f - radius, 0f - radius), pos + new Vector3(radius, radius, radius), color, duration);
	}

	public static Vector2? CircleCircleIntersection(Vector2 p0, Vector2 p1, float r0, float r1, bool positiveSolution)
	{
		float num = Vector3.Distance(p0, p1);
		if (num == 0f)
		{
			return null;
		}
		if (num >= r0 + r1)
		{
			return null;
		}
		if (num <= Mathf.Abs(r0 - r1))
		{
			return null;
		}
		float num2 = (r0 * r0 - r1 * r1 + num * num) / (2f * num);
		float num3 = Mathf.Sqrt(r0 * r0 - num2 * num2);
		float num4 = p0.x + num2 * (p1.x - p0.x) / num;
		float num5 = p0.y + num2 * (p1.y - p0.y) / num;
		if (positiveSolution)
		{
			return new Vector2(num4 - num3 * (p1.y - p0.y) / num, num5 + num3 * (p1.x - p0.x) / num);
		}
		return new Vector2(num4 + num3 * (p1.y - p0.y) / num, num5 - num3 * (p1.x - p0.x) / num);
	}

	public static void AverageQuaternion(ref Vector4 cumulative, float weight, Quaternion newRotation, Quaternion firstRotation)
	{
		if (!AreQuaternionsClose(newRotation, firstRotation))
		{
			newRotation = new Quaternion(0f - newRotation.x, 0f - newRotation.y, 0f - newRotation.z, 0f - newRotation.w);
		}
		cumulative.x += newRotation.x * weight;
		cumulative.y += newRotation.y * weight;
		cumulative.z += newRotation.z * weight;
		cumulative.w += newRotation.w * weight;
	}

	public static bool AreQuaternionsClose(Quaternion q1, Quaternion q2)
	{
		return Quaternion.Dot(q1, q2) >= 0f;
	}

	public static Vector3 ClosestPointOnBoxColliderSurface(Vector3 point, BoxCollider box)
	{
		Vector3 vector = box.ClosestPoint(point);
		Vector3 position = box.transform.InverseTransformPoint(vector) - box.center;
		float num = box.size.x * 0.5f;
		float num2 = box.size.y * 0.5f;
		float num3 = box.size.z * 0.5f;
		if (position.x > num || position.x < 0f - num || position.y > num2 || position.y < 0f - num2 || position.z > num3 || position.z < 0f - num3)
		{
			return vector;
		}
		Vector3 vector2 = new Vector3(num - Mathf.Abs(position.x), num2 - Mathf.Abs(position.y), num3 - Mathf.Abs(position.z));
		float num4 = Mathf.Min(vector2.x, Mathf.Min(vector2.y, vector2.z));
		if (num4 == vector2.x)
		{
			position.x = num * Mathf.Sign(position.x);
		}
		else if (num4 == vector2.y)
		{
			position.y = num2 * Mathf.Sign(position.y);
		}
		else
		{
			position.z = num3 * Mathf.Sign(position.z);
		}
		return box.transform.TransformPoint(position);
	}

	public static bool PointInsideBoxCollider(Vector3 point, BoxCollider box)
	{
		point = box.transform.InverseTransformPoint(point) - box.center;
		float num = box.size.x * 0.5f;
		float num2 = box.size.y * 0.5f;
		float num3 = box.size.z * 0.5f;
		if (point.x < num && point.x > 0f - num && point.y < num2 && point.y > 0f - num2 && point.z < num3 && point.z > 0f - num3)
		{
			return true;
		}
		return false;
	}

	public static void GizmoArrow(Vector3 a, Vector3 b, float shrinkPercent = 0f)
	{
		Vector3 vector = b - a;
		a += vector * shrinkPercent * 0.5f;
		b -= vector * shrinkPercent * 0.5f;
		Gizmos.DrawLine(a, b);
		Vector3 normalized = (b - a).normalized;
		normalized = Quaternion.Euler(0f, -30f, 0f) * normalized;
		Gizmos.DrawLine(b, b - normalized * 0.04f);
		normalized = Quaternion.Euler(0f, 60f, 0f) * normalized;
		Gizmos.DrawLine(b, b - normalized * 0.04f);
	}

	public static void DrawArrow(Vector3 a, Vector3 b, float shrinkPercent = 0f)
	{
		Vector3 vector = b - a;
		a += vector * shrinkPercent * 0.5f;
		b -= vector * shrinkPercent * 0.5f;
		UnityEngine.Debug.DrawLine(a, b, Color.green, 4f);
		Vector3 normalized = (b - a).normalized;
		normalized = Quaternion.Euler(0f, -30f, 0f) * normalized;
		UnityEngine.Debug.DrawLine(b, b - normalized * 0.04f, Color.green, 4f);
		normalized = Quaternion.Euler(0f, 60f, 0f) * normalized;
		UnityEngine.Debug.DrawLine(b, b - normalized * 0.04f, Color.green, 4f);
	}

	public static int SafeFloorToInt(float f)
	{
		return Mathf.FloorToInt(f + 0.01f);
	}

	public static void ClearNulls<T>(List<T> list)
	{
		int count = list.Count;
		while (count-- > 0)
		{
			if (list[count] == null)
			{
				list.RemoveAt(count);
			}
		}
	}

	public static Vector3 FlatForward(Vector3 forward)
	{
		forward.y = Mathf.Epsilon;
		return forward.normalized;
	}

	public static float CircleArea(float r)
	{
		return MathF.PI * r * r;
	}

	public static float ApproximateVolume(Collider collider)
	{
		SphereCollider sphereCollider = collider as SphereCollider;
		if ((bool)sphereCollider)
		{
			float num = sphereCollider.radius * collider.transform.lossyScale.y;
			return 4.1887903f * num * num * num;
		}
		CapsuleCollider capsuleCollider = collider as CapsuleCollider;
		if ((bool)capsuleCollider)
		{
			float num2 = capsuleCollider.radius * collider.transform.lossyScale.y;
			float num3 = Mathf.Max(capsuleCollider.height * collider.transform.lossyScale.y, num2 * 2f) / 2f - num2;
			return MathF.PI * num2 * num2 * (1.3333334f * num2 + num3);
		}
		BoxCollider boxCollider = collider as BoxCollider;
		if ((bool)boxCollider)
		{
			Vector3 zero = Vector3.zero;
			zero.x = collider.transform.lossyScale.x * boxCollider.size.x;
			zero.y = collider.transform.lossyScale.y * boxCollider.size.y;
			zero.z = collider.transform.lossyScale.z * boxCollider.size.z;
			return zero.x * zero.y * zero.z;
		}
		MeshCollider meshCollider = collider as MeshCollider;
		if ((bool)meshCollider)
		{
			return collider.transform.lossyScale.x * meshCollider.sharedMesh.bounds.size.magnitude;
		}
		return 0f;
	}

	public static Vector3 DirToVector3(int coord)
	{
		return coord switch
		{
			0 => Vector3.right, 
			1 => Vector3.up, 
			_ => Vector3.forward, 
		};
	}

	public static float CircleSectorArea(float r, float h)
	{
		if (r == 0f)
		{
			return 0f;
		}
		float num = Mathf.Acos(Mathf.Clamp(Mathf.Abs(h), 0f, r) / r) * 2f;
		if (h < 0f)
		{
			num = MathF.PI * 2f - num;
		}
		return r * r * (num - Mathf.Sin(num)) / 2f;
	}

	public static void EquidistantPoints(float size, int points, Vector2Callback onValue)
	{
		float num = 1f + Mathf.Sqrt(5f) / 4f;
		float num2 = MathF.PI * 2f * num;
		float num3 = 0f;
		for (int i = 0; i < points; i++)
		{
			float num4 = Mathf.Pow((float)i / (float)points, 0.5f);
			if (onValue(new Vector2(Mathf.Cos(num3), Mathf.Sin(num3)) * size * num4))
			{
				num3 += num2;
				continue;
			}
			break;
		}
	}

	public static string PrettifyBytes(int count)
	{
		if (count <= 999)
		{
			return count + "B";
		}
		if (count <= 999000)
		{
			return Mathf.RoundToInt(count / 1000) + "KB";
		}
		return Mathf.RoundToInt(count / 1000000) + "MB";
	}

	public static Quaternion SafeLookRotation(Vector3 diff, Vector3 up)
	{
		if (diff.sqrMagnitude <= 1E-05f)
		{
			return Quaternion.identity;
		}
		return Quaternion.LookRotation(diff, up);
	}

	public static Transform SearchTransformFamily(Transform branch, string target)
	{
		if (branch.name == target)
		{
			return branch;
		}
		Transform transform = null;
		for (int i = 0; i < branch.childCount; i++)
		{
			transform = SearchTransformFamily(branch.GetChild(i), target);
			if (transform != null)
			{
				break;
			}
		}
		return transform;
	}

	public static bool ExploreFile(string filePath)
	{
		if (!File.Exists(filePath))
		{
			return false;
		}
		filePath = Path.GetFullPath(filePath);
		Process.Start("explorer.exe", $"/select,\"{filePath}\"");
		return true;
	}

	public static Texture2D LoadTexture(byte[] data)
	{
		Texture2D texture2D = new Texture2D(1, 1);
		try
		{
			if (!texture2D.LoadImage(data, markNonReadable: true))
			{
				throw new Exception("Failed to load texture from image!");
			}
			return texture2D;
		}
		catch (Exception)
		{
			UnityEngine.Object.DestroyImmediate(texture2D);
			return null;
		}
	}

	public static bool IsOverriden<T>(string methodName)
	{
		MethodInfo method = typeof(T).GetMethod(methodName);
		if (method == null)
		{
			return false;
		}
		return method.GetBaseDefinition().DeclaringType != method.DeclaringType;
	}

	public static int CombineHashes(int a, int b)
	{
		return (17 * 37 + a) * 37 + b;
	}

	public static bool SearchTransformFamily(Transform branch, Transform target)
	{
		if (branch == target)
		{
			return true;
		}
		bool flag = false;
		for (int i = 0; i < branch.childCount; i++)
		{
			flag = SearchTransformFamily(branch.GetChild(i), target);
			if (flag)
			{
				break;
			}
		}
		return flag;
	}

	public static List<T> GetHierarchyComponents<T>(Transform root, int maxLevels) where T : Component
	{
		if (maxLevels <= 0)
		{
			return null;
		}
		if (!root)
		{
			return null;
		}
		List<T> list = new List<T>();
		T component = root.GetComponent<T>();
		if ((bool)component)
		{
			list.Add(component);
		}
		for (int i = 0; i < root.childCount; i++)
		{
			GetHierarchyComponentsRecursive(root.GetChild(i), maxLevels, list);
		}
		return list;
	}

	private static void GetHierarchyComponentsRecursive<T>(Transform branch, int maxLevels, List<T> results) where T : Component
	{
		if (maxLevels > 0)
		{
			T component = branch.GetComponent<T>();
			if ((bool)component)
			{
				results.Add(component);
			}
			for (int i = 0; i < branch.childCount; i++)
			{
				GetHierarchyComponentsRecursive(branch.GetChild(i), maxLevels - 1, results);
			}
		}
	}

	public static T SearchTransformAncestors<T>(Transform branch) where T : Component
	{
		Transform transform = branch;
		while (transform != null)
		{
			T component = transform.GetComponent<T>();
			if ((bool)component)
			{
				return component;
			}
			transform = transform.parent;
		}
		return null;
	}

	public static T LoadFromPreferences<T>(string filename)
	{
		string path = Application.persistentDataPath + "/" + filename + ".bin";
		if (File.Exists(path))
		{
			BinaryFormatter binaryFormatter = new BinaryFormatter();
			object obj = null;
			try
			{
				FileStream fileStream = new FileStream(path, FileMode.Open);
				obj = binaryFormatter.Deserialize(fileStream);
				fileStream.Close();
			}
			catch (Exception)
			{
			}
			return (T)obj;
		}
		return default;
	}

	public static void SaveToPreferences(object obj, string filename)
	{
		string path = Application.persistentDataPath + "/" + filename + ".bin";
		BinaryFormatter binaryFormatter = new BinaryFormatter();
		FileStream fileStream = new FileStream(path, FileMode.Create);
		binaryFormatter.Serialize(fileStream, obj);
		fileStream.Close();
	}

	public static byte[] SerializeObject<T>(T serializableObject)
	{
		IFormatter formatter = new BinaryFormatter();
		using MemoryStream memoryStream = new MemoryStream();
		formatter.Serialize(memoryStream, serializableObject);
		return memoryStream.ToArray();
	}

	public static T DeserializeObject<T>(byte[] serilizedBytes)
	{
		IFormatter formatter = new BinaryFormatter();
		using MemoryStream serializationStream = new MemoryStream(serilizedBytes);
		return (T)formatter.Deserialize(serializationStream);
	}

	public static T FindClosestToSphere<T>(Vector3 point, float radius, int mask, QueryTriggerInteraction queryTrigger = QueryTriggerInteraction.Collide) where T : Component
	{
		Collider[] array = Physics.OverlapSphere(point, radius, mask, queryTrigger);
		if (array == null)
		{
			return null;
		}
		Collider[] array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			T val = SearchTransformAncestors<T>(array2[i].transform);
			if (!(val == null))
			{
				return val;
			}
		}
		return null;
	}

	public static Vector3 ClosestPointOnCircle(Vector3 circleCenter, Vector3 point, float radius)
	{
		Vector3 vector = point - circleCenter;
		vector.y = 0f;
		vector.Normalize();
		return circleCenter + vector * radius;
	}
}
