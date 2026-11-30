using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using family;

namespace GAT
{
	[DisallowMultipleComponent]
	public sealed class WeatherManager : MonoBehaviour, IWorldSerializationParticipant, IRunOvernight
	{
		private struct ActiveWeatherState
		{
			public bool isRaining;

			public bool enableLightning;

			public bool enableFlashFloods;

			public ActiveWeatherState(bool isRaining, bool enableLightning, bool enableFlashFloods)
			{
				this.isRaining = isRaining;
				this.enableLightning = enableLightning;
				this.enableFlashFloods = enableFlashFloods;
			}
		}

		private const int RoofCellsPerChunk = 64;

		private const int PackedRoofWordsPerChunk = 16;

		private const int RoofMaskWordsPerChunk = 2;

		private const string WorldSerializationSectionId = "weather.state";

		[Header("Chunk Streaming")]
		[SerializeField]
		private CameraChunkChangeListener chunkChangeListener;

		[Header("Rain")]
		[SerializeField]
		private Material rainMaterial;

		[Range(0f, 1f)]
		[SerializeField]
		private float rainyChance = 0.2f;

		[Range(1f, 8f)]
		[SerializeField]
		private int dropsPerCell = 4;

		[Min(0.01f)]
		[SerializeField]
		private float rainTopDistance = 300f;

		[Min(0.01f)]
		[SerializeField]
		private float rainBottomDistance;

		[SerializeField]
		private SkyFrameOverride rainSkyOverride;

		[Min(0f)]
		[SerializeField]
		private AudioSource weatherAmbienceLoop;

		[SerializeField]
		private AudioClip rainOutdoors;

		[Min(0f)]
		[SerializeField]
		private float weatherBlendDuration = 1f;

		[Header("Flash Floods")]
		[SerializeField]
		private bool enableFlashFloods;

		[Min(0f)]
		[SerializeField]
		private float flashFloodMinInterval = 30f;

		[Min(0f)]
		[SerializeField]
		private float flashFloodMaxInterval = 60f;

		[Range(0f, 65535f)]
		[SerializeField]
		private ushort flashFloodWaterSize = ushort.MaxValue;

		[Min(1f)]
		[SerializeField]
		private int flashFloodHeightSamples = 10;

		[Header("Lightning")]
		[Min(0f)]
		[SerializeField]
		private float minLightningInterval = 5f;

		[Min(0f)]
		[SerializeField]
		private float maxLightningInterval = 10f;

		[Range(0f, 1f)]
		[SerializeField]
		private float chanceForConsecutiveLightning = 0.5f;

		[Min(0f)]
		[SerializeField]
		private float consecutiveLightningDistanceOffset = 30f;

		[Min(0f)]
		[SerializeField]
		private float minLightningDuration = 0.2f;

		[Min(0f)]
		[SerializeField]
		private float maxLightningDuration = 0.8f;

		[Min(0f)]
		[SerializeField]
		private float maxLightningXZDistance = 200f;

		[Min(0f)]
		[SerializeField]
		private float minLightningSize = 40f;

		[Min(0f)]
		[SerializeField]
		private float maxLightningSize = 100f;

		[Min(0f)]
		[SerializeField]
		private float lightningNoiseFrequency = 8f;

		[Min(0f)]
		[SerializeField]
		private float lightningNoiseAmplitude = 1f;

		[ColorUsage(true, true)]
		[SerializeField]
		private Color lightningAmbientAdd = Color.white;

		[Min(0f)]
		[SerializeField]
		private float lightningScareXZDist = 100f;

		[SerializeField]
		private AudioGroup thunderDistant;

		[SerializeField]
		private AudioGroup thunderClose;

		private bool enableLightning;

		private readonly Dictionary<uint, int> slotByChunk = new Dictionary<uint, int>();

		private uint[] chunkIndicesBySlot;

		private bool[] dirtySlots;

		private byte[] roofHeights;

		private uint[] packedRoofHeights;

		private uint[] roofMasks;

		private int visibleChunkCount;

		private int chunkCapacity;

		private ComputeBuffer roofHeightBuffer;

		private ComputeBuffer roofMaskBuffer;

		private ComputeBuffer chunkIndexBuffer;

		private MaterialPropertyBlock materialProperties;

		private bool subscribed;

		private bool isRaining;

		private float weatherAmbienceTargetVolume = 1f;

		private Coroutine weatherAmbienceFadeCoroutine;

		private Coroutine lightningCoroutine;

		private Coroutine flashFloodCoroutine;

		private bool isLightningActive;

		private Vector3 lightningWorldPosition;

		private float lightningIntensity;

		private float lightningSize = 1f;

		private bool hasDisabledState;

		private ActiveWeatherState disabledState;

		private bool hasPendingSerializedState;

		private ActiveWeatherState pendingState;

		public static WeatherManager ActiveInstance { get; private set; }

		public int VisibleChunkCount => visibleChunkCount;

		public int WaterDropletCount => visibleChunkCount * 64 * dropsPerCell;

		public bool IsRaining => isRaining;

		public bool IsLightningEnabled => enableLightning;

		public bool IsFlashFloodsEnabled => enableFlashFloods;

		public bool IsLightningActive => isLightningActive;

		public Vector3 LightningWorldPosition => lightningWorldPosition;

		public float LightningIntensity => lightningIntensity;

		public float LightningSize => lightningSize;

		private void Awake()
		{
			if (weatherAmbienceLoop != null)
			{
				weatherAmbienceTargetVolume = weatherAmbienceLoop.volume;
				weatherAmbienceLoop.playOnAwake = false;
				weatherAmbienceLoop.Stop();
				weatherAmbienceLoop.volume = 0f;
			}
		}

		private void OnValidate()
		{
			if (chunkChangeListener != null && chunkChangeListener.chunkSize != 8)
			{
				Debug.LogError($"[WeatherManager] CameraChunkChangeListener.chunkSize must be {8}.", this);
			}
			maxLightningInterval = Mathf.Max(minLightningInterval, maxLightningInterval);
			maxLightningDuration = Mathf.Max(minLightningDuration, maxLightningDuration);
			maxLightningSize = Mathf.Max(minLightningSize, maxLightningSize);
			lightningScareXZDist = Mathf.Max(0f, lightningScareXZDist);
			flashFloodMaxInterval = Mathf.Max(flashFloodMinInterval, flashFloodMaxInterval);
			flashFloodHeightSamples = Mathf.Max(1, flashFloodHeightSamples);
		}

		private void OnEnable()
		{
			if (ActiveInstance != null && ActiveInstance != this)
			{
				Debug.LogError("[WeatherManager] Only one active WeatherManager instance is supported.", this);
				base.enabled = false;
				return;
			}
			ActiveInstance = this;
			if (!ValidateConfiguration())
			{
				base.enabled = false;
				return;
			}
			EnsureCapacity();
			chunkChangeListener.Subscribe(OnChunkBecameVisible, OnChunkBecameInvisible);
			subscribed = true;
			World.navManager.onRainRoofHeightsChanged += OnRainRoofHeightsChanged;
			if (hasPendingSerializedState)
			{
				ApplyActiveState(pendingState, instant: true);
				hasPendingSerializedState = false;
				hasDisabledState = false;
				return;
			}
			if (hasDisabledState)
			{
				ApplyActiveState(disabledState, instant: false);
				hasDisabledState = false;
				return;
			}
			if (enableLightning)
			{
				StartLightning();
			}
			if (enableFlashFloods)
			{
				StartFlashFloods();
			}
		}

		private void OnDisable()
		{
			hasDisabledState = true;
			disabledState = new ActiveWeatherState(isRaining, enableLightning, enableFlashFloods);
			if (isRaining)
			{
				StopRain();
			}
			else
			{
				StopLightningCoroutine();
				StopFlashFloodCoroutine();
			}
			StopWeatherAmbience();
			if (subscribed && chunkChangeListener != null)
			{
				chunkChangeListener.Unsubscribe(OnChunkBecameVisible, OnChunkBecameInvisible);
			}
			subscribed = false;
			World.navManager.onRainRoofHeightsChanged -= OnRainRoofHeightsChanged;
			ReleaseBuffers();
			slotByChunk.Clear();
			visibleChunkCount = 0;
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("weather.state", this, 70, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			ActiveWeatherState activeWeatherState = (hasDisabledState ? disabledState : new ActiveWeatherState(isRaining, enableLightning, enableFlashFloods));
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 87, 84, 72);
				binaryWriter.Write(activeWeatherState.isRaining);
				binaryWriter.Write(activeWeatherState.enableLightning);
				binaryWriter.Write(activeWeatherState.enableFlashFloods);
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
				Tools.ReadSerializationMagic(binaryReader, stream, 87, 84, 72, "weather section");
				ActiveWeatherState activeWeatherState = new ActiveWeatherState(binaryReader.ReadBoolean(), binaryReader.ReadBoolean(), binaryReader.ReadBoolean());
				if (stream.Position != stream.Length)
				{
					throw new InvalidDataException("Weather section contains trailing data.");
				}
				pendingState = activeWeatherState;
				hasPendingSerializedState = true;
			}
			yield break;
		}

		private void ApplyActiveState(ActiveWeatherState state, bool instant)
		{
			if (state.isRaining)
			{
				StartRain(instant);
			}
			else
			{
				StopRain(instant);
			}
			if (state.enableLightning)
			{
				StartLightning();
			}
			else
			{
				StopLightning();
			}
			if (state.enableFlashFloods)
			{
				StartFlashFloods();
			}
			else
			{
				StopFlashFloods();
			}
		}

		public void StartRain(bool instant = false)
		{
			if (isRaining)
			{
				StartLightning();
				StartFlashFloods();
				return;
			}
			isRaining = true;
			float blendDuration = (instant ? 0f : weatherBlendDuration);
			CloudManager.ActiveInstance?.SetCloudTriCullEnabled(enabled: false);
			StartWeatherAmbience(blendDuration);
			World.skyManager?.SetActiveSkyFrameOverride(rainSkyOverride, blendDuration);
			StartLightning();
			StartFlashFloods();
		}

		public void StopRain(bool instant = false)
		{
			isRaining = false;
			float num = (instant ? 0f : weatherBlendDuration);
			StopLightning();
			StopFlashFloods();
			if (weatherAmbienceLoop == null)
			{
				CloudManager.ActiveInstance?.SetCloudTriCullEnabled(enabled: true);
			}
			FadeWeatherAmbience(0f, num);
			World.skyManager?.SetActiveSkyFrameOverride(null, num);
		}

		public void RunOvernight()
		{
			DayManager dayManager = World.dayManager;
			if (dayManager == null || dayManager.Day < 3)
			{
				if (isRaining)
				{
					StopRain();
				}
			}
			else if (dayManager.Day == 3 || UnityEngine.Random.value < Mathf.Clamp01(rainyChance))
			{
				StartRain();
			}
			else if (isRaining)
			{
				StopRain();
			}
		}

		private void StartWeatherAmbience(float blendDuration)
		{
			if (!(weatherAmbienceLoop == null) && !(rainOutdoors == null))
			{
				if (weatherAmbienceLoop.clip != rainOutdoors)
				{
					weatherAmbienceLoop.clip = rainOutdoors;
				}
				weatherAmbienceLoop.loop = true;
				if (!weatherAmbienceLoop.isPlaying)
				{
					weatherAmbienceLoop.Play();
				}
				FadeWeatherAmbience(weatherAmbienceTargetVolume, blendDuration);
			}
		}

		private void FadeWeatherAmbience(float targetVolume, float duration)
		{
			if (!(weatherAmbienceLoop == null))
			{
				if (weatherAmbienceFadeCoroutine != null)
				{
					StopCoroutine(weatherAmbienceFadeCoroutine);
				}
				weatherAmbienceFadeCoroutine = StartCoroutine(FadeWeatherAmbienceCoroutine(targetVolume, Mathf.Max(0f, duration)));
			}
		}

		private IEnumerator FadeWeatherAmbienceCoroutine(float targetVolume, float duration)
		{
			float startingVolume = weatherAmbienceLoop.volume;
			if (duration <= 0f)
			{
				weatherAmbienceLoop.volume = targetVolume;
			}
			else
			{
				float elapsed = 0f;
				while (elapsed < duration)
				{
					elapsed += Time.deltaTime;
					weatherAmbienceLoop.volume = Mathf.Lerp(startingVolume, targetVolume, Mathf.Clamp01(elapsed / duration));
					yield return null;
				}
				weatherAmbienceLoop.volume = targetVolume;
			}
			if (Mathf.Approximately(targetVolume, 0f))
			{
				StopWeatherAmbience();
			}
			else
			{
				weatherAmbienceFadeCoroutine = null;
			}
		}

		private void StopWeatherAmbience()
		{
			if (weatherAmbienceFadeCoroutine != null)
			{
				StopCoroutine(weatherAmbienceFadeCoroutine);
				weatherAmbienceFadeCoroutine = null;
			}
			if (!(weatherAmbienceLoop == null))
			{
				weatherAmbienceLoop.Stop();
				weatherAmbienceLoop.volume = 0f;
				CloudManager.ActiveInstance?.SetCloudTriCullEnabled(enabled: true);
			}
		}

		public void StartLightning()
		{
			enableLightning = true;
			if (lightningCoroutine == null)
			{
				lightningCoroutine = StartCoroutine(LightningLoop());
			}
		}

		public void StopLightning()
		{
			enableLightning = false;
			StopLightningCoroutine();
		}

		public void StartFlashFloods()
		{
			enableFlashFloods = true;
			if (flashFloodCoroutine == null)
			{
				flashFloodCoroutine = StartCoroutine(FlashFloodLoop());
			}
		}

		public void StopFlashFloods()
		{
			enableFlashFloods = false;
			StopFlashFloodCoroutine();
		}

		private void LateUpdate()
		{
			UploadDirtySlots();
		}

		private void StopLightningCoroutine()
		{
			if (lightningCoroutine != null)
			{
				StopCoroutine(lightningCoroutine);
				lightningCoroutine = null;
			}
			ClearLightningState();
		}

		private void StopFlashFloodCoroutine()
		{
			if (flashFloodCoroutine != null)
			{
				StopCoroutine(flashFloodCoroutine);
				flashFloodCoroutine = null;
			}
		}

		private IEnumerator FlashFloodLoop()
		{
			while (enableFlashFloods)
			{
				float seconds = UnityEngine.Random.Range(flashFloodMinInterval, flashFloodMaxInterval);
				yield return new WaitForSeconds(seconds);
				if (!enableFlashFloods)
				{
					break;
				}
				TryStartFlashFlood();
			}
			flashFloodCoroutine = null;
		}

		private bool TryStartFlashFlood()
		{
			WaterManager waterManager = World.waterManager;
			Heightfield heightfield = World.heightfield;
			NavManager navManager = World.navManager;
			if (waterManager == null || heightfield == null || navManager == null || !waterManager.TryGetWaterWindowBounds(out var minX, out var minZ, out var maxX, out var maxZ))
			{
				return false;
			}
			float num = float.MinValue;
			Vector2Int worldCell = default;
			int num2 = Mathf.Max(1, flashFloodHeightSamples);
			for (int i = 0; i < num2; i++)
			{
				int num3 = UnityEngine.Random.Range(minX, maxX);
				int num4 = UnityEngine.Random.Range(minZ, maxZ);
				float scaledHeight = heightfield.GetScaledHeight(num3, num4);
				if (!(scaledHeight <= num))
				{
					num = scaledHeight;
					worldCell = new Vector2Int(num3, num4);
				}
			}
			int num5 = Mathf.Clamp(Mathf.FloorToInt(num), 0, 255);
			bool flag = false;
			for (int j = num5; j <= 255; j++)
			{
				Vector3Int vector3Int = new Vector3Int(worldCell.x, j, worldCell.y);
				if (navManager.IsWalkableNavPrevent(vector3Int + Vector3Int.up))
				{
					return false;
				}
				if (navManager.IsWalkableNavPrevent(vector3Int))
				{
					flag = true;
				}
			}
			if (flag || !waterManager.SpawnWaterAtCell(worldCell, (float)(int)flashFloodWaterSize / 65535f))
			{
				return false;
			}
			Vector3 vector = new Vector3((float)worldCell.x + 0.5f, num, (float)worldCell.y + 0.5f);
			Debug.DrawLine(vector, vector + Vector3.up * 300f, Color.red, 5f);
			return true;
		}

		private IEnumerator LightningLoop()
		{
			while (enableLightning)
			{
				float seconds = UnityEngine.Random.Range(minLightningInterval, maxLightningInterval);
				yield return new WaitForSeconds(seconds);
				if (!enableLightning)
				{
					break;
				}
				Vector3 position = GetRandomLightningPosition();
				yield return AnimateLightning(position);
				while (enableLightning && UnityEngine.Random.value < chanceForConsecutiveLightning)
				{
					position = GetConsecutiveLightningPosition(position);
					yield return AnimateLightning(position);
				}
			}
			lightningCoroutine = null;
			ClearLightningState();
		}

		private IEnumerator AnimateLightning(Vector3 position)
		{
			float duration = UnityEngine.Random.Range(minLightningDuration, maxLightningDuration);
			lightningSize = UnityEngine.Random.Range(minLightningSize, maxLightningSize);
			float noiseSeed = UnityEngine.Random.Range(0f, 1000f);
			float elapsed = 0f;
			lightningWorldPosition = position;
			isLightningActive = true;
			if (thunderDistant != null || thunderClose != null)
			{
				float lightningAudioDistance = GetLightningAudioDistance(position);
				float num = Mathf.Max(0f, position.y);
				StartCoroutine(PlayDelayedThunder(position, lightningAudioDistance / 343f, num, num + lightningScareXZDist));
			}
			while (elapsed < duration && enableLightning)
			{
				float num2 = Mathf.PerlinNoise(noiseSeed, elapsed * lightningNoiseFrequency);
				lightningIntensity = num2 * lightningNoiseAmplitude;
				ApplyLightningAmbient(position, lightningIntensity);
				elapsed += Time.deltaTime;
				yield return null;
			}
			ClearLightningState();
		}

		private IEnumerator PlayDelayedThunder(Vector3 position, float delay, float minDistance, float maxDistance)
		{
			if (delay > 0f)
			{
				yield return new WaitForSeconds(delay);
			}
			bool num = GetLightningDistanceXZ(position) <= lightningScareXZDist;
			AudioGroup audioGroup = ((num && thunderClose != null) ? thunderClose : thunderDistant);
			if (num)
			{
				World.commandService?.StartleChildren(lightningScareXZDist);
			}
			if (audioGroup != null)
			{
				World.soundManager?.PlayAudioGroup(position, audioGroup, maxDistance, minDistance);
			}
		}

		private Vector3 GetRandomLightningPosition()
		{
			Vector3 lightningOrigin = GetLightningOrigin();
			Vector2 vector = UnityEngine.Random.insideUnitCircle * maxLightningXZDistance;
			return new Vector3(lightningOrigin.x + vector.x, lightningOrigin.y, lightningOrigin.z + vector.y);
		}

		private Vector3 GetConsecutiveLightningPosition(Vector3 previousPosition)
		{
			Vector3 lightningOrigin = GetLightningOrigin();
			Vector2 vector = UnityEngine.Random.insideUnitCircle.normalized;
			if (vector.sqrMagnitude <= 0.0001f)
			{
				vector = Vector2.right;
			}
			Vector3 result = previousPosition;
			result.x += vector.x * consecutiveLightningDistanceOffset;
			result.z += vector.y * consecutiveLightningDistanceOffset;
			Vector2 vector2 = new Vector2(result.x - lightningOrigin.x, result.z - lightningOrigin.z);
			float num = Mathf.Max(0f, maxLightningXZDistance);
			if (vector2.sqrMagnitude > num * num)
			{
				vector2 = vector2.normalized * num;
				result.x = lightningOrigin.x + vector2.x;
				result.z = lightningOrigin.z + vector2.y;
			}
			return result;
		}

		private Vector3 GetLightningOrigin()
		{
			Camera main = Camera.main;
			Vector3 result = ((main != null) ? main.transform.position : base.transform.position);
			if (CloudManager.ActiveInstance != null)
			{
				result.y = CloudManager.ActiveInstance.CloudHeight;
			}
			return result;
		}

		private float GetLightningAudioDistance(Vector3 position)
		{
			Camera main = Camera.main;
			return Vector3.Distance((main != null) ? main.transform.position : base.transform.position, position);
		}

		private float GetLightningDistanceXZ(Vector3 position)
		{
			Vector3 lightningOrigin = GetLightningOrigin();
			float num = position.x - lightningOrigin.x;
			float num2 = position.z - lightningOrigin.z;
			return Mathf.Sqrt(num * num + num2 * num2);
		}

		private void ApplyLightningAmbient(Vector3 position, float intensity)
		{
			float lightningDistanceXZ = GetLightningDistanceXZ(position);
			float num = 0f;
			if (lightningDistanceXZ <= lightningScareXZDist)
			{
				float t = Mathf.InverseLerp(lightningScareXZDist, 0f, lightningDistanceXZ);
				num = Mathf.Lerp(0.5f, 1f, t);
			}
			SetLightningAmbient(lightningAmbientAdd * (num * intensity));
		}

		private void ClearLightningState()
		{
			isLightningActive = false;
			lightningIntensity = 0f;
			lightningSize = 1f;
			SetLightningAmbient(Color.black);
		}

		private static void SetLightningAmbient(Color addColor)
		{
			SkyManager skyManager = World.skyManager;
			if (skyManager != null)
			{
				skyManager.SetAmbientAddColor(addColor);
			}
			else
			{
				SkyManager.ambientAddColor = addColor;
			}
		}

		private bool ValidateConfiguration()
		{
			if (chunkChangeListener == null)
			{
				Debug.LogError("[WeatherManager] A CameraChunkChangeListener is required.", this);
				return false;
			}
			if (chunkChangeListener.chunkSize != 8)
			{
				Debug.LogError($"[WeatherManager] CameraChunkChangeListener.chunkSize must be {8}.", this);
				return false;
			}
			if (rainMaterial == null)
			{
				Debug.LogError("[WeatherManager] A rain material is required.", this);
				return false;
			}
			return true;
		}

		private void EnsureCapacity()
		{
			int num = Mathf.Max(1, chunkChangeListener.MaxChunkCount);
			if (num != chunkCapacity || roofHeightBuffer == null)
			{
				ReleaseBuffers();
				chunkCapacity = num;
				chunkIndicesBySlot = new uint[chunkCapacity];
				dirtySlots = new bool[chunkCapacity];
				roofHeights = new byte[chunkCapacity * 64];
				packedRoofHeights = new uint[chunkCapacity * 16];
				roofMasks = new uint[chunkCapacity * 2];
				roofHeightBuffer = new ComputeBuffer(chunkCapacity * 16, 4, ComputeBufferType.Structured);
				roofMaskBuffer = new ComputeBuffer(chunkCapacity * 2, 4, ComputeBufferType.Structured);
				chunkIndexBuffer = new ComputeBuffer(chunkCapacity, 4, ComputeBufferType.Structured);
			}
		}

		private void OnChunkBecameVisible(Vector2Int chunk)
		{
			uint num = NavManager.PackHorizontalChunk(chunk.x, chunk.y);
			if (!slotByChunk.ContainsKey(num))
			{
				if (visibleChunkCount >= chunkCapacity)
				{
					Debug.LogError("[WeatherManager] Visible chunk count exceeded the listener capacity.", this);
					return;
				}
				int num2 = visibleChunkCount++;
				slotByChunk.Add(num, num2);
				chunkIndicesBySlot[num2] = num;
				RefreshRoofSlot(num2);
			}
		}

		private void OnChunkBecameInvisible(Vector2Int chunk)
		{
			uint key = NavManager.PackHorizontalChunk(chunk.x, chunk.y);
			if (slotByChunk.TryGetValue(key, out var value))
			{
				int num = visibleChunkCount - 1;
				slotByChunk.Remove(key);
				if (value != num)
				{
					uint num2 = chunkIndicesBySlot[num];
					chunkIndicesBySlot[value] = num2;
					slotByChunk[num2] = value;
					Array.Copy(roofHeights, num * 64, roofHeights, value * 64, 64);
					Array.Copy(packedRoofHeights, num * 16, packedRoofHeights, value * 16, 16);
					Array.Copy(roofMasks, num * 2, roofMasks, value * 2, 2);
					dirtySlots[value] = true;
				}
				dirtySlots[num] = false;
				visibleChunkCount = num;
			}
		}

		private void OnRainRoofHeightsChanged(uint chunkKey)
		{
			if (slotByChunk.TryGetValue(chunkKey, out var value))
			{
				RefreshRoofSlot(value);
			}
		}

		private void RefreshRoofSlot(int slot)
		{
			if (slot >= 0 && slot < visibleChunkCount)
			{
				uint chunkKey = chunkIndicesBySlot[slot];
				int num = slot * 64;
				World.navManager.CopyRainRoofData(chunkKey, roofHeights, num, out var roofMaskLow, out var roofMaskHigh);
				roofMasks[slot * 2] = roofMaskLow;
				roofMasks[slot * 2 + 1] = roofMaskHigh;
				int num2 = slot * 16;
				for (int i = 0; i < 16; i++)
				{
					int num3 = num + i * 4;
					packedRoofHeights[num2 + i] = (uint)(roofHeights[num3] | (roofHeights[num3 + 1] << 8) | (roofHeights[num3 + 2] << 16) | (roofHeights[num3 + 3] << 24));
				}
				dirtySlots[slot] = true;
			}
		}

		private void UploadDirtySlots()
		{
			if (roofHeightBuffer == null)
			{
				return;
			}
			for (int i = 0; i < visibleChunkCount; i++)
			{
				if (dirtySlots[i])
				{
					roofHeightBuffer.SetData(packedRoofHeights, i * 16, i * 16, 16);
					roofMaskBuffer.SetData(roofMasks, i * 2, i * 2, 2);
					chunkIndexBuffer.SetData(chunkIndicesBySlot, i, i, 1);
					dirtySlots[i] = false;
				}
			}
		}

		public void RenderForCamera(UnsafeCommandBuffer cmd, Camera camera)
		{
			if (cmd != null && !(camera == null) && base.isActiveAndEnabled && isRaining && visibleChunkCount != 0 && !(rainMaterial == null) && roofHeightBuffer != null && roofMaskBuffer != null && chunkIndexBuffer != null)
			{
				UploadDirtySlots();
				if (materialProperties == null)
				{
					materialProperties = new MaterialPropertyBlock();
				}
				materialProperties.Clear();
				materialProperties.SetBuffer(Constants.rainRoofHeightsID, roofHeightBuffer);
				materialProperties.SetBuffer(Constants.rainRoofMasksID, roofMaskBuffer);
				materialProperties.SetBuffer(Constants.rainChunkIndicesID, chunkIndexBuffer);
				materialProperties.SetInt(Constants.rainChunkCountID, visibleChunkCount);
				materialProperties.SetInt(Constants.rainDropsPerCellID, dropsPerCell);
				materialProperties.SetFloat(Constants.rainBottomYID, Mathf.Max(0f, camera.transform.position.y - rainBottomDistance));
				materialProperties.SetFloat(Constants.rainTopYID, camera.transform.position.y + rainTopDistance);
				int instanceCount = visibleChunkCount * 64 * dropsPerCell;
				cmd.DrawProcedural(Matrix4x4.identity, rainMaterial, 0, MeshTopology.Triangles, 3, instanceCount, materialProperties);
			}
		}

		private void ReleaseBuffers()
		{
			roofHeightBuffer?.Release();
			roofMaskBuffer?.Release();
			chunkIndexBuffer?.Release();
			roofHeightBuffer = null;
			roofMaskBuffer = null;
			chunkIndexBuffer = null;
			chunkCapacity = 0;
		}
	}
}
