using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATBuncher : MonoBehaviour
	{
		[StructLayout(LayoutKind.Explicit)]
		private struct FloatUintUnion
		{
			[FieldOffset(0)]
			public float f;

			[FieldOffset(0)]
			public uint u;
		}

		private struct BunchMetadata
		{
			public int memberStartIndex;

			public int memberCount;

			public int columnCount;
		}

		[SerializeField]
		private ComputeShader bunchComputeShader;

		[SerializeField]
		[Range(0f, 1f)]
		private float stiffness = 0.2f;

		[SerializeField]
		[Min(0f)]
		private float constraintRadiusScale = 2f;

		[SerializeField]
		[Min(0f)]
		private float breakDistance = 2f;

		private readonly List<GATBunch> _activeBunches = new List<GATBunch>();

		private int _collectKernel = -1;

		private int _applyKernel = -1;

		private int _applyCorrectionsKernel = -1;

		private bool _globalDirty = true;

		private ComputeBuffer _constraintBuffer;

		private ComputeBuffer _outputBuffer;

		private ComputeBuffer _correctionBuffer;

		private ComputeBuffer _bunchMembersBuffer;

		private ComputeBuffer _bunchMetadataBuffer;

		private int _lastInstanceCount = -1;

		private int _totalConstraints;

		private int _orderedBunchCount;

		private const int MaxOrderedBunchMembers = 8;

		private (GATBunch bunch, int count, int chainLength)[] _bunchesSnapshot;

		private const uint BrokenConstraintFlag = uint.MaxValue;

		private void Awake()
		{
			if (bunchComputeShader != null)
			{
				_collectKernel = bunchComputeShader.FindKernel("CollectBunchData");
				_applyKernel = bunchComputeShader.FindKernel("ApplyBunchConstraints");
			}
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onGATInstanceLayoutChanged += OnInstanceHandlesChanged;
			}
			GATApplyNavigationBehavior.onPostSampleFlowFields += OnPostSampleFlowFields;
			_globalDirty = true;
		}

		private void OnDisable()
		{
			if (World.gat != null)
			{
				World.gat.onGATInstanceLayoutChanged -= OnInstanceHandlesChanged;
			}
			GATApplyNavigationBehavior.onPostSampleFlowFields -= OnPostSampleFlowFields;
		}

		private void OnInstanceHandlesChanged()
		{
			_globalDirty = true;
		}

		private void EnsureKernels()
		{
			if (!(bunchComputeShader == null))
			{
				if (_collectKernel == -1)
				{
					_collectKernel = bunchComputeShader.FindKernel("CollectBunchData");
				}
				if (_applyKernel == -1)
				{
					_applyKernel = bunchComputeShader.FindKernel("ApplyBunchConstraints");
				}
				if (_applyCorrectionsKernel == -1)
				{
					_applyCorrectionsKernel = bunchComputeShader.FindKernel("ApplyCorrections");
				}
			}
		}

		private void RefreshSharedBuffers()
		{
			if (!_globalDirty)
			{
				foreach (GATBunch activeBunch in _activeBunches)
				{
					if (activeBunch.Dirty)
					{
						_globalDirty = true;
						break;
					}
				}
			}
			if (_globalDirty)
			{
				RebuildSharedBuffers();
				_globalDirty = false;
			}
		}

		private void EnsureCorrectionBuffer(GAT gat)
		{
			if (_correctionBuffer == null || gat.instanceCount != _lastInstanceCount)
			{
				_correctionBuffer?.Release();
				_lastInstanceCount = gat.instanceCount;
				int num = gat.instanceCount * 4;
				_correctionBuffer = new ComputeBuffer(num, 4);
				_correctionBuffer.SetData(new uint[num]);
			}
		}

		private void OnPostSampleFlowFields(GAT gat)
		{
			if (gat == null || gat != World.gat || !base.isActiveAndEnabled || bunchComputeShader == null)
			{
				return;
			}
			EnsureKernels();
			RefreshSharedBuffers();
			if (_constraintBuffer == null || _totalConstraints == 0 || _orderedBunchCount == 0)
			{
				return;
			}
			EnsureCorrectionBuffer(gat);
			if (!(World.navManager == null))
			{
				ComputeBuffer flowBucketCountsBuffer = World.navManager.GetFlowBucketCountsBuffer();
				ComputeBuffer flowKeysBuffer = World.navManager.GetFlowKeysBuffer();
				ComputeBuffer flowValuesBuffer = World.navManager.GetFlowValuesBuffer();
				if (flowBucketCountsBuffer != null && flowKeysBuffer != null && flowValuesBuffer != null)
				{
					bunchComputeShader.SetBuffer(_collectKernel, Constants.gatInstanceMatricesID, gat.GetInstanceMatricesBuffer());
					bunchComputeShader.SetBuffer(_collectKernel, Constants.gatInstanceInfoID, gat.GetInstanceInfoBuffer());
					bunchComputeShader.SetBuffer(_collectKernel, Constants.flowBucketCountsID, flowBucketCountsBuffer);
					bunchComputeShader.SetBuffer(_collectKernel, Constants.flowKeysID, flowKeysBuffer);
					bunchComputeShader.SetBuffer(_collectKernel, Constants.flowValuesID, flowValuesBuffer);
					bunchComputeShader.SetBuffer(_collectKernel, Constants.bunchMembersID, _bunchMembersBuffer);
					bunchComputeShader.SetBuffer(_collectKernel, Constants.bunchMetadataID, _bunchMetadataBuffer);
					bunchComputeShader.SetBuffer(_collectKernel, Constants.correctionBufferID, _correctionBuffer);
					bunchComputeShader.SetInt(Constants.flowFieldCapacityID, World.navManager.GetFlowFieldCapacity());
					bunchComputeShader.Dispatch(_collectKernel, _orderedBunchCount, 1, 1);
				}
			}
		}

		public GATBunch CreateBunch(int pairsToUseForAvgRadianOffset = -1, float interruptionStartupWindowSeconds = 0f)
		{
			GATBunch gATBunch = new GATBunch(interruptionStartupWindowSeconds);
			gATBunch.pairsToUseForAvgRadianOffset = pairsToUseForAvgRadianOffset;
			gATBunch.OnDisposed += OnBunchDisposed;
			_activeBunches.Add(gATBunch);
			_globalDirty = true;
			return gATBunch;
		}

		public GATBunch BuildBunch(Handle[] agents, GATPickupBehavior.CommandShape shape, float interruptionStartupWindowSeconds = 0f)
		{
			GATBunch gATBunch = CreateBunch(shape switch
			{
				GATPickupBehavior.CommandShape.THREE => 2, 
				GATPickupBehavior.CommandShape.TWO_BY_TWO => 2, 
				GATPickupBehavior.CommandShape.TWO_BY_THREE => 3, 
				_ => -1, 
			}, interruptionStartupWindowSeconds);
			switch (shape)
			{
			case GATPickupBehavior.CommandShape.SINGLE:
				gATBunch.AddPair(agents[0], agents[0], 0f);
				break;
			case GATPickupBehavior.CommandShape.TWO:
				gATBunch.AddPair(agents[0], agents[1], 0.45f);
				break;
			case GATPickupBehavior.CommandShape.THREE:
				gATBunch.AddPair(agents[0], agents[1], 0.45f);
				gATBunch.AddPair(agents[1], agents[2], 0.45f);
				break;
			case GATPickupBehavior.CommandShape.TWO_BY_TWO:
				gATBunch.AddPair(agents[0], agents[1], 0.45f);
				gATBunch.AddPair(agents[2], agents[3], 0.45f);
				gATBunch.AddPair(agents[0], agents[2], 0.45f);
				gATBunch.AddPair(agents[1], agents[3], 0.45f);
				gATBunch.AddPair(agents[0], agents[3], 0.64f);
				gATBunch.AddPair(agents[1], agents[2], 0.64f);
				break;
			case GATPickupBehavior.CommandShape.TWO_BY_THREE:
				gATBunch.AddPair(agents[0], agents[1], 0.5f);
				gATBunch.AddPair(agents[2], agents[3], 0.5f);
				gATBunch.AddPair(agents[4], agents[5], 0.5f);
				gATBunch.AddPair(agents[0], agents[2], 0.5f);
				gATBunch.AddPair(agents[1], agents[3], 0.5f);
				gATBunch.AddPair(agents[2], agents[4], 0.5f);
				gATBunch.AddPair(agents[3], agents[5], 0.5f);
				break;
			}
			if (agents != null && agents.Length != 0 && shape != GATPickupBehavior.CommandShape.NONE)
			{
				int columnCount = ((shape != GATPickupBehavior.CommandShape.TWO_BY_TWO && shape != GATPickupBehavior.CommandShape.TWO_BY_THREE) ? 1 : 2);
				gATBunch.SetOrderedMembers(agents, columnCount);
			}
			return gATBunch;
		}

		private void OnBunchDisposed(GATBunch bunch)
		{
			_activeBunches.Remove(bunch);
			_globalDirty = true;
		}

		public void ApplyConstraints()
		{
			if (World.gat == null || World.gat.instanceCount == 0 || bunchComputeShader == null || !base.isActiveAndEnabled)
			{
				return;
			}
			EnsureKernels();
			RefreshSharedBuffers();
			if (_constraintBuffer == null || _totalConstraints == 0)
			{
				return;
			}
			EnsureCorrectionBuffer(World.gat);
			bunchComputeShader.SetBuffer(_applyKernel, Constants.gatInstanceMatricesID, World.gat.GetInstanceMatricesBuffer());
			bunchComputeShader.SetBuffer(_applyKernel, Constants.constraintsID, _constraintBuffer);
			bunchComputeShader.SetBuffer(_applyKernel, Constants.constraintOutputID, _outputBuffer);
			bunchComputeShader.SetBuffer(_applyKernel, Constants.correctionBufferID, _correctionBuffer);
			bunchComputeShader.SetInt(Constants.constraintCountID, _totalConstraints);
			bunchComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
			bunchComputeShader.SetFloat(Constants.bunchStiffnessID, ToolUtil.GetFrameLerp(stiffness));
			bunchComputeShader.SetFloat(Constants.breakDistanceID, breakDistance);
			int threadGroupsX = (_totalConstraints + 63) / 64;
			bunchComputeShader.Dispatch(_applyKernel, threadGroupsX, 1, 1);
			bunchComputeShader.SetBuffer(_applyCorrectionsKernel, Constants.gatInstanceMatricesID, World.gat.GetInstanceMatricesBuffer());
			bunchComputeShader.SetBuffer(_applyCorrectionsKernel, Constants.gatInstanceVelocitiesID, World.gat.GetInstanceVelocityBuffer());
			bunchComputeShader.SetBuffer(_applyCorrectionsKernel, Constants.correctionBufferID, _correctionBuffer);
			bunchComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
			int threadGroupsX2 = (World.gat.instanceCount + 63) / 64;
			bunchComputeShader.Dispatch(_applyCorrectionsKernel, threadGroupsX2, 1, 1);
			(GATBunch bunch, int count, int chainLength)[] snapshot = _bunchesSnapshot;
			AsyncGPUReadback.Request(_outputBuffer, (AsyncGPUReadbackRequest request) =>
			{
				if (!request.hasError && !World.isShuttingDown && snapshot != null)
				{
					NativeArray<Vector4> data = request.GetData<Vector4>();
					int num = 0;
					for (int i = 0; i < snapshot.Length; i++)
					{
						int item = snapshot[i].count;
						int num2 = ((snapshot[i].chainLength > 0) ? Mathf.Min(snapshot[i].chainLength, item) : item);
						bool flag = false;
						for (int j = 0; j < item; j++)
						{
							if (new FloatUintUnion
							{
								f = data[num + j].w
							}.u == uint.MaxValue)
							{
								flag = true;
								break;
							}
						}
						Vector3 zero = Vector3.zero;
						for (int k = 0; k < item; k++)
						{
							Vector4 vector = data[num + k];
							zero += new Vector3(vector.x, vector.y, vector.z);
						}
						Vector3 averageDirection = Vector3.zero;
						if (num2 >= 2)
						{
							Vector3 vector2 = data[num];
							averageDirection = ((Vector3)data[num + num2 - 1] - vector2) / (num2 - 1);
						}
						else if (num2 == 1 && item > 0)
						{
							FloatUintUnion floatUintUnion = new FloatUintUnion
							{
								f = data[num].w
							};
							if ((floatUintUnion.u & 0x80000000u) != 0)
							{
								uint num3 = floatUintUnion.u & 0x7FFF;
								uint num4 = (floatUintUnion.u >> 15) & 0x7FFF;
								float f = (float)num3 / 32767f * (MathF.PI * 2f) - MathF.PI;
								float f2 = (float)num4 / 32767f * MathF.PI - MathF.PI / 2f;
								float num5 = Mathf.Cos(f2);
								averageDirection = new Vector3(num5 * Mathf.Cos(f), Mathf.Sin(f2), num5 * Mathf.Sin(f));
							}
						}
						if (item > 0)
						{
							snapshot[i].bunch.FireAverages(zero / item, averageDirection);
						}
						if (flag)
						{
							snapshot[i].bunch.FireOnBreak();
						}
						num += item;
					}
				}
			});
		}

		private void RebuildSharedBuffers()
		{
			_constraintBuffer?.Release();
			_outputBuffer?.Release();
			_bunchMembersBuffer?.Release();
			_bunchMetadataBuffer?.Release();
			if (_correctionBuffer != null && _lastInstanceCount > 0)
			{
				_correctionBuffer.SetData(new uint[_lastInstanceCount * 4]);
			}
			_constraintBuffer = null;
			_outputBuffer = null;
			_bunchMembersBuffer = null;
			_bunchMetadataBuffer = null;
			_orderedBunchCount = 0;
			int count = _activeBunches.Count;
			if (count == 0)
			{
				_totalConstraints = 0;
				_bunchesSnapshot = null;
				return;
			}
			List<GATBunch.ConstraintData> list = new List<GATBunch.ConstraintData>();
			List<uint> list2 = new List<uint>();
			List<BunchMetadata> list3 = new List<BunchMetadata>();
			_bunchesSnapshot = new (GATBunch, int, int)[count];
			for (int i = 0; i < count; i++)
			{
				GATBunch gATBunch = _activeBunches[i];
				gATBunch.Dirty = false;
				int num = 0;
				for (int j = 0; j < gATBunch.Pairs.Count; j++)
				{
					GATBunch.ConstraintPair constraintPair = gATBunch.Pairs[j];
					ushort num2 = World.gat.ResolveHandle(constraintPair.handleA);
					ushort num3 = World.gat.ResolveHandle(constraintPair.handleB);
					if (num2 != ushort.MaxValue && num3 != ushort.MaxValue)
					{
						list.Add(new GATBunch.ConstraintData
						{
							indexA = num2,
							indexB = num3,
							radius = constraintPair.radius * constraintRadiusScale
						});
						num++;
					}
				}
				if (gATBunch.OrderedMembers != null && gATBunch.OrderedMembers.Length != 0 && gATBunch.OrderedMembers.Length <= 8)
				{
					uint[] array = new uint[gATBunch.OrderedMembers.Length];
					bool flag = true;
					for (int k = 0; k < gATBunch.OrderedMembers.Length; k++)
					{
						ushort num4 = World.gat.ResolveHandle(gATBunch.OrderedMembers[k]);
						if (num4 == ushort.MaxValue)
						{
							flag = false;
							break;
						}
						array[k] = num4;
					}
					if (flag)
					{
						int count2 = list2.Count;
						list2.AddRange(array);
						list3.Add(new BunchMetadata
						{
							memberStartIndex = count2,
							memberCount = array.Length,
							columnCount = gATBunch.ColumnCount
						});
					}
				}
				_bunchesSnapshot[i] = (bunch: gATBunch, count: num, chainLength: gATBunch.pairsToUseForAvgRadianOffset);
			}
			_totalConstraints = list.Count;
			_orderedBunchCount = list3.Count;
			if (_totalConstraints > 0)
			{
				_constraintBuffer = new ComputeBuffer(_totalConstraints, Marshal.SizeOf<GATBunch.ConstraintData>());
				_constraintBuffer.SetData(list);
				_outputBuffer = new ComputeBuffer(_totalConstraints, 16);
			}
			if (list2.Count > 0)
			{
				_bunchMembersBuffer = new ComputeBuffer(list2.Count, 4);
				_bunchMembersBuffer.SetData(list2);
				_bunchMetadataBuffer = new ComputeBuffer(list3.Count, Marshal.SizeOf<BunchMetadata>());
				_bunchMetadataBuffer.SetData(list3);
			}
		}

		private void OnDestroy()
		{
			_constraintBuffer?.Release();
			_outputBuffer?.Release();
			_correctionBuffer?.Release();
			_bunchMembersBuffer?.Release();
			_bunchMetadataBuffer?.Release();
			_activeBunches.Clear();
		}
	}
}
