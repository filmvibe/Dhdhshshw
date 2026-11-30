using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	[DefaultExecutionOrder(-9999)]
	[DisallowMultipleComponent]
	public sealed class FakeGATManager : MonoBehaviour
	{
		private struct PositionQueryResult
		{
			public Vector3 position;

			public Vector3 forward;
		}

		private sealed class TrackedFakeGAT
		{
			public Handle handle;

			public Vector3 targetPosition;

			public Vector3 targetForward = Vector3.forward;

			public Vector3 targetUp = Vector3.up;

			public Vector3 smoothedPosition;

			public Vector3 smoothedForward = Vector3.forward;

			public Vector3 smoothedUp = Vector3.up;

			public Vector3 rawVelocity;

			public Vector3 smoothVelocity;

			public Vector3 lastRawPosition;

			public bool hasSample;

			public bool hasSmoothedPosition;

			public int registrationCount;
		}

		private const int PositionResultStrideBytes = 24;

		[Header("Fake GAT")]
		[SerializeField]
		private Template defaultTemplate;

		[SerializeField]
		private ComputeShader positionQueryShader;

		[SerializeField]
		private float positionSmoothTime = 0.04f;

		[SerializeField]
		private float predictionFrames = 2f;

		private readonly Dictionary<ushort, TrackedFakeGAT> _trackedByStableIndex = new Dictionary<ushort, TrackedFakeGAT>();

		private ComputeBuffer _physicalIndicesBuffer;

		private ComputeBuffer _positionResultsBuffer;

		private int _positionQueryKernel = -1;

		private int _queryBufferCapacity;

		private int _queryVersion;

		private bool _readbackPending;

		private bool _destroying;

		private bool _releaseBuffersWhenSafe;

		private GAT _subscribedGAT;

		public static FakeGATManager ActiveInstance { get; private set; }

		public event Action onPositionsUpdated;

		private void Awake()
		{
			if (ActiveInstance != null && ActiveInstance != this)
			{
				Debug.LogError("[FakeGATManager] Only one active manager is supported.", this);
				base.enabled = false;
				return;
			}
			ActiveInstance = this;
			if (positionQueryShader != null)
			{
				_positionQueryKernel = positionQueryShader.FindKernel("ExtractFakePositions");
			}
		}

		private void OnEnable()
		{
			_destroying = false;
			_releaseBuffersWhenSafe = false;
			TrySubscribeToGAT();
		}

		private void OnDisable()
		{
			UnsubscribeFromGAT();
			_queryVersion++;
			_releaseBuffersWhenSafe = true;
			if (!_readbackPending)
			{
				ReleaseQueryBuffers();
			}
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
		}

		private void OnDestroy()
		{
			_destroying = true;
			UnsubscribeFromGAT();
			_queryVersion++;
			_releaseBuffersWhenSafe = true;
			if (!_readbackPending)
			{
				ReleaseQueryBuffers();
			}
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
		}

		private void Update()
		{
			TrySubscribeToGAT();
			if (World.isShuttingDown)
			{
				return;
			}
			float num = Mathf.Max(Time.deltaTime, 0.0001f);
			float num2 = Mathf.Max(0.001f, positionSmoothTime);
			float t = 1f - Mathf.Exp((0f - num) / num2);
			bool flag = false;
			foreach (TrackedFakeGAT value in _trackedByStableIndex.Values)
			{
				if (value.hasSmoothedPosition)
				{
					Vector3 target = value.targetPosition + value.rawVelocity * (Mathf.Max(0f, predictionFrames) * num);
					value.smoothedPosition = Vector3.SmoothDamp(value.smoothedPosition, target, ref value.smoothVelocity, num2, float.PositiveInfinity, num);
					value.smoothedForward = Vector3.Slerp(value.smoothedForward, value.targetForward, t);
					value.smoothedForward = GetSafeForward(value.smoothedForward);
					value.smoothedUp = Vector3.Slerp(value.smoothedUp, value.targetUp, t);
					value.smoothedUp = GetSafeUp(value.smoothedUp);
					flag = true;
				}
			}
			if (flag)
			{
				onPositionsUpdated?.Invoke();
			}
		}

		private void LateUpdate()
		{
			TrySubscribeToGAT();
			if (!World.isShuttingDown && !_readbackPending && _trackedByStableIndex.Count != 0 && !(positionQueryShader == null) && _positionQueryKernel >= 0 && !(World.gat == null))
			{
				DispatchPositionQuery();
			}
		}

		public Handle CreateFakeGAT(Vector3 position)
		{
			return CreateFakeGAT(Matrix4x4.TRS(position, Quaternion.identity, Vector3.one));
		}

		public Handle CreateFakeGAT(Vector3 position, Quaternion rotation)
		{
			return CreateFakeGAT(Matrix4x4.TRS(position, rotation, Vector3.one));
		}

		public Handle CreateFakeGAT(Matrix4x4 localToWorldMatrix, Action<Handle> onCreated = null)
		{
			if (!TryGetDefaultTemplateIndex(out var templateIndex))
			{
				return Handle.Null;
			}
			Handle handle = World.gat.CreateInstance(localToWorldMatrix, templateIndex, onCreated);
			AddTrackedHandle(handle, localToWorldMatrix.GetColumn(3), localToWorldMatrix.GetColumn(2), hasInitialSample: true);
			return handle;
		}

		public bool RegisterHandle(Handle handle)
		{
			if (handle.isNull || World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			if (_trackedByStableIndex.TryGetValue(handle.stableIndex, out var value))
			{
				value.registrationCount++;
				return true;
			}
			AddTrackedHandle(handle, Vector3.zero, Vector3.forward, hasInitialSample: false);
			_trackedByStableIndex[handle.stableIndex].registrationCount = 1;
			return true;
		}

		public void UnregisterHandle(Handle handle)
		{
			if (!handle.isNull && _trackedByStableIndex.TryGetValue(handle.stableIndex, out var value) && value.registrationCount > 0)
			{
				value.registrationCount--;
				if (value.registrationCount == 0 && _trackedByStableIndex.Remove(handle.stableIndex))
				{
					_queryVersion++;
				}
			}
		}

		public void DeleteFakeGAT(Handle handle)
		{
			if (!handle.isNull)
			{
				if (_trackedByStableIndex.Remove(handle.stableIndex))
				{
					_queryVersion++;
				}
				World.gat?.DeleteInstance(handle);
			}
		}

		public Vector3 GetPosition(ushort stableIndex)
		{
			if (!_trackedByStableIndex.TryGetValue(stableIndex, out var value) || !value.hasSmoothedPosition)
			{
				return Vector3.zero;
			}
			return value.smoothedPosition;
		}

		public Vector3 GetPosition(Handle handle)
		{
			if (!handle.isNull)
			{
				return GetPosition(handle.stableIndex);
			}
			return Vector3.zero;
		}

		public bool TryGetPosition(ushort stableIndex, out Vector3 position)
		{
			if (_trackedByStableIndex.TryGetValue(stableIndex, out var value) && value.hasSmoothedPosition)
			{
				position = value.smoothedPosition;
				return true;
			}
			position = Vector3.zero;
			return false;
		}

		public bool TryGetPosition(Handle handle, out Vector3 position)
		{
			position = Vector3.zero;
			if (!handle.isNull)
			{
				return TryGetPosition(handle.stableIndex, out position);
			}
			return false;
		}

		public bool TryGetVelocity(ushort stableIndex, out Vector3 velocity)
		{
			if (_trackedByStableIndex.TryGetValue(stableIndex, out var value) && value.hasSmoothedPosition)
			{
				velocity = value.smoothVelocity;
				return true;
			}
			velocity = Vector3.zero;
			return false;
		}

		public Vector3 GetForward(ushort stableIndex)
		{
			if (!_trackedByStableIndex.TryGetValue(stableIndex, out var value) || !value.hasSmoothedPosition)
			{
				return Vector3.forward;
			}
			return value.smoothedForward;
		}

		public Vector3 GetForward(Handle handle)
		{
			if (!handle.isNull)
			{
				return GetForward(handle.stableIndex);
			}
			return Vector3.forward;
		}

		public bool TryGetForward(ushort stableIndex, out Vector3 forward)
		{
			if (_trackedByStableIndex.TryGetValue(stableIndex, out var value) && value.hasSmoothedPosition)
			{
				forward = value.smoothedForward;
				return true;
			}
			forward = Vector3.forward;
			return false;
		}

		public bool TryGetUp(ushort stableIndex, out Vector3 up)
		{
			if (_trackedByStableIndex.TryGetValue(stableIndex, out var value) && value.hasSmoothedPosition)
			{
				up = value.smoothedUp;
				return true;
			}
			up = Vector3.up;
			return false;
		}

		public bool SetImmediatePose(Handle handle, Vector3 position, Vector3 forward, Vector3 up)
		{
			if (handle.isNull || !_trackedByStableIndex.TryGetValue(handle.stableIndex, out var value) || value.handle != handle)
			{
				return false;
			}
			Vector3 safeForward = GetSafeForward(forward);
			Vector3 safeUp = GetSafeUp(up);
			value.targetPosition = position;
			value.targetForward = safeForward;
			value.targetUp = safeUp;
			value.smoothedPosition = position;
			value.smoothedForward = safeForward;
			value.smoothedUp = safeUp;
			value.rawVelocity = Vector3.zero;
			value.smoothVelocity = Vector3.zero;
			value.lastRawPosition = position;
			value.hasSample = true;
			value.hasSmoothedPosition = true;
			onPositionsUpdated?.Invoke();
			return true;
		}

		public bool ClearImmediatePose(Handle handle)
		{
			if (handle.isNull || !_trackedByStableIndex.TryGetValue(handle.stableIndex, out var value) || value.handle != handle)
			{
				return false;
			}
			value.targetUp = Vector3.up;
			value.smoothedUp = Vector3.up;
			onPositionsUpdated?.Invoke();
			return true;
		}

		private bool TryGetDefaultTemplateIndex(out int templateIndex)
		{
			templateIndex = -1;
			if (defaultTemplate == null)
			{
				Debug.LogError("[FakeGATManager] defaultTemplate is not assigned.", this);
				return false;
			}
			if (World.gat == null)
			{
				Debug.LogError("[FakeGATManager] Cannot create a fake GAT without a GAT manager.", this);
				return false;
			}
			templateIndex = World.gat.GetTemplateIndex(defaultTemplate);
			if (templateIndex < 0)
			{
				Debug.LogError("[FakeGATManager] defaultTemplate is not registered with GAT.", this);
				return false;
			}
			return true;
		}

		private void AddTrackedHandle(Handle handle, Vector3 position, Vector3 forward, bool hasInitialSample)
		{
			if (!handle.isNull)
			{
				Vector3 safeForward = GetSafeForward(forward);
				_trackedByStableIndex[handle.stableIndex] = new TrackedFakeGAT
				{
					handle = handle,
					targetPosition = position,
					targetForward = safeForward,
					targetUp = Vector3.up,
					smoothedPosition = position,
					smoothedForward = safeForward,
					smoothedUp = Vector3.up,
					lastRawPosition = position,
					hasSample = hasInitialSample,
					hasSmoothedPosition = hasInitialSample
				};
			}
		}

		private void TrySubscribeToGAT()
		{
			GAT gat = World.gat;
			if (!(_subscribedGAT == gat))
			{
				UnsubscribeFromGAT();
				if (!(gat == null))
				{
					_subscribedGAT = gat;
					_subscribedGAT.onGATInstanceLayoutChanged += OnGATLayoutChanged;
					_subscribedGAT.onHandleDeleted += OnGATHandleDeleted;
				}
			}
		}

		private void UnsubscribeFromGAT()
		{
			if (!(_subscribedGAT == null))
			{
				_subscribedGAT.onGATInstanceLayoutChanged -= OnGATLayoutChanged;
				_subscribedGAT.onHandleDeleted -= OnGATHandleDeleted;
				_subscribedGAT = null;
			}
		}

		private void OnGATLayoutChanged()
		{
			_queryVersion++;
			foreach (TrackedFakeGAT value in _trackedByStableIndex.Values)
			{
				value.hasSample = false;
			}
		}

		private void OnGATHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (_trackedByStableIndex.Remove(handle.stableIndex))
			{
				_queryVersion++;
			}
		}

		private void DispatchPositionQuery()
		{
			int count = _trackedByStableIndex.Count;
			EnsureQueryBuffers(count);
			uint[] array = new uint[count];
			Handle[] capturedHandles = new Handle[count];
			int queryCount = 0;
			foreach (TrackedFakeGAT value in _trackedByStableIndex.Values)
			{
				ushort num = World.gat.ResolveHandle(value.handle);
				if (num != ushort.MaxValue)
				{
					array[queryCount] = num;
					capturedHandles[queryCount] = value.handle;
					queryCount++;
				}
			}
			if (queryCount != 0)
			{
				_physicalIndicesBuffer.SetData(array, 0, 0, queryCount);
				positionQueryShader.SetBuffer(_positionQueryKernel, Constants.gatInstanceMatricesID, World.gat.GetInstanceMatricesBuffer());
				positionQueryShader.SetBuffer(_positionQueryKernel, Constants.fakeGATPhysicalIndicesID, _physicalIndicesBuffer);
				positionQueryShader.SetBuffer(_positionQueryKernel, Constants.fakeGATPositionResultsID, _positionResultsBuffer);
				positionQueryShader.SetInt(Constants.instanceCountID, queryCount);
				positionQueryShader.Dispatch(_positionQueryKernel, (queryCount + 63) / 64, 1, 1);
				int queryVersion = _queryVersion;
				_readbackPending = true;
				AsyncGPUReadback.Request(_positionResultsBuffer, 24 * queryCount, 0, (AsyncGPUReadbackRequest request) =>
				{
					OnPositionQueryComplete(request, capturedHandles, queryCount, queryVersion);
				});
			}
		}

		private void OnPositionQueryComplete(AsyncGPUReadbackRequest request, Handle[] capturedHandles, int queryCount, int queryVersion)
		{
			try
			{
				if (_destroying || World.isShuttingDown || request.hasError || queryVersion != _queryVersion)
				{
					return;
				}
				NativeArray<PositionQueryResult> data = request.GetData<PositionQueryResult>();
				int num = Mathf.Min(queryCount, data.Length);
				float num2 = Mathf.Max(Time.deltaTime, 0.0001f);
				for (int i = 0; i < num; i++)
				{
					Handle handle = capturedHandles[i];
					if (_trackedByStableIndex.TryGetValue(handle.stableIndex, out var value) && !(value.handle != handle))
					{
						Vector3 position = data[i].position;
						Vector3 safeForward = GetSafeForward(data[i].forward);
						if (value.hasSample)
						{
							Vector3 b = (position - value.lastRawPosition) / num2;
							value.rawVelocity = Vector3.Lerp(value.rawVelocity, b, 0.5f);
						}
						else if (!value.hasSmoothedPosition)
						{
							value.smoothedPosition = position;
							value.smoothVelocity = Vector3.zero;
							value.smoothedForward = safeForward;
							value.hasSmoothedPosition = true;
						}
						value.targetPosition = position;
						value.targetForward = safeForward;
						value.lastRawPosition = position;
						value.hasSample = true;
					}
				}
			}
			finally
			{
				_readbackPending = false;
				if (_releaseBuffersWhenSafe)
				{
					ReleaseQueryBuffers();
				}
			}
		}

		private void EnsureQueryBuffers(int count)
		{
			int num = Mathf.NextPowerOfTwo(Mathf.Max(1, count));
			if (_queryBufferCapacity < num || _physicalIndicesBuffer == null || _positionResultsBuffer == null)
			{
				ReleaseQueryBuffers();
				_physicalIndicesBuffer = new ComputeBuffer(num, 4);
				_positionResultsBuffer = new ComputeBuffer(num, 24);
				_queryBufferCapacity = num;
			}
		}

		private void ReleaseQueryBuffers()
		{
			_physicalIndicesBuffer?.Release();
			_positionResultsBuffer?.Release();
			_physicalIndicesBuffer = null;
			_positionResultsBuffer = null;
			_queryBufferCapacity = 0;
		}

		private static Vector3 GetSafeForward(Vector3 forward)
		{
			if (!(forward.sqrMagnitude > 1E-06f))
			{
				return Vector3.forward;
			}
			return forward.normalized;
		}

		private static Vector3 GetSafeUp(Vector3 up)
		{
			if (!(up.sqrMagnitude > 1E-06f))
			{
				return Vector3.up;
			}
			return up.normalized;
		}
	}
}
