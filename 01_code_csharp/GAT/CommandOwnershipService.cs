using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GAT
{
	[DisallowMultipleComponent]
	[DefaultExecutionOrder(-9000)]
	public sealed class CommandOwnershipService : MonoBehaviour, IWorldSerializationParticipant
	{
		private const string WorldSerializationSectionId = "gat.command-locks";

		private HashSet<CommandOwnershipToken> _pendingDeletedOwners = new HashSet<CommandOwnershipToken>();

		private HashSet<CommandOwnershipToken> _processingDeletedOwners = new HashSet<CommandOwnershipToken>();

		private CommandOwnershipLedger _ledger;

		private int _generation;

		private bool _initialized;

		private bool _subscribedToGAT;

		private bool _dispatchingDeletedOwners;

		private Handle[] _closestHandlesScratch = Array.Empty<Handle>();

		private float[] _closestDistancesScratch = Array.Empty<float>();

		private readonly Handle[] _singleHandleScratch = new Handle[1];

		private Template _workerTemplate;

		private GATTemplateEntry _workerTemplateEntry;

		private int _ownedWorkerCount;

		private int _lockedUnownedWorkerCount;

		public int Generation => _generation;

		public int AvailableWorkerCount => Mathf.Max(0, (_workerTemplateEntry?.count ?? 0) - _ownedWorkerCount - _lockedUnownedWorkerCount);

		public int WorkerTemplateAgentCount => _workerTemplateEntry?.count ?? 0;

		public int WorkerTemplateIndex { get; private set; } = -1;

		public event Action<CommandOwnershipToken> onOwnedHandlesDeleted;

		public event Action<CommandOwnershipToken, Handle> onCommandOwnershipLocked;

		public event Action onAvailableWorkerCountChanged;

		public void ConfigureWorkerTemplate(Template workerTemplate)
		{
			_workerTemplate = workerTemplate;
			RefreshWorkerTemplateEntry();
		}

		private void Awake()
		{
			EnsureLedger();
		}

		private void OnEnable()
		{
			if (_initialized)
			{
				SubscribeToGAT();
			}
		}

		private void OnDisable()
		{
			UnsubscribeFromGAT();
		}

		private void OnDestroy()
		{
			Shutdown();
		}

		public void Initialize()
		{
			EnsureLedger();
			if (!_initialized)
			{
				_initialized = true;
				if (_generation == 0)
				{
					_generation = 1;
				}
			}
			SubscribeToGAT();
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("gat.command-locks", this, 110, SaveWorldSerialization, LoadWorldSerialization);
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
				long position = stream.Position;
				binaryWriter.Write(0);
				int num = 0;
				for (int i = 0; i < 65536; i++)
				{
					if (_ledger.IsLocked((ushort)i))
					{
						binaryWriter.Write((ushort)i);
						num++;
					}
				}
				long position2 = stream.Position;
				stream.Position = position;
				binaryWriter.Write(num);
				stream.Position = position2;
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			EnsureLedger();
			_ledger.ClearLocks();
			_lockedUnownedWorkerCount = 0;
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				if (stream.Length < 4)
				{
					throw new InvalidDataException("Command lock section is truncated.");
				}
				int num = binaryReader.ReadInt32();
				if (num < 0 || num > 65536 || stream.Length - stream.Position != num * 2)
				{
					throw new InvalidDataException("Command lock section has an invalid handle count.");
				}
				Handle[] array = ((num > 0) ? new Handle[num] : Array.Empty<Handle>());
				for (int i = 0; i < num; i++)
				{
					Handle handle = new Handle
					{
						stableIndex = binaryReader.ReadUInt16()
					};
					if (!IsCommandLockCandidate(handle) || _ledger.IsLocked(handle.stableIndex))
					{
						throw new InvalidDataException("Command lock section contains an invalid handle.");
					}
					_ledger.SetLocked(handle.stableIndex, locked: true);
					array[i] = handle;
				}
				_lockedUnownedWorkerCount = num;
				World.gatUtilities?.SetInstancesScreenIconIndex(array, ScreenIcon.LOCKED);
				onAvailableWorkerCountChanged?.Invoke();
			}
			yield break;
		}

		public Handle[] FindAvailableWorkers(int agentCount, Vector3? closestToWorldPosition = null, float maxDistanceFromWorldPosition = -1f, Predicate<Handle> additionalFilter = null)
		{
			if (!_initialized || agentCount <= 0 || World.gat == null || _workerTemplateEntry == null)
			{
				return Array.Empty<Handle>();
			}
			int num = Mathf.Min(agentCount, AvailableWorkerCount);
			if (num <= 0)
			{
				return Array.Empty<Handle>();
			}
			if (closestToWorldPosition.HasValue)
			{
				bool flag = HasMaxDistance(maxDistanceFromWorldPosition);
				if (TryClaimClosestAgents(num, closestToWorldPosition.Value, maxDistanceFromWorldPosition, additionalFilter, out var result))
				{
					return result;
				}
				if (flag)
				{
					return Array.Empty<Handle>();
				}
			}
			return ClaimInRangeOrder(num, additionalFilter);
		}

		public bool IsHandleWithinDistance(Handle handle, Vector3 worldPosition, float maxDistance)
		{
			MapManager mapManager = World.mapManager;
			if (handle.isNull || mapManager == null || float.IsNaN(maxDistance) || maxDistance < 0f || !mapManager.TryGetCachedPackedCell(handle.stableIndex, out var packedCell))
			{
				return false;
			}
			Vector3 vector = Cell.Unpack(packedCell) + Vector3.one * 0.5f;
			float num = maxDistance * maxDistance;
			return (vector - worldPosition).sqrMagnitude <= num;
		}

		private Handle[] ClaimInRangeOrder(int selectionLimit, Predicate<Handle> additionalFilter)
		{
			Handle[] array = new Handle[selectionLimit];
			int num = 0;
			GetWorkerPhysicalRange(out var startIndex, out var endIndex);
			for (int i = startIndex; i < endIndex; i++)
			{
				Handle handle = World.gat.GetHandle((ushort)i);
				if (IsAvailableWorker(handle, additionalFilter))
				{
					array[num++] = handle;
					if (num == array.Length)
					{
						return array;
					}
				}
			}
			if (num == 0)
			{
				return Array.Empty<Handle>();
			}
			if (num != array.Length)
			{
				Array.Resize(ref array, num);
			}
			return array;
		}

		private bool TryClaimClosestAgents(int selectionLimit, Vector3 closestToWorldPosition, float maxDistanceFromWorldPosition, Predicate<Handle> additionalFilter, out Handle[] result)
		{
			result = null;
			MapManager mapManager = World.mapManager;
			if (mapManager == null)
			{
				return false;
			}
			bool flag = HasMaxDistance(maxDistanceFromWorldPosition);
			float num = Mathf.Max(0f, maxDistanceFromWorldPosition);
			float num2 = (flag ? (num * num) : 0f);
			EnsureClosestScratch(selectionLimit);
			int targetX = Mathf.FloorToInt(closestToWorldPosition.x);
			int targetZ = Mathf.FloorToInt(closestToWorldPosition.z);
			int currentCount = 0;
			GetWorkerPhysicalRange(out var startIndex, out var endIndex);
			for (int i = startIndex; i < endIndex; i++)
			{
				Handle handle = World.gat.GetHandle((ushort)i);
				if (!IsAvailableWorker(handle, additionalFilter))
				{
					continue;
				}
				if (!mapManager.TryGetCachedPackedCell(handle.stableIndex, out var packedCell))
				{
					if (!flag)
					{
						return false;
					}
					continue;
				}
				Vector3Int vector3Int = Cell.Unpack(packedCell);
				float horizontalDistanceSq = GetHorizontalDistanceSq(vector3Int.x, vector3Int.z, targetX, targetZ);
				if (!flag || !(horizontalDistanceSq > num2))
				{
					InsertClosestCandidate(ref currentCount, selectionLimit, handle, horizontalDistanceSq);
				}
			}
			if (currentCount == 0)
			{
				result = Array.Empty<Handle>();
				return true;
			}
			result = new Handle[currentCount];
			Array.Copy(_closestHandlesScratch, result, currentCount);
			return true;
		}

		private static bool HasMaxDistance(float maxDistance)
		{
			if (!float.IsNaN(maxDistance))
			{
				return maxDistance >= 0f;
			}
			return false;
		}

		private void EnsureClosestScratch(int count)
		{
			if (_closestHandlesScratch.Length < count)
			{
				Array.Resize(ref _closestHandlesScratch, count);
			}
			if (_closestDistancesScratch.Length < count)
			{
				Array.Resize(ref _closestDistancesScratch, count);
			}
		}

		private void InsertClosestCandidate(ref int currentCount, int capacity, Handle handle, float distanceSq)
		{
			ushort stableIndex = handle.stableIndex;
			if (currentCount == capacity && !IsCloser(distanceSq, stableIndex, _closestDistancesScratch[currentCount - 1], _closestHandlesScratch[currentCount - 1].stableIndex))
			{
				return;
			}
			int num = Mathf.Min(currentCount, capacity - 1);
			while (num > 0 && IsCloser(distanceSq, stableIndex, _closestDistancesScratch[num - 1], _closestHandlesScratch[num - 1].stableIndex))
			{
				if (num < capacity)
				{
					_closestDistancesScratch[num] = _closestDistancesScratch[num - 1];
					_closestHandlesScratch[num] = _closestHandlesScratch[num - 1];
				}
				num--;
			}
			_closestDistancesScratch[num] = distanceSq;
			_closestHandlesScratch[num] = handle;
			if (currentCount < capacity)
			{
				currentCount++;
			}
		}

		private static bool IsCloser(float candidateDistance, ushort candidateStableIndex, float existingDistance, ushort existingStableIndex)
		{
			if (!(candidateDistance < existingDistance))
			{
				if (candidateDistance == existingDistance)
				{
					return candidateStableIndex < existingStableIndex;
				}
				return false;
			}
			return true;
		}

		private static float GetHorizontalDistanceSq(int x, int z, int targetX, int targetZ)
		{
			float num = x - targetX;
			float num2 = z - targetZ;
			return num * num + num2 * num2;
		}

		public bool TryAcquire(CommandOwnershipKind kind, Handle[] handles, bool countsTowardWorkerAvailability, out CommandOwnershipToken token)
		{
			token = null;
			if (!_initialized || !_ledger.TryAcquire(kind, handles, out token))
			{
				return false;
			}
			ConfigureToken(token, countsTowardWorkerAvailability);
			return true;
		}

		internal bool TryAcquireEmpty(CommandOwnershipKind kind, bool countsTowardWorkerAvailability, out CommandOwnershipToken token)
		{
			token = null;
			if (!_initialized || !_ledger.TryAcquireEmpty(kind, out token))
			{
				return false;
			}
			ConfigureToken(token, countsTowardWorkerAvailability);
			return true;
		}

		public bool TryAdd(CommandOwnershipToken token, Handle[] handles)
		{
			if (!CanUseToken(token))
			{
				return false;
			}
			int agentCount = token.AgentCount;
			if (!_ledger.TryAdd(token, handles))
			{
				return false;
			}
			int num = token.AgentCount - agentCount;
			if (num > 0 && token.CountsTowardWorkerAvailability)
			{
				AdjustWorkerCounts(num, 0);
			}
			return true;
		}

		public bool TryRemove(CommandOwnershipToken token, Handle[] handles)
		{
			if (!CanUseToken(token))
			{
				return false;
			}
			int agentCount = token.AgentCount;
			if (!_ledger.TryRemove(token, handles, out var lockedCount))
			{
				return false;
			}
			int num = agentCount - token.AgentCount;
			if (num > 0 && token.CountsTowardWorkerAvailability)
			{
				AdjustWorkerCounts(-num, lockedCount);
			}
			return true;
		}

		public bool TryTransfer(CommandOwnershipToken source, CommandOwnershipToken destination, Handle[] handles)
		{
			if (CanTransfer(source, destination))
			{
				return _ledger.TryTransfer(source, destination, handles);
			}
			return false;
		}

		public bool TryTransferAll(CommandOwnershipToken source, CommandOwnershipToken destination)
		{
			if (CanTransfer(source, destination))
			{
				return _ledger.TryTransferAll(source, destination);
			}
			return false;
		}

		public bool ReleaseCommandOwnership(CommandOwnershipToken token)
		{
			if (!CanUseToken(token))
			{
				return false;
			}
			int num = (token.CountsTowardWorkerAvailability ? token.AgentCount : 0);
			int lockedUnownedDelta = ((num > 0) ? CountLocked(token.StableIndices) : 0);
			if (!_ledger.ReleaseCommandOwnership(token))
			{
				return false;
			}
			_pendingDeletedOwners.Remove(token);
			if (num > 0)
			{
				AdjustWorkerCounts(-num, lockedUnownedDelta);
			}
			return true;
		}

		public bool IsCommandLocked(Handle handle)
		{
			if (_initialized && !handle.isNull && _ledger != null)
			{
				return _ledger.IsLocked(handle.stableIndex);
			}
			return false;
		}

		public bool IsCommandLockCandidate(Handle handle)
		{
			WolfMama activeInstance = WolfMama.ActiveInstance;
			if (_initialized && !handle.isNull && World.gat != null && World.gat.IsHandleValid(handle) && (activeInstance == null || activeInstance.FakeGATHandle != handle))
			{
				return World.gat.GetTemplateIndexFromHandle(handle) == WorkerTemplateIndex;
			}
			return false;
		}

		public bool SetCommandLocked(Handle handle, bool locked)
		{
			if (!IsCommandLockCandidate(handle))
			{
				return false;
			}
			ushort stableIndex = handle.stableIndex;
			if (_ledger.IsLocked(stableIndex) == locked)
			{
				return true;
			}
			CommandOwnershipToken owner = _ledger.GetOwner(stableIndex);
			_ledger.SetLocked(stableIndex, locked);
			if (owner == null)
			{
				AdjustWorkerCounts(0, locked ? 1 : (-1));
			}
			_singleHandleScratch[0] = handle;
			World.gatUtilities?.SetInstancesScreenIconIndex(_singleHandleScratch, locked ? ScreenIcon.LOCKED : ScreenIcon.NONE);
			if (locked)
			{
				onCommandOwnershipLocked?.Invoke(owner, handle);
			}
			return true;
		}

		public void ResetForWorldLoad()
		{
			EnsureLedger();
			_generation = ((_generation == int.MaxValue) ? 1 : (_generation + 1));
			_ledger.Reset();
			_ownedWorkerCount = 0;
			_lockedUnownedWorkerCount = 0;
			ClearPendingDeleted();
			onAvailableWorkerCountChanged?.Invoke();
		}

		public void Shutdown()
		{
			if (_initialized || _ledger != null)
			{
				UnsubscribeFromGAT();
				ClearPendingDeleted();
				_ledger?.Reset();
				_ownedWorkerCount = 0;
				_lockedUnownedWorkerCount = 0;
				_initialized = false;
				onAvailableWorkerCountChanged?.Invoke();
			}
		}

		private void LateUpdate()
		{
			if (!_initialized || _pendingDeletedOwners.Count == 0)
			{
				return;
			}
			HashSet<CommandOwnershipToken> pendingDeletedOwners = _pendingDeletedOwners;
			_pendingDeletedOwners = _processingDeletedOwners;
			_processingDeletedOwners = pendingDeletedOwners;
			_pendingDeletedOwners.Clear();
			_dispatchingDeletedOwners = true;
			try
			{
				foreach (CommandOwnershipToken processingDeletedOwner in _processingDeletedOwners)
				{
					if (processingDeletedOwner.IsActive)
					{
						onOwnedHandlesDeleted?.Invoke(processingDeletedOwner);
					}
				}
			}
			finally
			{
				_dispatchingDeletedOwners = false;
				_processingDeletedOwners.Clear();
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (_initialized && _ledger.TryRemoveHandle(handle, out var token, out var wasLocked))
			{
				if (token != null && token.CountsTowardWorkerAvailability)
				{
					AdjustWorkerCounts(-1, 0);
				}
				else if (wasLocked)
				{
					AdjustWorkerCounts(0, -1);
				}
				if (token != null && token.IsActive)
				{
					_pendingDeletedOwners.Add(token);
				}
			}
		}

		private void AdjustWorkerCounts(int ownedDelta, int lockedUnownedDelta)
		{
			_ownedWorkerCount = Mathf.Max(0, _ownedWorkerCount + ownedDelta);
			_lockedUnownedWorkerCount = Mathf.Max(0, _lockedUnownedWorkerCount + lockedUnownedDelta);
			onAvailableWorkerCountChanged?.Invoke();
		}

		private int CountLocked(IReadOnlyList<ushort> stableIndices)
		{
			int num = 0;
			for (int i = 0; i < stableIndices.Count; i++)
			{
				if (_ledger.IsLocked(stableIndices[i]))
				{
					num++;
				}
			}
			return num;
		}

		private void ConfigureToken(CommandOwnershipToken token, bool countsTowardWorkerAvailability)
		{
			token.CountsTowardWorkerAvailability = countsTowardWorkerAvailability;
			if (countsTowardWorkerAvailability && token.AgentCount > 0)
			{
				AdjustWorkerCounts(token.AgentCount, 0);
			}
		}

		private bool CanTransfer(CommandOwnershipToken source, CommandOwnershipToken destination)
		{
			if (CanUseToken(source) && CanUseToken(destination))
			{
				return source.CountsTowardWorkerAvailability == destination.CountsTowardWorkerAvailability;
			}
			return false;
		}

		private bool CanUseToken(CommandOwnershipToken token)
		{
			if (_initialized && _ledger != null)
			{
				return token != null;
			}
			return false;
		}

		private bool IsAvailableWorker(Handle handle, Predicate<Handle> additionalFilter)
		{
			if (!_ledger.IsLocked(handle.stableIndex) && _ledger.GetOwner(handle.stableIndex) == null)
			{
				return additionalFilter?.Invoke(handle) ?? true;
			}
			return false;
		}

		private void GetWorkerPhysicalRange(out int startIndex, out int endIndex)
		{
			startIndex = Mathf.Max(0, _workerTemplateEntry.startIndex);
			endIndex = Mathf.Min(World.gat.instanceCount, _workerTemplateEntry.startIndex + _workerTemplateEntry.count);
		}

		private void EnsureLedger()
		{
			if (_ledger == null)
			{
				_ledger = new CommandOwnershipLedger();
			}
		}

		private void SubscribeToGAT()
		{
			if (!_subscribedToGAT && !(World.gat == null))
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onGATInstanceCountChanged += OnGATAvailabilityChanged;
				World.gat.OnTemplateEntriesLayoutChanged += RefreshWorkerTemplateEntry;
				_subscribedToGAT = true;
			}
		}

		private void UnsubscribeFromGAT()
		{
			if (_subscribedToGAT && !(World.gat == null))
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onGATInstanceCountChanged -= OnGATAvailabilityChanged;
				World.gat.OnTemplateEntriesLayoutChanged -= RefreshWorkerTemplateEntry;
				_subscribedToGAT = false;
			}
		}

		private void OnGATAvailabilityChanged()
		{
			onAvailableWorkerCountChanged?.Invoke();
		}

		private void RefreshWorkerTemplateEntry()
		{
			WorkerTemplateIndex = ((World.gat != null) ? World.gat.GetTemplateIndex(_workerTemplate) : (-1));
			IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
			_workerTemplateEntry = ((readOnlyList != null && WorkerTemplateIndex >= 0 && WorkerTemplateIndex < readOnlyList.Count) ? readOnlyList[WorkerTemplateIndex] : null);
		}

		private void ClearPendingDeleted()
		{
			_pendingDeletedOwners.Clear();
			if (!_dispatchingDeletedOwners)
			{
				_processingDeletedOwners.Clear();
			}
		}
	}
}
