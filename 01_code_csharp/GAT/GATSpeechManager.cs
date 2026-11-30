using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATSpeechManager : MonoBehaviour
	{
		private struct SpeechEntryGPU
		{
			public float phonemeTime;

			public uint startAndLength;

			public uint instanceAndFramerate;
		}

		[Header("Idle Speech")]
		[SerializeField]
		private float idleAudioGroupFrequency = 0.5f;

		[SerializeField]
		private float minGATInstanceSqDistanceForSound = 400f;

		[Header("Shaders")]
		[SerializeField]
		private ComputeShader speechFilterShader;

		[SerializeField]
		private ComputeShader processSpeechShader;

		private const int SpeechFilterRandomCapacity = 256;

		private const int SpeechFilterOutputCapacity = 128;

		private const float CleanupInterval = 1f;

		private AudioGroup[] _globalAudioGroupList;

		private Template[] _globalAudioGroupTemplates;

		private int[] _globalPhonemeDataStartIndices;

		private int[] _globalPhonemeDataLengths;

		private ComputeBuffer _audioGroupPhonemeDataBuffer;

		private readonly Dictionary<AudioGroup, int> _audioGroupGlobalIndexLookup = new Dictionary<AudioGroup, int>();

		private ComputeBuffer _randomTargetsBuffer;

		private ComputeBuffer _outputSpeakersBuffer;

		private ComputeBuffer _outputSpeakersCountBuffer;

		private readonly ComputeBufferPool _outputSpeakersCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private int _filterKernel = -1;

		private bool _filterReadbackInFlight;

		private readonly uint[] _randomTargetsScratch = new uint[256];

		private ComputeBuffer _processSpeechBuffer;

		private ComputeBuffer _completionCounterBuffer;

		private readonly ComputeBufferPool _completionCounterPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private readonly List<SpeechEntryGPU> _speechEntries = new List<SpeechEntryGPU>();

		private readonly List<(int gatPhysicalIndex, int audioGroupIndex)> _pendingNewAnimateMouthInstances = new List<(int, int)>();

		private int _processSpeechKernel = -1;

		private int _countCompletedKernel = -1;

		private bool _processSpeechBufferDirty;

		private float _cleanupTimer;

		private bool _cleanupReadbackInFlight;

		private void Awake()
		{
			InitializeSpeechShaders();
			BuildGlobalAudioGroupData();
			if (speechFilterShader != null)
			{
				_randomTargetsBuffer = new ComputeBuffer(256, 4);
				_outputSpeakersBuffer = new ComputeBuffer(128, 16, ComputeBufferType.Append);
				_outputSpeakersCountBuffer = _outputSpeakersCountPool.Rent(1);
			}
			_completionCounterBuffer = _completionCounterPool.Rent(1);
		}

		private void OnDestroy()
		{
			_randomTargetsBuffer?.Release();
			_outputSpeakersBuffer?.Release();
			_outputSpeakersCountPool.Release(_outputSpeakersCountBuffer);
			_processSpeechBuffer?.Release();
			_completionCounterPool.Release(_completionCounterBuffer);
			_audioGroupPhonemeDataBuffer?.Release();
		}

		private void Update()
		{
			if (!_cleanupReadbackInFlight)
			{
				FlushPendingNewSpeechEntries();
			}
			DispatchIdleAudioGroups();
			TryCleanupSpeechBuffer();
		}

		private void LateUpdate()
		{
			DispatchProcessSpeech();
		}

		private void BuildGlobalAudioGroupData()
		{
			if (World.gat == null)
			{
				return;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null)
			{
				return;
			}
			List<AudioGroup> list = new List<AudioGroup>();
			List<Template> list2 = new List<Template>();
			_audioGroupGlobalIndexLookup.Clear();
			for (int i = 0; i < templateEntries.Count; i++)
			{
				Template template = templateEntries[i].template;
				if (template == null)
				{
					continue;
				}
				template.EnsureAudioGroups();
				for (int j = 0; j < Template.AudioGroupCount; j++)
				{
					AudioGroup audioGroup = template.audioGroups[j];
					if (!(audioGroup == null) && !_audioGroupGlobalIndexLookup.TryGetValue(audioGroup, out var value))
					{
						value = list.Count;
						_audioGroupGlobalIndexLookup[audioGroup] = value;
						list.Add(audioGroup);
						list2.Add(template);
					}
				}
			}
			_globalAudioGroupList = list.ToArray();
			_globalAudioGroupTemplates = list2.ToArray();
			List<int> list3 = new List<int>();
			_globalPhonemeDataStartIndices = new int[_globalAudioGroupList.Length];
			_globalPhonemeDataLengths = new int[_globalAudioGroupList.Length];
			for (int k = 0; k < _globalAudioGroupList.Length; k++)
			{
				_globalPhonemeDataStartIndices[k] = list3.Count;
				int[] array = BakePhonemeData(_globalAudioGroupList[k], _globalAudioGroupTemplates[k]);
				_globalPhonemeDataLengths[k] = array.Length;
				list3.AddRange(array);
			}
			int num = Mathf.Max(1, list3.Count);
			int[] array2 = new int[num];
			if (list3.Count > 0)
			{
				list3.CopyTo(array2);
			}
			_audioGroupPhonemeDataBuffer = new ComputeBuffer(num, 4);
			_audioGroupPhonemeDataBuffer.SetData(array2);
		}

		private int[] BakePhonemeData(AudioGroup audioGroup, Template template)
		{
			if (audioGroup == null || string.IsNullOrEmpty(audioGroup.phonemes))
			{
				return Array.Empty<int>();
			}
			int num = FindPhonemePackedIndex(template, template.blendshapePhonemeA);
			int num2 = FindPhonemePackedIndex(template, template.blendshapePhonemeE);
			int num3 = FindPhonemePackedIndex(template, template.blendshapePhonemeO);
			string phonemes = audioGroup.phonemes;
			int[] array = new int[phonemes.Length];
			for (int i = 0; i < phonemes.Length; i++)
			{
				switch (char.ToLowerInvariant(phonemes[i]))
				{
				case 'a':
					array[i] = num;
					break;
				case 'e':
					array[i] = num2;
					break;
				case 'o':
					array[i] = num3;
					break;
				default:
					array[i] = -1;
					break;
				}
			}
			return array;
		}

		private static int FindPhonemePackedIndex(Template template, string blendshapeName)
		{
			if (template?.blendshapeSets == null || string.IsNullOrEmpty(blendshapeName))
			{
				return -1;
			}
			for (int i = 0; i < template.blendshapeSets.Length && i < 4; i++)
			{
				Template.BlendshapeSet blendshapeSet = template.blendshapeSets[i];
				if (blendshapeSet?.blendshapeNames == null)
				{
					continue;
				}
				for (int j = 0; j < blendshapeSet.blendshapeNames.Length && j < 7; j++)
				{
					if (blendshapeSet.blendshapeNames[j] == blendshapeName)
					{
						return j + 1 << i * 3;
					}
				}
			}
			return -1;
		}

		private void InitializeSpeechShaders()
		{
			if (speechFilterShader != null && _filterKernel < 0)
			{
				_filterKernel = speechFilterShader.FindKernel("FilterSpeakers");
			}
			if (processSpeechShader != null)
			{
				if (_processSpeechKernel < 0)
				{
					_processSpeechKernel = processSpeechShader.FindKernel("ProcessSpeech");
				}
				if (_countCompletedKernel < 0)
				{
					_countCompletedKernel = processSpeechShader.FindKernel("CountCompletedEntries");
				}
			}
		}

		private void DispatchIdleAudioGroups()
		{
			if (_filterReadbackInFlight || World.gat == null || speechFilterShader == null || _filterKernel < 0 || _outputSpeakersBuffer == null || _randomTargetsBuffer == null)
			{
				return;
			}
			ComputeBuffer computeBuffer = World.gatAnimationManager?.GetAnimationInfosBuffer();
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (computeBuffer == null || instanceMatricesBuffer == null)
			{
				return;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null)
			{
				return;
			}
			Camera main = Camera.main;
			Vector3 vector = ((main != null) ? main.transform.position : Vector3.zero);
			_outputSpeakersBuffer.SetCounterValue(0u);
			bool flag = false;
			for (int i = 0; i < templateEntries.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templateEntries[i];
				int count = gATTemplateEntry.count;
				if (count <= 0)
				{
					continue;
				}
				Template template = gATTemplateEntry.template;
				if (template == null || template.disableAnimations || template.GetAudioGroup(AudioGroupEnum.IDLE) == null)
				{
					continue;
				}
				float num = (float)count * Time.deltaTime * idleAudioGroupFrequency;
				int num2 = Mathf.FloorToInt(num);
				if (UnityEngine.Random.value < num - (float)num2)
				{
					num2++;
				}
				if (num2 > 0)
				{
					num2 = Mathf.Min(num2, 256);
					for (int j = 0; j < num2; j++)
					{
						_randomTargetsScratch[j] = (uint)UnityEngine.Random.Range(gATTemplateEntry.startIndex, gATTemplateEntry.startIndex + count);
					}
					_randomTargetsBuffer.SetData(_randomTargetsScratch, 0, 0, num2);
					speechFilterShader.SetBuffer(_filterKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					speechFilterShader.SetBuffer(_filterKernel, Constants.gatAnimationInfosID, computeBuffer);
					speechFilterShader.SetBuffer(_filterKernel, Constants.randomTargetsID, _randomTargetsBuffer);
					speechFilterShader.SetBuffer(_filterKernel, Constants.outputSpeakersID, _outputSpeakersBuffer);
					speechFilterShader.SetInt(Constants.speakerCountID, num2);
					speechFilterShader.SetFloat(Constants.minGATInstanceSqDistanceForSoundID, minGATInstanceSqDistanceForSound);
					speechFilterShader.SetVector(Constants.cameraPositionID, vector);
					speechFilterShader.SetInt(Constants.idleAnimationCountID, template.idleAnimationCount);
					speechFilterShader.SetVector(Constants.lookAtBoneBindPosID, template.lookAtBoneBindPos);
					int threadGroupsX = (num2 + 63) / 64;
					speechFilterShader.Dispatch(_filterKernel, threadGroupsX, 1, 1);
					flag = true;
				}
			}
			if (flag)
			{
				ComputeBuffer.CopyCount(_outputSpeakersBuffer, _outputSpeakersCountBuffer, 0);
				_filterReadbackInFlight = true;
				AsyncGPUReadback.Request(_outputSpeakersCountBuffer, OnSpeakersCountReadback);
			}
		}

		private void OnSpeakersCountReadback(AsyncGPUReadbackRequest req)
		{
			if (req.hasError || World.isShuttingDown)
			{
				_filterReadbackInFlight = false;
				return;
			}
			int num = (int)req.GetData<uint>()[0];
			if (num <= 0)
			{
				_filterReadbackInFlight = false;
				return;
			}
			int readCount = Mathf.Min(num, 128);
			AsyncGPUReadback.Request(_outputSpeakersBuffer, readCount * 4 * 4, 0, (AsyncGPUReadbackRequest req2) =>
			{
				OnSpeakersDataReadback(req2, readCount);
			});
		}

		private void OnSpeakersDataReadback(AsyncGPUReadbackRequest req, int count)
		{
			_filterReadbackInFlight = false;
			if (!req.hasError && !World.isShuttingDown)
			{
				NativeArray<Vector4> data = req.GetData<Vector4>();
				for (int i = 0; i < count && i < data.Length; i++)
				{
					Vector3 headPosition = new Vector3(data[i].x, data[i].y, data[i].z);
					ushort gatPhysicalIndex = (ushort)BitConverter.ToUInt32(BitConverter.GetBytes(data[i].w), 0);
					PlaySpeech(headPosition, AudioGroupEnum.IDLE, gatPhysicalIndex);
				}
			}
		}

		public void PlaySpeech(Vector3 headPosition, AudioGroupEnum audioGroupEnum, int gatPhysicalIndex)
		{
			if (gatPhysicalIndex < 0 || gatPhysicalIndex > 65535 || World.gat == null || World.soundManager == null)
			{
				return;
			}
			ushort physicalIndex = (ushort)gatPhysicalIndex;
			int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(physicalIndex);
			if (templateIndexFromPhysical < 0)
			{
				return;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null || templateIndexFromPhysical >= templateEntries.Count)
			{
				return;
			}
			Template template = templateEntries[templateIndexFromPhysical].template;
			if (!(template == null))
			{
				AudioGroup audioGroup = template.GetAudioGroup(audioGroupEnum);
				if (!(audioGroup == null) && World.soundManager.PlayAudioGroup(headPosition, audioGroup) && _audioGroupGlobalIndexLookup.TryGetValue(audioGroup, out var value) && _globalPhonemeDataLengths[value] > 0)
				{
					_pendingNewAnimateMouthInstances.Add((gatPhysicalIndex, value));
				}
			}
		}

		private void FlushPendingNewSpeechEntries()
		{
			if (_pendingNewAnimateMouthInstances.Count == 0)
			{
				return;
			}
			foreach (var (num, num2) in _pendingNewAnimateMouthInstances)
			{
				if (num2 >= 0 && num2 < _globalAudioGroupList.Length)
				{
					_speechEntries.Add(new SpeechEntryGPU
					{
						phonemeTime = 0f,
						startAndLength = (uint)((ushort)_globalPhonemeDataStartIndices[num2] | ((ushort)_globalPhonemeDataLengths[num2] << 16)),
						instanceAndFramerate = (uint)((ushort)num | ((ushort)_globalAudioGroupList[num2].phonemeFramerate << 16))
					});
				}
			}
			_pendingNewAnimateMouthInstances.Clear();
			_processSpeechBufferDirty = true;
		}

		private void RebuildProcessSpeechBuffer()
		{
			_processSpeechBuffer?.Release();
			_processSpeechBuffer = null;
			if (_speechEntries.Count != 0)
			{
				_processSpeechBuffer = new ComputeBuffer(_speechEntries.Count, Marshal.SizeOf<SpeechEntryGPU>());
				_processSpeechBuffer.SetData(_speechEntries);
				_processSpeechBufferDirty = false;
			}
		}

		private void DispatchProcessSpeech()
		{
			if (_processSpeechBufferDirty && !_cleanupReadbackInFlight)
			{
				RebuildProcessSpeechBuffer();
			}
			if (_processSpeechBuffer != null && _speechEntries.Count != 0 && !(processSpeechShader == null) && _processSpeechKernel >= 0 && _audioGroupPhonemeDataBuffer != null)
			{
				ComputeBuffer computeBuffer = World.gatAnimationManager?.GetSubAnimationInfosBuffer();
				if (computeBuffer != null)
				{
					processSpeechShader.SetBuffer(_processSpeechKernel, Constants.processSpeechBufferID, _processSpeechBuffer);
					processSpeechShader.SetBuffer(_processSpeechKernel, Constants.audioGroupPhonemeDataID, _audioGroupPhonemeDataBuffer);
					processSpeechShader.SetBuffer(_processSpeechKernel, Constants.gatSubAnimationInfosID, computeBuffer);
					processSpeechShader.SetInt(Constants.speechEntryCountID, _speechEntries.Count);
					processSpeechShader.SetFloat(Constants.deltaTimeID, Time.deltaTime);
					int threadGroupsX = (_speechEntries.Count + 63) / 64;
					processSpeechShader.Dispatch(_processSpeechKernel, threadGroupsX, 1, 1);
				}
			}
		}

		private void TryCleanupSpeechBuffer()
		{
			if (!_cleanupReadbackInFlight && _speechEntries.Count >= 2)
			{
				_cleanupTimer += Time.deltaTime;
				if (!(_cleanupTimer < 1f))
				{
					_cleanupTimer = 0f;
					DispatchCleanupCheck(_speechEntries.Count / 2);
				}
			}
		}

		private void DispatchCleanupCheck(int N)
		{
			if (_processSpeechBuffer != null && !(processSpeechShader == null) && _countCompletedKernel >= 0 && _completionCounterBuffer != null)
			{
				_completionCounterBuffer.SetData(new uint[1]);
				processSpeechShader.SetBuffer(_countCompletedKernel, Constants.processSpeechBufferID, _processSpeechBuffer);
				processSpeechShader.SetBuffer(_countCompletedKernel, Constants.completionCounterID, _completionCounterBuffer);
				processSpeechShader.SetInt(Constants.speechEntryCountID, N);
				int threadGroupsX = (N + 63) / 64;
				processSpeechShader.Dispatch(_countCompletedKernel, threadGroupsX, 1, 1);
				_cleanupReadbackInFlight = true;
				AsyncGPUReadback.Request(_completionCounterBuffer, (AsyncGPUReadbackRequest req) =>
				{
					OnCleanupCountReadback(req, N);
				});
			}
		}

		private void OnCleanupCountReadback(AsyncGPUReadbackRequest req, int N)
		{
			_cleanupReadbackInFlight = false;
			if (!req.hasError && !World.isShuttingDown && (int)req.GetData<uint>()[0] >= N && _processSpeechBuffer != null)
			{
				AsyncGPUReadback.Request(_processSpeechBuffer, (AsyncGPUReadbackRequest req2) =>
				{
					OnSpeechBufferReadbackForCleanup(req2, N);
				});
			}
		}

		private void OnSpeechBufferReadbackForCleanup(AsyncGPUReadbackRequest req, int N)
		{
			if (!req.hasError && !World.isShuttingDown)
			{
				NativeArray<SpeechEntryGPU> data = req.GetData<SpeechEntryGPU>();
				_speechEntries.Clear();
				for (int i = N; i < data.Length; i++)
				{
					_speechEntries.Add(data[i]);
				}
				RebuildProcessSpeechBuffer();
				FlushPendingNewSpeechEntries();
			}
		}
	}
}
