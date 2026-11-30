using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATSoundManager : MonoBehaviour
	{
		[Serializable]
		public class SoundTemplate
		{
			public string eventName;

			public AudioGroup cluster;

			public AudioGroup single;

			public float aliveTime = 0.5f;

			public float fadeInTime = 0.1f;

			public float fadeOutTime = 0.2f;
		}

		private class ClusterSoundSource
		{
			public AudioSource source;

			public float lastUpdateTime;

			public SoundTemplate soundTemplate;

			public Vector3 targetPosition;
		}

		private struct ClusterSample
		{
			public ushort eventId;

			public Vector3 position;
		}

		private class Cluster
		{
			public readonly List<ClusterSample> samples = new List<ClusterSample>();

			public Vector3 position;
		}

		private enum WaterAudioMode
		{
			None = 0,
			Slow = 1,
			Fast = 2
		}

		private class WaterLoopSource
		{
			public AudioSource source;

			public WaterAudioMode mode;

			public float targetVolume;
		}

		private class WaterAudioState
		{
			public Vector3 targetPosition;

			public float flowHeuristic;

			public float smoothedFlowHeuristic;

			public WaterAudioMode desiredMode;

			public WaterLoopSource current;

			public WaterLoopSource fading;

			public float transitionCooldownUntil;

			public int lastSnapshotVersion;

			public bool visible;
		}

		private const int KMeansK = 10;

		private const float ClusterAudioSourceMaxDistance = 32f;

		private const float WaterTransitionCooldown = 1f;

		private const float WaterHeuristicSmoothing = 2f;

		[Header("Audio Pool")]
		[SerializeField]
		private AudioSource gatInstanceAudioSourceTemplate;

		[SerializeField]
		private int preloadAudioSourceCount = 10;

		[SerializeField]
		private int maxGATSinglesPlayed = 10;

		[SerializeField]
		private int maxOtherSoundsPlayed = 32;

		[SerializeField]
		public List<SoundTemplate> clusterSoundTemplates = new List<SoundTemplate>();

		[SerializeField]
		private float clusterMatchMinDistance = 10f;

		[SerializeField]
		private float clusterToTargetLerp = 5f;

		[SerializeField]
		private bool debugSoundSources;

		[SerializeField]
		private AudioSource globalSoundSource;

		[Header("Water Audio")]
		[Min(0f)]
		[SerializeField]
		private int maxWaterSources = 10;

		[SerializeField]
		private CameraChunkChangeListener waterAudioChunkListener;

		[SerializeField]
		private AudioSource waterAudioSourceTemplate;

		[SerializeField]
		private AudioClip slowWaterLoop;

		[SerializeField]
		private AudioClip fastWaterLoop;

		[Min(0f)]
		[SerializeField]
		private float waterMinSlowFlowHeuristic = 0.1f;

		[Min(0f)]
		[SerializeField]
		private float waterMinFastFlowHeuristic = 0.5f;

		[Min(0f)]
		[SerializeField]
		private float waterMaxFastFlowHeuristic = 1f;

		[SerializeField]
		private float waterMinPitch = 0.8f;

		[SerializeField]
		private float waterMaxPitch = 1.2f;

		[Min(0f)]
		[SerializeField]
		private float waterMinVolume = 0.5f;

		[Min(0f)]
		[SerializeField]
		private float waterMaxVolume = 1f;

		[Min(0f)]
		[SerializeField]
		private float waterFadeDuration = 1f;

		[Min(0f)]
		[SerializeField]
		private float waterPositionLerp = 5f;

		private readonly List<ClusterSoundSource> activeClusterSoundSources = new List<ClusterSoundSource>();

		private readonly List<Vector3> currentBatchPositions = new List<Vector3>();

		private readonly Cluster[] clusters = new Cluster[10];

		private readonly Dictionary<ushort, SoundTemplate> soundTemplateByEventId = new Dictionary<ushort, SoundTemplate>();

		private readonly HashSet<AudioSource> activeGATSingleSources = new HashSet<AudioSource>();

		private readonly Queue<AudioSource> _availableSources = new Queue<AudioSource>();

		private readonly Dictionary<Vector2Int, WaterAudioState> activeWaterAudioStates = new Dictionary<Vector2Int, WaterAudioState>();

		private readonly Queue<AudioSource> availableWaterSources = new Queue<AudioSource>();

		private readonly List<Vector2Int> waterStatesToRemove = new List<Vector2Int>();

		private int _totalSourceCount;

		private int totalWaterSourceCount;

		private int waterSnapshotVersion;

		private bool waterChunkListenerSubscribed;

		private bool hasPendingSamples;

		private bool shouldDigestClusteredSounds;

		private void Awake()
		{
			EnsureClustersInitialized();
			BuildAudioSourcePool();
		}

		private void OnEnable()
		{
			SubscribeClusterEventListeners();
			SubscribeWaterAudioListeners();
		}

		private void OnDisable()
		{
			UnsubscribeClusterEventListeners();
			UnsubscribeWaterAudioListeners();
			StopAllWaterAudioImmediately();
			FinishCurrentBatch();
			shouldDigestClusteredSounds = false;
		}

		private void OnValidate()
		{
			maxWaterSources = Mathf.Max(0, maxWaterSources);
			waterMinSlowFlowHeuristic = Mathf.Max(0f, waterMinSlowFlowHeuristic);
			waterMinFastFlowHeuristic = Mathf.Max(waterMinSlowFlowHeuristic, waterMinFastFlowHeuristic);
			waterMaxFastFlowHeuristic = Mathf.Max(waterMinFastFlowHeuristic, waterMaxFastFlowHeuristic);
			waterMaxPitch = Mathf.Max(waterMinPitch, waterMaxPitch);
			waterMaxVolume = Mathf.Max(waterMinVolume, waterMaxVolume);
			waterFadeDuration = Mathf.Max(0f, waterFadeDuration);
			waterPositionLerp = Mathf.Max(0f, waterPositionLerp);
		}

		private void SubscribeWaterAudioListeners()
		{
			if (waterAudioChunkListener != null && waterAudioChunkListener.chunkSize == 8)
			{
				waterAudioChunkListener.Subscribe(null, OnWaterChunkBecameInvisible);
				waterChunkListenerSubscribed = true;
			}
			else if (waterAudioChunkListener != null)
			{
				Debug.LogError($"[GATSoundManager] CameraChunkChangeListener.chunkSize must be {8}.", this);
			}
			World.waterManager.onWaterNavigationUpdated += OnWaterNavigationUpdated;
		}

		private void UnsubscribeWaterAudioListeners()
		{
			if (waterChunkListenerSubscribed && waterAudioChunkListener != null)
			{
				waterAudioChunkListener.Unsubscribe(null, OnWaterChunkBecameInvisible);
				waterChunkListenerSubscribed = false;
			}
			World.waterManager.onWaterNavigationUpdated -= OnWaterNavigationUpdated;
		}

		private void BuildAudioSourcePool()
		{
			if (!(gatInstanceAudioSourceTemplate == null))
			{
				for (int i = 0; i < preloadAudioSourceCount; i++)
				{
					AudioSource audioSource = UnityEngine.Object.Instantiate(gatInstanceAudioSourceTemplate);
					audioSource.gameObject.SetActive(value: false);
					audioSource.transform.SetParent(base.transform);
					_availableSources.Enqueue(audioSource);
					_totalSourceCount++;
				}
			}
		}

		private AudioSource TakeAudioSource()
		{
			if (_availableSources.Count > 0)
			{
				return _availableSources.Dequeue();
			}
			if (gatInstanceAudioSourceTemplate != null && _totalSourceCount < maxOtherSoundsPlayed)
			{
				AudioSource audioSource = UnityEngine.Object.Instantiate(gatInstanceAudioSourceTemplate);
				audioSource.gameObject.SetActive(value: false);
				audioSource.transform.SetParent(base.transform);
				_totalSourceCount++;
				return audioSource;
			}
			return null;
		}

		private void ReturnAudioSource(AudioSource source)
		{
			if (!(source == null))
			{
				activeGATSingleSources.Remove(source);
				source.Stop();
				source.clip = null;
				source.gameObject.SetActive(value: false);
				_availableSources.Enqueue(source);
			}
		}

		private IEnumerator ReturnAudioSourceAfterDelay(AudioSource source, float delay)
		{
			yield return new WaitForSeconds(delay);
			ReturnAudioSource(source);
		}

		private AudioSource TakeWaterAudioSource(Vector3 priorityPosition)
		{
			if (availableWaterSources.Count > 0)
			{
				return availableWaterSources.Dequeue();
			}
			int num = Mathf.Max(0, maxWaterSources);
			if (waterAudioSourceTemplate != null && totalWaterSourceCount < num)
			{
				AudioSource audioSource = UnityEngine.Object.Instantiate(waterAudioSourceTemplate);
				audioSource.gameObject.SetActive(value: false);
				audioSource.transform.SetParent(base.transform);
				totalWaterSourceCount++;
				return audioSource;
			}
			WaterAudioState waterAudioState = null;
			float num2 = float.MaxValue;
			Camera main = Camera.main;
			if (main != null)
			{
				num2 = (priorityPosition - main.transform.position).sqrMagnitude;
			}
			float num3 = num2;
			foreach (WaterAudioState value in activeWaterAudioStates.Values)
			{
				if (value.visible && value.current != null && value.fading == null && !(value.current.source == null))
				{
					float num4 = ((main != null) ? (value.targetPosition - main.transform.position).sqrMagnitude : 0f);
					if (!(num4 <= num3))
					{
						num3 = num4;
						waterAudioState = value;
					}
				}
			}
			if (waterAudioState == null)
			{
				return null;
			}
			AudioSource source = waterAudioState.current.source;
			waterAudioState.current = null;
			source.Stop();
			source.clip = null;
			source.volume = 0f;
			source.gameObject.SetActive(value: false);
			source.transform.SetParent(base.transform);
			return source;
		}

		private void ReturnWaterAudioSource(AudioSource source)
		{
			if (!(source == null))
			{
				source.Stop();
				source.clip = null;
				source.volume = ((waterAudioSourceTemplate != null) ? waterAudioSourceTemplate.volume : 1f);
				source.gameObject.SetActive(value: false);
				source.transform.SetParent(base.transform);
				availableWaterSources.Enqueue(source);
			}
		}

		private static AudioClip GetWaterAudioClip(WaterAudioMode mode, AudioClip slowClip, AudioClip fastClip)
		{
			return mode switch
			{
				WaterAudioMode.Fast => fastClip, 
				WaterAudioMode.Slow => slowClip, 
				_ => null, 
			};
		}

		private WaterAudioMode GetWaterAudioMode(float flowHeuristic)
		{
			if (float.IsNaN(flowHeuristic) || float.IsInfinity(flowHeuristic))
			{
				return WaterAudioMode.None;
			}
			float num = Mathf.Max(0f, waterMinSlowFlowHeuristic);
			float num2 = Mathf.Max(num, waterMinFastFlowHeuristic);
			if (flowHeuristic < num)
			{
				return WaterAudioMode.None;
			}
			if (flowHeuristic >= num2 && fastWaterLoop != null)
			{
				return WaterAudioMode.Fast;
			}
			if (!(slowWaterLoop != null))
			{
				return WaterAudioMode.None;
			}
			return WaterAudioMode.Slow;
		}

		private float GetWaterParameterT(WaterAudioMode mode, float flowHeuristic)
		{
			float num = Mathf.Max(0f, waterMinSlowFlowHeuristic);
			float num2 = Mathf.Max(num, waterMinFastFlowHeuristic);
			float a = ((mode == WaterAudioMode.Fast) ? num2 : num);
			float b = ((mode == WaterAudioMode.Fast) ? Mathf.Max(num2, waterMaxFastFlowHeuristic) : num2);
			return Mathf.InverseLerp(a, b, flowHeuristic);
		}

		private void UpdateWaterAudioProperties(WaterLoopSource waterSource, float flowHeuristic)
		{
			if (waterSource != null && !(waterSource.source == null))
			{
				float waterParameterT = GetWaterParameterT(waterSource.mode, flowHeuristic);
				waterSource.source.pitch = Mathf.Lerp(waterMinPitch, waterMaxPitch, waterParameterT);
				waterSource.targetVolume = Mathf.Lerp(waterMinVolume, waterMaxVolume, waterParameterT);
			}
		}

		private void OnWaterChunkBecameInvisible(Vector2Int chunk)
		{
			if (activeWaterAudioStates.TryGetValue(chunk, out var value))
			{
				value.visible = false;
				SetDesiredWaterMode(value, WaterAudioMode.None);
			}
		}

		private void OnWaterNavigationUpdated(int originChunkX, int originChunkZ, int resolution, WaterNavChunkData[] chunkData)
		{
			if (resolution <= 0 || chunkData == null || chunkData.Length != resolution * resolution || waterAudioChunkListener == null)
			{
				return;
			}
			int num = ++waterSnapshotVersion;
			foreach (Vector2Int item in waterAudioChunkListener.CurrentlyVisible)
			{
				int num2 = item.x - originChunkX;
				int num3 = item.y - originChunkZ;
				if (num2 < 0 || num2 >= resolution || num3 < 0 || num3 >= resolution)
				{
					continue;
				}
				WaterNavChunkData waterNavChunkData = chunkData[num3 * resolution + num2];
				WaterAudioMode waterAudioMode = GetWaterAudioMode(waterNavChunkData.flowHeuristic);
				if (!activeWaterAudioStates.TryGetValue(item, out var value))
				{
					if (waterAudioMode == WaterAudioMode.None)
					{
						continue;
					}
					value = new WaterAudioState
					{
						flowHeuristic = waterNavChunkData.flowHeuristic,
						smoothedFlowHeuristic = waterNavChunkData.flowHeuristic,
						desiredMode = WaterAudioMode.None
					};
					activeWaterAudioStates.Add(item, value);
				}
				value.visible = true;
				value.lastSnapshotVersion = num;
				value.flowHeuristic = waterNavChunkData.flowHeuristic;
				if (waterAudioMode != WaterAudioMode.None)
				{
					value.targetPosition = new Vector3((float)(item.x * 8) + 4f, waterNavChunkData.surfaceY, (float)(item.y * 8) + 4f);
				}
				SetDesiredWaterMode(value, waterAudioMode);
			}
			foreach (WaterAudioState value2 in activeWaterAudioStates.Values)
			{
				if (value2.visible && value2.lastSnapshotVersion != num)
				{
					value2.visible = false;
					SetDesiredWaterMode(value2, WaterAudioMode.None);
				}
			}
		}

		private void SetDesiredWaterMode(WaterAudioState state, WaterAudioMode desiredMode)
		{
			if (desiredMode == WaterAudioMode.None)
			{
				state.desiredMode = WaterAudioMode.None;
				if (state.fading != null)
				{
					ReturnWaterAudioSource(state.fading.source);
					state.fading = null;
				}
				return;
			}
			state.desiredMode = desiredMode;
			if (state.current == null)
			{
				TryStartWaterAudio(state);
				return;
			}
			if (state.current.mode == desiredMode)
			{
				if (state.fading != null)
				{
					ReturnWaterAudioSource(state.fading.source);
					state.fading = null;
				}
				return;
			}
			if (state.fading != null)
			{
				if (state.fading.mode == desiredMode)
				{
					return;
				}
				ReturnWaterAudioSource(state.fading.source);
				state.fading = null;
			}
			if (!(Time.time < state.transitionCooldownUntil))
			{
				AudioSource audioSource = TakeWaterAudioSource(state.targetPosition);
				if (audioSource == null)
				{
					SwitchWaterAudio(state.current, desiredMode);
				}
				else
				{
					state.fading = StartWaterAudio(audioSource, desiredMode, state.targetPosition, 0f);
				}
			}
		}

		private void TryStartWaterAudio(WaterAudioState state)
		{
			if (state.desiredMode != WaterAudioMode.None && state.current == null && !(Time.time < state.transitionCooldownUntil))
			{
				AudioSource audioSource = TakeWaterAudioSource(state.targetPosition);
				if (!(audioSource == null))
				{
					state.current = StartWaterAudio(audioSource, state.desiredMode, state.targetPosition, 0f);
				}
			}
		}

		private WaterLoopSource StartWaterAudio(AudioSource source, WaterAudioMode mode, Vector3 position, float initialVolume)
		{
			AudioClip waterAudioClip = GetWaterAudioClip(mode, slowWaterLoop, fastWaterLoop);
			if (source == null || waterAudioClip == null)
			{
				return null;
			}
			float targetVolume = ((waterAudioSourceTemplate != null) ? Mathf.Max(0f, waterAudioSourceTemplate.volume) : 1f);
			source.transform.SetParent(base.transform);
			source.transform.position = position;
			source.loop = true;
			source.playOnAwake = false;
			source.clip = waterAudioClip;
			source.volume = initialVolume;
			source.gameObject.SetActive(value: true);
			source.time = ((waterAudioClip.length > 0f) ? UnityEngine.Random.Range(0f, waterAudioClip.length) : 0f);
			source.Play();
			return new WaterLoopSource
			{
				source = source,
				mode = mode,
				targetVolume = targetVolume
			};
		}

		private void SwitchWaterAudio(WaterLoopSource waterSource, WaterAudioMode mode)
		{
			AudioClip waterAudioClip = GetWaterAudioClip(mode, slowWaterLoop, fastWaterLoop);
			if (waterSource != null && !(waterSource.source == null) && !(waterAudioClip == null))
			{
				waterSource.source.Stop();
				waterSource.source.clip = waterAudioClip;
				waterSource.source.time = ((waterAudioClip.length > 0f) ? UnityEngine.Random.Range(0f, waterAudioClip.length) : 0f);
				waterSource.source.Play();
				waterSource.mode = mode;
			}
		}

		private void StopAllWaterAudioImmediately()
		{
			foreach (WaterAudioState value in activeWaterAudioStates.Values)
			{
				if (value.current != null)
				{
					ReturnWaterAudioSource(value.current.source);
				}
				if (value.fading != null)
				{
					ReturnWaterAudioSource(value.fading.source);
				}
			}
			activeWaterAudioStates.Clear();
		}

		private void UpdateWaterAudio()
		{
			float positionLerp = Mathf.Clamp01(waterPositionLerp * Time.deltaTime);
			waterStatesToRemove.Clear();
			foreach (KeyValuePair<Vector2Int, WaterAudioState> activeWaterAudioState in activeWaterAudioStates)
			{
				WaterAudioState value = activeWaterAudioState.Value;
				TryStartWaterAudio(value);
				float t = Mathf.Clamp01(Time.deltaTime * 2f);
				value.smoothedFlowHeuristic = Mathf.Lerp(value.smoothedFlowHeuristic, value.flowHeuristic, t);
				UpdateWaterAudioProperties(value.current, value.smoothedFlowHeuristic);
				UpdateWaterAudioProperties(value.fading, value.smoothedFlowHeuristic);
				if (value.desiredMode != WaterAudioMode.None)
				{
					MoveWaterAudioSource(value.current, value.targetPosition, positionLerp);
					MoveWaterAudioSource(value.fading, value.targetPosition, positionLerp);
				}
				if (value.fading != null)
				{
					FadeWaterAudioSource(value.current, 0f);
					FadeWaterAudioSource(value.fading, value.fading.targetVolume);
					if (value.current == null || value.current.source == null || value.current.source.volume <= 0.001f)
					{
						if (value.current != null)
						{
							ReturnWaterAudioSource(value.current.source);
						}
						value.current = value.fading;
						value.fading = null;
						value.transitionCooldownUntil = Time.time + 1f;
						if (value.current != null && value.current.mode != value.desiredMode)
						{
							SetDesiredWaterMode(value, value.desiredMode);
						}
					}
				}
				else if (value.current != null)
				{
					if (value.desiredMode == WaterAudioMode.None)
					{
						FadeWaterAudioSource(value.current, 0f);
						if (value.current.source == null || value.current.source.volume <= 0.001f)
						{
							ReturnWaterAudioSource(value.current.source);
							value.current = null;
						}
					}
					else if (value.current.mode != value.desiredMode)
					{
						SetDesiredWaterMode(value, value.desiredMode);
					}
					else
					{
						FadeWaterAudioSource(value.current, value.current.targetVolume);
					}
				}
				if (value.current == null && value.fading == null && value.desiredMode == WaterAudioMode.None)
				{
					waterStatesToRemove.Add(activeWaterAudioState.Key);
				}
			}
			for (int i = 0; i < waterStatesToRemove.Count; i++)
			{
				activeWaterAudioStates.Remove(waterStatesToRemove[i]);
			}
		}

		private static void MoveWaterAudioSource(WaterLoopSource waterSource, Vector3 targetPosition, float positionLerp)
		{
			if (waterSource != null && !(waterSource.source == null))
			{
				waterSource.source.transform.position = Vector3.Lerp(waterSource.source.transform.position, targetPosition, positionLerp);
			}
		}

		private void FadeWaterAudioSource(WaterLoopSource waterSource, float targetVolume)
		{
			if (waterSource != null && !(waterSource.source == null))
			{
				if (waterFadeDuration <= 0f)
				{
					waterSource.source.volume = targetVolume;
					return;
				}
				float maxDelta = Time.deltaTime / waterFadeDuration;
				waterSource.source.volume = Mathf.MoveTowards(waterSource.source.volume, targetVolume, maxDelta);
			}
		}

		public void PlayOneShot(AudioClip clip, float volumeScale = 1f)
		{
			globalSoundSource?.PlayOneShot(clip, volumeScale);
		}

		public void PlayOneShot(Vector3 position, AudioClip clip, float volumeScale = 1f)
		{
			if (clip == null)
			{
				return;
			}
			AudioSource audioSource = TakeAudioSource();
			if (!(audioSource == null))
			{
				audioSource.transform.SetParent(null);
				audioSource.pitch = 1f;
				audioSource.loop = false;
				audioSource.transform.position = position;
				audioSource.clip = clip;
				audioSource.volume = volumeScale;
				if (gatInstanceAudioSourceTemplate != null)
				{
					audioSource.minDistance = gatInstanceAudioSourceTemplate.minDistance;
					audioSource.maxDistance = gatInstanceAudioSourceTemplate.maxDistance;
				}
				audioSource.gameObject.SetActive(value: true);
				audioSource.Play();
				StartCoroutine(ReturnAudioSourceAfterDelay(audioSource, clip.length));
			}
		}

		public void PlayAudioGroup(AudioGroup audioGroup)
		{
			if ((bool)Camera.main)
			{
				PlayAudioGroupAt(Camera.main.transform.position, audioGroup, cameraSound: true, isGATSingle: false, null, null);
			}
		}

		public bool PlayAudioGroup(Vector3 position, AudioGroup audioGroup, float? overrideMaxDistance = null, float? overrideMinDistance = null)
		{
			return PlayAudioGroupAt(position, audioGroup, cameraSound: false, isGATSingle: false, overrideMaxDistance, overrideMinDistance);
		}

		public bool PlayGATSingle(Vector3 position, AudioGroup audioGroup)
		{
			return PlayAudioGroupAt(position, audioGroup, cameraSound: false, isGATSingle: true, null, null);
		}

		private bool PlayAudioGroupAt(Vector3 position, AudioGroup audioGroup, bool cameraSound, bool isGATSingle, float? overrideMaxDistance, float? overrideMinDistance)
		{
			if (isGATSingle && activeGATSingleSources.Count >= Mathf.Max(0, maxGATSinglesPlayed))
			{
				return false;
			}
			if (!TryGetRandomClip(audioGroup, out var clip))
			{
				return false;
			}
			AudioSource audioSource = TakeAudioSource();
			if (audioSource == null)
			{
				return false;
			}
			audioSource.transform.SetParent((!cameraSound) ? null : Camera.main?.transform);
			audioSource.pitch = 1f + UnityEngine.Random.Range(0f - audioGroup.pitchRandom, audioGroup.pitchRandom);
			audioSource.loop = false;
			audioSource.transform.position = position;
			audioSource.clip = clip;
			audioSource.volume = audioGroup.volume;
			audioSource.gameObject.SetActive(value: true);
			float num = Mathf.Max(0f, overrideMinDistance ?? gatInstanceAudioSourceTemplate.minDistance);
			float maxDistance = Mathf.Max(num, overrideMaxDistance ?? gatInstanceAudioSourceTemplate.maxDistance);
			audioSource.Play();
			audioSource.maxDistance = maxDistance;
			audioSource.minDistance = num;
			if (isGATSingle)
			{
				activeGATSingleSources.Add(audioSource);
			}
			StartCoroutine(ReturnAudioSourceAfterDelay(audioSource, clip.length));
			return true;
		}

		private static bool TryGetRandomClip(AudioGroup audioGroup, out AudioClip clip)
		{
			clip = null;
			if (audioGroup == null || audioGroup.clips == null || audioGroup.clips.Length == 0)
			{
				return false;
			}
			int num = UnityEngine.Random.Range(0, audioGroup.clips.Length);
			for (int i = 0; i < audioGroup.clips.Length; i++)
			{
				AudioClip audioClip = audioGroup.clips[(num + i) % audioGroup.clips.Length];
				if (!(audioClip == null))
				{
					clip = audioClip;
					return true;
				}
			}
			return false;
		}

		public void MarkSamplePoint(ushort eventId, Vector3 samplePosition)
		{
			if (eventId == 0)
			{
				return;
			}
			Camera main = Camera.main;
			if (main != null && (samplePosition - main.transform.position).sqrMagnitude > 1024f)
			{
				return;
			}
			EnsureClustersInitialized();
			if (!hasPendingSamples)
			{
				ClearCurrentClusterSamples();
				currentBatchPositions.Clear();
				hasPendingSamples = true;
			}
			int num = 0;
			float num2 = float.MaxValue;
			for (int i = 0; i < 10; i++)
			{
				float sqrMagnitude = (samplePosition - clusters[i].position).sqrMagnitude;
				if (sqrMagnitude < num2)
				{
					num2 = sqrMagnitude;
					num = i;
				}
			}
			clusters[num].samples.Add(new ClusterSample
			{
				eventId = eventId,
				position = samplePosition
			});
			currentBatchPositions.Add(samplePosition);
		}

		private void UpdateClusteredSounds()
		{
			if (!hasPendingSamples || currentBatchPositions.Count == 0)
			{
				FinishCurrentBatch();
				return;
			}
			for (int i = 0; i < 10; i++)
			{
				Cluster cluster = clusters[i];
				if (cluster.samples.Count == 0)
				{
					int index = UnityEngine.Random.Range(0, currentBatchPositions.Count);
					cluster.position = currentBatchPositions[index];
				}
			}
			for (int j = 0; j < 10; j++)
			{
				Cluster cluster2 = clusters[j];
				if (cluster2.samples.Count != 0)
				{
					Vector3 zero = Vector3.zero;
					for (int k = 0; k < cluster2.samples.Count; k++)
					{
						zero += cluster2.samples[k].position;
					}
					cluster2.position = zero / cluster2.samples.Count;
				}
			}
			HashSet<ClusterSoundSource> hashSet = new HashSet<ClusterSoundSource>();
			for (int l = 0; l < 10; l++)
			{
				Cluster cluster3 = clusters[l];
				for (int m = 0; m < cluster3.samples.Count; m++)
				{
					ClusterSample clusterSample = cluster3.samples[m];
					if (!soundTemplateByEventId.TryGetValue(clusterSample.eventId, out var value) || value == null)
					{
						continue;
					}
					if (!HasUsableAudioGroup(value.cluster))
					{
						PlayGATSingle(clusterSample.position, value.single);
					}
					else
					{
						if (AlreadyHandledInCluster(cluster3, m, clusterSample.eventId))
						{
							continue;
						}
						ClusterSoundSource clusterSoundSource = null;
						float num = clusterMatchMinDistance * clusterMatchMinDistance;
						foreach (ClusterSoundSource activeClusterSoundSource in activeClusterSoundSources)
						{
							if (!hashSet.Contains(activeClusterSoundSource) && activeClusterSoundSource.soundTemplate == value && IsClusterSoundSourceAlive(activeClusterSoundSource))
							{
								float sqrMagnitude = (activeClusterSoundSource.source.transform.position - cluster3.position).sqrMagnitude;
								if (sqrMagnitude < num)
								{
									num = sqrMagnitude;
									clusterSoundSource = activeClusterSoundSource;
								}
							}
						}
						if (clusterSoundSource == null && CountSamplesForEvent(cluster3, clusterSample.eventId) < 2)
						{
							PlayGATSingle(clusterSample.position, value.single);
							continue;
						}
						if (clusterSoundSource == null)
						{
							clusterSoundSource = CreateClusterSoundSource(value);
							if (clusterSoundSource == null)
							{
								PlayGATSingle(clusterSample.position, value.single);
								continue;
							}
							clusterSoundSource.source.transform.position = cluster3.position;
							activeClusterSoundSources.Add(clusterSoundSource);
						}
						clusterSoundSource.targetPosition = cluster3.position;
						clusterSoundSource.lastUpdateTime = Time.time;
						hashSet.Add(clusterSoundSource);
					}
				}
			}
			FinishCurrentBatch();
		}

		private bool AlreadyHandledInCluster(Cluster cluster, int sampleIndex, ushort eventId)
		{
			for (int i = 0; i < sampleIndex; i++)
			{
				if (cluster.samples[i].eventId == eventId)
				{
					return true;
				}
			}
			return false;
		}

		private static int CountSamplesForEvent(Cluster cluster, ushort eventId)
		{
			int num = 0;
			for (int i = 0; i < cluster.samples.Count; i++)
			{
				if (cluster.samples[i].eventId == eventId)
				{
					num++;
				}
			}
			return num;
		}

		private static bool HasUsableAudioGroup(AudioGroup audioGroup)
		{
			if (audioGroup == null || audioGroup.clips == null)
			{
				return false;
			}
			for (int i = 0; i < audioGroup.clips.Length; i++)
			{
				if (audioGroup.clips[i] != null)
				{
					return true;
				}
			}
			return false;
		}

		private static bool IsClusterSoundSourceAlive(ClusterSoundSource soundSource)
		{
			if (soundSource.source != null && soundSource.source.gameObject.activeInHierarchy)
			{
				return Time.time - soundSource.lastUpdateTime <= soundSource.soundTemplate.aliveTime;
			}
			return false;
		}

		private void EnsureClustersInitialized()
		{
			for (int i = 0; i < 10; i++)
			{
				if (clusters[i] == null)
				{
					clusters[i] = new Cluster();
				}
			}
		}

		private void ClearCurrentClusterSamples()
		{
			EnsureClustersInitialized();
			for (int i = 0; i < 10; i++)
			{
				clusters[i].samples.Clear();
			}
		}

		private void FinishCurrentBatch()
		{
			ClearCurrentClusterSamples();
			currentBatchPositions.Clear();
			hasPendingSamples = false;
		}

		private void Update()
		{
			UpdateWaterAudio();
			if (shouldDigestClusteredSounds)
			{
				UpdateClusteredSounds();
				shouldDigestClusteredSounds = false;
			}
			float time = Time.time;
			for (int num = activeClusterSoundSources.Count - 1; num >= 0; num--)
			{
				ClusterSoundSource clusterSoundSource = activeClusterSoundSources[num];
				clusterSoundSource.source.transform.position = Vector3.Lerp(clusterSoundSource.source.transform.position, clusterSoundSource.targetPosition, clusterToTargetLerp * Time.deltaTime);
				float num2 = time - clusterSoundSource.lastUpdateTime;
				if (num2 > clusterSoundSource.soundTemplate.aliveTime)
				{
					float fadeOutTime = clusterSoundSource.soundTemplate.fadeOutTime;
					float t = ((fadeOutTime > 0f) ? Mathf.Clamp01((num2 - clusterSoundSource.soundTemplate.aliveTime) / fadeOutTime) : 1f);
					clusterSoundSource.source.volume = Mathf.Lerp(clusterSoundSource.source.volume, 0f, t);
					if (clusterSoundSource.source.volume < 0.001f)
					{
						UnityEngine.Object.Destroy(clusterSoundSource.source.gameObject);
						activeClusterSoundSources.RemoveAt(num);
					}
				}
				else
				{
					float fadeInTime = clusterSoundSource.soundTemplate.fadeInTime;
					clusterSoundSource.source.volume = Mathf.MoveTowards(clusterSoundSource.source.volume, clusterSoundSource.soundTemplate.cluster.volume, Time.deltaTime / Mathf.Max(fadeInTime, 0.0001f));
				}
			}
		}

		private ClusterSoundSource CreateClusterSoundSource(SoundTemplate template)
		{
			if (!TryGetRandomClip(template.cluster, out var clip))
			{
				return null;
			}
			GameObject gameObject = new GameObject("ClusterSound_" + template.eventName);
			gameObject.transform.SetParent(base.transform);
			AudioSource audioSource = gameObject.AddComponent<AudioSource>();
			audioSource.clip = clip;
			audioSource.loop = true;
			audioSource.spatialBlend = 1f;
			audioSource.volume = 0f;
			audioSource.pitch = 1f + UnityEngine.Random.Range(0f - template.cluster.pitchRandom, template.cluster.pitchRandom);
			audioSource.maxDistance = 32f;
			audioSource.time = UnityEngine.Random.Range(0f, clip.length);
			audioSource.Play();
			return new ClusterSoundSource
			{
				source = audioSource,
				lastUpdateTime = Time.time,
				soundTemplate = template,
				targetPosition = gameObject.transform.position
			};
		}

		private void SubscribeClusterEventListeners()
		{
			if (World.gatAnimationManager == null)
			{
				return;
			}
			soundTemplateByEventId.Clear();
			foreach (SoundTemplate clusterSoundTemplate in clusterSoundTemplates)
			{
				if (clusterSoundTemplate != null && !string.IsNullOrEmpty(clusterSoundTemplate.eventName))
				{
					ushort animationEventId = GATAnimationManager.GetAnimationEventId(clusterSoundTemplate.eventName);
					if (animationEventId != 0)
					{
						soundTemplateByEventId[animationEventId] = clusterSoundTemplate;
						World.gatAnimationManager.AddEventListener(clusterSoundTemplate.eventName, HandleSoundEvent);
					}
				}
			}
		}

		private void UnsubscribeClusterEventListeners()
		{
			if (World.gatAnimationManager == null)
			{
				return;
			}
			foreach (SoundTemplate clusterSoundTemplate in clusterSoundTemplates)
			{
				if (clusterSoundTemplate != null && !string.IsNullOrEmpty(clusterSoundTemplate.eventName))
				{
					World.gatAnimationManager.RemoveEventListener(clusterSoundTemplate.eventName, HandleSoundEvent);
				}
			}
			soundTemplateByEventId.Clear();
		}

		private void HandleSoundEvent(TriggeredAnimationEventGPU evt)
		{
			if (soundTemplateByEventId.ContainsKey(evt.EventIndex))
			{
				MarkSamplePoint(evt.EventIndex, evt.instancePosition);
				shouldDigestClusteredSounds = true;
			}
		}

		private void OnDrawGizmos()
		{
			if (!debugSoundSources)
			{
				return;
			}
			Gizmos.color = Color.green;
			foreach (ClusterSoundSource activeClusterSoundSource in activeClusterSoundSources)
			{
				if (!(activeClusterSoundSource.source == null))
				{
					Gizmos.DrawLine(activeClusterSoundSource.source.transform.position, activeClusterSoundSource.targetPosition);
					Gizmos.DrawLine(activeClusterSoundSource.source.transform.position, activeClusterSoundSource.source.transform.position + Vector3.up * activeClusterSoundSource.source.maxDistance);
				}
			}
		}
	}
}
