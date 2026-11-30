using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATRunRandomlyBehavior : MonoBehaviour
	{
		private struct TimeoutEntry
		{
			public Handle handle;

			public float time;
		}

		[SerializeField]
		private ComputeShader runRandomlyShader;

		[SerializeField]
		private float randomWaveSpeed = 0.1f;

		[SerializeField]
		private float timeout = 6f;

		private readonly HashSet<Handle> _assignedHandles = new HashSet<Handle>();

		private readonly List<Handle> _assignedList = new List<Handle>();

		private readonly List<TimeoutEntry> _timeouts = new List<TimeoutEntry>();

		private uint[] _physicalsScratch = Array.Empty<uint>();

		private ComputeBuffer _assignedPhysicalsBuffer;

		private readonly List<Handle> _expiredHandles = new List<Handle>();

		private bool _dirty;

		private bool _physicalsDirty;

		private int _validCount;

		private int _kernel = -1;

		private void Awake()
		{
			if (runRandomlyShader != null)
			{
				_kernel = runRandomlyShader.FindKernel("RunRandomly");
			}
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged += OnInstanceHandlesChanged;
			}
		}

		private void OnDisable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged -= OnInstanceHandlesChanged;
			}
		}

		private void OnDestroy()
		{
			_assignedPhysicalsBuffer?.Release();
		}

		private void Update()
		{
			ProcessExpiredTimeouts();
			if (_dirty)
			{
				RebuildAssignedList();
			}
			if (_physicalsDirty)
			{
				UploadPhysicals();
			}
			if (_assignedHandles.Count != 0 && !(runRandomlyShader == null) && _kernel >= 0 && _validCount != 0)
			{
				DispatchRunRandomly();
			}
		}

		public void Add(Handle[] handles)
		{
			Add(handles, timeout);
		}

		public void Add(Handle[] handles, float duration)
		{
			if (World.gat == null || handles == null)
			{
				return;
			}
			float num = Mathf.Max(0f, duration);
			foreach (Handle handle in handles)
			{
				if (World.gat.IsHandleValid(handle))
				{
					if (_assignedHandles.Add(handle))
					{
						_dirty = true;
					}
					RemoveTimeout(handle);
					InsertTimeout(handle, Time.time + num);
				}
			}
			World.gatUtilities?.SetInstancesFlowFieldIndex(handles, byte.MaxValue, null);
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (_assignedHandles.Remove(handle))
			{
				_dirty = true;
			}
			RemoveTimeout(handle);
		}

		private void OnInstanceHandlesChanged()
		{
			_physicalsDirty = true;
		}

		private void InsertTimeout(Handle handle, float expirationTime)
		{
			int num = 0;
			int num2 = _timeouts.Count;
			while (num < num2)
			{
				int num3 = num + (num2 - num >> 1);
				if (_timeouts[num3].time <= expirationTime)
				{
					num = num3 + 1;
				}
				else
				{
					num2 = num3;
				}
			}
			_timeouts.Insert(num, new TimeoutEntry
			{
				handle = handle,
				time = expirationTime
			});
		}

		private void RemoveTimeout(Handle handle)
		{
			for (int i = 0; i < _timeouts.Count; i++)
			{
				if (!(_timeouts[i].handle != handle))
				{
					_timeouts.RemoveAt(i);
					break;
				}
			}
		}

		private void ProcessExpiredTimeouts()
		{
			if (_timeouts.Count == 0 || _timeouts[0].time > Time.time)
			{
				return;
			}
			_expiredHandles.Clear();
			int i;
			for (i = 0; i < _timeouts.Count && _timeouts[i].time <= Time.time; i++)
			{
				Handle handle = _timeouts[i].handle;
				if (_assignedHandles.Remove(handle))
				{
					_expiredHandles.Add(handle);
					_dirty = true;
				}
			}
			_timeouts.RemoveRange(0, i);
			if (_expiredHandles.Count > 0)
			{
				World.gatUtilities?.SetInstancesFlowFieldIndexIfMatches(_expiredHandles.ToArray(), byte.MaxValue, byte.MaxValue, null);
			}
		}

		private void RebuildAssignedList()
		{
			_dirty = false;
			_assignedList.Clear();
			foreach (Handle assignedHandle in _assignedHandles)
			{
				_assignedList.Add(assignedHandle);
			}
			_physicalsDirty = true;
		}

		private void UploadPhysicals()
		{
			_physicalsDirty = false;
			int count = _assignedList.Count;
			if (count == 0)
			{
				_validCount = 0;
				return;
			}
			if (_physicalsScratch.Length < count)
			{
				_physicalsScratch = new uint[count];
			}
			int num = 0;
			for (int i = 0; i < count; i++)
			{
				ushort num2 = World.gat.ResolveHandle(_assignedList[i]);
				if (num2 != ushort.MaxValue)
				{
					_physicalsScratch[num++] = num2;
				}
			}
			_validCount = num;
			if (num != 0)
			{
				int count2 = Mathf.NextPowerOfTwo(Mathf.Max(1, num));
				if (_assignedPhysicalsBuffer == null || _assignedPhysicalsBuffer.count < num)
				{
					_assignedPhysicalsBuffer?.Release();
					_assignedPhysicalsBuffer = new ComputeBuffer(count2, 4);
				}
				_assignedPhysicalsBuffer.SetData(_physicalsScratch, 0, 0, num);
			}
		}

		private void DispatchRunRandomly()
		{
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			if (instanceInfoBuffer != null && _assignedPhysicalsBuffer != null)
			{
				runRandomlyShader.SetBuffer(_kernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
				runRandomlyShader.SetBuffer(_kernel, Constants.assignedPhysicalsID, _assignedPhysicalsBuffer);
				runRandomlyShader.SetInt(Constants.assignedCountID, _validCount);
				runRandomlyShader.SetFloat(Constants.currentTimeID, Time.time);
				runRandomlyShader.SetFloat(Constants.randomWaveSpeedID, randomWaveSpeed);
				runRandomlyShader.Dispatch(_kernel, (_validCount + 63) / 64, 1, 1);
			}
		}
	}
}
