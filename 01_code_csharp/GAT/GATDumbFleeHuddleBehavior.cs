using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATDumbFleeHuddleBehavior : MonoBehaviour
	{
		private struct ExpirationEntry
		{
			public Handle handle;

			public float time;

			public uint generation;
		}

		[SerializeField]
		private ComputeShader setGroupIndicesComputeShader;

		[SerializeField]
		private float smallHuddleDistance = 2f;

		[SerializeField]
		private float largeHuddleDistance = 2f;

		private readonly HashSet<Handle> _fleeHandles = new HashSet<Handle>();

		private readonly HashSet<Handle> _huddleHandles = new HashSet<Handle>();

		private readonly List<Handle> _fleeList = new List<Handle>();

		private readonly List<Handle> _huddleList = new List<Handle>();

		private readonly List<ExpirationEntry> _expirations = new List<ExpirationEntry>();

		private readonly Dictionary<Handle, uint> _timerGenerations = new Dictionary<Handle, uint>();

		private readonly HashSet<Handle> _pendingSlowEnable = new HashSet<Handle>();

		private readonly HashSet<Handle> _pendingSlowDisable = new HashSet<Handle>();

		private uint[] _fleePhysicalScratch = Array.Empty<uint>();

		private uint[] _huddlePhysicalScratch = Array.Empty<uint>();

		private ComputeBuffer _fleePhysicalsBuffer;

		private ComputeBuffer _huddlePhysicalsBuffer;

		private int _fleeValidCount;

		private int _huddleValidCount;

		private bool _membershipDirty = true;

		private bool _physicalsDirty = true;

		private int _kernel = -1;

		private void Awake()
		{
			if (setGroupIndicesComputeShader != null)
			{
				_kernel = setGroupIndicesComputeShader.FindKernel("SetInstancesFleeHuddle");
			}
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged += OnInstanceLayoutChanged;
			}
		}

		private void OnDisable()
		{
			if (_huddleHandles.Count > 0)
			{
				World.gatUtilities?.SetInstancesSlow(ToArray(_huddleHandles), enabled: false);
			}
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged -= OnInstanceLayoutChanged;
			}
			_fleeHandles.Clear();
			_huddleHandles.Clear();
			_fleeList.Clear();
			_huddleList.Clear();
			_expirations.Clear();
			_timerGenerations.Clear();
			_pendingSlowEnable.Clear();
			_pendingSlowDisable.Clear();
			_fleeValidCount = 0;
			_huddleValidCount = 0;
			_membershipDirty = true;
			_physicalsDirty = true;
		}

		private void OnDestroy()
		{
			_fleePhysicalsBuffer?.Release();
			_huddlePhysicalsBuffer?.Release();
			_fleePhysicalsBuffer = null;
			_huddlePhysicalsBuffer = null;
		}

		private void LateUpdate()
		{
			if (!(World.gat == null))
			{
				ProcessExpired();
				if (_membershipDirty)
				{
					RebuildLists();
				}
				if (_physicalsDirty)
				{
					UploadPhysicals();
				}
				FlushSlowChanges();
				DispatchReaction(_fleePhysicalsBuffer, _fleeValidCount, 1f);
				DispatchReaction(_huddlePhysicalsBuffer, _huddleValidCount, -1f);
			}
		}

		public void Add(Handle handle, bool flee, float duration)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return;
			}
			if (flee)
			{
				if (_huddleHandles.Remove(handle))
				{
					_membershipDirty = true;
					QueueSlowDisable(handle);
				}
				if (_fleeHandles.Add(handle))
				{
					_membershipDirty = true;
				}
			}
			else
			{
				if (_fleeHandles.Remove(handle))
				{
					_membershipDirty = true;
				}
				if (_huddleHandles.Add(handle))
				{
					_membershipDirty = true;
					QueueSlowEnable(handle);
				}
			}
			uint generation = NextTimerGeneration(handle);
			InsertExpiration(new ExpirationEntry
			{
				handle = handle,
				time = Time.time + Mathf.Max(0f, duration),
				generation = generation
			});
		}

		public void Remove(Handle handle)
		{
			bool flag = _fleeHandles.Remove(handle);
			if (_huddleHandles.Remove(handle))
			{
				flag = true;
				QueueSlowDisable(handle);
			}
			if (flag)
			{
				_membershipDirty = true;
			}
			InvalidateTimer(handle);
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			Remove(handle);
		}

		private void OnInstanceLayoutChanged()
		{
			_physicalsDirty = true;
		}

		private uint NextTimerGeneration(Handle handle)
		{
			_timerGenerations.TryGetValue(handle, out var value);
			value++;
			if (value == 0)
			{
				value = 1u;
			}
			_timerGenerations[handle] = value;
			return value;
		}

		private void InvalidateTimer(Handle handle)
		{
			NextTimerGeneration(handle);
		}

		private void InsertExpiration(ExpirationEntry entry)
		{
			int num = 0;
			int num2 = _expirations.Count;
			while (num < num2)
			{
				int num3 = num + (num2 - num >> 1);
				if (_expirations[num3].time <= entry.time)
				{
					num = num3 + 1;
				}
				else
				{
					num2 = num3;
				}
			}
			_expirations.Insert(num, entry);
		}

		private void ProcessExpired()
		{
			int num = 0;
			while (num < _expirations.Count && _expirations[num].time <= Time.time)
			{
				ExpirationEntry expirationEntry = _expirations[num++];
				if (_timerGenerations.TryGetValue(expirationEntry.handle, out var value) && value == expirationEntry.generation)
				{
					if (_fleeHandles.Remove(expirationEntry.handle))
					{
						_membershipDirty = true;
					}
					if (_huddleHandles.Remove(expirationEntry.handle))
					{
						_membershipDirty = true;
						QueueSlowDisable(expirationEntry.handle);
					}
				}
			}
			if (num > 0)
			{
				_expirations.RemoveRange(0, num);
			}
		}

		private void RebuildLists()
		{
			_membershipDirty = false;
			_fleeList.Clear();
			_huddleList.Clear();
			_fleeList.AddRange(_fleeHandles);
			_huddleList.AddRange(_huddleHandles);
			_physicalsDirty = true;
		}

		private void UploadPhysicals()
		{
			_physicalsDirty = false;
			_fleeValidCount = UploadPhysicals(_fleeList, ref _fleePhysicalScratch, ref _fleePhysicalsBuffer);
			_huddleValidCount = UploadPhysicals(_huddleList, ref _huddlePhysicalScratch, ref _huddlePhysicalsBuffer);
		}

		private int UploadPhysicals(List<Handle> handles, ref uint[] scratch, ref ComputeBuffer buffer)
		{
			if (handles.Count == 0)
			{
				return 0;
			}
			if (scratch.Length < handles.Count)
			{
				scratch = new uint[handles.Count];
			}
			int num = 0;
			for (int i = 0; i < handles.Count; i++)
			{
				ushort num2 = World.gat.ResolveHandle(handles[i]);
				if (num2 != ushort.MaxValue)
				{
					scratch[num++] = num2;
				}
			}
			if (num == 0)
			{
				return 0;
			}
			int count = Mathf.NextPowerOfTwo(Mathf.Max(1, num));
			if (buffer == null || buffer.count < num)
			{
				buffer?.Release();
				buffer = new ComputeBuffer(count, 4);
			}
			buffer.SetData(scratch, 0, 0, num);
			return num;
		}

		private void FlushSlowChanges()
		{
			if (!(World.gatUtilities == null))
			{
				if (_pendingSlowDisable.Count > 0)
				{
					World.gatUtilities.SetInstancesSlow(ToArray(_pendingSlowDisable), enabled: false);
					_pendingSlowDisable.Clear();
				}
				if (_pendingSlowEnable.Count > 0)
				{
					World.gatUtilities.SetInstancesSlow(ToArray(_pendingSlowEnable), enabled: true);
					_pendingSlowEnable.Clear();
				}
			}
		}

		private void QueueSlowEnable(Handle handle)
		{
			_pendingSlowEnable.Add(handle);
			_pendingSlowDisable.Remove(handle);
		}

		private void QueueSlowDisable(Handle handle)
		{
			_pendingSlowDisable.Add(handle);
			_pendingSlowEnable.Remove(handle);
		}

		private void DispatchReaction(ComputeBuffer physicals, int validCount, float direction)
		{
			if (validCount != 0 && !(setGroupIndicesComputeShader == null) && _kernel >= 0)
			{
				ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
				ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
				ComputeBuffer computeBuffer = World.gatAnimationManager?.GetSubAnimationInfosBuffer();
				if (instanceInfoBuffer != null && instanceMatricesBuffer != null && computeBuffer != null && physicals != null)
				{
					setGroupIndicesComputeShader.SetBuffer(_kernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
					setGroupIndicesComputeShader.SetBuffer(_kernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					setGroupIndicesComputeShader.SetBuffer(_kernel, Constants.gatSubAnimationInfosID, computeBuffer);
					setGroupIndicesComputeShader.SetBuffer(_kernel, Constants.ratIndicesID, physicals);
					setGroupIndicesComputeShader.SetInt(Constants.setCountID, validCount);
					setGroupIndicesComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
					setGroupIndicesComputeShader.SetInt(Constants.largeObjectPhysIndexID, World.gat.largeObjectPhysIndex);
					setGroupIndicesComputeShader.SetFloat(Constants.fleeHuddleDirectionID, direction);
					setGroupIndicesComputeShader.SetFloat(Constants.smallHuddleDistanceID, smallHuddleDistance * smallHuddleDistance);
					setGroupIndicesComputeShader.SetFloat(Constants.largeHuddleDistanceID, largeHuddleDistance * largeHuddleDistance);
					setGroupIndicesComputeShader.Dispatch(_kernel, (validCount + 63) / 64, 1, 1);
				}
			}
		}

		private static Handle[] ToArray(HashSet<Handle> handles)
		{
			Handle[] array = new Handle[handles.Count];
			handles.CopyTo(array);
			return array;
		}
	}
}
