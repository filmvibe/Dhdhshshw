using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATAnimationManager : MonoBehaviour
	{
		private struct GATAnimationInfoGPU
		{
			public uint currentAnimIndex;

			public uint animationMotionSet;
		}

		private struct GATAnimationTransitionInfoGPU
		{
			public float currentFrame;

			public float transitionFrame;

			public float interpolation;
		}

		private struct AnimationClipInfoGPU
		{
			public uint frameStartEnd;

			public uint event0;

			public uint event1;

			public uint event2;

			public uint event3;

			public uint clipAnimationFlags;
		}

		private struct PlayNodeRuntime
		{
			public uint nextNode0;

			public uint nextNode1;

			public uint nextNode2;

			public uint nextNode3;

			public uint nextNodeCount;
		}

		private class PlayGraphRuntime
		{
			public PlayNodeRuntime[] nodes;

			public int[] animationEnumToIndicesMap;

			public ComputeBuffer buffer;
		}

		private const int SubAnimationInfoFloatStride = 18;

		[Header("Animation")]
		[SerializeField]
		public float animSpeed = 1f;

		[SerializeField]
		public float animationFps = 24f;

		[SerializeField]
		private ComputeShader subAnimationComputeShader;

		[SerializeField]
		private ComputeShader rootMotionComputeShader;

		[SerializeField]
		private ComputeShader updateAnimFramesShader;

		[SerializeField]
		private float animationTransitionSpeed = 4f;

		[SerializeField]
		private float updateFrequency = 60f;

		private float animUpdateAccum;

		private ComputeBuffer gatFramesBuffer;

		private ComputeBuffer subAnimationInfos;

		private ComputeBuffer animationInfosBuffer;

		private ComputeBuffer triggeredAnimationEventsAppend;

		private ComputeBuffer triggeredAnimationEventsCountBuffer;

		private ComputeBuffer instanceMatricesBuffer;

		private readonly ComputeBufferPool _triggeredAnimationEventsCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private ComputeBuffer[][] blendshapeOffsetsBuffers = Array.Empty<ComputeBuffer[]>();

		private ComputeBuffer[] animationClipsBuffers = Array.Empty<ComputeBuffer>();

		private PlayGraphRuntime[] _playGraphRuntimes = Array.Empty<PlayGraphRuntime>();

		private uint[][] _templateMotionIndices = Array.Empty<uint[]>();

		private readonly List<GATTemplateModifiedRange> _pendingMotionInitRanges = new List<GATTemplateModifiedRange>();

		private int applyCurrentAnimationKernel = -1;

		private int setAnimationKernel = -1;

		private int setAnimationWithinDistanceKernel = -1;

		private int completeAnimationKernel = -1;

		private int setMotionIndicesKernel = -1;

		private int rootMotionKernel = -1;

		private ComputeBuffer _setAnimationCommandBuffer;

		private ComputeBuffer _completeAnimationCommandBuffer;

		private ComputeBuffer _setMotionIndicesCommandBuffer;

		private int instanceCount;

		private int _instanceBufferCapacity;

		private bool _kernelsInitialized;

		private uint dispatchEpoch;

		private uint nextProcessEpoch;

		private readonly SortedDictionary<uint, TriggeredAnimationEventGPU[]> pendingEventBatches = new SortedDictionary<uint, TriggeredAnimationEventGPU[]>();

		private readonly Dictionary<string, Action<TriggeredAnimationEventGPU>> animationEventListenersByName = new Dictionary<string, Action<TriggeredAnimationEventGPU>>(StringComparer.Ordinal);

		private readonly Dictionary<ushort, Action<TriggeredAnimationEventGPU>> animationEventListenersById = new Dictionary<ushort, Action<TriggeredAnimationEventGPU>>();

		private readonly Dictionary<int, List<ushort>> _physicalIndicesByTemplateScratch = new Dictionary<int, List<ushort>>();

		private readonly List<List<ushort>> _physicalIndexListsScratch = new List<List<ushort>>();

		public static ushort GetAnimationEventId(string animationEventName)
		{
			uint num = 2166136261u;
			for (int i = 0; i < animationEventName.Length; i++)
			{
				num ^= animationEventName[i];
				num *= 16777619;
			}
			ushort num2 = (ushort)(num ^ (num >> 16));
			if (num2 != 0)
			{
				return num2;
			}
			return 1;
		}

		public void AddEventListener(string animationEventName, Action<TriggeredAnimationEventGPU> listener)
		{
			if (!string.IsNullOrEmpty(animationEventName) && listener != null)
			{
				if (animationEventListenersByName.TryGetValue(animationEventName, out var value))
				{
					animationEventListenersByName[animationEventName] = (Action<TriggeredAnimationEventGPU>)Delegate.Combine(value, listener);
				}
				else
				{
					animationEventListenersByName[animationEventName] = listener;
				}
				ushort animationEventId = GetAnimationEventId(animationEventName);
				animationEventListenersById[animationEventId] = animationEventListenersByName[animationEventName];
			}
		}

		public void RemoveEventListener(string animationEventName, Action<TriggeredAnimationEventGPU> listener)
		{
			if (!string.IsNullOrEmpty(animationEventName) && listener != null && animationEventListenersByName.TryGetValue(animationEventName, out var value))
			{
				value = (Action<TriggeredAnimationEventGPU>)Delegate.Remove(value, listener);
				if (value == null)
				{
					animationEventListenersByName.Remove(animationEventName);
				}
				else
				{
					animationEventListenersByName[animationEventName] = value;
				}
				ushort animationEventId = GetAnimationEventId(animationEventName);
				if (value == null)
				{
					animationEventListenersById.Remove(animationEventId);
				}
				else
				{
					animationEventListenersById[animationEventId] = value;
				}
			}
		}

		private void OnEnable()
		{
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.onRelayout += OnRelayout;
			}
		}

		private void OnDisable()
		{
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.onRelayout -= OnRelayout;
			}
		}

		public void SetTargetMaterials()
		{
			InitializeKernels();
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (readOnlyList == null)
			{
				return;
			}
			for (int i = 0; i < readOnlyList.Count; i++)
			{
				Template template = readOnlyList[i].template;
				if (template == null || template.texture == null || template.templateMeshes == null)
				{
					continue;
				}
				for (int j = 0; j < template.templateMeshes.Count; j++)
				{
					Material material = ((j < readOnlyList[i].runtimeMaterials.Count) ? readOnlyList[i].runtimeMaterials[j] : null);
					if (!(material == null))
					{
						material.SetTexture(Constants.gatTexID, template.texture);
						material.SetFloat(Constants.gatWidthID, template.boneCount * 2 + 1);
						material.SetFloat(Constants.gatHeightID, template.frameCount);
						material.SetInt(Constants.gatBlendshapeVertexCountID, Mathf.Max(0, template.templateMeshes[j]?.blendshapeVertexCount ?? 0));
						material.SetInt(Constants.lookAtBoneIndexID, template.lookAtBoneIndex);
						material.SetInt(Constants.lookAtBoneChildBoneEndIndexID, template.lookAtBoneChildBoneEndIndex);
						material.SetVector(Constants.lookAtBonePosBindID, template.lookAtBoneBindPos);
						material.SetVector(Constants.gatBlendshapeSetIndexOffsetsID, ComputeBlendshapeSetIndexOffsets(template));
					}
				}
			}
			RebuildBlendshapeOffsetBuffers(readOnlyList);
			UploadAnimationClips();
			BuildPlayGraphs();
			BindAnimationBuffersToMaterials();
		}

		private void InitializeKernels()
		{
			if (!_kernelsInitialized)
			{
				if (updateAnimFramesShader != null)
				{
					applyCurrentAnimationKernel = updateAnimFramesShader.FindKernel("AdvanceAnimationGraph");
					setAnimationKernel = updateAnimFramesShader.FindKernel("SetInstanceAnimation");
					setAnimationWithinDistanceKernel = updateAnimFramesShader.FindKernel("SetAnimationWithinDistance");
					completeAnimationKernel = updateAnimFramesShader.FindKernel("CompleteAnimation");
					setMotionIndicesKernel = updateAnimFramesShader.FindKernel("SetAnimationMotionSet");
				}
				if (rootMotionComputeShader != null)
				{
					rootMotionKernel = rootMotionComputeShader.FindKernel("ApplyRootMotion");
				}
				_kernelsInitialized = true;
			}
		}

		private void BindAnimationBuffersToMaterials()
		{
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (readOnlyList == null)
			{
				return;
			}
			for (int i = 0; i < readOnlyList.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = readOnlyList[i];
				Template template = gATTemplateEntry.template;
				if (template == null || template.templateMeshes == null)
				{
					continue;
				}
				for (int j = 0; j < template.templateMeshes.Count; j++)
				{
					Material material = ((j < gATTemplateEntry.runtimeMaterials.Count) ? gATTemplateEntry.runtimeMaterials[j] : null);
					if (!(material == null))
					{
						if (gatFramesBuffer != null)
						{
							material.SetBuffer(Constants.gatFramesID, gatFramesBuffer);
						}
						if (subAnimationInfos != null)
						{
							material.SetBuffer(Constants.gatSubAnimationInfosID, subAnimationInfos);
						}
						ComputeBuffer computeBuffer = ((i < blendshapeOffsetsBuffers.Length && blendshapeOffsetsBuffers[i] != null && j < blendshapeOffsetsBuffers[i].Length) ? blendshapeOffsetsBuffers[i][j] : null);
						int value = template.templateMeshes[j]?.blendshapeVertexCount ?? 0;
						material.SetInt(Constants.gatBlendshapeVertexCountID, value);
						material.SetVector(Constants.gatBlendshapeSetIndexOffsetsID, ComputeBlendshapeSetIndexOffsets(template));
						if (computeBuffer != null)
						{
							material.SetBuffer(Constants.gatBlendshapeOffsetsID, computeBuffer);
						}
					}
				}
			}
		}

		private void RebuildBlendshapeOffsetBuffers(IReadOnlyList<GATTemplateEntry> entries)
		{
			int num = entries?.Count ?? 0;
			for (int i = num; i < blendshapeOffsetsBuffers.Length; i++)
			{
				if (blendshapeOffsetsBuffers[i] != null)
				{
					ComputeBuffer[] array = blendshapeOffsetsBuffers[i];
					for (int j = 0; j < array.Length; j++)
					{
						array[j]?.Release();
					}
				}
				blendshapeOffsetsBuffers[i] = null;
			}
			if (blendshapeOffsetsBuffers.Length < num)
			{
				Array.Resize(ref blendshapeOffsetsBuffers, num);
			}
			for (int k = 0; k < num; k++)
			{
				if (blendshapeOffsetsBuffers[k] != null)
				{
					ComputeBuffer[] array = blendshapeOffsetsBuffers[k];
					for (int j = 0; j < array.Length; j++)
					{
						array[j]?.Release();
					}
				}
				Template template = entries[k].template;
				if (template == null || template.templateMeshes == null || template.templateMeshes.Count == 0)
				{
					blendshapeOffsetsBuffers[k] = Array.Empty<ComputeBuffer>();
					continue;
				}
				int count = template.templateMeshes.Count;
				blendshapeOffsetsBuffers[k] = new ComputeBuffer[count];
				for (int l = 0; l < count; l++)
				{
					Mesh mesh = template.templateMeshes[l]?.mesh;
					if (mesh == null)
					{
						blendshapeOffsetsBuffers[k][l] = null;
						continue;
					}
					int blendshapeVertexCount = template.templateMeshes[l].blendshapeVertexCount;
					if (blendshapeVertexCount <= 0)
					{
						blendshapeOffsetsBuffers[k][l] = null;
						continue;
					}
					Template.BlendshapeSet[] blendshapeSets = template.blendshapeSets;
					List<string> list = new List<string>();
					for (int m = 0; m < 4; m++)
					{
						if (blendshapeSets != null && m < blendshapeSets.Length && blendshapeSets[m] != null && blendshapeSets[m].blendshapeNames != null && blendshapeSets[m].blendshapeNames.Length != 0)
						{
							string[] blendshapeNames = blendshapeSets[m].blendshapeNames;
							foreach (string item in blendshapeNames)
							{
								list.Add(item);
							}
						}
					}
					int count2 = list.Count;
					if (count2 == 0)
					{
						blendshapeOffsetsBuffers[k][l] = null;
						continue;
					}
					blendshapeOffsetsBuffers[k][l] = new ComputeBuffer(count2 * blendshapeVertexCount, 12);
					Vector3[] array2 = new Vector3[count2 * blendshapeVertexCount];
					for (int n = 0; n < count2; n++)
					{
						int num2 = FindBlendshapeByName(mesh, list[n]);
						Vector3[] array3 = ((num2 >= 0) ? GetBlendshapeDeltas(mesh, num2) : null);
						for (int num3 = 0; num3 < blendshapeVertexCount; num3++)
						{
							array2[n * blendshapeVertexCount + num3] = ((array3 != null && num3 < array3.Length) ? array3[num3] : Vector3.zero);
						}
					}
					blendshapeOffsetsBuffers[k][l].SetData(array2);
				}
			}
		}

		private void OnRelayout(GAT.StructuralDelta delta)
		{
			if (delta == null)
			{
				return;
			}
			BufferRelayoutUtil bufferRelayoutUtil = World.bufferRelayoutUtil;
			if (delta.reallocated)
			{
				ComputeBuffer computeBuffer = gatFramesBuffer;
				ComputeBuffer computeBuffer2 = animationInfosBuffer;
				ComputeBuffer computeBuffer3 = subAnimationInfos;
				gatFramesBuffer = null;
				animationInfosBuffer = null;
				subAnimationInfos = null;
				EnsureInstanceBuffersCapacity(delta.newCapacity);
				if (delta.oldInstanceCount > 0 && delta.indexOffsets != null && bufferRelayoutUtil != null)
				{
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer, gatFramesBuffer, delta.indexOffsets, delta.oldInstanceCount, Marshal.SizeOf<GATAnimationTransitionInfoGPU>());
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer2, animationInfosBuffer, delta.indexOffsets, delta.oldInstanceCount, 8);
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer3, subAnimationInfos, delta.indexOffsets, delta.oldInstanceCount, 72);
					bufferRelayoutUtil.RemapLookInfoPhysical(subAnimationInfos, delta.newInstanceCount, delta.oldInstanceCount, delta.indexOffsets);
				}
				bufferRelayoutUtil?.ScheduleBufferRelease(computeBuffer);
				bufferRelayoutUtil?.ScheduleBufferRelease(computeBuffer2);
				bufferRelayoutUtil?.ScheduleBufferRelease(computeBuffer3);
				BindAnimationBuffersToMaterials();
			}
			instanceCount = delta.newInstanceCount;
			InitializeNewAnimationRanges(delta.newRanges);
		}

		private void InitializeNewAnimationRanges(List<GATTemplateModifiedRange> newRanges)
		{
			if (newRanges == null || newRanges.Count == 0 || animationInfosBuffer == null || gatFramesBuffer == null || subAnimationInfos == null)
			{
				return;
			}
			float num = BitConverter.Int32BitsToSingle(-1);
			for (int i = 0; i < newRanges.Count; i++)
			{
				GATTemplateModifiedRange item = newRanges[i];
				int rangeStart = item.rangeStart;
				int rangeLength = item.rangeLength;
				if (rangeLength > 0 && rangeStart >= 0 && rangeStart + rangeLength <= _instanceBufferCapacity)
				{
					int templateIndex = item.templateIndex;
					bool flag = templateIndex >= 0 && _templateMotionIndices != null && templateIndex < _templateMotionIndices.Length && _templateMotionIndices[templateIndex] != null;
					uint animationMotionSet = (flag ? GetTemplateDefaultPackedMotionIndices(templateIndex) : uint.MaxValue);
					GATAnimationInfoGPU[] array = new GATAnimationInfoGPU[rangeLength];
					for (int j = 0; j < rangeLength; j++)
					{
						array[j] = new GATAnimationInfoGPU
						{
							currentAnimIndex = 0u,
							animationMotionSet = animationMotionSet
						};
					}
					animationInfosBuffer.SetData(array, 0, rangeStart, rangeLength);
					gatFramesBuffer.SetData(new GATAnimationTransitionInfoGPU[rangeLength], 0, rangeStart, rangeLength);
					float[] array2 = new float[rangeLength * 18];
					for (int k = 0; k < rangeLength; k++)
					{
						array2[k * 18 + 16] = num;
					}
					subAnimationInfos.SetData(array2, 0, rangeStart * 18, rangeLength * 18);
					if (!flag)
					{
						_pendingMotionInitRanges.Add(item);
					}
				}
			}
		}

		private bool EnsureInstanceBuffersCapacity(int newCapacity)
		{
			newCapacity = Mathf.Max(1, newCapacity);
			if (newCapacity <= _instanceBufferCapacity && gatFramesBuffer != null)
			{
				return false;
			}
			gatFramesBuffer?.Release();
			subAnimationInfos?.Release();
			animationInfosBuffer?.Release();
			triggeredAnimationEventsAppend?.Release();
			_triggeredAnimationEventsCountPool.Release(triggeredAnimationEventsCountBuffer);
			gatFramesBuffer = new ComputeBuffer(newCapacity, Marshal.SizeOf<GATAnimationTransitionInfoGPU>());
			subAnimationInfos = new ComputeBuffer(newCapacity, 72);
			animationInfosBuffer = new ComputeBuffer(newCapacity, 8);
			triggeredAnimationEventsAppend = new ComputeBuffer(newCapacity, Marshal.SizeOf<TriggeredAnimationEventGPU>(), ComputeBufferType.Append);
			triggeredAnimationEventsCountBuffer = _triggeredAnimationEventsCountPool.Rent(1);
			_instanceBufferCapacity = newCapacity;
			return true;
		}

		public void SetInstanceCount(int count)
		{
			instanceCount = count;
		}

		public void ResetInstanceState(int count)
		{
			instanceCount = Mathf.Max(0, count);
			ReleaseInstanceBuffers();
			if (instanceCount <= 0)
			{
				return;
			}
			SetTargetMaterials();
			EnsureInstanceBuffersCapacity(Mathf.NextPowerOfTwo(Mathf.Max(1, instanceCount)));
			List<GATTemplateModifiedRange> list = new List<GATTemplateModifiedRange>();
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (readOnlyList != null)
			{
				for (int i = 0; i < readOnlyList.Count; i++)
				{
					GATTemplateEntry gATTemplateEntry = readOnlyList[i];
					if (gATTemplateEntry.count > 0)
					{
						list.Add(new GATTemplateModifiedRange
						{
							templateIndex = i,
							rangeStart = gATTemplateEntry.startIndex,
							rangeLength = gATTemplateEntry.count
						});
					}
				}
			}
			InitializeNewAnimationRanges(list);
			BindShaderData(World.gat.GetInstanceMatricesBuffer(), World.gat.GetInstanceVelocityBuffer(), World.gat.GetInstanceInfoBuffer(), World.gat.GetLastTimeOnGroundBuffer());
			BindAnimationBuffersToMaterials();
		}

		private void ReleaseInstanceBuffers()
		{
			gatFramesBuffer?.Release();
			subAnimationInfos?.Release();
			animationInfosBuffer?.Release();
			triggeredAnimationEventsAppend?.Release();
			_triggeredAnimationEventsCountPool.Release(triggeredAnimationEventsCountBuffer);
			gatFramesBuffer = null;
			subAnimationInfos = null;
			animationInfosBuffer = null;
			triggeredAnimationEventsAppend = null;
			triggeredAnimationEventsCountBuffer = null;
			_instanceBufferCapacity = 0;
		}

		public ComputeBuffer GetAnimationInfosBuffer()
		{
			return animationInfosBuffer;
		}

		public ComputeBuffer GetSubAnimationInfosBuffer()
		{
			return subAnimationInfos;
		}

		public ComputeBuffer GetFramesBuffer()
		{
			return gatFramesBuffer;
		}

		public void BindShaderData(ComputeBuffer instanceMatricesBuffer, ComputeBuffer velocitiesBuffer, ComputeBuffer instanceInfoBuffer, ComputeBuffer lastTimeOnGroundBuffer)
		{
			InitializeKernels();
			this.instanceMatricesBuffer = instanceMatricesBuffer;
			if (subAnimationComputeShader != null && gatFramesBuffer != null && subAnimationInfos != null)
			{
				subAnimationComputeShader.SetBuffer(0, Constants.gatFramesID, gatFramesBuffer);
				subAnimationComputeShader.SetBuffer(0, Constants.gatSubAnimationInfosID, subAnimationInfos);
				subAnimationComputeShader.SetBuffer(0, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			}
			if (rootMotionComputeShader != null && rootMotionKernel >= 0 && gatFramesBuffer != null)
			{
				rootMotionComputeShader.SetBuffer(rootMotionKernel, Constants.gatFramesID, gatFramesBuffer);
				rootMotionComputeShader.SetBuffer(rootMotionKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			}
			if (updateAnimFramesShader != null && applyCurrentAnimationKernel >= 0 && gatFramesBuffer != null && animationInfosBuffer != null)
			{
				updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatFramesID, gatFramesBuffer);
				updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatAnimationInfosID, animationInfosBuffer);
				updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				if (triggeredAnimationEventsAppend != null)
				{
					updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatTriggeredAnimationEventsID, triggeredAnimationEventsAppend);
				}
				if (subAnimationInfos != null)
				{
					updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatSubAnimationInfosID, subAnimationInfos);
				}
				if (velocitiesBuffer != null)
				{
					updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatInstanceVelocitiesID, velocitiesBuffer);
				}
				if (instanceInfoBuffer != null)
				{
					updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
				}
				if (lastTimeOnGroundBuffer != null)
				{
					updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatLastTimeOnGroundID, lastTimeOnGroundBuffer);
				}
			}
		}

		private void Update()
		{
			WorldSerializer worldSerializer = World.worldSerializer;
			if (((object)worldSerializer == null || !worldSerializer.isLoadingInProgress) && instanceCount > 0 && gatFramesBuffer != null)
			{
				UpdateAnimationTimelines();
				UpdateRootMotion();
				UpdateSubAnimations();
				DrainEventQueue();
			}
		}

		private void UpdateSubAnimations()
		{
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (!subAnimationComputeShader || readOnlyList == null)
			{
				return;
			}
			subAnimationComputeShader.SetFloat(Constants.deltaTimeID, Time.deltaTime);
			subAnimationComputeShader.SetInt(Constants.largeObjectPhysIndexID, World.gat.largeObjectPhysIndex);
			subAnimationComputeShader.SetInt(Constants.wolfMamaIndexID, WolfMama.GetHandlePhysicalIndex());
			for (int i = 0; i < readOnlyList.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = readOnlyList[i];
				Template template = gATTemplateEntry.template;
				if (!(template == null) && !(template.texture == null) && !template.disableAnimations)
				{
					int startIndex = gATTemplateEntry.startIndex;
					int count = gATTemplateEntry.count;
					if (count > 0)
					{
						subAnimationComputeShader.SetTexture(0, Constants.gatTexID, template.texture);
						subAnimationComputeShader.SetFloat(Constants.gatWidthID, template.boneCount * 2 + 1);
						subAnimationComputeShader.SetFloat(Constants.gatHeightID, template.frameCount);
						subAnimationComputeShader.SetInt(Constants.lookAtBoneIndexID, template.lookAtBoneIndex);
						subAnimationComputeShader.SetVector(Constants.lookAtBonePosBindID, template.lookAtBoneBindPos);
						subAnimationComputeShader.SetFloat(Constants.lookTargetLerpSpeedID, template.lookTargetLerpSpeed);
						subAnimationComputeShader.SetFloat(Constants.lookTargetStateSpeedID, template.lookTargetStateChangeSpeed);
						subAnimationComputeShader.SetInt(Constants.startIndexID, startIndex);
						subAnimationComputeShader.SetInt(Constants.instanceCountID, count);
						int threadGroupsX = (count + 63) / 64;
						subAnimationComputeShader.Dispatch(0, threadGroupsX, 1, 1);
					}
				}
			}
		}

		private void UpdateRootMotion()
		{
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (!rootMotionComputeShader || rootMotionKernel < 0 || readOnlyList == null)
			{
				return;
			}
			float val = animationFps * animSpeed * Time.deltaTime;
			for (int i = 0; i < readOnlyList.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = readOnlyList[i];
				Template template = gATTemplateEntry.template;
				if (!(template == null) && !(template.texture == null) && !template.disableAnimations)
				{
					int startIndex = gATTemplateEntry.startIndex;
					int count = gATTemplateEntry.count;
					if (count > 0)
					{
						rootMotionComputeShader.SetTexture(rootMotionKernel, Constants.gatTexID, template.texture);
						rootMotionComputeShader.SetFloat(Constants.gatWidthID, template.boneCount * 2 + 1);
						rootMotionComputeShader.SetFloat(Constants.gatHeightID, template.frameCount);
						rootMotionComputeShader.SetInt(Constants.startIndexID, startIndex);
						rootMotionComputeShader.SetInt(Constants.instanceCountID, count);
						rootMotionComputeShader.SetFloat(Constants.frameStepID, val);
						int threadGroupsX = (count + 63) / 64;
						rootMotionComputeShader.Dispatch(rootMotionKernel, threadGroupsX, 1, 1);
					}
				}
			}
		}

		private void UpdateAnimationTimelines()
		{
			animUpdateAccum += Time.deltaTime;
			float num = ((updateFrequency > 0f) ? (1f / updateFrequency) : 0f);
			if (!(updateAnimFramesShader != null) || applyCurrentAnimationKernel < 0 || !(animUpdateAccum >= num))
			{
				return;
			}
			float val = animationFps * animSpeed * animUpdateAccum;
			animUpdateAccum = 0f;
			triggeredAnimationEventsAppend?.SetCounterValue(0u);
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (readOnlyList != null)
			{
				for (int i = 0; i < readOnlyList.Count; i++)
				{
					GATTemplateEntry gATTemplateEntry = readOnlyList[i];
					Template template = gATTemplateEntry.template;
					if (!(template == null) && template.animations != null && template.animations.Length != 0 && !template.disableAnimations && i < animationClipsBuffers.Length && animationClipsBuffers[i] != null)
					{
						int startIndex = gATTemplateEntry.startIndex;
						int count = gATTemplateEntry.count;
						if (count > 0)
						{
							updateAnimFramesShader.SetTexture(applyCurrentAnimationKernel, Constants.gatTexID, template.texture);
							updateAnimFramesShader.SetFloat(Constants.gatWidthID, template.boneCount * 2 + 1);
							updateAnimFramesShader.SetFloat(Constants.gatHeightID, template.frameCount);
							updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatAnimationClipsID, animationClipsBuffers[i]);
							updateAnimFramesShader.SetInt(Constants.animCountID, template.animations.Length);
							updateAnimFramesShader.SetInt(Constants.startIndexID, startIndex);
							updateAnimFramesShader.SetInt(Constants.instanceCountID, count);
							updateAnimFramesShader.SetFloat(Constants.timeStepID, val);
							updateAnimFramesShader.SetInt(Constants.frameSeedID, UnityEngine.Random.Range(int.MinValue, int.MaxValue));
							updateAnimFramesShader.SetFloat(Constants.minWalkSpeedSqID, template.minWalkSpeed * template.minWalkSpeed);
							updateAnimFramesShader.SetFloat(Constants.minRunSpeedSqID, template.minRunSpeed * template.minRunSpeed);
							updateAnimFramesShader.SetFloat(Constants.gatTransitionSpeedID, animationTransitionSpeed);
							updateAnimFramesShader.SetFloat(Constants.currentTimeID, Time.time);
							updateAnimFramesShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
							updateAnimFramesShader.SetFloat(Constants.idleAnimationProbabilityID, template.idleAnimationProbability);
							updateAnimFramesShader.SetInt(Constants.idleAnimationCountID, template.idleAnimationCount);
							updateAnimFramesShader.SetFloat(Constants.inAirFairFallAnimationID, GetAnimationIndex(AnimationEnum.IN_AIR_FALL, i));
							updateAnimFramesShader.SetFloat(Constants.fallGetUpAnimationID, GetAnimationIndex(AnimationEnum.FALL_GET_UP, i));
							updateAnimFramesShader.SetInt(Constants.swimmingAnimationID, GetAnimationIndex(AnimationEnum.SWIMMING, i));
							updateAnimFramesShader.SetBuffer(applyCurrentAnimationKernel, Constants.gatPlayGraphID, _playGraphRuntimes[i].buffer);
							int threadGroupsX = (count + 63) / 64;
							updateAnimFramesShader.Dispatch(applyCurrentAnimationKernel, threadGroupsX, 1, 1);
						}
					}
				}
			}
			if (triggeredAnimationEventsAppend != null && triggeredAnimationEventsCountBuffer != null)
			{
				uint epoch = dispatchEpoch++;
				ComputeBuffer.CopyCount(triggeredAnimationEventsAppend, triggeredAnimationEventsCountBuffer, 0);
				AsyncGPUReadback.Request(triggeredAnimationEventsCountBuffer, (AsyncGPUReadbackRequest req) =>
				{
					OnTriggeredEventCountReadback(req, epoch);
				});
			}
		}

		private void OnTriggeredEventCountReadback(AsyncGPUReadbackRequest request, uint epoch)
		{
			if (request.hasError || triggeredAnimationEventsAppend == null || World.isShuttingDown)
			{
				pendingEventBatches[epoch] = Array.Empty<TriggeredAnimationEventGPU>();
				return;
			}
			int num = (int)request.GetData<uint>()[0];
			if (num <= 0)
			{
				pendingEventBatches[epoch] = Array.Empty<TriggeredAnimationEventGPU>();
				return;
			}
			int size = num * Marshal.SizeOf<TriggeredAnimationEventGPU>();
			AsyncGPUReadback.Request(triggeredAnimationEventsAppend, size, 0, (AsyncGPUReadbackRequest req) =>
			{
				OnTriggeredEventReadback(req, epoch);
			});
		}

		private void OnTriggeredEventReadback(AsyncGPUReadbackRequest request, uint epoch)
		{
			if (request.hasError || World.isShuttingDown)
			{
				pendingEventBatches[epoch] = Array.Empty<TriggeredAnimationEventGPU>();
				return;
			}
			NativeArray<TriggeredAnimationEventGPU> data = request.GetData<TriggeredAnimationEventGPU>();
			pendingEventBatches[epoch] = data.ToArray();
		}

		private void DrainEventQueue()
		{
			TriggeredAnimationEventGPU[] value;
			while (pendingEventBatches.TryGetValue(nextProcessEpoch, out value))
			{
				pendingEventBatches.Remove(nextProcessEpoch);
				nextProcessEpoch++;
				if (value.Length == 0)
				{
					continue;
				}
				for (int i = 0; i < value.Length; i++)
				{
					TriggeredAnimationEventGPU obj = value[i];
					if (animationEventListenersById.TryGetValue(obj.EventIndex, out var value2) && value2 != null)
					{
						try
						{
							value2(obj);
						}
						catch (Exception exception)
						{
							Debug.LogException(exception);
						}
					}
				}
			}
		}

		private Dictionary<int, List<ushort>> GroupPhysicalIndicesByTemplate(Handle[] handles)
		{
			for (int i = 0; i < _physicalIndexListsScratch.Count; i++)
			{
				_physicalIndexListsScratch[i].Clear();
			}
			_physicalIndicesByTemplateScratch.Clear();
			Dictionary<int, List<ushort>> physicalIndicesByTemplateScratch = _physicalIndicesByTemplateScratch;
			if (handles == null || handles.Length == 0 || World.gat == null)
			{
				return physicalIndicesByTemplateScratch;
			}
			for (int j = 0; j < handles.Length; j++)
			{
				ushort num = World.gat.ResolveHandle(handles[j]);
				if (num == ushort.MaxValue || num >= instanceCount)
				{
					continue;
				}
				int templateIndexFromPhysical = World.gat.GetTemplateIndexFromPhysical(num);
				if (templateIndexFromPhysical < 0)
				{
					continue;
				}
				if (!physicalIndicesByTemplateScratch.TryGetValue(templateIndexFromPhysical, out var value))
				{
					if (_physicalIndexListsScratch.Count == physicalIndicesByTemplateScratch.Count)
					{
						_physicalIndexListsScratch.Add(new List<ushort>());
					}
					value = (physicalIndicesByTemplateScratch[templateIndexFromPhysical] = _physicalIndexListsScratch[physicalIndicesByTemplateScratch.Count]);
				}
				value.Add(num);
			}
			return physicalIndicesByTemplateScratch;
		}

		public void PlayAnimations(Handle[] handles, AnimationEnum animationType, int? motionSetFilterMatch = null, bool filterOnlyWhenIdling = false, AnimationEnum? filterOnlyAnimationType = null, Template templateHint = null)
		{
			if (handles == null || handles.Length == 0 || World.gat == null)
			{
				return;
			}
			if (templateHint != null)
			{
				int templateIndex = World.gat.GetTemplateIndex(templateHint);
				if (templateIndex >= 0)
				{
					int animationIndex = GetAnimationIndex(animationType, templateIndex);
					if (animationIndex >= 0)
					{
						PlayAnimationsSharedTemplate(handles, templateIndex, animationIndex, motionSetFilterMatch, filterOnlyWhenIdling, filterOnlyAnimationType);
					}
				}
				return;
			}
			foreach (KeyValuePair<int, List<ushort>> item in GroupPhysicalIndicesByTemplate(handles))
			{
				int key = item.Key;
				int animationIndex2 = GetAnimationIndex(animationType, key);
				if (animationIndex2 >= 0)
				{
					ExecuteSetInstancesAnimations(item.Value.ToArray(), animationIndex2, key, motionSetFilterMatch, filterOnlyWhenIdling, filterOnlyAnimationType);
				}
			}
		}

		public void PlayAnimationsWithinDistance(Vector3 origin, float radius, AnimationEnum animationType, int templateIndex, int? motionSetFilterMatch = null, bool filterOnlyWhenIdling = false, AnimationEnum? filterOnlyAnimationType = null)
		{
			if (World.gat == null || radius < 0f || float.IsNaN(radius) || templateIndex < 0)
			{
				return;
			}
			InitializeKernels();
			if (updateAnimFramesShader == null || setAnimationWithinDistanceKernel < 0 || gatFramesBuffer == null || animationInfosBuffer == null || instanceMatricesBuffer == null)
			{
				return;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null || templateIndex >= templateEntries.Count)
			{
				return;
			}
			GATTemplateEntry gATTemplateEntry = templateEntries[templateIndex];
			Template template = gATTemplateEntry?.template;
			if (template == null || template.animations == null || template.animations.Length == 0 || template.disableAnimations || gATTemplateEntry.count <= 0 || templateIndex >= animationClipsBuffers.Length || animationClipsBuffers[templateIndex] == null)
			{
				return;
			}
			int animationIndex = GetAnimationIndex(animationType, templateIndex);
			if (animationIndex < 0)
			{
				return;
			}
			int val = BuildMotionSetFilter(templateIndex, motionSetFilterMatch);
			int val2 = (filterOnlyWhenIdling ? 1 : 0);
			int num = -1;
			if (filterOnlyAnimationType.HasValue)
			{
				num = GetAnimationIndex(filterOnlyAnimationType.Value, templateIndex);
				if (num < 0)
				{
					return;
				}
			}
			updateAnimFramesShader.SetBuffer(setAnimationWithinDistanceKernel, Constants.gatFramesID, gatFramesBuffer);
			updateAnimFramesShader.SetBuffer(setAnimationWithinDistanceKernel, Constants.gatAnimationInfosID, animationInfosBuffer);
			updateAnimFramesShader.SetBuffer(setAnimationWithinDistanceKernel, Constants.gatAnimationClipsID, animationClipsBuffers[templateIndex]);
			updateAnimFramesShader.SetBuffer(setAnimationWithinDistanceKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			updateAnimFramesShader.SetVector(Constants.setAnimationDistanceOriginID, origin);
			updateAnimFramesShader.SetFloat(Constants.setAnimationDistanceSqID, radius * radius);
			updateAnimFramesShader.SetInt(Constants.startIndexID, gATTemplateEntry.startIndex);
			updateAnimFramesShader.SetInt(Constants.setAnimationRangeCountID, gATTemplateEntry.count);
			updateAnimFramesShader.SetInt(Constants.setAnimationAnimIndexID, animationIndex);
			updateAnimFramesShader.SetFloat(Constants.setAnimationStartFrameID, template.animations[animationIndex].start);
			updateAnimFramesShader.SetInt(Constants.setAnimationMotionSetFilterMatchID, val);
			updateAnimFramesShader.SetInt(Constants.setAnimationFilterOnlyWhenIdlingID, val2);
			updateAnimFramesShader.SetInt(Constants.setAnimationFilterOnlyAnimationIndexID, num);
			updateAnimFramesShader.SetInt(Constants.animCountID, template.animations.Length);
			updateAnimFramesShader.SetInt(Constants.idleAnimationCountID, template.idleAnimationCount);
			updateAnimFramesShader.SetInt(Constants.instanceCountID, instanceCount);
			updateAnimFramesShader.Dispatch(setAnimationWithinDistanceKernel, (gATTemplateEntry.count + 63) / 64, 1, 1);
		}

		public void CompleteAnimations(Handle[] handles, AnimationEnum animationType, Template template)
		{
			if (handles == null || handles.Length == 0 || template == null || World.gat == null)
			{
				return;
			}
			InitializeKernels();
			if (updateAnimFramesShader == null || completeAnimationKernel < 0 || gatFramesBuffer == null || animationInfosBuffer == null)
			{
				return;
			}
			int templateIndex = World.gat.GetTemplateIndex(template);
			if (templateIndex < 0)
			{
				return;
			}
			int animationIndex = GetAnimationIndex(animationType, templateIndex);
			if (animationIndex < 0 || template.animations == null || animationIndex >= template.animations.Length || templateIndex >= animationClipsBuffers.Length || animationClipsBuffers[templateIndex] == null)
			{
				return;
			}
			uint[] array = new uint[handles.Length];
			int num = 0;
			for (int i = 0; i < handles.Length; i++)
			{
				ushort num2 = World.gat.ResolveHandle(handles[i]);
				if (num2 != ushort.MaxValue && num2 < instanceCount)
				{
					array[num++] = num2;
				}
			}
			if (num != 0)
			{
				if (_completeAnimationCommandBuffer == null || _completeAnimationCommandBuffer.count < num)
				{
					_completeAnimationCommandBuffer?.Release();
					_completeAnimationCommandBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(Mathf.Max(1, num)), 4);
				}
				_completeAnimationCommandBuffer.SetData(array, 0, 0, num);
				updateAnimFramesShader.SetBuffer(completeAnimationKernel, Constants.gatFramesID, gatFramesBuffer);
				updateAnimFramesShader.SetBuffer(completeAnimationKernel, Constants.gatAnimationInfosID, animationInfosBuffer);
				updateAnimFramesShader.SetBuffer(completeAnimationKernel, Constants.gatSetAnimationCommandsID, _completeAnimationCommandBuffer);
				updateAnimFramesShader.SetBuffer(completeAnimationKernel, Constants.gatAnimationClipsID, animationClipsBuffers[templateIndex]);
				updateAnimFramesShader.SetInt(Constants.setAnimationAnimIndexID, animationIndex);
				updateAnimFramesShader.SetInt(Constants.setAnimationCommandCountID, num);
				updateAnimFramesShader.SetInt(Constants.instanceCountID, instanceCount);
				updateAnimFramesShader.Dispatch(completeAnimationKernel, (num + 63) / 64, 1, 1);
			}
		}

		public void PlayAnimationsSharedTemplate(Handle[] handles, int templateIndex, int animationIndex, int? motionSetFilterMatch = null, bool filterOnlyWhenIdling = false, AnimationEnum? filterOnlyAnimationType = null)
		{
			if (handles != null && handles.Length != 0 && !(World.gat == null))
			{
				ushort[] array = new ushort[handles.Length];
				for (int i = 0; i < handles.Length; i++)
				{
					array[i] = World.gat.ResolveHandle(handles[i]);
				}
				ExecuteSetInstancesAnimations(array, animationIndex, templateIndex, motionSetFilterMatch, filterOnlyWhenIdling, filterOnlyAnimationType);
			}
		}

		private void ExecuteSetInstancesAnimations(ushort[] physicalIndices, int animationIndex, int templateIndex, int? motionSetFilterMatch = null, bool filterOnlyWhenIdling = false, AnimationEnum? filterOnlyAnimationType = null)
		{
			if (physicalIndices == null || physicalIndices.Length == 0)
			{
				return;
			}
			Template template = World.gat?.GetTemplate(templateIndex);
			if (template == null || template.animations == null || template.animations.Length == 0 || template.disableAnimations)
			{
				return;
			}
			animationIndex = Mathf.Clamp(animationIndex, 0, template.animations.Length - 1);
			float val = template.animations[animationIndex].start;
			int val2 = BuildMotionSetFilter(templateIndex, motionSetFilterMatch);
			int val3 = (filterOnlyWhenIdling ? 1 : 0);
			int num = -1;
			if (filterOnlyAnimationType.HasValue)
			{
				num = GetAnimationIndex(filterOnlyAnimationType.Value, templateIndex);
				if (num < 0)
				{
					return;
				}
			}
			uint[] array = new uint[physicalIndices.Length];
			for (int i = 0; i < physicalIndices.Length; i++)
			{
				array[i] = physicalIndices[i];
			}
			if (updateAnimFramesShader != null && setAnimationKernel >= 0 && gatFramesBuffer != null)
			{
				int num2 = array.Length;
				if (_setAnimationCommandBuffer == null || _setAnimationCommandBuffer.count < num2)
				{
					_setAnimationCommandBuffer?.Release();
					_setAnimationCommandBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(Mathf.Max(1, num2)), 4);
				}
				_setAnimationCommandBuffer.SetData(array);
				updateAnimFramesShader.SetBuffer(setAnimationKernel, Constants.gatFramesID, gatFramesBuffer);
				updateAnimFramesShader.SetBuffer(setAnimationKernel, Constants.gatAnimationInfosID, animationInfosBuffer);
				updateAnimFramesShader.SetBuffer(setAnimationKernel, Constants.gatSetAnimationCommandsID, _setAnimationCommandBuffer);
				if (templateIndex < animationClipsBuffers.Length && animationClipsBuffers[templateIndex] != null)
				{
					updateAnimFramesShader.SetBuffer(setAnimationKernel, Constants.gatAnimationClipsID, animationClipsBuffers[templateIndex]);
				}
				if (instanceMatricesBuffer != null)
				{
					updateAnimFramesShader.SetBuffer(setAnimationKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				}
				updateAnimFramesShader.SetInt(Constants.setAnimationAnimIndexID, animationIndex);
				updateAnimFramesShader.SetFloat(Constants.setAnimationStartFrameID, val);
				updateAnimFramesShader.SetInt(Constants.setAnimationMotionSetFilterMatchID, val2);
				updateAnimFramesShader.SetInt(Constants.setAnimationFilterOnlyWhenIdlingID, val3);
				updateAnimFramesShader.SetInt(Constants.setAnimationFilterOnlyAnimationIndexID, num);
				updateAnimFramesShader.SetInt(Constants.setAnimationCommandCountID, num2);
				updateAnimFramesShader.SetInt(Constants.animCountID, template.animations.Length);
				updateAnimFramesShader.SetInt(Constants.idleAnimationCountID, template.idleAnimationCount);
				updateAnimFramesShader.SetInt(Constants.instanceCountID, instanceCount);
				updateAnimFramesShader.Dispatch(setAnimationKernel, (num2 + 63) / 64, 1, 1);
			}
		}

		public void SetInstanceMotionSets(Handle[] handles, int motionSetIndex, int templateIndex, bool alsoAssignIdleAsAnimation)
		{
			if (handles == null || handles.Length == 0 || animationInfosBuffer == null || World.gat == null)
			{
				return;
			}
			Template template = World.gat.GetTemplate(templateIndex);
			if (template.disableAnimations)
			{
				return;
			}
			uint templatePackedMotionSetIndices = GetTemplatePackedMotionSetIndices(templateIndex, motionSetIndex);
			uint[] array = new uint[handles.Length];
			int num = 0;
			for (int i = 0; i < handles.Length; i++)
			{
				ushort num2 = World.gat.ResolveHandle(handles[i]);
				if (num2 >= instanceCount)
				{
					Debug.LogError($"Invalid handle at index {i} with physical index {num2}");
				}
				else
				{
					array[num++] = num2;
				}
			}
			if (num <= 0)
			{
				return;
			}
			if (updateAnimFramesShader != null && setMotionIndicesKernel >= 0)
			{
				if (_setMotionIndicesCommandBuffer == null || _setMotionIndicesCommandBuffer.count < num)
				{
					_setMotionIndicesCommandBuffer?.Release();
					_setMotionIndicesCommandBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(Mathf.Max(1, num)), 4);
				}
				_setMotionIndicesCommandBuffer.SetData(array, 0, 0, num);
				updateAnimFramesShader.SetBuffer(setMotionIndicesKernel, Constants.gatAnimationInfosID, animationInfosBuffer);
				updateAnimFramesShader.SetBuffer(setMotionIndicesKernel, Constants.gatSetMotionIndicesPhysicalIndicesID, _setMotionIndicesCommandBuffer);
				if (gatFramesBuffer != null)
				{
					updateAnimFramesShader.SetBuffer(setMotionIndicesKernel, Constants.gatFramesID, gatFramesBuffer);
				}
				if (templateIndex < animationClipsBuffers.Length && animationClipsBuffers[templateIndex] != null)
				{
					updateAnimFramesShader.SetBuffer(setMotionIndicesKernel, Constants.gatAnimationClipsID, animationClipsBuffers[templateIndex]);
				}
				if (instanceMatricesBuffer != null)
				{
					updateAnimFramesShader.SetBuffer(setMotionIndicesKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				}
				updateAnimFramesShader.SetInt(Constants.setMotionIndicesCommandCountID, num);
				updateAnimFramesShader.SetInt(Constants.commandAnimationMotionSetID, (int)templatePackedMotionSetIndices);
				updateAnimFramesShader.SetInt(Constants.setMotionIndicesAssignIdleAsAnimationID, alsoAssignIdleAsAnimation ? 1 : 0);
				updateAnimFramesShader.SetInt(Constants.animCountID, (template != null && template.animations != null) ? template.animations.Length : 0);
				updateAnimFramesShader.SetInt(Constants.instanceCountID, instanceCount);
				updateAnimFramesShader.Dispatch(setMotionIndicesKernel, (num + 63) / 64, 1, 1);
			}
			else
			{
				Debug.LogError($"SetMotionSets failed: missing shader or kernel. Shader: {updateAnimFramesShader}, Kernel: {setMotionIndicesKernel}");
			}
		}

		public void OnDestroy()
		{
			gatFramesBuffer?.Release();
			_setAnimationCommandBuffer?.Release();
			_completeAnimationCommandBuffer?.Release();
			_setMotionIndicesCommandBuffer?.Release();
			subAnimationInfos?.Release();
			animationInfosBuffer?.Release();
			triggeredAnimationEventsAppend?.Release();
			_triggeredAnimationEventsCountPool.Release(triggeredAnimationEventsCountBuffer);
			_instanceBufferCapacity = 0;
			if (blendshapeOffsetsBuffers != null)
			{
				ComputeBuffer[][] array = blendshapeOffsetsBuffers;
				foreach (ComputeBuffer[] array2 in array)
				{
					if (array2 != null)
					{
						ComputeBuffer[] array3 = array2;
						for (int j = 0; j < array3.Length; j++)
						{
							array3[j]?.Release();
						}
					}
				}
			}
			if (animationClipsBuffers != null)
			{
				ComputeBuffer[] array3 = animationClipsBuffers;
				for (int i = 0; i < array3.Length; i++)
				{
					array3[i]?.Release();
				}
			}
			if (_playGraphRuntimes != null)
			{
				PlayGraphRuntime[] playGraphRuntimes = _playGraphRuntimes;
				for (int i = 0; i < playGraphRuntimes.Length; i++)
				{
					playGraphRuntimes[i]?.buffer?.Release();
				}
			}
		}

		public int GetAnimationIndex(AnimationEnum animationType, int templateIndex = 0)
		{
			if (_playGraphRuntimes == null || templateIndex < 0 || templateIndex >= _playGraphRuntimes.Length)
			{
				return -1;
			}
			PlayGraphRuntime playGraphRuntime = _playGraphRuntimes[templateIndex];
			if (playGraphRuntime == null || playGraphRuntime.animationEnumToIndicesMap == null)
			{
				return -1;
			}
			if (animationType < AnimationEnum.HUNGER || (int)animationType >= playGraphRuntime.animationEnumToIndicesMap.Length)
			{
				return -1;
			}
			return playGraphRuntime.animationEnumToIndicesMap[(int)animationType];
		}

		private void UploadAnimationClips()
		{
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (readOnlyList == null)
			{
				return;
			}
			int count = readOnlyList.Count;
			for (int i = count; i < animationClipsBuffers.Length; i++)
			{
				animationClipsBuffers[i]?.Release();
			}
			if (animationClipsBuffers.Length < count)
			{
				Array.Resize(ref animationClipsBuffers, count);
			}
			for (int j = 0; j < count; j++)
			{
				Template template = readOnlyList[j].template;
				animationClipsBuffers[j]?.Release();
				animationClipsBuffers[j] = null;
				if (!(template == null) && template.animations != null && template.animations.Length != 0)
				{
					int num = template.animations.Length;
					AnimationClipInfoGPU[] array = new AnimationClipInfoGPU[num];
					for (int k = 0; k < num; k++)
					{
						bool flag = IsMotionAnimationName(template, template.animations[k].name);
						ushort num2 = (ushort)template.animations[k].start;
						ushort num3 = (ushort)template.animations[k].end;
						array[k].frameStartEnd = (uint)(num2 | (num3 << 16));
						Template.AnimationEvent[] animationEvents = template.animations[k].animationEvents;
						array[k].event0 = PackAnimEvent(animationEvents, 0);
						array[k].event1 = PackAnimEvent(animationEvents, 1);
						array[k].event2 = PackAnimEvent(animationEvents, 2);
						array[k].event3 = PackAnimEvent(animationEvents, 3);
						array[k].clipAnimationFlags = (uint)((template.animations[k].allowLookTarget ? 1 : 0) | ((template.animations[k].allowMovement | flag) ? 2 : 0));
					}
					animationClipsBuffers[j] = new ComputeBuffer(num, 24);
					animationClipsBuffers[j].SetData(array);
				}
			}
		}

		private uint PackAnimEvent(Template.AnimationEvent[] animEvents, int slot)
		{
			if (animEvents == null || slot >= animEvents.Length)
			{
				return 65535u;
			}
			Template.AnimationEvent animationEvent = animEvents[slot];
			if (animationEvent == null || animationEvent.localTriggerFrame < 0)
			{
				return 65535u;
			}
			if (string.IsNullOrEmpty(animationEvent.name))
			{
				return 65535u;
			}
			ushort animationEventId = GetAnimationEventId(animationEvent.name);
			return (uint)((ushort)Mathf.Max(1, animationEvent.localTriggerFrame) | (animationEventId << 16));
		}

		private static bool IsMotionAnimationName(Template tmpl, string animationName)
		{
			if (tmpl == null || string.IsNullOrEmpty(animationName))
			{
				return false;
			}
			if (tmpl.motionSets == null)
			{
				return false;
			}
			for (int i = 0; i < tmpl.motionSets.Length; i++)
			{
				Template.MotionSet motionSet = tmpl.motionSets[i];
				if (motionSet != null && (animationName == motionSet.walkAnimationName || animationName == motionSet.runAnimationName || animationName == motionSet.idleAnimationName))
				{
					return true;
				}
			}
			return false;
		}

		private static uint ResolveAnimationIndexByName(Template tmpl, string animationName)
		{
			if (tmpl == null || tmpl.animations == null || string.IsNullOrEmpty(animationName))
			{
				return 255u;
			}
			for (int i = 0; i < tmpl.animations.Length; i++)
			{
				if (tmpl.animations[i] != null && tmpl.animations[i].name == animationName)
				{
					return (uint)i;
				}
			}
			return 255u;
		}

		private static int[] BuildAnimationEnumToIndicesMap(Template tmpl)
		{
			int[] array = new int[Template.AnimationCount];
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = -1;
			}
			if (tmpl == null || tmpl.animationsByType == null || tmpl.animationsByType.Length == 0 || tmpl.animations == null || tmpl.animations.Length == 0)
			{
				return array;
			}
			int num = Mathf.Min(array.Length, tmpl.animationsByType.Length);
			for (int j = 0; j < num; j++)
			{
				uint num2 = ResolveAnimationIndexByName(tmpl, tmpl.animationsByType[j]);
				array[j] = ((num2 == 255) ? (-1) : ((int)num2));
			}
			return array;
		}

		private static uint ResolvePackedMotionIndices(Template tmpl, int motionSetIndex)
		{
			if (tmpl == null)
			{
				return uint.MaxValue;
			}
			if (tmpl.motionSets == null || tmpl.motionSets.Length == 0)
			{
				return uint.MaxValue;
			}
			int num = Mathf.Clamp(motionSetIndex, 0, tmpl.motionSets.Length - 1);
			Template.MotionSet motionSet = tmpl.motionSets[num];
			if (motionSet == null)
			{
				return uint.MaxValue;
			}
			uint num2 = ResolveAnimationIndexByName(tmpl, motionSet.walkAnimationName);
			uint num3 = ResolveAnimationIndexByName(tmpl, motionSet.runAnimationName);
			uint num4 = ResolveAnimationIndexByName(tmpl, motionSet.idleAnimationName);
			return (num2 & 0xFF) | ((num3 & 0xFF) << 8) | ((num4 & 0xFF) << 16);
		}

		private static uint[] BuildTemplateMotionIndices(Template tmpl)
		{
			if (tmpl == null || tmpl.motionSets == null || tmpl.motionSets.Length == 0)
			{
				return new uint[1] { 4294967295u };
			}
			uint[] array = new uint[tmpl.motionSets.Length];
			for (int i = 0; i < tmpl.motionSets.Length; i++)
			{
				array[i] = ResolvePackedMotionIndices(tmpl, i);
			}
			return array;
		}

		public uint GetTemplatePackedMotionSetIndices(int templateIndex, int motionSetIndex)
		{
			if (_templateMotionIndices != null && templateIndex >= 0 && templateIndex < _templateMotionIndices.Length)
			{
				uint[] array = _templateMotionIndices[templateIndex];
				if (array != null && array.Length != 0)
				{
					int num = Mathf.Clamp(motionSetIndex, 0, array.Length - 1);
					return array[num];
				}
			}
			return ResolvePackedMotionIndices(World.gat?.GetTemplate(templateIndex), motionSetIndex);
		}

		public int BuildMotionSetFilter(int templateIndex, int? motionSetIndex)
		{
			if (!motionSetIndex.HasValue)
			{
				return -1;
			}
			return (int)GetTemplatePackedMotionSetIndices(templateIndex, motionSetIndex.Value);
		}

		private uint GetTemplateDefaultPackedMotionIndices(int templateIndex)
		{
			return GetTemplatePackedMotionSetIndices(templateIndex, 0);
		}

		private static Vector3[] GetBlendshapeDeltas(Mesh mesh, int blendshapeIndex)
		{
			if (mesh.blendShapeCount <= blendshapeIndex)
			{
				return null;
			}
			Vector3[] array = new Vector3[mesh.vertexCount];
			mesh.GetBlendShapeFrameVertices(blendshapeIndex, 0, array, null, null);
			return array;
		}

		private static int FindBlendshapeByName(Mesh mesh, string name)
		{
			for (int i = 0; i < mesh.blendShapeCount; i++)
			{
				if (mesh.GetBlendShapeName(i) == name)
				{
					return i;
				}
			}
			return -1;
		}

		private static Vector4 ComputeBlendshapeSetIndexOffsets(Template tmpl)
		{
			Template.BlendshapeSet[] array = tmpl?.blendshapeSets;
			float[] array2 = new float[4] { -1f, -1f, -1f, -1f };
			if (array == null)
			{
				return new Vector4(-1f, -1f, -1f, -1f);
			}
			int num = 0;
			for (int i = 0; i < 4 && i < array.Length; i++)
			{
				if (array[i] != null && array[i].blendshapeNames != null && array[i].blendshapeNames.Length != 0)
				{
					array2[i] = num;
					num += array[i].blendshapeNames.Length;
				}
			}
			return new Vector4(array2[0], array2[1], array2[2], array2[3]);
		}

		private void BuildPlayGraphs()
		{
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			if (readOnlyList == null)
			{
				return;
			}
			int count = readOnlyList.Count;
			for (int i = count; i < _playGraphRuntimes.Length; i++)
			{
				_playGraphRuntimes[i]?.buffer?.Release();
			}
			if (_playGraphRuntimes.Length < count)
			{
				Array.Resize(ref _playGraphRuntimes, count);
			}
			if (_templateMotionIndices.Length < count)
			{
				Array.Resize(ref _templateMotionIndices, count);
			}
			for (int j = 0; j < count; j++)
			{
				Template template = readOnlyList[j].template;
				_playGraphRuntimes[j]?.buffer?.Release();
				_playGraphRuntimes[j] = null;
				if (template == null || template.animations == null || template.animations.Length == 0 || template.disableAnimations)
				{
					_templateMotionIndices[j] = new uint[1] { 4294967295u };
					continue;
				}
				int num = template.animations.Length;
				PlayNodeRuntime[] array = new PlayNodeRuntime[num];
				if (template.playGraph != null)
				{
					Template.PlayNode[] playGraph = template.playGraph;
					foreach (Template.PlayNode playNode in playGraph)
					{
						if (playNode.nextNodes != null && playNode.nextNodes.Length > 4)
						{
							Debug.LogError($"[GAT] PlayNode at animation index {playNode.animationIndex} has {playNode.nextNodes.Length} nextNodes; maximum is 4. Excess edges will be ignored.");
						}
						int animationIndex = playNode.animationIndex;
						if (animationIndex < 0 || animationIndex >= num)
						{
							continue;
						}
						PlayNodeRuntime playNodeRuntime = default;
						int num2 = 0;
						int num3 = ((playNode.nextNodes != null) ? Mathf.Min(playNode.nextNodes.Length, 4) : 0);
						for (int l = 0; l < num3; l++)
						{
							int num4 = playNode.nextNodes[l];
							if (num4 < 0 || num4 >= template.playGraph.Length)
							{
								Debug.LogError($"[GAT] PlayNode at animation index {playNode.animationIndex} references invalid nextNode {num4}; edge will be ignored.");
								continue;
							}
							int animationIndex2 = template.playGraph[num4].animationIndex;
							if (animationIndex2 < 0 || animationIndex2 >= num)
							{
								Debug.LogError($"[GAT] PlayNode at animation index {playNode.animationIndex} references nextNode {num4}, which resolves to invalid animation index {animationIndex2}; edge will be ignored.");
								continue;
							}
							switch (num2)
							{
							case 0:
								playNodeRuntime.nextNode0 = (uint)animationIndex2;
								break;
							case 1:
								playNodeRuntime.nextNode1 = (uint)animationIndex2;
								break;
							case 2:
								playNodeRuntime.nextNode2 = (uint)animationIndex2;
								break;
							case 3:
								playNodeRuntime.nextNode3 = (uint)animationIndex2;
								break;
							}
							num2++;
						}
						playNodeRuntime.nextNodeCount = (uint)num2;
						array[animationIndex] = playNodeRuntime;
					}
				}
				PlayGraphRuntime playGraphRuntime = new PlayGraphRuntime();
				playGraphRuntime.nodes = array;
				playGraphRuntime.animationEnumToIndicesMap = BuildAnimationEnumToIndicesMap(template);
				playGraphRuntime.buffer = new ComputeBuffer(num, 20);
				playGraphRuntime.buffer.SetData(array);
				_playGraphRuntimes[j] = playGraphRuntime;
				_templateMotionIndices[j] = BuildTemplateMotionIndices(template);
			}
			if (_pendingMotionInitRanges.Count <= 0 || animationInfosBuffer == null)
			{
				return;
			}
			for (int m = 0; m < _pendingMotionInitRanges.Count; m++)
			{
				GATTemplateModifiedRange gATTemplateModifiedRange = _pendingMotionInitRanges[m];
				int rangeStart = gATTemplateModifiedRange.rangeStart;
				int rangeLength = gATTemplateModifiedRange.rangeLength;
				if (rangeLength > 0 && rangeStart >= 0 && rangeStart + rangeLength <= _instanceBufferCapacity)
				{
					uint templateDefaultPackedMotionIndices = GetTemplateDefaultPackedMotionIndices(gATTemplateModifiedRange.templateIndex);
					GATAnimationInfoGPU[] array2 = new GATAnimationInfoGPU[rangeLength];
					for (int n = 0; n < rangeLength; n++)
					{
						array2[n] = new GATAnimationInfoGPU
						{
							currentAnimIndex = 0u,
							animationMotionSet = templateDefaultPackedMotionIndices
						};
					}
					animationInfosBuffer.SetData(array2, 0, rangeStart, rangeLength);
				}
			}
			_pendingMotionInitRanges.Clear();
		}
	}
}
